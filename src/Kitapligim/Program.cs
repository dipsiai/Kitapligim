using Ortak;
using Ortak.Arayuz;

namespace Kitapligim;

internal static class Program
{
    public const string AppName = "Kitaplığım";

    /// <summary>
    /// Normalde seçeneksiz açılır. Deneme seçenekleri:
    ///   --veri KLASÖR     ayar ve dizin başka klasörde tutulsun
    ///   --kok KLASÖR      yalnızca bu klasör taransın (birden çok kez verilebilir)
    ///   --turler LİSTE    okunacak türler, virgülle: pdf,word,excel,powerpoint,metin
    ///   --ara METİN       açılışta bu arama yapılsın
    ///   --gorunum AD      açılışta bu görünüm seçilsin: benzer | gruplar | tasi | ayarlar | menu | hakkinda | karsilama
    ///   --ekran DOSYA     ilk tarama bitince pencerenin görüntüsünü kaydet ve kapan
    /// </summary>
    [STAThread]
    private static void Main(string[] args)
    {
        Ui.Init(AppName);
        AppInfo.RepoUrl = "https://github.com/dipsiai/Kitapligim";
        string? dataOverride = Ui.Args(args, "--veri").FirstOrDefault();
        if (dataOverride == null) AdoptOldData();
        string dataDir = JsonStore.DataDir("Kitapligim", dataOverride);
        var options = new StartOptions
        {
            Roots = Ui.Args(args, "--kok"),
            Search = Ui.Args(args, "--ara").FirstOrDefault(),
            View = Ui.Args(args, "--gorunum").FirstOrDefault(),
            Screenshot = Ui.Args(args, "--ekran").FirstOrDefault(),
            Kinds = Ui.Args(args, "--turler").FirstOrDefault(),
        };
        using var form = new AnaForm(dataDir, options);
        Application.Run(form);
    }

    /// <summary>
    /// Programın eski adı "PDF Kitaplığı" idi. O adla oluşturulmuş veri klasörü varsa (ve yenisi yoksa)
    /// yeni adına taşınır; dizin baştan kurulmaz.
    /// </summary>
    private static void AdoptOldData()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string old = Path.Combine(local, "PdfKitapligi"), current = Path.Combine(local, "Kitapligim");
        try
        {
            if (Directory.Exists(old) && !Directory.Exists(current)) Directory.Move(old, current);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Taşınamazsa (eski program açık olabilir) yeni klasörle baştan başlanır; eski veriler yerinde durur.
        }
    }
}

internal sealed class StartOptions
{
    public List<string> Roots = new();
    public string? Search;
    public string? View;
    public string? Screenshot;
    public string? Kinds;
}
