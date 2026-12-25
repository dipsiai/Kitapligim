using Microsoft.Data.Sqlite;

namespace PdfCekirdek;

public enum DocStatus
{
    /// <summary>İçeriği henüz okunmadı.</summary>
    Pending = 0,
    Ok = 1,
    /// <summary>Okundu ama içinde metin yok (taranmış sayfa görüntüsü olabilir).</summary>
    NoText = 2,
    Error = 3,
    /// <summary>Şu an okunuyor. Program kapanırken bu durumda kalan belge, programı çökertmiş olabilir.</summary>
    Working = 4,
}

public sealed class PdfDoc
{
    public long Id;
    public string Path = "";
    public long Size;
    public long MTime;
    public DocStatus Status;
    public string? Error;
    public int Pages;
    public string? Title;
    public string? Author;
    public long Chars;
    public byte[]? FileHash;
    public byte[]? TextHash;
    /// <summary>Şu anki tarama ayarlarının kapsamında mı? Kapsam dışındakiler listede gösterilmez ama dizinleri saklanır.</summary>
    public bool InScope = true;
    /// <summary>Bulunduğu disk şu an takılı değil (kaydedilmez, her taramada hesaplanır).</summary>
    public bool Offline;

    public string Name => System.IO.Path.GetFileName(Path);
    public string Dir => System.IO.Path.GetDirectoryName(Path) ?? "";
    public DateTime ModifiedUtc => new(MTime, DateTimeKind.Utc);
}

public sealed class DocGroup
{
    public long Id;
    public string Name = "";
    public HashSet<long> DocIds = new();
}

/// <summary>Dizine girecek tek bir sayfa.</summary>
public sealed class PageEntry
{
    public int Page;
    public string Text = "";
    public string IndexText = "";
}

/// <summary>Bir belgenin aramayla eşleşen sayfaları.</summary>
public sealed class DocHit
{
    public int PageCount;
    public double Score;
    public List<int> Pages = new();
}

/// <summary>
/// PDF'lerin kaydı ve arama dizini (tek bir SQLite dosyası). Sayfa metinleri "pages" tablosunda asıl hâliyle,
/// arama dizini "fts" tablosunda sadeleşmiş hâliyle durur. Bütün çağrılar iş parçacığı güvenlidir.
/// </summary>
public sealed class PdfIndex : IDisposable
{
    /// <summary>Sayfa anahtarı = belge no × 65536 + sayfa no.</summary>
    private const long PageSpan = 65536;

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS docs(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            path TEXT NOT NULL UNIQUE COLLATE NOCASE,
            size INTEGER NOT NULL,
            mtime INTEGER NOT NULL,
            status INTEGER NOT NULL DEFAULT 0,
            error TEXT,
            pages INTEGER NOT NULL DEFAULT 0,
            title TEXT,
            author TEXT,
            chars INTEGER NOT NULL DEFAULT 0,
            file_hash BLOB,
            text_hash BLOB,
            terms BLOB,
            in_scope INTEGER NOT NULL DEFAULT 1);
        CREATE TABLE IF NOT EXISTS pages(id INTEGER PRIMARY KEY, text TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS groups(id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL UNIQUE COLLATE NOCASE);
        CREATE TABLE IF NOT EXISTS group_docs(group_id INTEGER NOT NULL, doc_id INTEGER NOT NULL,
            PRIMARY KEY(group_id, doc_id)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT) WITHOUT ROWID;
        """;

    // İçeriksiz FTS5: yalnızca dizin tutulur, metnin ikinci bir kopyası saklanmaz.
    private const string FtsSchema = "CREATE VIRTUAL TABLE IF NOT EXISTS fts USING fts5(body, content='', tokenize='unicode61')";

    private readonly SqliteConnection _c;
    private readonly object _gate = new();
    private int _depth;

    public PdfIndex(string dbPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dbPath))!);
        _c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString());
        _c.Open();
        Exec("PRAGMA journal_mode=WAL");
        Exec("PRAGMA synchronous=NORMAL");
        Exec(Schema);
        Exec(FtsSchema);
        if (GetMeta("fold_version") != TextFold.Version.ToString())
        {
            RebuildFts();
            SetMeta("fold_version", TextFold.Version.ToString());
        }
    }

    public void Dispose()
    {
        lock (_gate) _c.Dispose();
    }

    // ---------------------------------------------------------------- yardımcılar

    private SqliteCommand Cmd(string sql, params (string Name, object? Value)[] args)
    {
        var cmd = _c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    private void Exec(string sql, params (string Name, object? Value)[] args)
    {
        lock (_gate)
        {
            using var cmd = Cmd(sql, args);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>İçindeki bütün yazmalar tek seferde diske işlenir (ya hepsi ya hiçbiri).</summary>
    public void Batch(Action action)
    {
        lock (_gate)
        {
            if (_depth++ == 0) Exec("BEGIN IMMEDIATE");
            try
            {
                action();
            }
            catch
            {
                if (--_depth == 0) Exec("ROLLBACK");
                throw;
            }
            if (--_depth == 0) Exec("COMMIT");
        }
    }

    public string? GetMeta(string key)
    {
        lock (_gate)
        {
            using var cmd = Cmd("SELECT value FROM meta WHERE key=$k", ("$k", key));
            return cmd.ExecuteScalar() as string;
        }
    }

    public void SetMeta(string key, string value) =>
        Exec("INSERT INTO meta(key, value) VALUES($k, $v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", ("$k", key), ("$v", value));

    // ---------------------------------------------------------------- belgeler

    public List<PdfDoc> LoadDocs()
    {
        var list = new List<PdfDoc>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id, path, size, mtime, status, error, pages, title, author, chars, file_hash, text_hash, in_scope FROM docs");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new PdfDoc
                {
                    Id = r.GetInt64(0),
                    Path = r.GetString(1),
                    Size = r.GetInt64(2),
                    MTime = r.GetInt64(3),
                    Status = (DocStatus)r.GetInt32(4),
                    Error = r.IsDBNull(5) ? null : r.GetString(5),
                    Pages = r.GetInt32(6),
                    Title = r.IsDBNull(7) ? null : r.GetString(7),
                    Author = r.IsDBNull(8) ? null : r.GetString(8),
                    Chars = r.GetInt64(9),
                    FileHash = r.IsDBNull(10) ? null : r.GetFieldValue<byte[]>(10),
                    TextHash = r.IsDBNull(11) ? null : r.GetFieldValue<byte[]>(11),
                    InScope = r.GetInt32(12) != 0,
                });
            }
        }
        return list;
    }

    public long AddDoc(string path, long size, long mtime)
    {
        lock (_gate)
        {
            Exec("INSERT INTO docs(path, size, mtime) VALUES($p, $s, $m)", ("$p", path), ("$s", size), ("$m", mtime));
            using var cmd = Cmd("SELECT last_insert_rowid()");
            return (long)cmd.ExecuteScalar()!;
        }
    }

    /// <summary>Dosya değişmiş: yeni boyut/tarih yazılır, içeriği yeniden okunmak üzere sıraya girer.</summary>
    public void MarkChanged(long id, long size, long mtime) =>
        Exec("UPDATE docs SET size=$s, mtime=$m, status=0, error=NULL WHERE id=$id", ("$s", size), ("$m", mtime), ("$id", id));

    public void SetPath(long id, string path) =>
        Exec("UPDATE docs SET path=$p WHERE id=$id", ("$p", path), ("$id", id));

    public void SetInScope(long id, bool inScope) =>
        Exec("UPDATE docs SET in_scope=$v WHERE id=$id", ("$v", inScope ? 1 : 0), ("$id", id));

    public void SetStatus(long id, DocStatus status, string? error) =>
        Exec("UPDATE docs SET status=$s, error=$e WHERE id=$id", ("$s", (int)status), ("$e", error), ("$id", id));

    public void RemoveDoc(long id)
    {
        Batch(() =>
        {
            DeletePages(id);
            Exec("DELETE FROM group_docs WHERE doc_id=$id", ("$id", id));
            Exec("DELETE FROM docs WHERE id=$id", ("$id", id));
        });
    }

    /// <summary>Okunan içeriği belgeye yazar: eski sayfalar dizinden çıkar, yenileri girer.</summary>
    public void SaveExtraction(PdfDoc doc, List<PageEntry> pages, byte[] terms)
    {
        Batch(() =>
        {
            DeletePages(doc.Id);
            using (var insPage = Cmd("INSERT INTO pages(id, text) VALUES($id, $t)", ("$id", 0L), ("$t", "")))
            using (var insFts = Cmd("INSERT INTO fts(rowid, body) VALUES($id, $b)", ("$id", 0L), ("$b", "")))
            {
                foreach (var p in pages)
                {
                    long key = doc.Id * PageSpan + p.Page;
                    insPage.Parameters[0].Value = key;
                    insPage.Parameters[1].Value = p.Text;
                    insPage.ExecuteNonQuery();
                    insFts.Parameters[0].Value = key;
                    insFts.Parameters[1].Value = p.IndexText;
                    insFts.ExecuteNonQuery();
                }
            }
            Exec("""
                 UPDATE docs SET status=$s, error=$e, pages=$p, title=$t, author=$a, chars=$c,
                                 file_hash=$fh, text_hash=$th, terms=$tm WHERE id=$id
                 """,
                ("$s", (int)doc.Status), ("$e", doc.Error), ("$p", doc.Pages), ("$t", doc.Title), ("$a", doc.Author),
                ("$c", doc.Chars), ("$fh", doc.FileHash), ("$th", doc.TextHash), ("$tm", terms), ("$id", doc.Id));
        });
    }

    private void DeletePages(long docId)
    {
        var range = new (string, object?)[] { ("$a", docId * PageSpan), ("$b", (docId + 1) * PageSpan) };
        var old = new List<(long Key, string Text)>();
        using (var q = Cmd("SELECT id, text FROM pages WHERE id >= $a AND id < $b", range))
        using (var r = q.ExecuteReader())
            while (r.Read()) old.Add((r.GetInt64(0), r.GetString(1)));
        if (old.Count == 0) return;

        // İçeriksiz FTS tablosundan silmek için dizine girmiş metnin aynısı verilmelidir.
        using (var del = Cmd("INSERT INTO fts(fts, rowid, body) VALUES('delete', $id, $b)", ("$id", 0L), ("$b", "")))
        {
            foreach (var (key, text) in old)
            {
                del.Parameters[0].Value = key;
                del.Parameters[1].Value = TextFold.ForIndex(TextFold.Fold(text));
                del.ExecuteNonQuery();
            }
        }
        Exec("DELETE FROM pages WHERE id >= $a AND id < $b", range);
    }

    /// <summary>Arama dizinini saklanan sayfa metinlerinden baştan kurar.</summary>
    private void RebuildFts()
    {
        Batch(() =>
        {
            Exec("DROP TABLE IF EXISTS fts");
            Exec(FtsSchema);
            var rows = new List<(long Key, string Text)>();
            using (var q = Cmd("SELECT id, text FROM pages"))
            using (var r = q.ExecuteReader())
                while (r.Read()) rows.Add((r.GetInt64(0), r.GetString(1)));
            using var ins = Cmd("INSERT INTO fts(rowid, body) VALUES($id, $b)", ("$id", 0L), ("$b", ""));
            foreach (var (key, text) in rows)
            {
                ins.Parameters[0].Value = key;
                ins.Parameters[1].Value = TextFold.ForIndex(TextFold.Fold(text));
                ins.ExecuteNonQuery();
            }
        });
    }

    /// <summary>Program beklenmedik biçimde kapanırken okunmakta olan belgeleri hatalı sayar; kaç tane olduğunu döndürür.</summary>
    public int RecoverInterrupted()
    {
        lock (_gate)
        {
            using var cmd = Cmd("UPDATE docs SET status=3, error=$e WHERE status=4",
                ("$e", "Okunurken program kapandı; yeniden denenmedi"));
            return cmd.ExecuteNonQuery();
        }
    }

    // ---------------------------------------------------------------- arama

    /// <summary>FTS5 sorgusuyla eşleşen sayfaları belgelere göre toplar.</summary>
    public Dictionary<long, DocHit> Search(string fts, int maxRows = 400_000)
    {
        var hits = new Dictionary<long, DocHit>();
        if (fts.Length == 0) return hits;
        lock (_gate)
        {
            try
            {
                using var cmd = Cmd("SELECT rowid, bm25(fts) FROM fts WHERE fts MATCH $q LIMIT $n", ("$q", fts), ("$n", maxRows));
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    long key = r.GetInt64(0);
                    long id = key / PageSpan;
                    if (!hits.TryGetValue(id, out var hit)) hits[id] = hit = new DocHit();
                    hit.PageCount++;
                    hit.Score -= r.GetDouble(1);   // bm25 küçüldükçe iyi; ters çevirip topluyoruz
                    if (hit.Pages.Count < 500) hit.Pages.Add((int)(key % PageSpan));
                }
            }
            catch (SqliteException)
            {
                return hits;   // sorgu FTS'e göre geçersizse sonuç yok sayılır
            }
        }
        foreach (var h in hits.Values) h.Pages.Sort();
        return hits;
    }

    /// <summary>Belgenin istenen sayfalarının metni; <paramref name="pages"/> null ise baştan <paramref name="limit"/> sayfa.</summary>
    public Dictionary<int, string> GetPages(long docId, IReadOnlyCollection<int>? pages = null, int limit = 3)
    {
        var result = new Dictionary<int, string>();
        lock (_gate)
        {
            if (pages == null)
            {
                using var cmd = Cmd("SELECT id, text FROM pages WHERE id >= $a AND id < $b ORDER BY id LIMIT $n",
                    ("$a", docId * PageSpan), ("$b", (docId + 1) * PageSpan), ("$n", limit));
                using var r = cmd.ExecuteReader();
                while (r.Read()) result[(int)(r.GetInt64(0) % PageSpan)] = r.GetString(1);
            }
            else
            {
                using var cmd = Cmd("SELECT text FROM pages WHERE id=$id", ("$id", 0L));
                foreach (int page in pages)
                {
                    cmd.Parameters[0].Value = docId * PageSpan + page;
                    if (cmd.ExecuteScalar() is string text) result[page] = text;
                }
            }
        }
        return result;
    }

    /// <summary>Benzerlik hesabı için kapsamdaki belgelerin kelime sayımları.</summary>
    public Dictionary<long, byte[]> LoadTerms()
    {
        var map = new Dictionary<long, byte[]>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id, terms FROM docs WHERE in_scope=1 AND terms IS NOT NULL");
            using var r = cmd.ExecuteReader();
            while (r.Read()) map[r.GetInt64(0)] = r.GetFieldValue<byte[]>(1);
        }
        return map;
    }

    // ---------------------------------------------------------------- gruplar

    public List<DocGroup> LoadGroups()
    {
        var map = new Dictionary<long, DocGroup>();
        lock (_gate)
        {
            using (var cmd = Cmd("SELECT id, name FROM groups"))
            using (var r = cmd.ExecuteReader())
                while (r.Read()) map[r.GetInt64(0)] = new DocGroup { Id = r.GetInt64(0), Name = r.GetString(1) };
            using (var cmd = Cmd("SELECT group_id, doc_id FROM group_docs"))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                    if (map.TryGetValue(r.GetInt64(0), out var g)) g.DocIds.Add(r.GetInt64(1));
        }
        return map.Values.ToList();
    }

    public long CreateGroup(string name)
    {
        lock (_gate)
        {
            Exec("INSERT INTO groups(name) VALUES($n)", ("$n", name));
            using var cmd = Cmd("SELECT last_insert_rowid()");
            return (long)cmd.ExecuteScalar()!;
        }
    }

    public void RenameGroup(long id, string name) =>
        Exec("UPDATE groups SET name=$n WHERE id=$id", ("$n", name), ("$id", id));

    public void DeleteGroup(long id)
    {
        Batch(() =>
        {
            Exec("DELETE FROM group_docs WHERE group_id=$id", ("$id", id));
            Exec("DELETE FROM groups WHERE id=$id", ("$id", id));
        });
    }

    public void AddToGroup(long groupId, IEnumerable<long> docIds)
    {
        Batch(() =>
        {
            foreach (long d in docIds)
                Exec("INSERT OR IGNORE INTO group_docs(group_id, doc_id) VALUES($g, $d)", ("$g", groupId), ("$d", d));
        });
    }

    public void RemoveFromGroup(long groupId, IEnumerable<long> docIds)
    {
        Batch(() =>
        {
            foreach (long d in docIds)
                Exec("DELETE FROM group_docs WHERE group_id=$g AND doc_id=$d", ("$g", groupId), ("$d", d));
        });
    }
}
