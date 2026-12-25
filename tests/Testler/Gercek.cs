using System.Diagnostics;
using Ortak;
#if KITAPLIK
using PdfCekirdek;
#endif

namespace Testler;

/// <summary>
/// Gerçek disklerde salt okunur deneme: "Testler gercek VERİ_KLASÖRÜ [saniye] [kopya|pdf]".
/// Programların varsayılan ayarlarla ilk açılışta yapacağı işi yapar; dosya adı ya da içerik yazdırmaz,
/// yalnızca sayıları ve süreleri döker. Dizin ve önbellek verilen klasöre yazılır (deneme sonunda silinebilir).
/// </summary>
internal static class RealRun
{
    /// <param name="steps">"kopya", "pdf" ya da ikisi için boş.</param>
    public static int Run(string dataDir, int limitSeconds, string steps = "")
    {
        Directory.CreateDirectory(dataDir);
        var settings = new ScanSettings();
        settings.EnsureDrives();
        var roots = settings.ActiveRoots();
        Console.WriteLine($"Kökler: {string.Join("  ", roots)}   (süre sınırı: adım başına {limitSeconds} sn; çekirdek: {Environment.ProcessorCount})");

        Console.WriteLine("Disk türleri: " + string.Join("  ", roots.Select(r => $"{r} {(DriveKind.IsSolidState(r) ? "SSD" : "HDD/bilinmiyor")} ×{DriveKind.Readers(r, true)}/{DriveKind.Readers(r, false)}")));
        if (limitSeconds <= 0) return 0;
        if (steps is "" or "kopya") Duplicates(dataDir, settings, roots, limitSeconds);
#if KITAPLIK
        if (steps is "" or "pdf") Pdfs(dataDir, settings, roots, limitSeconds);
#endif
        return 0;
    }

    private static void Duplicates(string dataDir, ScanSettings settings, List<string> roots, int limitSeconds)
    {
        Console.WriteLine();
        Console.WriteLine("== Kopya taraması (en küçük dosya 1 KB) ==");
        var st = new ScanStatus();
        var cache = new HashCache(Path.Combine(dataDir, "ozetler.bin"));
        var options = new DuplicateScanOptions { Roots = roots, Settings = settings, MinSize = 1024 };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(limitSeconds));
        var sw = Stopwatch.StartNew();

        // Aşama geçişlerinin süresini dışarıdan izle.
        var phaseTimes = new List<string>();
        using var watcherStop = new CancellationTokenSource();
        var watcher = Task.Run(async () =>
        {
            var last = ScanPhase.Idle;
            while (!watcherStop.IsCancellationRequested)
            {
                var now = st.Phase;
                if (now != last)
                {
                    lock (phaseTimes) phaseTimes.Add($"{now} @ {sw.Elapsed.TotalSeconds:0.0} sn");
                    last = now;
                }
                await Task.Delay(50);
            }
        });

        try
        {
            var result = DuplicateScanner.Scan(options, cache, st, cts.Token);
            Console.WriteLine($"Bitti: {Bicim.Sure(result.Elapsed)}");
            Console.WriteLine($"Taranan: {Bicim.Sayi(result.FilesScanned)} dosya, {Bicim.Boyut(result.BytesScanned)}; okunamayan: {Bicim.Sayi(result.Errors)}");
            Console.WriteLine($"Özeti çıkarılan: {Bicim.Sayi(Interlocked.Read(ref st.HashFilesDone))} dosya, {Bicim.Boyut(Interlocked.Read(ref st.HashBytesDone))}");
            Console.WriteLine($"Kopya grubu: {Bicim.Sayi(result.Groups.Count)}; gereksiz kopya: {Bicim.Sayi(result.ExtraCopies)}; boşa giden: {Bicim.Boyut(result.WastedBytes)}");
            foreach (var g in result.Groups.OrderByDescending(g => g.Wasted).Take(5))
                Console.WriteLine($"   {g.Files.Count} kopya × {Bicim.Boyut(g.Size)}  ({Path.GetExtension(g.Files[0].Name).ToLowerInvariant()})");
        }
        catch (OperationCanceledException)
        {
            long done = Interlocked.Read(ref st.HashBytesDone), total = Interlocked.Read(ref st.HashBytesTotal);
            Console.WriteLine($"Süre doldu ({sw.Elapsed.TotalSeconds:0} sn), aşama: {st.Phase}");
            Console.WriteLine($"Görülen: {Bicim.Sayi(Interlocked.Read(ref st.FilesSeen))} dosya, {Bicim.Boyut(Interlocked.Read(ref st.BytesSeen))}");
            Console.WriteLine($"Özet: {Bicim.Sayi(Interlocked.Read(ref st.HashFilesDone))} / {Bicim.Sayi(Interlocked.Read(ref st.HashFilesTotal))} dosya, {Bicim.Boyut(done)} / {Bicim.Boyut(total)}");
            // Önbelleği tarayıcının kendisi kaydeder (yarıda kesilse de); burada yeniden kaydetmeye gerek yok.
        }
        watcherStop.Cancel();
        watcher.Wait();
        Console.WriteLine("Aşamalar: " + string.Join("; ", phaseTimes));
        Console.WriteLine($"Okuma hatası: {Bicim.Sayi(Interlocked.Read(ref st.Errors))}; önbellekten: {Bicim.Sayi(Interlocked.Read(ref st.CacheHits))}");
    }

#if KITAPLIK
    private static void Pdfs(string dataDir, ScanSettings settings, List<string> roots, int limitSeconds)
    {
        Console.WriteLine();
        Console.WriteLine("== PDF kitaplığı ==");
        using var lib = new Library(Path.Combine(dataDir, "dizin.db"));
        var sw = Stopwatch.StartNew();
        var sync = lib.Sync(settings, roots, new ScanStatus(), CancellationToken.None);
        Console.WriteLine($"Bulma: {sw.Elapsed.TotalSeconds:0.0} sn; bulunan {sync.Found}, yeni {sync.Added}, değişen {sync.Changed}, taşınan {sync.Moved}, silinen {sync.Removed}");
        var all = lib.Snapshot();
        Console.WriteLine($"Toplam boyut: {Bicim.Boyut(all.Sum(d => d.Size))}; en büyük: {Bicim.Boyut(all.Count == 0 ? 0 : all.Max(d => d.Size))}; klasör sayısı: {all.Select(d => d.Dir).Distinct(StringComparer.OrdinalIgnoreCase).Count()}");

        var progress = new IndexProgress();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(limitSeconds));
        sw.Restart();
        bool cancelled = false;
        try { lib.IndexPending(progress, cts.Token); }
        catch (OperationCanceledException) { cancelled = true; }
        double seconds = sw.Elapsed.TotalSeconds;
        all = lib.Snapshot();
        Console.WriteLine($"İçerik okuma: {seconds:0.0} sn{(cancelled || cts.IsCancellationRequested ? " (süre doldu)" : "")}; okunan {progress.Done} / {progress.Total}, başarısız {progress.Failed}");
        foreach (var g in all.GroupBy(d => d.Status).OrderBy(g => g.Key))
            Console.WriteLine($"   {g.Key}: {g.Count()}  ({Bicim.Boyut(g.Sum(d => d.Size))}, {Bicim.Sayi(g.Sum(d => (long)d.Pages))} sayfa, {Bicim.Sayi(g.Sum(d => d.Chars))} karakter)");
        foreach (var g in all.Where(d => d.Error != null).GroupBy(d => d.Error).OrderByDescending(g => g.Count()))
            Console.WriteLine($"   hata «{g.Key}»: {g.Count()}");
        Console.WriteLine($"   başlığı bulunan: {all.Count(d => !string.IsNullOrEmpty(d.Title))}");

        sw.Restart();
        var sim = lib.BuildSimilarity();
        double simSeconds = sw.Elapsed.TotalSeconds;
        foreach (float t in new[] { 0.35f, 0.5f, 0.7f, 0.9f })
        {
            var clusters = sim.Clusters(t);
            Console.WriteLine($"   benzerlik %{t * 100:0}: {clusters.Count} küme, {clusters.Sum(c => c.Members.Count)} PDF" +
                              $" (aynı dosya {clusters.Count(c => c.Kind == ClusterKind.SameFile)}, aynı metin {clusters.Count(c => c.Kind == ClusterKind.SameText)}, benzer {clusters.Count(c => c.Kind == ClusterKind.Similar)}; en büyük {(clusters.Count == 0 ? 0 : clusters.Max(c => c.Members.Count))})");
        }
        Console.WriteLine($"Benzerlik hesabı: {simSeconds:0.00} sn");

        foreach (string word in new[] { "fatura", "sözleşme", "unity", "the" })
        {
            sw.Restart();
            var found = lib.Search(SearchQuery.Parse(word));
            Console.WriteLine($"   arama «{word}»: {found.Hits.Count} PDF içinde, {found.NameHits.Count} adında ({sw.Elapsed.TotalMilliseconds:0} ms)");
        }
        Console.WriteLine($"Dizin dosyası: {Bicim.Boyut(new FileInfo(Path.Combine(dataDir, "dizin.db")).Length)}");
    }
#endif
}
