using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace PdfCekirdek;

/// <summary>Kitaplığın okuyabildiği bir belge türü.</summary>
public sealed record DocKind(string Key, string Name, string[] Extensions)
{
    /// <summary>Ayarlar penceresinde görünen ad, ör. "Word (.docx)".</summary>
    public string Label => $"{Name} ({string.Join(", ", Extensions)})";
}

public static class DocKinds
{
    public const string Pdf = "pdf";

    public static readonly IReadOnlyList<DocKind> All = new[]
    {
        new DocKind(Pdf, "PDF", new[] { ".pdf" }),
        new DocKind("word", "Word", new[] { ".docx" }),
        new DocKind("excel", "Excel", new[] { ".xlsx" }),
        new DocKind("powerpoint", "PowerPoint", new[] { ".pptx" }),
        new DocKind("metin", "Düz metin", new[] { ".txt", ".md" }),
    };

    /// <summary>Dosyanın türü; tanınmayan uzantıda null.</summary>
    public static DocKind? Of(string path)
    {
        string ext = Path.GetExtension(path);
        return All.FirstOrDefault(k => k.Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Seçili türlerin uzantıları. Hiçbiri seçili değilse (ya da anahtarlar tanınmıyorsa) yalnızca PDF.</summary>
    public static string[] Extensions(IEnumerable<string>? keys)
    {
        var set = new HashSet<string>(keys ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var list = All.Where(k => set.Contains(k.Key)).SelectMany(k => k.Extensions).ToArray();
        return list.Length > 0 ? list : All[0].Extensions;
    }
}

/// <summary>Türüne göre doğru okuyucuyu seçer.</summary>
public static class DocExtractor
{
    public static ExtractedPdf Extract(string path, CancellationToken ct, Action? heartbeat = null) =>
        DocKinds.Of(path)?.Key switch
        {
            null or DocKinds.Pdf => PdfExtractor.Extract(path, ct, heartbeat),
            _ => OfficeExtractor.Extract(path, ct, heartbeat),
        };

    public static string Describe(string path, Exception e)
    {
        if (DocKinds.Of(path)?.Key is null or DocKinds.Pdf) return PdfExtractor.Describe(e);
        return e switch
        {
            FileNotFoundException or DirectoryNotFoundException => "Dosya bulunamadı",
            UnauthorizedAccessException => "Erişim izni yok",
            InvalidDataException or XmlException => "Şifreli, bozuk ya da desteklenmeyen dosya",
            IOException => "Dosya okunamadı (kullanımda olabilir)",
            OutOfMemoryException => "Belge belleğe sığmadı",
            _ => "Bozuk ya da desteklenmeyen dosya",
        };
    }
}

/// <summary>
/// Word (.docx), Excel (.xlsx), PowerPoint (.pptx) ve düz metin dosyalarından yazı çıkarır.
/// Office dosyaları içinde XML bulunan zip arşivleridir; ek kütüphane gerekmez.
/// "Sayfa" karşılığı: Word'de sayfa sonları, Excel'de çalışma sayfaları, PowerPoint'te slaytlar.
/// </summary>
public static class OfficeExtractor
{
    private const int TextChunk = 6000;

    public static ExtractedPdf Extract(string path, CancellationToken ct, Action? heartbeat = null)
    {
        var result = new ExtractedPdf();
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        result.FileHash = SHA256.HashData(fs).AsSpan(0, 16).ToArray();
        fs.Position = 0;
        heartbeat?.Invoke();

        var pages = new List<string>();
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".txt" or ".md")
        {
            pages = Chunks(ReadPlainText(fs));
        }
        else
        {
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            ReadCore(zip, result);
            switch (ext)
            {
                case ".docx": ReadWord(zip, pages, ct, heartbeat); break;
                case ".xlsx": ReadExcel(zip, pages, ct, heartbeat); break;
                case ".pptx": ReadSlides(zip, pages, ct, heartbeat); break;
                default: throw new InvalidDataException("Desteklenmeyen tür: " + ext);
            }
        }

        long total = 0;
        foreach (string raw in pages)
        {
            if (result.Pages.Count >= PdfExtractor.MaxPages || total > PdfExtractor.MaxTotalChars)
            {
                result.Truncated = true;
                break;
            }
            string text = TextFold.Clean(raw);
            if (text.Length > PdfExtractor.MaxPageChars)
            {
                text = text[..PdfExtractor.MaxPageChars];
                result.Truncated = true;
            }
            result.Pages.Add(text);
            total += text.Length;
        }
        result.PageCount = Math.Max(pages.Count, 1);
        return result;
    }

    // ---------------------------------------------------------------- düz metin

    private static string ReadPlainText(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        byte[] bytes = ms.ToArray();
        if (bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF)))
            return (bytes[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode).GetString(bytes, 2, bytes.Length - 2);
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            // UTF-8 değil: eski Türkçe Windows metin dosyası say.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1254).GetString(bytes);
        }
    }

    /// <summary>Uzun metni satır sonlarından bölerek "sayfalara" ayırır (alıntılar ve sayfa numaraları anlamlı olsun).</summary>
    private static List<string> Chunks(string text)
    {
        var pages = new List<string>();
        int start = 0;
        while (start < text.Length)
        {
            int end = Math.Min(text.Length, start + TextChunk);
            if (end < text.Length)
            {
                int nl = text.LastIndexOf('\n', end - 1, end - start);
                if (nl > start + TextChunk / 2) end = nl + 1;
            }
            pages.Add(text[start..end]);
            start = end;
        }
        return pages;
    }

    // ---------------------------------------------------------------- Office

    private static readonly XmlReaderSettings XmlSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true,
    };

    private static XmlReader Open(ZipArchiveEntry entry) => XmlReader.Create(entry.Open(), XmlSettings);

    /// <summary>Başlık ve yazar (docProps/core.xml).</summary>
    private static void ReadCore(ZipArchive zip, ExtractedPdf result)
    {
        var entry = zip.GetEntry("docProps/core.xml");
        if (entry == null) return;
        try
        {
            using var xml = Open(entry);
            while (xml.Read())
            {
                if (xml.NodeType != XmlNodeType.Element) continue;
                if (xml.LocalName == "title") result.Title = Tidy(xml.ReadElementContentAsString());
                else if (xml.LocalName == "creator") result.Author = Tidy(xml.ReadElementContentAsString());
            }
        }
        catch (XmlException)
        {
            // Künye okunamazsa belgenin kendisi yine okunur.
        }
    }

    private static string? Tidy(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = TextFold.Clean(s).Replace('\n', ' ').Trim();
        if (s.Length > 300) s = s[..300];
        return s.Length == 0 ? null : s;
    }

    private static void ReadWord(ZipArchive zip, List<string> pages, CancellationToken ct, Action? heartbeat)
    {
        var entry = zip.GetEntry("word/document.xml") ?? throw new InvalidDataException("word/document.xml yok");
        var page = new StringBuilder();
        void Flush()
        {
            if (page.Length > 0) pages.Add(page.ToString());
            page.Clear();
            heartbeat?.Invoke();
        }
        using var xml = Open(entry);
        while (xml.Read())
        {
            if (xml.NodeType == XmlNodeType.Element)
            {
                switch (xml.LocalName)
                {
                    case "t":
                        if (!xml.IsEmptyElement) page.Append(xml.ReadElementContentAsString());
                        break;
                    case "tab":
                        page.Append('\t');
                        break;
                    case "lastRenderedPageBreak":
                        Flush();
                        break;
                    case "br":
                        if (xml.GetAttribute("type", xml.NamespaceURI) == "page") Flush();
                        else page.Append('\n');
                        break;
                }
            }
            else if (xml.NodeType == XmlNodeType.EndElement && xml.LocalName is "p" or "tc")
            {
                page.Append(xml.LocalName == "p" ? '\n' : '\t');
                ct.ThrowIfCancellationRequested();
            }
        }
        Flush();
    }

    private static void ReadSlides(ZipArchive zip, List<string> pages, CancellationToken ct, Action? heartbeat)
    {
        foreach (var entry in Numbered(zip, "ppt/slides/slide"))
        {
            ct.ThrowIfCancellationRequested();
            var slide = new StringBuilder();
            using (var xml = Open(entry))
            {
                while (xml.Read())
                {
                    if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "t" && !xml.IsEmptyElement) slide.Append(xml.ReadElementContentAsString());
                    else if (xml.NodeType == XmlNodeType.EndElement && xml.LocalName == "p") slide.Append('\n');
                }
            }
            pages.Add(slide.ToString());
            heartbeat?.Invoke();
        }
    }

    private static void ReadExcel(ZipArchive zip, List<string> pages, CancellationToken ct, Action? heartbeat)
    {
        var shared = new List<string>();
        var sharedEntry = zip.GetEntry("xl/sharedStrings.xml");
        if (sharedEntry != null)
        {
            using var xml = Open(sharedEntry);
            StringBuilder? item = null;
            bool phonetic = false;
            while (xml.Read())
            {
                if (xml.NodeType == XmlNodeType.Element)
                {
                    if (xml.LocalName == "si") item = new StringBuilder();
                    else if (xml.LocalName == "rPh") phonetic = !xml.IsEmptyElement;
                    else if (xml.LocalName == "t" && item != null && !xml.IsEmptyElement)
                    {
                        string value = xml.ReadElementContentAsString();
                        if (!phonetic) item.Append(value);
                    }
                }
                else if (xml.NodeType == XmlNodeType.EndElement)
                {
                    if (xml.LocalName == "rPh") phonetic = false;
                    else if (xml.LocalName == "si" && item != null)
                    {
                        shared.Add(item.ToString());
                        item = null;
                        if (shared.Count % 20000 == 0)
                        {
                            ct.ThrowIfCancellationRequested();
                            heartbeat?.Invoke();
                        }
                    }
                }
            }
        }

        foreach (var entry in Numbered(zip, "xl/worksheets/sheet"))
        {
            ct.ThrowIfCancellationRequested();
            var sheet = new StringBuilder();
            using (var xml = Open(entry))
            {
                string type = "";
                int cells = 0;
                while (xml.Read())
                {
                    if (xml.NodeType == XmlNodeType.Element)
                    {
                        if (xml.LocalName == "c") type = xml.GetAttribute("t") ?? "";
                        else if (xml.LocalName is "v" or "t" && !xml.IsEmptyElement)
                        {
                            bool isValue = xml.LocalName == "v";
                            string value = xml.ReadElementContentAsString();
                            if (isValue && type == "s") value = int.TryParse(value, out int i) && i >= 0 && i < shared.Count ? shared[i] : "";
                            else if (isValue && type == "b") value = value == "1" ? "DOĞRU" : "YANLIŞ";
                            if (value.Length > 0 && sheet.Length <= PdfExtractor.MaxPageChars) sheet.Append(value).Append('\t');
                            if (++cells % 20000 == 0)
                            {
                                ct.ThrowIfCancellationRequested();
                                heartbeat?.Invoke();
                            }
                        }
                    }
                    else if (xml.NodeType == XmlNodeType.EndElement && xml.LocalName == "row" && sheet.Length <= PdfExtractor.MaxPageChars)
                    {
                        sheet.Append('\n');
                    }
                }
            }
            pages.Add(sheet.ToString());
            heartbeat?.Invoke();
        }
    }

    /// <summary>"önek1.xml, önek2.xml, …" girdilerini numara sırasıyla döndürür.</summary>
    private static List<ZipArchiveEntry> Numbered(ZipArchive zip, string prefix) =>
        zip.Entries
            .Where(e => e.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .Select(e => (Entry: e, Number: int.TryParse(e.FullName.AsSpan(prefix.Length, e.FullName.Length - prefix.Length - 4), out int n) ? n : -1))
            .Where(x => x.Number >= 0)
            .OrderBy(x => x.Number)
            .Select(x => x.Entry)
            .ToList();
}
