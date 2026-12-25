namespace Ortak;

/// <summary>
/// Tarama sırasında hangi klasöre girileceğine ve hangi dosyanın sayılacağına karar verir.
/// "Sistem klasörlerini atla" seçeneğinin bütün kuralları buradadır.
/// </summary>
public sealed class ScanFilter
{
    // Disk kökünün hemen altındaki, kullanıcının dosya koymadığı Windows klasörleri.
    private static readonly HashSet<string> SystemRootNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Windows.old", "Program Files", "Program Files (x86)", "ProgramData",
        "$Recycle.Bin", "System Volume Information", "Recovery", "PerfLogs", "MSOCache",
        "Config.Msi", "$WinREAgent", "$SysReset", "$Windows.~BT", "$Windows.~WS", "$GetCurrent",
        "Documents and Settings", "OneDriveTemp",
    };

    // C:\Users altındaki, gerçek bir kullanıcıya ait olmayan profiller.
    private static readonly HashSet<string> SystemProfileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Default", "Default User", "All Users",
    };

    // Adı her yerde aynı olan araç önbellekleri: içleri kopya dosyayla doludur ama kullanıcının dosyası değildir.
    private static readonly HashSet<string> DevCacheNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".svn", ".hg", "node_modules", ".vs", ".idea", ".gradle", "__pycache__",
        ".venv", ".tox", ".mypy_cache", ".pytest_cache", ".nuget", ".cache", ".npm",
    };

    // Yalnızca bir Unity projesinin içindeyse (yanında Assets ve ProjectSettings varsa) önbellek sayılır.
    private static readonly HashSet<string> UnityCacheNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Library", "Temp", "Logs", "obj", "UserSettings", "MemoryCaptures",
    };

    // Bulutta duran (OneDrive vb.) dosyalar: okumaya kalkınca indirilir, o yüzden dokunulmaz.
    private const FileAttributes CloudOnly =
        FileAttributes.Offline | (FileAttributes)0x00040000 | (FileAttributes)0x00400000;

    private readonly bool _skipSystem;
    private readonly bool _skipHidden;
    private readonly bool _skipDev;
    private readonly long _minSize;
    private readonly string[]? _extensions;
    private readonly HashSet<string> _roots;
    private readonly HashSet<string> _excluded;
    private readonly HashSet<string> _systemPaths = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="roots">Taranan köklerin tamamı. Biri diğerinin içindeyse içteki, dıştaki taranırken atlanır.</param>
    /// <param name="extensions">Noktalı uzantılar (".pdf"); null ise bütün dosyalar.</param>
    public ScanFilter(ScanSettings settings, IEnumerable<string> roots, long minSize = 1, IEnumerable<string>? extensions = null)
    {
        _skipSystem = settings.SkipSystemFolders;
        _skipHidden = settings.SkipHidden;
        _skipDev = settings.SkipDevCaches;
        _minSize = Math.Max(1, minSize);   // boş dosyalar hiçbir zaman sayılmaz
        _extensions = extensions?.ToArray();
        _roots = new HashSet<string>(roots.Select(Normalize), StringComparer.OrdinalIgnoreCase);
        _excluded = new HashSet<string>(settings.ExcludedPaths.Select(Normalize), StringComparer.OrdinalIgnoreCase);

        if (_skipSystem)
        {
            foreach (var f in new[]
                     {
                         Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles,
                         Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData,
                         Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
                     })
            {
                string p = Environment.GetFolderPath(f);
                if (p.Length > 0) _systemPaths.Add(Normalize(p));
            }
        }
    }

    /// <summary>Yolu karşılaştırmaya uygun hâle getirir: tam yol, sonda \ yok (disk kökü hariç).</summary>
    public static string Normalize(string path)
    {
        string full = Path.GetFullPath(path);
        string root = Path.GetPathRoot(full) ?? "";
        return full.Length > root.Length ? full.TrimEnd('\\', '/') : full;
    }

    public bool ShouldIncludeFile(ReadOnlySpan<char> name, long length, FileAttributes attrs)
    {
        if (length < _minSize) return false;
        if ((attrs & (CloudOnly | FileAttributes.ReparsePoint)) != 0) return false;
        if (_skipHidden && (attrs & FileAttributes.Hidden) != 0) return false;
        if (_skipSystem && (attrs & FileAttributes.System) != 0) return false;
        if (_extensions != null)
        {
            var ext = Path.GetExtension(name);
            foreach (var e in _extensions)
                if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        return true;
    }

    public bool ShouldEnterDirectory(ReadOnlySpan<char> parent, ReadOnlySpan<char> name, FileAttributes attrs)
    {
        // Bağlantı (junction/symlink) klasörlerine girilmez: aynı dosya iki kez sayılır, döngü oluşabilir.
        if ((attrs & FileAttributes.ReparsePoint) != 0) return false;
        if (_skipHidden && (attrs & FileAttributes.Hidden) != 0) return false;

        string nameStr = name.ToString();
        if (_skipSystem)
        {
            if ((attrs & FileAttributes.System) != 0 && (attrs & FileAttributes.Hidden) != 0) return false;
            if (IsDriveRoot(parent) && SystemRootNames.Contains(nameStr)) return false;
            if (IsUsersFolder(parent) && SystemProfileNames.Contains(nameStr)) return false;
            if (nameStr.Equals("AppData", StringComparison.OrdinalIgnoreCase) && IsUsersFolder(Path.GetDirectoryName(parent)))
                return false;
        }
        if (_skipDev)
        {
            if (DevCacheNames.Contains(nameStr)) return false;
            if (UnityCacheNames.Contains(nameStr) && IsUnityProject(parent)) return false;
        }

        string full = Path.Join(parent, name);
        if (_skipSystem && _systemPaths.Contains(full)) return false;
        if (_roots.Contains(full)) return false;       // kendi kökü olarak ayrıca taranıyor
        if (_excluded.Contains(full)) return false;
        return true;
    }

    /// <summary>Tam yolu verilen klasöre girilir mi? (denemeler ve arayüz için)</summary>
    public bool WouldEnter(string directory, FileAttributes attrs = FileAttributes.Directory)
    {
        string full = Normalize(directory);
        string? parent = Path.GetDirectoryName(full);
        if (parent == null) return true;   // disk kökü
        return ShouldEnterDirectory(parent, Path.GetFileName(full), attrs);
    }

    private static bool IsDriveRoot(ReadOnlySpan<char> path) =>
        path.Length > 0 && Path.GetPathRoot(path).Length == path.Length;

    /// <summary>"X:\Users" mı?</summary>
    private static bool IsUsersFolder(ReadOnlySpan<char> path) =>
        path.Length > 0
        && Path.GetFileName(path).Equals("Users", StringComparison.OrdinalIgnoreCase)
        && IsDriveRoot(Path.GetDirectoryName(path));

    private static bool IsUnityProject(ReadOnlySpan<char> dir)
    {
        string d = dir.ToString();
        return Directory.Exists(Path.Combine(d, "Assets")) && Directory.Exists(Path.Combine(d, "ProjectSettings"));
    }
}
