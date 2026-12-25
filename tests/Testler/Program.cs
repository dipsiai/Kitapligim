using System.Text;
using Ortak;
#if KITAPLIK
using PdfCekirdek;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
#endif

namespace Testler;

/// <summary>
/// Çekirdek denemeleri. Ayrı bir deneme çatısı kullanılmaz: "dotnet run --project tests/Testler" yeter.
/// Bir süzgeç verilirse yalnızca adı onu içeren denemeler çalışır.
/// </summary>
internal static class Program
{
    private static int _checks, _failures;
    private static string _tmp = "";

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length >= 2 && args[0] == "glif")
        {
            GlyphSheet.Write(args[1], args[2..]);
            return 0;
        }
        if (args.Length == 2 && args[0] == "simge")
        {
            IconMaker.Write(args[1]);
            Console.WriteLine("Simgeler yazıldı: " + args[1]);
            return 0;
        }
        if (args.Length >= 2 && args[0] == "gercek")
            return RealRun.Run(args[1], args.Length > 2 ? int.Parse(args[2]) : 120, args.Length > 3 ? args[3] : "");
#if KITAPLIK
        if (args.Length == 2 && args[0] == "ornek")
        {
            MakeSamples(args[1]);
            Console.WriteLine("Örnek belgeler yazıldı: " + args[1]);
            return 0;
        }
#endif
        string filter = args.Length > 0 ? args[0] : "";
        _tmp = Path.Combine(Path.GetTempPath(), "dosya-araclari-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tmp);
        try
        {
            var tests = new (string Name, Action Body)[]
            {
                ("filtre: sistem klasörleri", FilterSystem),
                ("filtre: dosyalar ve uzantılar", FilterFiles),
                ("filtre: Unity projesi", FilterUnity),
                ("kopya: gruplar", DuplicateGroups),
                ("kopya: seçenekler", DuplicateOptions),
                ("kopya: önbellek ve değişen dosya", DuplicateCache),
                ("kabuk: geri dönüşüm kutusu", RecycleBin),
                ("kabuk: dosya kimliği", FileIdentity),
#if KITAPLIK
                ("metin: sadeleştirme", Folding),
                ("metin: sorgu ve alıntı", QueryAndSnippet),
                ("benzerlik: kümeler", SimilarityClusters),
                ("pdf: dizin ve arama", PdfSearch),
                ("pdf: gruplar, taşıma, eşitleme", PdfOrganize),
                ("belge: Word, Excel, PowerPoint, metin", OfficeDocs),
#endif
                ("arayüz: tekerlekle yumuşak kaydırma", WheelGlide),
            };
            foreach (var (name, body) in tests)
            {
                if (!name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                Console.WriteLine(name);
                try
                {
                    body();
                }
                catch (Exception e)
                {
                    _failures++;
                    Console.WriteLine("  İSTİSNA: " + e);
                }
            }
        }
        finally
        {
            try { Directory.Delete(_tmp, recursive: true); }
            catch (IOException) { }
        }
        Console.WriteLine(_failures == 0 ? $"TAMAM: {_checks} denetim geçti" : $"BAŞARISIZ: {_failures} hata ({_checks} denetim)");
        return _failures == 0 ? 0 : 1;
    }

    private static void Check(bool condition, string what)
    {
        _checks++;
        if (condition) return;
        _failures++;
        Console.WriteLine("  HATA: " + what);
    }

    private static void Eq<T>(T expected, T actual, string what)
    {
        Check(EqualityComparer<T>.Default.Equals(expected, actual), $"{what}: beklenen <{expected}>, gelen <{actual}>");
    }

    private static string Dir(params string[] parts)
    {
        string d = Path.Combine(new[] { _tmp }.Concat(parts).ToArray());
        Directory.CreateDirectory(d);
        return d;
    }

    private static void WriteRandom(string path, int size, int seed)
    {
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
    }

    // ---------------------------------------------------------------- filtre

    private static void FilterSystem()
    {
        var f = new ScanFilter(new ScanSettings(), new[] { @"C:\", @"D:\" });
        foreach (var p in new[]
                 {
                     @"C:\Windows", @"C:\Program Files", @"C:\Program Files (x86)", @"C:\ProgramData", @"C:\$Recycle.Bin",
                     @"D:\System Volume Information", @"D:\$RECYCLE.BIN", @"C:\Users\Ayse\AppData", @"C:\Users\Default",
                     @"D:\proje\.git", @"D:\proje\node_modules",
                 })
            Check(!f.WouldEnter(p), "atlanmalıydı: " + p);
        foreach (var p in new[]
                 {
                     @"C:\Users", @"C:\Users\Ayse", @"C:\Users\Ayse\Desktop", @"C:\Users\Ayse\Documents\Windows",
                     @"D:\Belgeler\AppData", @"D:\pdf", @"C:\Users\Public",
                 })
            Check(f.WouldEnter(p), "girilmeliydi: " + p);
        Check(!f.WouldEnter(@"D:\gizli", FileAttributes.Directory | FileAttributes.Hidden), "gizli klasör atlanmalı");
        Check(!f.WouldEnter(@"D:\baglanti", FileAttributes.Directory | FileAttributes.ReparsePoint), "bağlantı klasörü atlanmalı");

        var off = new ScanFilter(new ScanSettings { SkipSystemFolders = false, SkipHidden = false, SkipDevCaches = false }, new[] { @"C:\" });
        Check(off.WouldEnter(@"C:\Windows"), "seçenek kapalıyken Windows'a girilmeli");
        Check(off.WouldEnter(@"C:\Users\Ayse\AppData"), "seçenek kapalıyken AppData'ya girilmeli");
        Check(off.WouldEnter(@"D:\proje\.git"), "seçenek kapalıyken .git'e girilmeli");
        Check(off.WouldEnter(@"D:\gizli", FileAttributes.Directory | FileAttributes.Hidden), "seçenek kapalıyken gizliye girilmeli");
        Check(!off.WouldEnter(@"D:\baglanti", FileAttributes.Directory | FileAttributes.ReparsePoint), "bağlantıya hiçbir zaman girilmez");

        var excluded = new ScanFilter(new ScanSettings { ExcludedPaths = { @"D:\Oyunlar\" } }, new[] { @"D:\" });
        Check(!excluded.WouldEnter(@"D:\Oyunlar"), "hariç tutulan klasör atlanmalı");
        Check(excluded.WouldEnter(@"D:\Oyunlar2"), "adı benzeyen klasör atlanmamalı");

        var nested = new ScanFilter(new ScanSettings(), new[] { @"D:\", @"D:\Belgeler" });
        Check(!nested.WouldEnter(@"D:\Belgeler"), "iç içe kök, dıştaki taranırken atlanmalı (çift sayılmasın)");
    }

    private static void FilterFiles()
    {
        var f = new ScanFilter(new ScanSettings(), new[] { @"C:\" });
        Check(f.ShouldIncludeFile("a.txt", 10, FileAttributes.Normal), "sıradan dosya");
        Check(!f.ShouldIncludeFile("a.txt", 0, FileAttributes.Normal), "boş dosya sayılmaz");
        Check(!f.ShouldIncludeFile("a.txt", 10, FileAttributes.Hidden), "gizli dosya");
        Check(!f.ShouldIncludeFile("pagefile.sys", 10, FileAttributes.System), "sistem dosyası");
        Check(!f.ShouldIncludeFile("bulut.docx", 10, FileAttributes.Offline), "bulutta duran dosya indirilmemeli");
        Check(!f.ShouldIncludeFile("bulut.docx", 10, (FileAttributes)0x00400000), "bulutta duran dosya (recall)");

        var big = new ScanFilter(new ScanSettings(), new[] { @"C:\" }, minSize: 1000);
        Check(!big.ShouldIncludeFile("a.txt", 999, FileAttributes.Normal), "en küçük boyutun altı");
        Check(big.ShouldIncludeFile("a.txt", 1000, FileAttributes.Normal), "en küçük boyut");

        var pdf = new ScanFilter(new ScanSettings(), new[] { @"C:\" }, 1, new[] { ".pdf" });
        Check(pdf.ShouldIncludeFile("Rapor.PDF", 5, FileAttributes.Normal), "uzantı büyük/küçük harfe bakmaz");
        Check(!pdf.ShouldIncludeFile("rapor.pdfx", 5, FileAttributes.Normal), "benzer uzantı");
        Check(!pdf.ShouldIncludeFile("pdf", 5, FileAttributes.Normal), "uzantısız");
    }

    private static void FilterUnity()
    {
        string unity = Dir("unity", "Oyun");
        foreach (var d in new[] { "Assets", "ProjectSettings", "Library", "Temp" }) Directory.CreateDirectory(Path.Combine(unity, d));
        string plain = Dir("unity", "Duz");
        Directory.CreateDirectory(Path.Combine(plain, "Library"));

        var f = new ScanFilter(new ScanSettings(), new[] { _tmp });
        Check(!f.WouldEnter(Path.Combine(unity, "Library")), "Unity projesinin Library klasörü atlanmalı");
        Check(!f.WouldEnter(Path.Combine(unity, "Temp")), "Unity projesinin Temp klasörü atlanmalı");
        Check(f.WouldEnter(Path.Combine(unity, "Assets")), "Assets klasörüne girilmeli");
        Check(f.WouldEnter(Path.Combine(plain, "Library")), "Unity dışında Library sıradan klasördür");
    }

    // ---------------------------------------------------------------- kopya bulma

    private static string MakeDuplicateTree(string name)
    {
        string root = Dir(name);
        string a = Dir(name, "a"), b = Dir(name, "b"), c = Dir(name, "c"), git = Dir(name, ".git");
        File.WriteAllText(Path.Combine(a, "kucuk.txt"), new string('x', 100));
        File.WriteAllText(Path.Combine(b, "kucuk-kopya.txt"), new string('x', 100));
        File.WriteAllText(Path.Combine(git, "nesne"), new string('x', 100));
        string hidden = Path.Combine(root, "gizli.txt");
        File.WriteAllText(hidden, new string('x', 100));
        File.SetAttributes(hidden, FileAttributes.Hidden);

        WriteRandom(Path.Combine(a, "buyuk.bin"), 600_000, 1);
        File.Copy(Path.Combine(a, "buyuk.bin"), Path.Combine(b, "buyuk-kopya.bin"));
        File.Copy(Path.Combine(a, "buyuk.bin"), Path.Combine(c, "buyuk-kopya2.bin"));

        // Başı ve sonu aynı, ortası farklı: hızlı özet aynı çıkar, tam özet ayırmalı.
        var bytes = File.ReadAllBytes(Path.Combine(a, "buyuk.bin"));
        bytes[300_000] ^= 0xFF;
        File.WriteAllBytes(Path.Combine(c, "ortasi-farkli.bin"), bytes);

        WriteRandom(Path.Combine(a, "ayni-boyut-1.dat"), 5000, 3);
        WriteRandom(Path.Combine(b, "ayni-boyut-2.dat"), 5000, 4);
        File.WriteAllBytes(Path.Combine(a, "bos1.txt"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(b, "bos2.txt"), Array.Empty<byte>());
        File.WriteAllText(Path.Combine(a, "tek.txt"), "yalnızca bir tane");
        return root;
    }

    private static DuplicateScanResult ScanTree(string root, Action<DuplicateScanOptions>? tweak = null, HashCache? cache = null, ScanStatus? st = null)
    {
        var o = new DuplicateScanOptions { Roots = { root } };
        tweak?.Invoke(o);
        return DuplicateScanner.Scan(o, cache, st ?? new ScanStatus(), CancellationToken.None);
    }

    private static void DuplicateGroups()
    {
        string root = MakeDuplicateTree("kopya1");
        var r = ScanTree(root);
        Eq(2, r.Groups.Count, "grup sayısı");
        Eq(3L, r.ExtraCopies, "gereksiz kopya sayısı");
        Eq(2 * 600_000L + 100L, r.WastedBytes, "boşa giden alan");
        var big = r.Groups[0];
        Eq(3, big.Files.Count, "en çok yer kaplayan grup başta, üç kopya");
        Check(big.Files.All(f => f.Name.StartsWith("buyuk")), "ortası farklı dosya gruba girmemeli");
        Check(r.Groups[1].Files.All(f => f.Name.StartsWith("kucuk")), ".git ve gizli dosya gruba girmemeli");
        Eq(0L, r.Errors, "hata sayısı");

        // İç içe kökler aynı dosyayı iki kez saydırmamalı.
        var nested = ScanTree(root, o => o.Roots.Add(Path.Combine(root, "a")));
        Eq(2, nested.Groups.Count, "iç içe kökte grup sayısı");
        Eq(3L, nested.ExtraCopies, "iç içe kökte kopya sayısı");

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        bool cancelled = false;
        try
        {
            DuplicateScanner.Scan(new DuplicateScanOptions { Roots = { root } }, null, new ScanStatus(), cts.Token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        Check(cancelled, "iptal edilen tarama OperationCanceledException fırlatmalı");
    }

    private static void DuplicateOptions()
    {
        string root = MakeDuplicateTree("kopya2");
        var all = ScanTree(root, o => o.Settings = new ScanSettings { SkipHidden = false, SkipDevCaches = false });
        Eq(4, all.Groups.Single(g => g.Size == 100).Files.Count, "seçenekler kapalıyken .git ve gizli dosya da sayılır");

        var bigOnly = ScanTree(root, o => o.MinSize = 1000);
        Eq(1, bigOnly.Groups.Count, "en küçük boyut 1000 iken küçük grup çıkmaz");

        var binOnly = ScanTree(root, o => o.Extensions = new[] { ".bin" });
        Eq(1, binOnly.Groups.Count, "yalnızca .bin");
        Eq(3, binOnly.Groups[0].Files.Count, "yalnızca .bin: üç kopya");

        var excluded = ScanTree(root, o => o.Settings = new ScanSettings { ExcludedPaths = { Path.Combine(root, "b") } });
        Eq(1, excluded.Groups.Count, "b klasörü hariçken küçük grubun eşi kalmaz");
        Eq(2, excluded.Groups[0].Files.Count, "b klasörü hariçken büyük grupta iki kopya");
    }

    private static void DuplicateCache()
    {
        string root = MakeDuplicateTree("kopya3");
        string cacheFile = Path.Combine(Dir("kopya3-veri"), "ozetler.bin");

        var st1 = new ScanStatus();
        ScanTree(root, cache: new HashCache(cacheFile), st: st1);
        Eq(0L, Interlocked.Read(ref st1.CacheHits), "ilk taramada önbellek boş");

        var cache2 = new HashCache(cacheFile);
        Check(cache2.Count > 0, "önbellek diske yazılıp geri okunmalı");
        var st2 = new ScanStatus();
        var r2 = ScanTree(root, cache: cache2, st: st2);
        Eq(2, r2.Groups.Count, "önbellekli taramada grup sayısı");
        Check(Interlocked.Read(ref st2.CacheHits) > 0, "ikinci taramada özetler önbellekten gelmeli");
        Eq(0L, Interlocked.Read(ref st2.HashFilesTotal), "ikinci taramada okunacak dosya kalmamalı");

        // Arada tarama yapılmadan yeniden kaydetmek önbelleği boşaltmamalı.
        int before = cache2.Count;
        cache2.Save(new[] { root });
        Eq(before, new HashCache(cacheFile).Count, "art arda iki kayıt önbelleği silmemeli");

        // Aynı boyutta ama içeriği değişen dosya eski özetiyle kopya sayılmamalı.
        string changed = Path.Combine(root, "b", "buyuk-kopya.bin");
        WriteRandom(changed, 600_000, 99);
        File.SetLastWriteTimeUtc(changed, DateTime.UtcNow.AddMinutes(5));
        var r3 = ScanTree(root, cache: new HashCache(cacheFile));
        Eq(2, r3.Groups.Single(g => g.Size == 600_000).Files.Count, "değişen dosya gruptan çıkmalı");
    }

    private static void RecycleBin()
    {
        string file = Path.Combine(Dir("cop"), "kopya-bulucu-deneme.tmp");
        File.WriteAllText(file, "deneme");
        var failed = Shell.MoveToRecycleBin(new[] { file }, IntPtr.Zero, silent: true);
        Eq(0, failed.Count, "taşınamayan dosya olmamalı");
        Check(!File.Exists(file), "dosya yerinden kalkmış olmalı");

        var missing = Shell.MoveToRecycleBin(new[] { "göreli\\yol.txt" }, IntPtr.Zero, silent: true);
        Eq(1, missing.Count, "tam olmayan yol reddedilmeli");
    }

    private static void FileIdentity()
    {
        string dir = Dir("kimlik");
        string a = Path.Combine(dir, "a.bin"), b = Path.Combine(dir, "b.bin"), link = Path.Combine(dir, "a-baglanti.bin");
        File.WriteAllText(a, "aynı içerik");
        File.Copy(a, b);
        var idA = Shell.FileIdentity(a);
        Check(idA.HasValue, "kimlik okunmalı");
        Eq(idA, Shell.FileIdentity(a), "aynı dosya aynı kimliği verir");
        Check(Shell.FileIdentity(b) != idA, "kopya ayrı bir dosyadır");
        Check(Shell.FileIdentity(Path.Combine(dir, "yok.bin")) == null, "olmayan dosyanın kimliği yok");

        // Sabit bağlantı: iki ad, tek dosya. Kopya gibi görünür ama biri silinince veri öbür adda kalır;
        // subst sürücüsünde ise ikisi birden gider. Kimlik ikisini de yakalar.
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /H \"{link}\" \"{a}\"")
               { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!)
            p.WaitForExit();
        Check(File.Exists(link), "sabit bağlantı oluşmalı");
        Eq(idA, Shell.FileIdentity(link), "sabit bağlantı aynı dosyadır");
    }

    // ---------------------------------------------------------------- metin

#if KITAPLIK
    private static void Folding()
    {
        Eq("isik ilik istanbul cgosu cgosu", TextFold.Fold("IŞIK Ilık İstanbul ÇĞÖŞÜ çğöşü"), "Türkçe harfler");
        Eq("cafe naive uber", TextFold.Fold("Café Naïve Über"), "diğer aksanlar");
        string s = "Şeker İçin ığdır";
        Eq(s.Length, TextFold.Fold(s).Length, "sadeleştirme uzunluğu değiştirmez");
        Eq("a b\ncd fi", TextFold.Clean("a  b\n\n c\u00ADd \uFB01"), "temizleme");
        Eq("abc  def 12", TextFold.ForIndex("abc, def-12"), "dizin metni");
    }

    private static void QueryAndSnippet()
    {
        var q = SearchQuery.Parse("Fatura \"Tam İfade\" 2023");
        Eq("fatura,2023", string.Join(',', q.Words), "kelimeler");
        Eq("tam ifade", string.Join(' ', q.Phrases.Single()), "tırnaklı ifade");
        Eq("\"tam ifade\" AND \"fatura\"* AND \"2023\"*", q.ToFts(), "FTS sorgusu");
        Check(SearchQuery.Parse("  \"\" , ").IsEmpty, "boş sorgu");

        string text = "Bu FATURANIN tam ifade hâli 2023'te düzenlendi; tam bir ifade değil.";
        string folded = TextFold.Fold(text);
        var matches = q.FindMatches(folded);
        Eq(3, matches.Count, "eşleşme sayısı");
        Eq("FATURANIN", text.Substring(matches[0].Start, matches[0].Length), "ile başlayan kelime");
        Eq("tam ifade", text.Substring(matches[1].Start, matches[1].Length), "tam ifade");
        Eq("2023", text.Substring(matches[2].Start, matches[2].Length), "sayı");
        Check(q.MatchesAll(folded), "hepsi geçiyor");
        Check(!SearchQuery.Parse("fatura yok").MatchesAll(folded), "biri geçmiyorsa eşleşmez");
        Check(!SearchQuery.Parse("\"ifade tam\"").MatchesAll(folded), "ifadede sıra önemli");

        string longText = new string('a', 300) + " önce gelen kelimeler burada aranan şey tam burada ve sonrası " + new string('b', 300);
        var m = SearchQuery.Parse("aranan").FindMatches(TextFold.Fold(longText));
        var snip = Snippet.Around(longText, m, 0);
        Check(snip.Text.StartsWith("…") && snip.Text.EndsWith("…"), "alıntı iki uçtan kısaltılmalı");
        Eq(1, snip.Highlights.Count, "alıntıda vurgu sayısı");
        Eq("aranan", snip.Text.Substring(snip.Highlights[0].Start, snip.Highlights[0].Length), "vurgu doğru yerde");
    }

    private static Dictionary<string, int> TermsOf(string text)
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        Terms.Count(TextFold.Fold(text), d);
        return d;
    }

    private static void SimilarityClusters()
    {
        var counts = TermsOf("Fatura fatura tutar ve 2025 bir abc ab");
        Eq(2, counts.GetValueOrDefault("fatura"), "kelime sayımı");
        Check(!counts.ContainsKey("bir") && !counts.ContainsKey("ab") && !counts.ContainsKey("2025"), "dolgu kelime, kısa kelime ve sayı sayılmaz");
        var round = Terms.Unpack(Terms.Pack(counts));
        Eq(counts.Count, round.Count, "paketle/aç");

        string invoice = "elektrik faturası abone numarası toplam tutar ödeme tarihi enerji dağıtım şirketi sayaç tüketim kilovat";
        var hashA = new byte[] { 1, 2, 3 };
        var docs = new List<SimInput>
        {
            new() { Id = 1, Terms = TermsOf(invoice + " ocak"), FileHash = hashA },
            new() { Id = 2, Terms = TermsOf(invoice + " şubat"), FileHash = new byte[] { 9 } },
            new() { Id = 3, Terms = TermsOf("diferansiyel denklemler laplace dönüşümü türev integral matris vektör"), FileHash = new byte[] { 8 } },
            new() { Id = 4, Terms = TermsOf("yemek tarifi soğan domates biber tuz zeytinyağı fırın"), FileHash = new byte[] { 7 } },
            new() { Id = 5, Terms = null, FileHash = new byte[] { 5, 5 } },   // taranmış: kelime yok
            new() { Id = 6, Terms = null, FileHash = new byte[] { 5, 5 } },   // aynı dosya
        };
        var model = SimilarityModel.Build(docs);
        var near = model.Neighbors(1);
        Check(near.Count == 1 && near[0].Id == 2 && near[0].Sim > 0.7f, "1'in tek benzeri 2 olmalı");
        Eq(0, model.Neighbors(3).Count, "konusu farklı belgenin benzeri olmamalı");
        Check(model.SharedTerms(1, 2).Contains("faturasi"), "ortak kelimeler");

        var clusters = model.Clusters(0.5f);
        Eq(2, clusters.Count, "küme sayısı");
        Eq(ClusterKind.SameFile, clusters[0].Kind, "aynı dosyalar başta");
        Check(clusters[0].Members.Select(m => m.Id).OrderBy(x => x).SequenceEqual(new long[] { 5, 6 }), "aynı dosya kümesi");
        Eq(ClusterKind.Similar, clusters[1].Kind, "benzer içerik kümesi");
        Check(clusters[1].Members.Select(m => m.Id).OrderBy(x => x).SequenceEqual(new long[] { 1, 2 }), "benzer içerik üyeleri");
        Eq(0, model.Clusters(0.999f).Count(c => c.Kind == ClusterKind.Similar), "çok sıkı eşikte benzer küme kalmaz");
    }

    // ---------------------------------------------------------------- PDF

    private static void MakePdf(string path, string? title, params string[][] pages)
    {
        var b = new PdfDocumentBuilder();
        PdfDocumentBuilder.AddedFont font;
        string arial = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf");
        font = File.Exists(arial) ? b.AddTrueTypeFont(File.ReadAllBytes(arial)) : b.AddStandard14Font(Standard14Font.Helvetica);
        if (title != null) b.DocumentInformation.Title = title;
        foreach (var lines in pages)
        {
            var page = b.AddPage(PageSize.A4);
            double y = 780;
            foreach (var line in lines)
            {
                page.AddText(line, 11, new PdfPoint(40, y), font);
                y -= 16;
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, b.Build());
    }

    /// <summary>Programı elle denemek ve ekran görüntüsü almak için küçük bir örnek PDF arşivi üretir.</summary>
    private static void MakeSamples(string root)
    {
        string[] Invoice(string month, string amount) => new[]
        {
            $"Elektrik faturası {month} 2025", $"Toplam tutar {amount} TL", "Abone numarası 12345", "Işık Enerji Dağıtım Şirketi",
            "Fatura dönemi boyunca tüketilen enerji aşağıda gösterilmiştir.",
        };
        string[] lesson1 =
        {
            "Diferansiyel Denklemler - 3. Hafta Ders Notu", "Birinci mertebeden lineer denklemler ve integral çarpanı yöntemi",
            "Laplace dönüşümü, ters dönüşüm ve başlangıç değer problemleri", "Homojen denklemlerin genel çözümü ve özdeğer yaklaşımı",
            "Örnek: sönümlü salınım yapan yay kütle sisteminin çözümü",
        };
        string[] lesson2 =
        {
            "Diferansiyel Denklemler - 4. Hafta Ders Notu", "İkinci mertebeden lineer denklemler ve karakteristik denklem",
            "Laplace dönüşümü ile başlangıç değer problemlerinin çözümü", "Homojen olmayan denklemler: belirsiz katsayılar yöntemi",
            "Örnek: zorlanmış salınım yapan yay kütle sisteminin çözümü",
        };
        string[] contract =
        {
            "Kira Sözleşmesi", "Kiraya veren ile kiracı arasında aşağıdaki koşullarda anlaşılmıştır.",
            "Aylık kira bedeli her ayın beşinde banka hesabına ödenecektir.", "Depozito tutarı iki aylık kira bedeli kadardır.",
            "Kiracı taşınmazı özenle kullanmak ve sözleşme sonunda teslim etmekle yükümlüdür.",
        };
        string[] recipe =
        {
            "Mercimek Çorbası Tarifi", "Bir su bardağı kırmızı mercimek, bir soğan, bir havuç ve bir patates",
            "Sebzeleri zeytinyağında kavurun, mercimeği ve sıcak suyu ekleyin.", "Yirmi dakika pişirip blenderdan geçirin, limonla servis edin.",
        };

        MakePdf(Path.Combine(root, "Belgeler", "Faturalar", "elektrik-ocak.pdf"), "Ocak Faturası", Invoice("Ocak", "450"), InvoicePage2);
        MakePdf(Path.Combine(root, "Belgeler", "Faturalar", "elektrik-subat.pdf"), "Şubat Faturası", Invoice("Şubat", "480"), InvoicePage2);
        MakePdf(Path.Combine(root, "İndirilenler", "belge_0042.pdf"), null, Invoice("Mart", "510"), InvoicePage2);
        File.Copy(Path.Combine(root, "Belgeler", "Faturalar", "elektrik-ocak.pdf"), Path.Combine(root, "İndirilenler", "document (3).pdf"), overwrite: true);
        MakePdf(Path.Combine(root, "Okul", "dif-denk-hafta3.pdf"), "Diferansiyel Denklemler 3", lesson1, lesson1.Reverse().ToArray());
        MakePdf(Path.Combine(root, "Masaüstü", "ders notu son.pdf"), null, lesson2, lesson2.Reverse().ToArray());
        File.Copy(Path.Combine(root, "Okul", "dif-denk-hafta3.pdf"), Path.Combine(root, "Masaüstü", "yeni.pdf"), overwrite: true);
        MakePdf(Path.Combine(root, "Belgeler", "kira-sozlesmesi-2025.pdf"), "Kira Sözleşmesi", contract);
        MakePdf(Path.Combine(root, "Masaüstü", "tarif.pdf"), null, recipe);
        MakePdf(Path.Combine(root, "Belgeler", "taranmis-tapu.pdf"), null, Array.Empty<string>());

        // Öbür türlerden birer örnek (yalnızca metin taşıyan en küçük hâlleri).
        const string W = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
        string Para(string text) => $"<w:p><w:r><w:t>{text}</w:t></w:r></w:p>";
        Zip(Path.Combine(root, "Belgeler", "kira-sozlesmesi-taslak.docx"),
            ("docProps/core.xml", "<cp:coreProperties xmlns:cp=\"x\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:title>Kira Sözleşmesi (taslak)</dc:title></cp:coreProperties>"),
            ("word/document.xml", $"<w:document {W}><w:body>{string.Concat(contract.Select(Para))}</w:body></w:document>"));
        Zip(Path.Combine(root, "Belgeler", "Faturalar", "fatura-takibi-2025.xlsx"),
            ("xl/sharedStrings.xml", "<sst><si><t>Ay</t></si><si><t>Elektrik faturası</t></si><si><t>Ocak</t></si><si><t>Şubat</t></si><si><t>Mart</t></si></sst>"),
            ("xl/worksheets/sheet1.xml", "<worksheet><sheetData><row><c t=\"s\"><v>0</v></c><c t=\"s\"><v>1</v></c></row>" +
                "<row><c t=\"s\"><v>2</v></c><c><v>450</v></c></row><row><c t=\"s\"><v>3</v></c><c><v>480</v></c></row><row><c t=\"s\"><v>4</v></c><c><v>510</v></c></row></sheetData></worksheet>"));
        Zip(Path.Combine(root, "Okul", "dif-denk-sunum.pptx"),
            ("docProps/core.xml", "<cp:coreProperties xmlns:cp=\"x\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:title>Laplace Dönüşümü Sunumu</dc:title></cp:coreProperties>"),
            ("ppt/slides/slide1.xml", $"<p:sld xmlns:p=\"p\" xmlns:a=\"a\"><a:p><a:r><a:t>{lesson1[2]}</a:t></a:r></a:p></p:sld>"),
            ("ppt/slides/slide2.xml", $"<p:sld xmlns:p=\"p\" xmlns:a=\"a\"><a:p><a:r><a:t>{lesson1[4]}</a:t></a:r></a:p></p:sld>"));
        File.WriteAllText(Path.Combine(root, "Masaüstü", "alisveris-notu.txt"), "Alışveriş listesi\nmercimek, soğan, havuç, limon\nElektrik faturası ödenecek", new UTF8Encoding(false));
    }

    private static readonly string[] InvoicePage2 =
    {
        "Ödeme bilgileri ve son ödeme tarihi aşağıdadır.",
        "Fatura itirazları için müşteri hizmetlerini arayınız.",
        "Sayaç okuma tüketim kilovat saat birim fiyat vergi dağıtım bedeli",
        "Tüketim dönemi endeks değerleri gündüz puant gece tarifesi mesken abonesi",
        "Gecikme zammı uygulanmaması için ödemenizi banka veya internet şubesinden yapınız.",
        "Tesisat numarası sözleşme hesap numarası trafo merkezi bölge müdürlüğü",
        "Enerji fonu belediye tüketim vergisi katma değer vergisi yuvarlama farkı",
    };

    private static string MakeLibraryTree(string name)
    {
        string root = Dir(name);
        MakePdf(Path.Combine(root, "fatura-ocak.pdf"), "Ocak Faturası",
            new[] { "Elektrik faturası Ocak 2025", "Toplam tutar 450 TL", "Abone numarası 12345", "Işık Enerji Dağıtım Şirketi" },
            InvoicePage2);
        MakePdf(Path.Combine(root, "belge-0042.pdf"), null,
            new[] { "Elektrik faturası Şubat 2025", "Toplam tutar 480 TL", "Abone numarası 12345", "Işık Enerji Dağıtım Şirketi" },
            InvoicePage2);
        File.Copy(Path.Combine(root, "fatura-ocak.pdf"), Path.Combine(Dir(name, "kopya"), "taranmis_0001.pdf"));
        MakePdf(Path.Combine(root, "ders-notu.pdf"), "Diferansiyel Denklemler",
            new[]
            {
                "Diferansiyel denklemler ders notu", "Birinci mertebeden lineer denklemler", "Laplace dönüşümü ve uygulamaları",
                "Türev integral matris özdeğer özvektör çözüm yöntemi sınır koşulu",
            });
        MakePdf(Path.Combine(root, "bos.pdf"), null, Array.Empty<string>());
        File.WriteAllText(Path.Combine(root, "bozuk.pdf"), "bu bir pdf değil, yalnızca uzantısı öyle");
        File.WriteAllText(Path.Combine(root, "not.txt"), "pdf olmayan dosya sayılmaz");
        return root;
    }

    private static Library OpenLibrary(string root, string dbDir, out SyncSummary sync, ScanSettings? settings = null)
    {
        var lib = new Library(Path.Combine(Dir(dbDir), "dizin.db"));
        sync = lib.Sync(settings ?? new ScanSettings(), new[] { root }, new ScanStatus(), CancellationToken.None);
        lib.IndexPending(new IndexProgress(), CancellationToken.None);
        return lib;
    }

    private static PdfDoc Doc(Library lib, string fileName) =>
        lib.Snapshot().Single(d => string.Equals(d.Name, fileName, StringComparison.OrdinalIgnoreCase));

    private static HashSet<string> Names(Library lib, IEnumerable<long> ids) =>
        ids.Select(id => lib.Get(id)!.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static SearchResult Find(Library lib, string query) => lib.Search(SearchQuery.Parse(query));

    private static void Zip(string path, params (string Name, string Xml)[] parts)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
        foreach (var (name, xml) in parts)
        {
            using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            w.Write(xml);
        }
    }

    private static void OfficeDocs()
    {
        string root = Dir("ofis");
        const string W = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
        Zip(Path.Combine(root, "rapor.docx"),
            ("docProps/core.xml", "<cp:coreProperties xmlns:cp=\"x\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:title>Yıllık Rapor</dc:title><dc:creator>Ayşe</dc:creator></cp:coreProperties>"),
            ("word/document.xml", $"<w:document {W}><w:body>" +
                "<w:p><w:r><w:t>Yıllık faaliyet </w:t></w:r><w:r><w:t>raporu</w:t></w:r></w:p>" +
                "<w:p><w:r><w:t>Işık Enerji gelirleri arttı</w:t></w:r></w:p>" +
                "<w:p><w:r><w:br w:type=\"page\"/><w:t>İkinci sayfa: bütçe tablosu</w:t></w:r></w:p>" +
                "</w:body></w:document>"));
        Zip(Path.Combine(root, "butce.xlsx"),
            ("xl/sharedStrings.xml", "<sst><si><t>Kalem</t></si><si><t>Tutar</t></si><si><r><t>Kira </t></r><r><t>gideri</t></r></si></sst>"),
            ("xl/worksheets/sheet1.xml", "<worksheet><sheetData><row><c t=\"s\"><v>0</v></c><c t=\"s\"><v>1</v></c></row><row><c t=\"s\"><v>2</v></c><c><v>12500</v></c></row></sheetData></worksheet>"),
            ("xl/worksheets/sheet2.xml", "<worksheet><sheetData><row><c t=\"inlineStr\"><is><t>Özet sayfası</t></is></c></row></sheetData></worksheet>"));
        Zip(Path.Combine(root, "sunum.pptx"),
            ("ppt/slides/slide2.xml", "<p:sld xmlns:p=\"p\" xmlns:a=\"a\"><a:p><a:r><a:t>Sonuç ve öneriler</a:t></a:r></a:p></p:sld>"),
            ("ppt/slides/slide1.xml", "<p:sld xmlns:p=\"p\" xmlns:a=\"a\"><a:p><a:r><a:t>Proje tanıtımı</a:t></a:r></a:p></p:sld>"));
        File.WriteAllText(Path.Combine(root, "notlar.txt"), "Alışveriş listesi\nçilek, şeftali, ığdır kayısısı", new UTF8Encoding(false));
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        File.WriteAllBytes(Path.Combine(root, "eski.txt"), Encoding.GetEncoding(1254).GetBytes("Eski yazı: şömine ve ğ harfi"));
        File.WriteAllText(Path.Combine(root, "~$rapor.docx"), "kilit dosyası");
        File.WriteAllText(Path.Combine(root, "bozuk.docx"), "zip değil");
        MakePdf(Path.Combine(root, "fatura.pdf"), null, new[] { "Elektrik faturası", "Işık Enerji" });

        var word = DocExtractor.Extract(Path.Combine(root, "rapor.docx"), CancellationToken.None);
        Eq(2, word.Pages.Count, "Word: sayfa sonu iki sayfaya böler");
        Eq("Yıllık Rapor", word.Title, "Word: başlık");
        Check(word.Pages[0].Contains("Yıllık faaliyet raporu") && word.Pages[1].Contains("bütçe tablosu"), "Word: metin");
        var excel = DocExtractor.Extract(Path.Combine(root, "butce.xlsx"), CancellationToken.None);
        Eq(2, excel.Pages.Count, "Excel: her çalışma sayfası bir sayfa");
        Check(excel.Pages[0].Contains("Kira gideri") && excel.Pages[0].Contains("12500") && excel.Pages[1].Contains("Özet sayfası"), "Excel: hücreler");
        var slides = DocExtractor.Extract(Path.Combine(root, "sunum.pptx"), CancellationToken.None);
        Check(slides.Pages.Count == 2 && slides.Pages[0].Contains("Proje tanıtımı") && slides.Pages[1].Contains("Sonuç"), "PowerPoint: slaytlar sırasıyla");
        Check(DocExtractor.Extract(Path.Combine(root, "eski.txt"), CancellationToken.None).Pages[0].Contains("şömine ve ğ"), "metin: eski Türkçe kodlama");

        // Yalnızca PDF seçiliyken öbür türler kitaplığa girmez.
        using var lib = new Library(Path.Combine(Dir("ofis-veri"), "dizin.db"));
        lib.Sync(new ScanSettings(), new[] { root }, new ScanStatus(), CancellationToken.None);
        Eq(1, lib.Snapshot().Count, "varsayılan: yalnızca PDF");

        var all = DocKinds.Extensions(DocKinds.All.Select(k => k.Key));
        var sync = lib.Sync(new ScanSettings(), new[] { root }, new ScanStatus(), CancellationToken.None, all);
        Eq(7, sync.Found, "bütün türler seçilince bulunanlar (kilit dosyası hariç)");
        lib.IndexPending(new IndexProgress(), CancellationToken.None);
        Eq(DocStatus.Ok, Doc(lib, "rapor.docx").Status, "Word okundu");
        Eq(DocStatus.Error, Doc(lib, "bozuk.docx").Status, "bozuk Word");
        Check(Names(lib, Find(lib, "isik enerji").Hits.Keys).SetEquals(new[] { "rapor.docx", "fatura.pdf" }), "arama PDF ve Word'ü birlikte bulur");
        Check(Names(lib, Find(lib, "kira").Hits.Keys).SetEquals(new[] { "butce.xlsx" }), "Excel içinde arama");
        Check(Names(lib, Find(lib, "oneriler").Hits.Keys).SetEquals(new[] { "sunum.pptx" }), "PowerPoint içinde arama");
        Check(Names(lib, Find(lib, "seftali").Hits.Keys).SetEquals(new[] { "notlar.txt" }), "metin dosyasında arama");
        Eq(2, Find(lib, "butce").Hits[Doc(lib, "rapor.docx").Id].Pages.Single(), "Word'de eşleşen sayfa numarası");

        // Tür kapatılınca belgeler listeden kalkar ama dizinleri durur; yeniden açılınca okumadan geri gelir.
        lib.Sync(new ScanSettings(), new[] { root }, new ScanStatus(), CancellationToken.None, DocKinds.Extensions(new[] { "pdf", "word" }));
        Check(lib.Snapshot().Select(d => d.Name).ToHashSet().SetEquals(new[] { "fatura.pdf", "rapor.docx", "bozuk.docx" }), "kapatılan türler listeden kalkar");
        lib.Sync(new ScanSettings(), new[] { root }, new ScanStatus(), CancellationToken.None, all);
        Eq(0, lib.PendingCount(), "yeniden açılan tür baştan okunmaz");
        Eq(7, lib.Snapshot().Count, "yeniden açılan tür geri gelir");
    }

#endif

    private sealed class Line : Ortak.Arayuz.ListRow
    {
        public int N;
        public override string GetText(int column) => "satır " + N;
    }

    private static void WheelGlide()
    {
        using var form = new Form { ClientSize = new Size(400, 300), ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-2000, -2000) };
        var list = new Ortak.Arayuz.GroupedList(withCheckboxes: false) { Dock = DockStyle.Fill };
        list.AddTextColumn("Ad", 200);
        form.Controls.Add(list);
        form.Show();
        list.SetRows(Enumerable.Range(0, 500).Select(i => (Ortak.Arayuz.ListRow)new Line { N = i }).ToList());
        Application.DoEvents();
        int lines = SystemInformation.MouseWheelScrollLines > 0 ? SystemInformation.MouseWheelScrollLines : 3;

        var seen = new List<int>();
        void Pump(int ms)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                Application.DoEvents();
                int row = list.FirstDisplayedScrollingRowIndex;
                if (seen.Count == 0 || seen[^1] != row) seen.Add(row);
                Thread.Sleep(5);
            }
        }
        list.WheelBy(-120);
        list.WheelBy(-120);
        Pump(600);
        Eq(2 * lines, list.FirstDisplayedScrollingRowIndex, "iki çentik: hedef satıra varılır");
        Check(seen.Count >= 4, $"hedefe sıçramadan, ara satırlardan geçerek varılır (görülen: {string.Join(",", seen)})");
        Check(seen.Zip(seen.Skip(1)).All(p => p.Second > p.First), "kaydırma hep aynı yönde ilerler");
        list.WheelBy(120 * 50);
        Pump(600);
        Eq(0, list.FirstDisplayedScrollingRowIndex, "listenin başından öteye gidilmez");
        form.Close();
    }

#if KITAPLIK
    private static void PdfSearch()
    {
        string root = MakeLibraryTree("pdf1");
        using var lib = OpenLibrary(root, "pdf1-veri", out var sync);
        Eq(6, sync.Found, "bulunan PDF sayısı");
        Eq(6, sync.Added, "eklenen PDF sayısı");
        Eq(0, lib.PendingCount(), "okunmayı bekleyen kalmamalı");

        Eq(DocStatus.Ok, Doc(lib, "fatura-ocak.pdf").Status, "metinli PDF");
        Eq(2, Doc(lib, "fatura-ocak.pdf").Pages, "sayfa sayısı");
        Eq("Ocak Faturası", Doc(lib, "fatura-ocak.pdf").Title, "başlık (PDF bilgisinden)");
        Check((Doc(lib, "belge-0042.pdf").Title ?? "").StartsWith("Elektrik faturası"), "başlık yoksa ilk satır kullanılır");
        Eq(DocStatus.NoText, Doc(lib, "bos.pdf").Status, "metni olmayan PDF");
        Eq(DocStatus.Error, Doc(lib, "bozuk.pdf").Status, "bozuk PDF");

        var fatura = Find(lib, "fatura");
        Check(Names(lib, fatura.Hits.Keys).SetEquals(new[] { "fatura-ocak.pdf", "belge-0042.pdf", "taranmis_0001.pdf" }), "içeriğinde 'fatura' geçenler");
        Check(fatura.Hits[Doc(lib, "fatura-ocak.pdf").Id].Pages.SequenceEqual(new[] { 1, 2 }), "eşleşen sayfalar");
        Check(Names(lib, fatura.NameHits).Contains("fatura-ocak.pdf"), "dosya adı eşleşmesi");

        Eq(3, Find(lib, "isik").Hits.Count, "Türkçe karaktersiz arama (isik → Işık)");
        Eq(3, Find(lib, "IŞIK ENERJİ").Hits.Count, "büyük harfle arama");
        Eq(3, Find(lib, "odeme").Hits.Count, "ile başlayan (odeme → Ödeme)");
        Eq(3, Find(lib, "\"son ödeme tarihi\"").Hits.Count, "tam ifade");
        Eq(0, Find(lib, "\"ödeme son tarihi\"").Hits.Count, "sırası bozuk ifade");
        Check(Names(lib, Find(lib, "laplace dönüşümü").Hits.Keys).SetEquals(new[] { "ders-notu.pdf" }), "iki kelime birden");
        Eq(0, Find(lib, "fatura laplace").Hits.Count, "iki kelime aynı sayfada yoksa eşleşmez");
        Eq(1, Find(lib, "şubat").Hits.Count, "tek belgede geçen kelime");
        var none = Find(lib, "xyzyok");
        Check(none.Hits.Count == 0 && none.NameHits.Count == 0, "geçmeyen kelime");
        Check(Names(lib, Find(lib, "diferansiyel").NameHits).Contains("ders-notu.pdf"), "başlık eşleşmesi");

        long ocak = Doc(lib, "fatura-ocak.pdf").Id;
        Check(lib.PageTexts(ocak, new[] { 1 })[1].Contains("Abone numarası 12345"), "sayfa metni asıl hâliyle saklanır");

        var model = lib.BuildSimilarity();
        Eq(ClusterKind.SameFile, model.Relation(ocak, Doc(lib, "taranmis_0001.pdf").Id), "adı farklı, kendisi aynı dosya");
        var cluster = model.Clusters(0.5f).Single();
        Check(Names(lib, cluster.Members.Select(m => m.Id)).SetEquals(new[] { "fatura-ocak.pdf", "belge-0042.pdf", "taranmis_0001.pdf" }),
            "adları farklı ama içerikleri benzeyen üç PDF aynı kümede");
    }

    private static void PdfOrganize()
    {
        string root = MakeLibraryTree("pdf2");
        string dbDir = "pdf2-veri";
        var lib = OpenLibrary(root, dbDir, out _);
        long ocak = Doc(lib, "fatura-ocak.pdf").Id, subat = Doc(lib, "belge-0042.pdf").Id, ders = Doc(lib, "ders-notu.pdf").Id;

        // Gruplar
        long group = lib.CreateGroup("Faturalar");
        Eq(group, lib.CreateGroup("faturalar"), "aynı adla ikinci grup açılmaz");
        lib.AddToGroup(group, new[] { ocak, subat });
        long lessons = lib.CreateGroup("Dersler");
        lib.AddToGroup(lessons, new[] { ders });
        Check(!lib.RenameGroup(lessons, "Faturalar"), "kullanılan ad verilemez");
        Check(lib.RenameGroup(lessons, "Ders notları"), "grup adı değişir");

        // Taşıma: klasör yoksa oluşturulur, aynı adda dosya varsa üzerine yazılmaz.
        string target = Path.Combine(root, "Arşiv", "Faturalar");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "belge-0042.pdf"), "önceden duran başka dosya");
        var moved = lib.Move(new[] { ocak, subat }, target);
        Eq(2, moved.Moved.Count, "taşınan dosya sayısı");
        Eq(0, moved.Failed.Count, "taşınamayan dosya sayısı");
        Check(File.Exists(Path.Combine(target, "fatura-ocak.pdf")) && !File.Exists(Path.Combine(root, "fatura-ocak.pdf")), "dosya yeni yerinde");
        Eq(Path.Combine(target, "belge-0042 (2).pdf"), lib.Get(subat)!.Path, "çakışan ada ek verilir");
        Eq("önceden duran başka dosya", File.ReadAllText(Path.Combine(target, "belge-0042.pdf")), "eski dosyanın üzerine yazılmaz");
        Check(Find(lib, "şubat").Hits.ContainsKey(subat), "taşınan dosya aramada bulunmaya devam eder");

        var undone = lib.UndoMove(moved);
        Eq(2, undone.Moved.Count, "geri alınan dosya sayısı");
        Check(File.Exists(Path.Combine(root, "belge-0042.pdf")), "geri alınca dosya eski yerinde");
        lib.Move(new[] { ocak, subat }, target);

        // Yeniden adlandırma
        Eq(null, lib.Rename(subat, "Şubat faturası"), "yeniden adlandırma");
        Eq("Şubat faturası.pdf", lib.Get(subat)!.Name, "uzantı korunur");
        Check(lib.Rename(subat, "a/b") != null, "geçersiz ad reddedilir");
        Check(lib.Rename(subat, "fatura-ocak") != null, "var olan ad reddedilir");

        // Program dışında taşınan dosya: dizini ve grubu korunur, yeniden okunmaz.
        string newHome = Path.Combine(Dir("pdf2", "tasindi"), "yeni-ad.pdf");
        File.Move(Path.Combine(root, "ders-notu.pdf"), newHome);
        // Program dışında değişen dosya: yeniden okunur, eski kelimeleri dizinden çıkar.
        MakePdf(lib.Get(subat)!.Path, null, new[] { "Bu belge baştan yazıldı, artık kiraya dairdir.", "Kira sözleşmesi ve depozito koşulları" });
        // Program dışında silinen dosya
        File.Delete(Path.Combine(root, "bos.pdf"));

        var sync = lib.Sync(new ScanSettings(), new[] { root }, new ScanStatus(), CancellationToken.None);
        Eq(1, sync.Moved, "taşındığı anlaşılan dosya");
        Eq(1, sync.Changed, "değiştiği anlaşılan dosya");
        Eq(1, sync.Removed, "silindiği anlaşılan dosya");
        Eq(1, sync.Added, "hedef klasörde önceden duran dosya yeni sayılır");
        Eq(newHome, lib.Get(ders)!.Path, "taşınan dosyanın yeni yolu");
        Eq(DocStatus.Ok, lib.Get(ders)!.Status, "taşınan dosya yeniden okunmaz");
        Eq(2, lib.PendingCount(), "yalnızca değişen ve yeni dosya sırada");
        lib.IndexPending(new IndexProgress(), CancellationToken.None);
        Check(Find(lib, "depozito").Hits.ContainsKey(subat), "değişen dosyanın yeni içeriği bulunur");
        Check(!Find(lib, "şubat").Hits.ContainsKey(subat), "değişen dosyanın eski içeriği dizinden çıkar");
        Check(Find(lib, "laplace").Hits.ContainsKey(ders), "taşınan dosyanın dizini durur");

        // Kapsam: hariç tutulan klasördeki PDF listeden çıkar ama dizini saklanır.
        var narrow = new ScanSettings { ExcludedPaths = { Path.Combine(root, "kopya") } };
        var s2 = lib.Sync(narrow, new[] { root }, new ScanStatus(), CancellationToken.None);
        Eq(1, s2.OutOfScope, "kapsam dışına çıkan dosya");
        Check(lib.Snapshot().All(d => d.Name != "taranmis_0001.pdf"), "kapsam dışı dosya listede yok");
        Eq(1, Find(lib, "isik").Hits.Count, "kapsam dışı dosya aramada çıkmaz");
        lib.Sync(new ScanSettings(), new[] { root }, new ScanStatus(), CancellationToken.None);
        Eq(0, lib.PendingCount(), "kapsama geri dönen dosya yeniden okunmaz");
        Eq(3, Find(lib, "isik").Hits.Count + Find(lib, "depozito").Hits.Count, "kapsama dönen dosya yine aranır");

        // Kalıcılık: kapatıp açınca belgeler ve gruplar yerinde.
        lib.Dispose();
        lib = new Library(Path.Combine(Dir(dbDir), "dizin.db"));
        var groups = lib.Groups();
        Eq(2, groups.Count, "grup sayısı (yeniden açınca)");
        Check(groups.Single(g => g.Name == "Faturalar").DocIds.SetEquals(new[] { ocak, subat }), "Faturalar grubunun üyeleri");
        Check(groups.Single(g => g.Name == "Ders notları").DocIds.Contains(ders), "taşınan dosya grubunda kalır");
        Check(Find(lib, "laplace").Hits.ContainsKey(ders), "dizin kalıcı");

        // Geri Dönüşüm Kutusu: dosya gider, kayıt ve grup üyeliği silinir.
        var failed = lib.Recycle(new[] { ocak }, IntPtr.Zero, silent: true);
        Eq(0, failed.Count, "geri dönüşüme taşınamayan");
        Check(lib.Get(ocak) == null, "silinen belge kitaplıktan çıkar");
        Check(!lib.Groups().Single(g => g.Name == "Faturalar").DocIds.Contains(ocak), "silinen belge gruptan çıkar");
        lib.DeleteGroup(group);
        Eq(1, lib.Groups().Count, "grup silinir, dosyalar durur");
        Check(File.Exists(lib.Get(subat)!.Path), "grup silinince dosya silinmez");
        lib.Dispose();
    }
#endif
}
