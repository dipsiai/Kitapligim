using Ortak;
using Ortak.Arayuz;

namespace KopyaBulucu;

internal static class Program
{
    public const string AppName = "Kopya Bulucu";

    /// <summary>
    /// Normalde seçeneksiz açılır. Deneme seçenekleri:
    ///   --veri KLASÖR   ayar ve önbellek başka klasörde tutulsun
    ///   --kok KLASÖR    yalnızca bu klasör taransın (birden çok kez verilebilir)
    ///   --ekran DOSYA   ilk tarama bitince pencerenin görüntüsünü kaydet ve kapan
    ///   --gorunum AD    (--ekran ile) tarama yapmadan şu durumun görüntüsü: bos | tarama | temiz
    /// </summary>
    [STAThread]
    private static void Main(string[] args)
    {
        Ui.Init(AppName);
        string dataDir = JsonStore.DataDir("KopyaBulucu", Ui.Args(args, "--veri").FirstOrDefault());
        var form = new AnaForm(dataDir, Ui.Args(args, "--kok"), Ui.Args(args, "--ekran").FirstOrDefault(), Ui.Args(args, "--gorunum").FirstOrDefault());
        Application.Run(form);
    }
}
