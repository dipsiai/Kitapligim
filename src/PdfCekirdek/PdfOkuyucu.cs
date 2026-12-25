using System.Security.Cryptography;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;

namespace PdfCekirdek;

/// <summary>Bir PDF'ten okunanlar.</summary>
public sealed class ExtractedPdf
{
    public int PageCount;
    public string? Title;
    public string? Author;
    /// <summary>Sayfa metinleri (temizlenmiş); metni olmayan sayfa boş string.</summary>
    public List<string> Pages = new();
    /// <summary>Sınır aşıldığı için belgenin yalnızca baş tarafı okundu.</summary>
    public bool Truncated;
    public byte[] FileHash = Array.Empty<byte>();
}

/// <summary>PDF dosyasından sayfa sayfa metin çıkarır (PdfPig ile).</summary>
public static class PdfExtractor
{
    public const int MaxPages = 5000;
    public const int MaxPageChars = 200_000;
    public const long MaxTotalChars = 30_000_000;

    /// <param name="heartbeat">Her sayfadan sonra çağrılır: okuma ilerliyor demektir.</param>
    public static ExtractedPdf Extract(string path, CancellationToken ct, Action? heartbeat = null)
    {
        var result = new ExtractedPdf();
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            result.FileHash = SHA256.HashData(fs).AsSpan(0, 16).ToArray();
        heartbeat?.Invoke();

        using var doc = PdfDocument.Open(path, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
        result.PageCount = doc.NumberOfPages;
        result.Title = Tidy(doc.Information.Title);
        result.Author = Tidy(doc.Information.Author);

        long total = 0;
        int pages = Math.Min(result.PageCount, MaxPages);
        for (int i = 1; i <= pages; i++)
        {
            ct.ThrowIfCancellationRequested();
            string text;
            try
            {
                var page = doc.GetPage(i);
                text = ContentOrderTextExtractor.GetText(page);
                if (string.IsNullOrWhiteSpace(text)) text = string.Join(' ', page.GetWords().Select(w => w.Text));
            }
            catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException)
            {
                text = "";   // bozuk tek bir sayfa bütün belgeyi düşürmesin
            }
            text = TextFold.Clean(text);
            if (text.Length > MaxPageChars) text = text[..MaxPageChars];
            result.Pages.Add(text);
            total += text.Length;
            heartbeat?.Invoke();
            if (total > MaxTotalChars)
            {
                result.Truncated = true;
                break;
            }
        }
        if (pages < result.PageCount) result.Truncated = true;
        return result;
    }

    /// <summary>Hatayı kullanıcıya gösterilecek kısa bir nedene çevirir.</summary>
    public static string Describe(Exception e) => e switch
    {
        PdfDocumentEncryptedException => "Şifreli PDF",
        FileNotFoundException or DirectoryNotFoundException => "Dosya bulunamadı",
        UnauthorizedAccessException => "Erişim izni yok",
        IOException => "Dosya okunamadı (kullanımda olabilir)",
        OutOfMemoryException => "Belge belleğe sığmadı",
        _ => "Bozuk ya da desteklenmeyen PDF",
    };

    private static string? Tidy(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = TextFold.Clean(s).Replace('\n', ' ').Trim();
        if (s.Length > 300) s = s[..300];
        return s.Length == 0 ? null : s;
    }
}
