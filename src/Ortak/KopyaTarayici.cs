using System.Diagnostics;
using System.Security;
using System.Security.Cryptography;

namespace Ortak;

public enum ScanPhase { Idle, Listing, QuickHash, FullHash, Done }

/// <summary>Tarama sürerken arayüzün okuduğu sayaçlar. Tarama iş parçacıkları yazar, arayüz zamanlayıcıyla okur.</summary>
public sealed class ScanStatus
{
    public volatile ScanPhase Phase;
    public volatile string CurrentPath = "";
    public long FilesSeen;
    public long BytesSeen;
    public long HashFilesTotal;
    public long HashFilesDone;
    public long HashBytesTotal;
    public long HashBytesDone;
    public long CacheHits;
    public long Errors;
}

public sealed class DuplicateScanOptions
{
    public List<string> Roots { get; set; } = new();
    public ScanSettings Settings { get; set; } = new();
    public long MinSize { get; set; } = 1;
    public string[]? Extensions { get; set; }
}

/// <summary>İçeriği birebir aynı olan dosyalar.</summary>
public sealed class DuplicateGroup
{
    public long Size;
    public List<FileItem> Files = new();
    public long Wasted => Size * (Files.Count - 1);
}

public sealed class DuplicateScanResult
{
    public List<DuplicateGroup> Groups = new();
    public long FilesScanned;
    public long BytesScanned;
    public long Errors;
    public TimeSpan Elapsed;

    public long ExtraCopies => Groups.Sum(g => (long)g.Files.Count - 1);
    public long WastedBytes => Groups.Sum(g => g.Wasted);
}

/// <summary>
/// Kopya dosyaları üç adımda bulur: (1) boyutu aynı olanlar, (2) başı ve sonu aynı olanlar,
/// (3) tamamı aynı olanlar. Her adım bir öncekinden kalan adayları okur; çoğu dosya hiç açılmaz.
/// </summary>
public static class DuplicateScanner
{
    /// <summary>Bu boyuta kadar olan dosyalar ilk adımda baştan sona okunur.</summary>
    public const int SmallLimit = 256 * 1024;
    private const int QuickChunk = 64 * 1024;
    private const int BufferSize = 1024 * 1024;

    public static DuplicateScanResult Scan(DuplicateScanOptions o, HashCache? cache, ScanStatus st, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var roots = o.Roots.Select(ScanFilter.Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var filter = new ScanFilter(o.Settings, roots, o.MinSize, o.Extensions);

        try
        {
            // 1) Dosyaları listele: her kök kendi iş parçacığında.
            st.Phase = ScanPhase.Listing;
            var lists = new List<FileItem>[roots.Count];
            RunAll(roots.Select((root, i) => (Action)(() => lists[i] = ListRoot(root, filter, st, ct))), ct);

            var all = new FileItem[lists.Sum(l => l.Count)];
            int at = 0;
            foreach (var l in lists) { l.CopyTo(all, at); at += l.Count; }
            var result = new DuplicateScanResult { FilesScanned = all.Length, BytesScanned = all.Sum(f => f.Size) };
            Interlocked.Exchange(ref st.FilesSeen, all.Length);

            // 2) Boyutu aynı olanlar aday; hızlı özetle (baş + son) ayıkla.
            Array.Sort(all, (a, b) => a.Size.CompareTo(b.Size));
            var candidates = Runs(all, (a, b) => a.Size == b.Size);
            all = Array.Empty<FileItem>();
            st.Phase = ScanPhase.QuickHash;
            HashStage(candidates, quick: true, cache, st, ct);

            // 3) Hızlı özeti de aynı olanların tamamını oku.
            candidates.RemoveAll(f => f.Failed);
            candidates.Sort((a, b) =>
            {
                int c = a.Size.CompareTo(b.Size);
                return c != 0 ? c : a.Quick.CompareTo(b.Quick);
            });
            candidates = Runs(candidates, (a, b) => a.Size == b.Size && a.Quick == b.Quick);
            st.Phase = ScanPhase.FullHash;
            HashStage(candidates.Where(f => f.HashState < 2).ToList(), quick: false, cache, st, ct);

            candidates.RemoveAll(f => f.Failed || f.HashState < 2);
            candidates.Sort((a, b) =>
            {
                int c = a.Size.CompareTo(b.Size);
                return c != 0 ? c : a.Full.CompareTo(b.Full);
            });
            DuplicateGroup? group = null;
            foreach (var f in Runs(candidates, (a, b) => a.Size == b.Size && a.Full == b.Full))
            {
                if (group == null || group.Size != f.Size || group.Files[0].Full != f.Full)
                {
                    group = new DuplicateGroup { Size = f.Size };
                    result.Groups.Add(group);
                }
                group.Files.Add(f);
            }
            foreach (var g in result.Groups)
                g.Files.Sort((a, b) => string.Compare(a.FullPath, b.FullPath, StringComparison.OrdinalIgnoreCase));
            result.Groups.Sort((a, b) => b.Wasted.CompareTo(a.Wasted));

            cache?.Save(roots);
            result.Errors = Interlocked.Read(ref st.Errors);
            result.Elapsed = sw.Elapsed;
            st.Phase = ScanPhase.Done;
            return result;
        }
        catch (OperationCanceledException)
        {
            cache?.Save(null);   // yarıda kesilse de hesaplanan özetler boşa gitmesin
            st.Phase = ScanPhase.Idle;
            throw;
        }
    }

    private static List<FileItem> ListRoot(string root, ScanFilter filter, ScanStatus st, CancellationToken ct)
    {
        var list = new List<FileItem>();
        long bytes = 0;
        foreach (var f in FileWalker.Walk(root, filter, ct))
        {
            list.Add(f);
            bytes += f.Size;
            if ((list.Count & 255) == 0)
            {
                Interlocked.Add(ref st.FilesSeen, 256);
                Interlocked.Add(ref st.BytesSeen, bytes);
                bytes = 0;
                st.CurrentPath = f.Dir;
            }
        }
        Interlocked.Add(ref st.FilesSeen, list.Count & 255);
        Interlocked.Add(ref st.BytesSeen, bytes);
        return list;
    }

    /// <summary>Sıralı listede en az iki elemanlı "aynı" dizilerin elemanlarını döndürür.</summary>
    private static List<FileItem> Runs(IReadOnlyList<FileItem> sorted, Func<FileItem, FileItem, bool> same)
    {
        var keep = new List<FileItem>();
        int i = 0;
        while (i < sorted.Count)
        {
            int j = i + 1;
            while (j < sorted.Count && same(sorted[i], sorted[j])) j++;
            if (j - i >= 2)
                for (int k = i; k < j; k++) keep.Add(sorted[k]);
            i = j;
        }
        return keep;
    }

    private static void HashStage(List<FileItem> files, bool quick, HashCache? cache, ScanStatus st, CancellationToken ct)
    {
        var pending = new List<FileItem>();
        long bytes = 0;
        foreach (var f in files)
        {
            if (f.HashState >= (quick ? 1 : 2)) continue;
            if (cache != null && cache.TryGet(f, needFull: !quick))
            {
                Interlocked.Increment(ref st.CacheHits);
                continue;
            }
            pending.Add(f);
            bytes += quick && f.Size > SmallLimit ? 2 * QuickChunk : f.Size;
        }
        Interlocked.Exchange(ref st.HashFilesTotal, pending.Count);
        Interlocked.Exchange(ref st.HashFilesDone, 0);
        Interlocked.Exchange(ref st.HashBytesTotal, bytes);
        Interlocked.Exchange(ref st.HashBytesDone, 0);
        if (pending.Count == 0) return;

        // Her disk kendi kuyruğunda çalışır: farklı diskler birbirini beklemez. Okuyucu sayısı diskin türüne
        // ve işin cinsine göre seçilir (bkz. DriveKind.Readers).
        var perDrive = pending.GroupBy(f => Path.GetPathRoot(f.Dir) ?? "", StringComparer.OrdinalIgnoreCase)
            .Select(g => (Readers: DriveKind.Readers(g.Key, smallReads: quick), Files: g.OrderBy(f => f.Dir, StringComparer.OrdinalIgnoreCase).ToList())).ToList();
        RunAll(perDrive.Select(drive => (Action)(() =>
        {
            Parallel.ForEach(drive.Files, new ParallelOptions { MaxDegreeOfParallelism = drive.Readers, CancellationToken = ct },
                () => new byte[BufferSize],
                (f, _, buffer) =>
                {
                    st.CurrentPath = f.FullPath;
                    HashOne(f, quick, buffer, st, ct);
                    cache?.Put(f);
                    Interlocked.Increment(ref st.HashFilesDone);
                    return buffer;
                },
                _ => { });
        })), ct);
    }

    private static void HashOne(FileItem f, bool quick, byte[] buffer, ScanStatus st, CancellationToken ct)
    {
        try
        {
            using var fs = new FileStream(f.FullPath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, bufferSize: 0, FileOptions.SequentialScan);
            if (fs.Length != f.Size) throw new IOException("Dosya tarama sırasında değişti.");
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Span<byte> digest = stackalloc byte[32];

            if (quick && f.Size > SmallLimit)
            {
                Feed(fs, sha, buffer, QuickChunk, st);
                fs.Seek(-QuickChunk, SeekOrigin.End);
                Feed(fs, sha, buffer, QuickChunk, st);
                sha.GetHashAndReset(digest);
                f.Quick = Hash128.FromBytes(digest);
                f.HashState = 1;
                return;
            }

            long left = f.Size;
            while (left > 0)
            {
                ct.ThrowIfCancellationRequested();
                int n = Feed(fs, sha, buffer, (int)Math.Min(left, buffer.Length), st);
                if (n == 0) throw new IOException("Dosya beklenenden kısa.");
                left -= n;
            }
            sha.GetHashAndReset(digest);
            f.Full = Hash128.FromBytes(digest);
            if (f.HashState == 0) f.Quick = f.Full;   // küçük dosyada hızlı özet = tam özet
            f.HashState = 2;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException or NotSupportedException)
        {
            // Kilitli ya da okunamayan dosya: hiçbir kopya grubuna girmez, hata sayısına eklenir.
            f.Failed = true;
            Interlocked.Increment(ref st.Errors);
        }
    }

    private static int Feed(FileStream fs, IncrementalHash sha, byte[] buffer, int count, ScanStatus st)
    {
        int n = fs.ReadAtLeast(buffer.AsSpan(0, count), count, throwOnEndOfStream: false);
        sha.AppendData(buffer, 0, n);
        Interlocked.Add(ref st.HashBytesDone, n);
        return n;
    }

    /// <summary>İşleri ayrı iş parçacıklarında çalıştırır; iptal edildiyse OperationCanceledException fırlatır.</summary>
    private static void RunAll(IEnumerable<Action> actions, CancellationToken ct)
    {
        var tasks = actions.Select(a => Task.Factory.StartNew(a, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        try
        {
            Task.WaitAll(tasks);
        }
        catch (AggregateException ae)
        {
            ct.ThrowIfCancellationRequested();
            var first = ae.Flatten().InnerExceptions.FirstOrDefault(e => e is not OperationCanceledException);
            if (first == null) throw new OperationCanceledException(ct);
            throw first;
        }
    }
}
