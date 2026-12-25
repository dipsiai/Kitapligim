using System.Buffers.Binary;
using System.IO.Enumeration;

namespace Ortak;

/// <summary>Dosya içeriğinin 128 bitlik özeti (SHA-256'nın ilk yarısı).</summary>
public readonly record struct Hash128(ulong A, ulong B) : IComparable<Hash128>
{
    public static Hash128 FromBytes(ReadOnlySpan<byte> b) =>
        new(BinaryPrimitives.ReadUInt64LittleEndian(b), BinaryPrimitives.ReadUInt64LittleEndian(b[8..]));

    public int CompareTo(Hash128 other)
    {
        int c = A.CompareTo(other.A);
        return c != 0 ? c : B.CompareTo(other.B);
    }
}

/// <summary>Taramada bulunan tek bir dosya.</summary>
public sealed class FileItem
{
    public readonly string Dir;
    public readonly string Name;
    public readonly long Size;
    public readonly long MTimeTicks;

    /// <summary>0: özet yok, 1: yalnız hızlı özet (baş+son), 2: tam özet.</summary>
    public byte HashState;
    public Hash128 Quick;
    public Hash128 Full;
    public bool Failed;

    public FileItem(string dir, string name, long size, long mtimeTicks)
    {
        Dir = dir;
        Name = name;
        Size = size;
        MTimeTicks = mtimeTicks;
    }

    public string FullPath => Path.Join(Dir, Name);
    public DateTime ModifiedUtc => new(MTimeTicks, DateTimeKind.Utc);
}

/// <summary>Bir kökün altındaki dosyaları filtreye göre dolaşır. Erişilemeyen klasörler sessizce atlanır.</summary>
public static class FileWalker
{
    public static IEnumerable<FileItem> Walk(string root, ScanFilter filter, CancellationToken ct = default)
    {
        Enumerator? en = null;
        try
        {
            if (Directory.Exists(root)) en = new Enumerator(root, filter);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            en = null;   // kök okunamıyor (disk takılı değil, izin yok): bu kök boş sayılır
        }
        if (en == null) yield break;

        using (en)
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                bool ok;
                try
                {
                    ok = en.MoveNext();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    ok = false;   // tarama ortasında disk çıkarıldı: bu kök burada biter
                }
                if (!ok) yield break;
                yield return en.Current;
            }
        }
    }

    private sealed class Enumerator : FileSystemEnumerator<FileItem>
    {
        private readonly ScanFilter _filter;
        private string _lastDir = "";

        public Enumerator(string root, ScanFilter filter)
            : base(root, new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = true,
                AttributesToSkip = 0,          // gizli/sistem kararını filtre verir
                ReturnSpecialDirectories = false,
            })
        {
            _filter = filter;
        }

        protected override bool ShouldIncludeEntry(ref FileSystemEntry entry) =>
            !entry.IsDirectory && _filter.ShouldIncludeFile(entry.FileName, entry.Length, entry.Attributes);

        protected override bool ShouldRecurseIntoEntry(ref FileSystemEntry entry) =>
            _filter.ShouldEnterDirectory(entry.Directory, entry.FileName, entry.Attributes);

        protected override FileItem TransformEntry(ref FileSystemEntry entry)
        {
            // Aynı klasördeki dosyalar art arda gelir: klasör yolu için tek bir string paylaşılır.
            if (!entry.Directory.SequenceEqual(_lastDir.AsSpan())) _lastDir = entry.Directory.ToString();
            return new FileItem(_lastDir, entry.FileName.ToString(), entry.Length, entry.LastWriteTimeUtc.UtcTicks);
        }

        protected override bool ContinueOnError(int error) => true;
    }
}
