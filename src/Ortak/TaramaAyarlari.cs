using System.Text.Encodings.Web;
using System.Text.Json;

namespace Ortak;

/// <summary>Taranacak bir yer (disk ya da klasör) ve açık olup olmadığı.</summary>
public sealed class RootEntry
{
    public string Path { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

/// <summary>İki programın da kullandığı "nerede aranacak, neler atlanacak" ayarları.</summary>
public sealed class ScanSettings
{
    public List<RootEntry> Roots { get; set; } = new();
    public bool SkipSystemFolders { get; set; } = true;
    public bool SkipHidden { get; set; } = true;
    public bool SkipDevCaches { get; set; } = true;
    public List<string> ExcludedPaths { get; set; } = new();

    /// <summary>Listede olmayan sabit diskleri ekler (yeni takılan disk kendiliğinden taransın).</summary>
    public void EnsureDrives()
    {
        foreach (var d in DriveInfo.GetDrives())
        {
            bool ready;
            try { ready = d.DriveType == DriveType.Fixed && d.IsReady; }
            catch (IOException) { ready = false; }
            if (!ready) continue;
            string root = d.RootDirectory.FullName;
            if (!Roots.Any(r => string.Equals(r.Path, root, StringComparison.OrdinalIgnoreCase)))
                Roots.Add(new RootEntry { Path = root });
        }
    }

    public List<string> ActiveRoots() => Roots.Where(r => r.Enabled).Select(r => r.Path).ToList();
}

/// <summary>Ayar dosyalarını JSON olarak okur ve yazar.</summary>
public static class JsonStore
{
    private static readonly JsonSerializerOptions Opt = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Programın verilerini tuttuğu klasör. Denemelerde --veri ile başka yere alınır.</summary>
    public static string DataDir(string app, string? overrideDir = null)
    {
        string dir = overrideDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), app);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static T Load<T>(string path) where T : new()
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Opt) ?? new T();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // Bozuk ayar dosyası programı açılmaz hâle getirmesin: varsayılanlarla devam.
        }
        return new T();
    }

    public static void Save<T>(string path, T value)
    {
        try
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Opt));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Ayar kaydedilemezse bir sonraki açılışta eski ayarlar gelir; çalışmayı kesmeye değmez.
        }
    }
}
