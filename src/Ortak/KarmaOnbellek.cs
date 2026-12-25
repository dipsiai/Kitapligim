using System.Text;

namespace Ortak;

/// <summary>
/// Daha önce hesaplanan dosya özetlerini saklar. Dosyanın boyutu ve değişiklik tarihi aynıysa
/// özet yeniden hesaplanmaz; program ikinci açılışta bu sayede çok daha çabuk biter.
/// </summary>
public sealed class HashCache
{
    private const int Magic = 0x3148424B;   // "KBH1"

    private sealed class Entry
    {
        public long Size, MTime;
        public Hash128 Quick, Full;
        public byte State;
        public bool Touched;
    }

    private readonly Dictionary<string, Entry> _map = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private readonly string _file;
    /// <summary>Son kayıttan beri önbelleğe soruldu ya da yazıldı mı (yani arada bir tarama oldu mu).</summary>
    private bool _used;

    public HashCache(string file)
    {
        _file = file;
        Load();
    }

    public int Count
    {
        get { lock (_gate) return _map.Count; }
    }

    /// <summary>Bütün kayıtları ve diskteki dosyayı siler; sonraki tarama özetleri baştan hesaplar.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _map.Clear();
            _used = false;
            File.Delete(_file);
            File.Delete(_file + ".tmp");
        }
    }

    /// <summary>Özet önbellekte varsa dosyaya yazar. <paramref name="needFull"/> ise tam özet aranır.</summary>
    public bool TryGet(FileItem f, bool needFull)
    {
        lock (_gate)
        {
            _used = true;
            if (!_map.TryGetValue(f.FullPath, out var e)) return false;
            if (e.Size != f.Size || e.MTime != f.MTimeTicks) return false;
            e.Touched = true;
            if (e.State < (needFull ? 2 : 1)) return false;
            f.Quick = e.Quick;
            f.Full = e.Full;
            f.HashState = e.State;
            return true;
        }
    }

    public void Put(FileItem f)
    {
        if (f.Failed || f.HashState == 0) return;
        lock (_gate)
        {
            _used = true;
            _map[f.FullPath] = new Entry
            {
                Size = f.Size, MTime = f.MTimeTicks, Quick = f.Quick, Full = f.Full, State = f.HashState, Touched = true,
            };
        }
    }

    /// <summary>
    /// Önbelleği diske yazar. <paramref name="scannedRoots"/> verilirse, o köklerin altında olup bu taramada
    /// hiç sorulmayan kayıtlar (silinmiş ya da artık eşi kalmamış dosyalar) atılır. Arada tarama yapılmadan
    /// ikinci kez çağrılırsa hiçbir şey atılmaz: yoksa "sorulmadı" işaretleri sıfırlandığı için her şey silinirdi.
    /// </summary>
    public void Save(IReadOnlyCollection<string>? scannedRoots)
    {
        lock (_gate)
        {
            if (scannedRoots != null && _used)
            {
                var prefixes = scannedRoots.Select(r => r.EndsWith('\\') ? r : r + "\\").ToArray();
                var stale = _map.Where(kv => !kv.Value.Touched && prefixes.Any(p => kv.Key.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                    .Select(kv => kv.Key).ToList();
                foreach (var k in stale) _map.Remove(k);
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                string tmp = _file + ".tmp";
                using (var w = new BinaryWriter(File.Create(tmp), Encoding.UTF8))
                {
                    w.Write(Magic);
                    w.Write(_map.Count);
                    foreach (var (path, e) in _map)
                    {
                        w.Write(path);
                        w.Write(e.Size);
                        w.Write(e.MTime);
                        w.Write(e.State);
                        w.Write(e.Quick.A); w.Write(e.Quick.B);
                        w.Write(e.Full.A); w.Write(e.Full.B);
                    }
                }
                File.Move(tmp, _file, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Önbellek yazılamazsa yalnızca bir sonraki tarama yavaş olur.
            }
            foreach (var e in _map.Values) e.Touched = false;
            _used = false;
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_file)) return;
            using var r = new BinaryReader(File.OpenRead(_file), Encoding.UTF8);
            if (r.ReadInt32() != Magic) return;
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                string path = r.ReadString();
                var e = new Entry { Size = r.ReadInt64(), MTime = r.ReadInt64(), State = r.ReadByte() };
                e.Quick = new Hash128(r.ReadUInt64(), r.ReadUInt64());
                e.Full = new Hash128(r.ReadUInt64(), r.ReadUInt64());
                _map[path] = e;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EndOfStreamException or FormatException)
        {
            _map.Clear();   // bozuk önbellek: baştan hesaplanır
        }
    }
}
