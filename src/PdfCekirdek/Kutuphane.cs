using System.Security.Cryptography;
using System.Text;
using Ortak;

namespace PdfCekirdek;

/// <summary>Diskle dizini eşitlemenin özeti.</summary>
public sealed class SyncSummary
{
    public int Found, Added, Changed, Moved, Removed, OutOfScope;
}

/// <summary>İçerik okuma sürerken arayüzün baktığı sayaçlar.</summary>
public sealed class IndexProgress
{
    public int Total;
    public int Done;
    public int Failed;
    /// <summary>Okunacak ve okunmuş dosyaların toplam boyutu; kalan süre sayıya göre değil buna göre kestirilir.</summary>
    public long BytesTotal;
    public long BytesDone;
    public volatile string Current = "";
}

public sealed class MoveResult
{
    public List<(long Id, string From, string To)> Moved = new();
    public List<(string Path, string Error)> Failed = new();
}

public sealed class SearchResult
{
    /// <summary>İçeriğinde geçen belgeler ve eşleşen sayfaları.</summary>
    public Dictionary<long, DocHit> Hits = new();
    /// <summary>Dosya adında ya da başlığında geçen belgeler.</summary>
    public HashSet<long> NameHits = new();
}

/// <summary>
/// PDF kitaplığı: diskteki PDF'leri bulur, içeriklerini okuyup dizine alır, arar, gruplar ve taşır.
/// Arayüz yalnızca bu sınıfla konuşur. Bütün çağrılar iş parçacığı güvenlidir.
/// </summary>
public sealed class Library : IDisposable
{
    /// <summary>Bundan büyük PDF'lerin içeriği okunmaz (belleğe sığmayabilir); listede yine görünür.</summary>
    public const long MaxFileBytes = 400L * 1024 * 1024;

    /// <summary>Okunan belgede bu kadar süre hiç sayfa ilerlemezse belge bırakılır.</summary>
    public static int StallTimeoutMs = 90_000;

    private PdfIndex _db;
    private readonly string _dbPath;
    private readonly object _gate = new();
    private readonly Dictionary<long, PdfDoc> _docs = new();
    private readonly Dictionary<long, DocGroup> _groups = new();
    private int _version;

    public Library(string dbPath)
    {
        _dbPath = dbPath;
        _db = new PdfIndex(dbPath);
        Interrupted = _db.RecoverInterrupted();
        foreach (var d in _db.LoadDocs()) _docs[d.Id] = d;
        foreach (var g in _db.LoadGroups()) _groups[g.Id] = g;
    }

    /// <summary>Önceki çalışmada okunurken programın kapandığı belge sayısı.</summary>
    public int Interrupted { get; }

    /// <summary>Kitaplıkta bir şey her değiştiğinde artar; arayüz bununla yenilenmesi gerektiğini anlar.</summary>
    public int Version => Volatile.Read(ref _version);

    private void Bump() => Interlocked.Increment(ref _version);

    public void Dispose() => _db.Dispose();

    /// <summary>Dizinin diskte kapladığı yer (asıl dosya ve SQLite'ın yan dosyaları).</summary>
    public static long SizeOnDisk(string dbPath) =>
        new[] { dbPath, dbPath + "-wal", dbPath + "-shm" }.Sum(f => File.Exists(f) ? new FileInfo(f).Length : 0L);

    /// <summary>
    /// Dizini tamamen siler: okunan metinler, benzerlik verileri ve gruplar gider; PDF dosyalarına dokunulmaz.
    /// Tarama ya da okuma sürerken çağrılmamalıdır. Dosya silinemezse eski dizin açık kalır ve hata fırlatılır.
    /// </summary>
    public void Clear()
    {
        lock (_gate)
        {
            _db.Dispose();
            try
            {
                foreach (string f in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm" }) File.Delete(f);
            }
            finally
            {
                _db = new PdfIndex(_dbPath);
                _docs.Clear();
                _groups.Clear();
                foreach (var d in _db.LoadDocs()) _docs[d.Id] = d;      // silme başarısız olduysa eski kayıtlar
                foreach (var g in _db.LoadGroups()) _groups[g.Id] = g;
                Bump();
            }
        }
    }

    /// <summary>Kapsamdaki belgeler (nesneler paylaşılır; alanları arka planda güncellenebilir).</summary>
    public List<PdfDoc> Snapshot()
    {
        lock (_gate) return _docs.Values.Where(d => d.InScope).ToList();
    }

    public PdfDoc? Get(long id)
    {
        lock (_gate) return _docs.GetValueOrDefault(id);
    }

    public int PendingCount()
    {
        lock (_gate) return _docs.Values.Count(d => d.InScope && !d.Offline && d.Status == DocStatus.Pending);
    }

    // ---------------------------------------------------------------- diskle eşitleme

    /// <summary>
    /// Köklerdeki PDF'leri listeler ve dizinle karşılaştırır: yeni ve değişenler okunmak üzere sıraya girer,
    /// taşınanların kaydı (dizini ve grupları) yeni yerine aktarılır, silinenler dizinden çıkar.
    /// </summary>
    /// <param name="extensions">Kitaplığa alınacak dosya uzantıları; verilmezse yalnızca PDF.</param>
    public SyncSummary Sync(ScanSettings settings, IReadOnlyList<string> roots, ScanStatus st, CancellationToken ct,
        IReadOnlyCollection<string>? extensions = null)
    {
        var normRoots = roots.Select(ScanFilter.Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var filter = new ScanFilter(settings, normRoots, 1, extensions is { Count: > 0 } ? extensions : new[] { ".pdf" });
        st.Phase = ScanPhase.Listing;

        var found = new List<FileItem>();
        if (normRoots.Count > 0)
        {
            Parallel.ForEach(normRoots, new ParallelOptions { MaxDegreeOfParallelism = normRoots.Count, CancellationToken = ct }, root =>
            {
                var local = new List<FileItem>();
                foreach (var f in FileWalker.Walk(root, filter, ct))
                {
                    if (f.Name.StartsWith("~$", StringComparison.Ordinal)) continue;   // Office'in açık dosya için tuttuğu kilit dosyası
                    local.Add(f);
                    Interlocked.Increment(ref st.FilesSeen);
                    st.CurrentPath = f.Dir;
                }
                lock (found) found.AddRange(local);
            });
        }
        ct.ThrowIfCancellationRequested();

        var summary = new SyncSummary { Found = found.Count };
        lock (_gate)
        {
            _db.Batch(() => Reconcile(found, summary));
        }
        st.Phase = ScanPhase.Done;
        Bump();
        return summary;
    }

    private void Reconcile(List<FileItem> found, SyncSummary summary)
    {
        var byPath = _docs.Values.ToDictionary(d => d.Path, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<long>();
        var fresh = new List<FileItem>();
        foreach (var f in found)
        {
            if (!byPath.TryGetValue(f.FullPath, out var doc))
            {
                fresh.Add(f);
                continue;
            }
            seen.Add(doc.Id);
            doc.Offline = false;
            if (!doc.InScope)
            {
                doc.InScope = true;
                _db.SetInScope(doc.Id, true);
            }
            if (doc.Size != f.Size || doc.MTime != f.MTimeTicks)
            {
                doc.Size = f.Size;
                doc.MTime = f.MTimeTicks;
                doc.Status = DocStatus.Pending;
                doc.Error = null;
                _db.MarkChanged(doc.Id, f.Size, f.MTimeTicks);
                summary.Changed++;
            }
        }

        // Taramada görülmeyen kayıtlar: diski takılı değilse dokunma; dosya yerindeyse yalnızca kapsam dışı;
        // dosya yoksa ya taşınmıştır ya silinmiştir.
        var gone = new Dictionary<(long Size, long MTime), List<PdfDoc>>();
        foreach (var d in _docs.Values.Where(d => !seen.Contains(d.Id)).ToList())
        {
            string root = Path.GetPathRoot(d.Path) ?? "";
            if (root.Length == 0 || !Directory.Exists(root))
            {
                d.Offline = true;
                continue;
            }
            d.Offline = false;
            if (File.Exists(d.Path))
            {
                if (d.InScope)
                {
                    d.InScope = false;
                    _db.SetInScope(d.Id, false);
                    summary.OutOfScope++;
                }
                continue;
            }
            if (!gone.TryGetValue((d.Size, d.MTime), out var list)) gone[(d.Size, d.MTime)] = list = new List<PdfDoc>();
            list.Add(d);
        }

        foreach (var f in fresh)
        {
            string path = f.FullPath;
            if (gone.TryGetValue((f.Size, f.MTimeTicks), out var candidates) && candidates.Count > 0)
            {
                // Boyutu ve tarihi aynı, eski yerinde yok: dosya taşınmış ya da adı değişmiş. Dizini ve grupları korunur.
                var doc = candidates.FirstOrDefault(c => string.Equals(c.Name, f.Name, StringComparison.OrdinalIgnoreCase)) ?? candidates[0];
                candidates.Remove(doc);
                doc.Path = path;
                doc.InScope = true;
                _db.SetPath(doc.Id, path);
                _db.SetInScope(doc.Id, true);
                summary.Moved++;
            }
            else
            {
                long id = _db.AddDoc(path, f.Size, f.MTimeTicks);
                _docs[id] = new PdfDoc { Id = id, Path = path, Size = f.Size, MTime = f.MTimeTicks, Status = DocStatus.Pending };
                summary.Added++;
            }
        }

        foreach (var d in gone.Values.SelectMany(l => l))
        {
            _db.RemoveDoc(d.Id);
            _docs.Remove(d.Id);
            foreach (var g in _groups.Values) g.DocIds.Remove(d.Id);
            summary.Removed++;
        }
    }

    // ---------------------------------------------------------------- içerik okuma

    /// <summary>Sırada bekleyen belgelerin içeriğini okuyup dizine alır.</summary>
    public void IndexPending(IndexProgress progress, CancellationToken ct)
    {
        List<PdfDoc> pending;
        lock (_gate)
            pending = _docs.Values.Where(d => d.InScope && !d.Offline && d.Status == DocStatus.Pending).OrderBy(d => d.Size).ToList();
        progress.Total = pending.Count;
        Interlocked.Exchange(ref progress.BytesTotal, pending.Sum(d => d.Size));
        if (pending.Count == 0) return;

        int workers = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        try
        {
            Parallel.ForEach(pending, new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = ct },
                doc => IndexOne(doc, progress, ct));
        }
        finally
        {
            Bump();
        }
    }

    private void IndexOne(PdfDoc doc, IndexProgress progress, CancellationToken ct)
    {
        progress.Current = doc.Path;
        SetStatus(doc, DocStatus.Working, null);
        ExtractedPdf? extracted = null;
        string? error = null;
        try
        {
            if (doc.Size > MaxFileBytes) error = $"Çok büyük dosya ({Bicim.Boyut(doc.Size)}); içeriği okunmadı";
            else extracted = ExtractWithWatchdog(doc.Path, ct, out error);
        }
        catch (OperationCanceledException)
        {
            SetStatus(doc, DocStatus.Pending, null);   // yarıda kesildi: bir dahaki sefere yeniden sıraya girsin
            throw;
        }

        if (extracted == null)
        {
            SetStatus(doc, DocStatus.Error, error ?? "Okunamadı");
            Interlocked.Increment(ref progress.Failed);
        }
        else
        {
            Save(doc, extracted);
        }
        Interlocked.Add(ref progress.BytesDone, doc.Size);
        Interlocked.Increment(ref progress.Done);
        Bump();
    }

    /// <summary>
    /// Belgeyi ayrı bir iş parçacığında okur. Bozuk bir PDF okuyucuyu sonsuz döngüye sokarsa
    /// (uzun süre hiç sayfa ilerlemezse) beklemeyi bırakır; kalan belgeler etkilenmez.
    /// </summary>
    private static ExtractedPdf? ExtractWithWatchdog(string path, CancellationToken ct, out string? error)
    {
        error = null;
        long lastBeat = Environment.TickCount64;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);   // binlerce belgede bağlantı birikmesin
        var token = cts.Token;
        var task = Task.Factory.StartNew(
            () => DocExtractor.Extract(path, token, () => Volatile.Write(ref lastBeat, Environment.TickCount64)),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        while (true)
        {
            try
            {
                if (task.Wait(250)) return task.Result;
            }
            catch (AggregateException ae)
            {
                var inner = ae.Flatten().InnerExceptions[0];
                if (inner is OperationCanceledException) ct.ThrowIfCancellationRequested();
                error = DocExtractor.Describe(path, inner);
                return null;
            }
            if (ct.IsCancellationRequested)
            {
                cts.Cancel();
                throw new OperationCanceledException(ct);
            }
            if (Environment.TickCount64 - Volatile.Read(ref lastBeat) > StallTimeoutMs)
            {
                cts.Cancel();
                _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);   // sonradan gelen hata yutulsun
                error = "Okuma çok uzun sürdü; belge bırakıldı";
                return null;
            }
        }
    }

    private void SetStatus(PdfDoc doc, DocStatus status, string? error)
    {
        doc.Status = status;
        doc.Error = error;
        _db.SetStatus(doc.Id, status, error);
    }

    /// <summary>Okunan sayfaları arama dizinine, kelime sayımlarını benzerlik hesabı için belgeye yazar.</summary>
    private void Save(PdfDoc doc, ExtractedPdf ex)
    {
        var entries = new List<PageEntry>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var words = new StringBuilder();
        long letters = 0;
        string? firstLine = null;

        for (int i = 0; i < ex.Pages.Count; i++)
        {
            string text = ex.Pages[i];
            if (text.Length == 0) continue;
            string folded = TextFold.Fold(text);
            entries.Add(new PageEntry { Page = i + 1, Text = text, IndexText = TextFold.ForIndex(folded) });
            Terms.Count(folded, counts);

            // Metin özeti: yalnızca kelimeler, tek boşlukla. Sayfa bölünmesi ve boşluk farkları sonucu değiştirmez.
            words.Clear();
            foreach (var t in Tokenizer.Tokenize(folded))
            {
                words.Append(folded, t.Start, t.Length).Append(' ');
                letters += t.Length;
            }
            sha.AppendData(Encoding.UTF8.GetBytes(words.ToString()));

            if (firstLine == null)
            {
                int nl = text.IndexOf('\n');
                string line = (nl >= 0 ? text[..nl] : text).Trim();
                if (line.Length >= 4) firstLine = line.Length > 120 ? line[..120] : line;
            }
        }

        bool hasText = letters >= 20;
        string title = ex.Title ?? firstLine ?? "";
        if (hasText)
            Terms.Count(TextFold.Fold(title + " " + Path.GetFileNameWithoutExtension(doc.Path)), counts, weight: 3);

        doc.Pages = ex.PageCount;
        doc.Title = title.Length > 0 ? title : null;
        doc.Author = ex.Author;
        doc.Chars = letters;
        doc.FileHash = ex.FileHash;
        doc.TextHash = hasText ? sha.GetHashAndReset().AsSpan(0, 16).ToArray() : null;
        doc.Error = ex.Truncated ? "Belge çok uzun; yalnızca baş tarafı dizine alındı" : null;
        doc.Status = hasText ? DocStatus.Ok : DocStatus.NoText;
        _db.SaveExtraction(doc, entries, hasText ? Terms.Pack(counts) : Array.Empty<byte>());
    }

    /// <summary>Okunamayan belgeleri yeniden sıraya alır; kaç tane olduğunu döndürür.</summary>
    public int RetryFailed()
    {
        int n = 0;
        lock (_gate)
        {
            foreach (var d in _docs.Values.Where(d => d.InScope && d.Status == DocStatus.Error))
            {
                SetStatus(d, DocStatus.Pending, null);
                n++;
            }
        }
        if (n > 0) Bump();
        return n;
    }

    // ---------------------------------------------------------------- arama ve benzerlik

    public SearchResult Search(SearchQuery query)
    {
        var result = new SearchResult();
        if (query.IsEmpty) return result;
        var hits = _db.Search(query.ToFts());
        lock (_gate)
        {
            foreach (var (id, hit) in hits)
                if (_docs.TryGetValue(id, out var d) && d.InScope) result.Hits[id] = hit;
            foreach (var d in _docs.Values)
            {
                if (!d.InScope) continue;
                if (query.MatchesAll(TextFold.Fold(d.Name + " " + d.Title))) result.NameHits.Add(d.Id);
            }
        }
        return result;
    }

    /// <summary>Belgenin sayfa metinleri; <paramref name="pages"/> null ise ilk <paramref name="limit"/> sayfa.</summary>
    public Dictionary<int, string> PageTexts(long docId, IReadOnlyCollection<int>? pages = null, int limit = 3) =>
        _db.GetPages(docId, pages, limit);

    public SimilarityModel BuildSimilarity(CancellationToken ct = default)
    {
        var terms = _db.LoadTerms();
        List<SimInput> inputs;
        lock (_gate)
        {
            inputs = _docs.Values.Where(d => d.InScope && d.Status is DocStatus.Ok or DocStatus.NoText)
                .Select(d => new SimInput
                {
                    Id = d.Id,
                    Terms = terms.TryGetValue(d.Id, out var blob) ? Terms.Unpack(blob) : null,
                    FileHash = d.FileHash,
                    TextHash = d.TextHash,
                }).ToList();
        }
        return SimilarityModel.Build(inputs, ct);
    }

    // ---------------------------------------------------------------- gruplar

    public List<DocGroup> Groups()
    {
        lock (_gate)
            return _groups.Values.Select(g => new DocGroup { Id = g.Id, Name = g.Name, DocIds = new HashSet<long>(g.DocIds) })
                .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Grup oluşturur; aynı adda grup varsa onu döndürür.</summary>
    public long CreateGroup(string name)
    {
        name = name.Trim();
        lock (_gate)
        {
            var existing = _groups.Values.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.CurrentCultureIgnoreCase));
            if (existing != null) return existing.Id;
            long id = _db.CreateGroup(name);
            _groups[id] = new DocGroup { Id = id, Name = name };
            Bump();
            return id;
        }
    }

    /// <summary>Grubun adını değiştirir; ad başka bir grupta kullanılıyorsa false.</summary>
    public bool RenameGroup(long id, string name)
    {
        name = name.Trim();
        lock (_gate)
        {
            if (!_groups.TryGetValue(id, out var g)) return false;
            if (_groups.Values.Any(o => o.Id != id && string.Equals(o.Name, name, StringComparison.CurrentCultureIgnoreCase))) return false;
            _db.RenameGroup(id, name);
            g.Name = name;
            Bump();
            return true;
        }
    }

    /// <summary>Grubu siler; içindeki dosyalara dokunulmaz.</summary>
    public void DeleteGroup(long id)
    {
        lock (_gate)
        {
            if (!_groups.Remove(id)) return;
            _db.DeleteGroup(id);
            Bump();
        }
    }

    public void AddToGroup(long groupId, IReadOnlyCollection<long> docIds)
    {
        lock (_gate)
        {
            if (!_groups.TryGetValue(groupId, out var g)) return;
            _db.AddToGroup(groupId, docIds);
            foreach (long d in docIds) g.DocIds.Add(d);
            Bump();
        }
    }

    public void RemoveFromGroup(long groupId, IReadOnlyCollection<long> docIds)
    {
        lock (_gate)
        {
            if (!_groups.TryGetValue(groupId, out var g)) return;
            _db.RemoveFromGroup(groupId, docIds);
            foreach (long d in docIds) g.DocIds.Remove(d);
            Bump();
        }
    }

    // ---------------------------------------------------------------- dosya işlemleri

    /// <summary>
    /// Belgeleri hedef klasöre taşır (klasör yoksa oluşturulur). Hedefte aynı adda dosya varsa üzerine yazılmaz,
    /// yeni dosyaya " (2)" gibi bir ek verilir. Dizin ve gruplar dosyayla birlikte taşınır.
    /// </summary>
    public MoveResult Move(IReadOnlyCollection<long> ids, string targetDir)
    {
        var result = new MoveResult();
        targetDir = ScanFilter.Normalize(targetDir);
        try
        {
            Directory.CreateDirectory(targetDir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            result.Failed.Add((targetDir, "Klasör oluşturulamadı: " + e.Message));
            return result;
        }

        lock (_gate)
        {
            foreach (long id in ids)
            {
                if (!_docs.TryGetValue(id, out var doc)) continue;
                if (string.Equals(doc.Dir, targetDir, StringComparison.OrdinalIgnoreCase)) continue;   // zaten orada
                string target = FreePath(Path.Combine(targetDir, doc.Name));
                if (TryMove(doc, target, out string? error)) result.Moved.Add((id, doc.Path, target));
                else result.Failed.Add((doc.Path, error!));
                if (error == null) doc.Path = target;
            }
        }
        Bump();
        return result;
    }

    /// <summary>Son taşımayı geri alır: dosyalar eski yerlerine döner (eski yer doluysa o dosya atlanır).</summary>
    public MoveResult UndoMove(MoveResult last)
    {
        var result = new MoveResult();
        lock (_gate)
        {
            foreach (var (id, from, to) in last.Moved)
            {
                if (!_docs.TryGetValue(id, out var doc) || !string.Equals(doc.Path, to, StringComparison.OrdinalIgnoreCase)) continue;
                if (File.Exists(from))
                {
                    result.Failed.Add((to, "Eski yerinde aynı adda başka bir dosya var"));
                    continue;
                }
                string? error;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(from)!);
                    TryMove(doc, from, out error);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    error = e.Message;
                }
                if (error == null)
                {
                    doc.Path = from;
                    result.Moved.Add((id, to, from));
                }
                else result.Failed.Add((to, error));
            }
        }
        Bump();
        return result;
    }

    /// <summary>Dosyanın adını değiştirir (uzantı korunur). Hata varsa açıklamasını, yoksa null döndürür.</summary>
    public string? Rename(long id, string newName)
    {
        newName = newName.Trim();
        if (newName.Length == 0 || newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return "Dosya adında şu karakterler olamaz: \\ / : * ? \" < > |";
        if (!newName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) newName += ".pdf";
        lock (_gate)
        {
            if (!_docs.TryGetValue(id, out var doc)) return "Belge bulunamadı";
            string target = Path.Combine(doc.Dir, newName);
            if (string.Equals(target, doc.Path, StringComparison.Ordinal)) return null;
            // Yalnızca büyük/küçük harf değişiyorsa hedef "var" görünür ama aynı dosyadır.
            if (!string.Equals(target, doc.Path, StringComparison.OrdinalIgnoreCase) && File.Exists(target))
                return "Bu klasörde aynı adda bir dosya zaten var";
            if (!TryMove(doc, target, out string? error)) return error;
            doc.Path = target;
        }
        Bump();
        return null;
    }

    /// <summary>Belgeleri Geri Dönüşüm Kutusu'na taşır ve dizinden çıkarır. Taşınamayanların yolunu döndürür.</summary>
    public List<string> Recycle(IReadOnlyCollection<long> ids, IntPtr owner, bool silent = false)
    {
        List<PdfDoc> docs;
        lock (_gate) docs = ids.Select(id => _docs.GetValueOrDefault(id)).Where(d => d != null).Select(d => d!).ToList();
        var failed = Shell.MoveToRecycleBin(docs.Select(d => d.Path).ToList(), owner, silent);
        lock (_gate)
        {
            foreach (var d in docs)
            {
                if (File.Exists(d.Path)) continue;
                _db.RemoveDoc(d.Id);
                _docs.Remove(d.Id);
                foreach (var g in _groups.Values) g.DocIds.Remove(d.Id);
            }
        }
        Bump();
        return failed;
    }

    private bool TryMove(PdfDoc doc, string target, out string? error)
    {
        try
        {
            File.Move(doc.Path, target);
            // Hedef yol için eski bir kayıt kalmışsa (dosyası program dışında silinmiş) yeni kayıtla çakışmasın.
            var stale = _docs.Values.FirstOrDefault(o => o.Id != doc.Id && string.Equals(o.Path, target, StringComparison.OrdinalIgnoreCase));
            if (stale != null)
            {
                _db.RemoveDoc(stale.Id);
                _docs.Remove(stale.Id);
                foreach (var g in _groups.Values) g.DocIds.Remove(stale.Id);
            }
            _db.SetPath(doc.Id, target);
            error = null;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            error = e is FileNotFoundException ? "Dosya yerinde değil" : e.Message;
            return false;
        }
    }

    /// <summary>Yol doluysa "ad (2).pdf", "ad (3).pdf" … diye boş bir ad bulur.</summary>
    private static string FreePath(string path)
    {
        if (!File.Exists(path)) return path;
        string dir = Path.GetDirectoryName(path)!;
        string name = Path.GetFileNameWithoutExtension(path);
        string ext = Path.GetExtension(path);
        for (int i = 2; ; i++)
        {
            string candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
    }
}
