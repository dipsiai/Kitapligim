using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace Ortak.Arayuz;

/// <summary>İki programın ortak künyesi: yapımcı, bağlantılar, logo.</summary>
public static class AppInfo
{
    public const string Studio = "Dipsi9 Studio";
    /// <summary>Programın kaynak kodunun durduğu depo; her program açılışta kendininkini yazar.</summary>
    public static string RepoUrl { get; set; } = "https://github.com/dipsiai";
    public const string SiteUrl = "https://dipsiai.github.io";

    private static Image? _logo, _logoSmall;

    public static string Version => Application.ProductVersion.Split('+')[0];

    /// <summary>Stüdyo logosu. Küçük olanı yalnızca harfleri içerir; 20 piksel gibi boyutlarda da okunur.</summary>
    public static Image Logo(bool small)
    {
        ref Image? slot = ref small ? ref _logoSmall : ref _logo;
        if (slot != null) return slot;
        using var stream = typeof(AppInfo).Assembly.GetManifestResourceStream(small ? "Ortak.d9-kucuk.png" : "Ortak.d9.png")
            ?? throw new InvalidOperationException("Logo kaynağı bulunamadı.");
        using var loaded = Image.FromStream(stream);
        slot = new Bitmap(loaded);   // akıştan bağımsız kopya
        return slot;
    }

    public static void DrawLogo(Graphics g, Rectangle bounds, float radius, bool small)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using (var path = Theme.Rounded(bounds, radius))
        {
            g.SetClip(path, CombineMode.Intersect);
            g.DrawImage(Logo(small), bounds);
        }
        g.Restore(state);
    }

    /// <summary>Bağlantıyı varsayılan tarayıcıda, klasörü Dosya Gezgini'nde açar.</summary>
    public static void OpenExternal(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            // Açılamazsa yapılacak bir şey yok; bağlantı pencerede yazılı.
        }
    }

    /// <summary>Klasördeki dosyaların toplam boyutu (alt klasörler dahil).</summary>
    public static long FolderSize(string dir)
    {
        try
        {
            return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }
}

/// <summary>Logoyu yuvarlak köşeli çizen küçük denetim.</summary>
public sealed class LogoBox : Control
{
    public LogoBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Size = new Size(72, 72);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Theme.BackOf(Parent));
        AppInfo.DrawLogo(e.Graphics, new Rectangle(0, 0, Width - 1, Height - 1), Width * 0.2f, small: false);
    }
}

/// <summary>Hakkında penceresi: programın adı, sürümü, yapımcısı, sitesi, kaynak kodu ve verilerin yeri.</summary>
public sealed class AboutDialog : Form
{
    private int _rowTop = 148;

    /// <param name="libraries">Kullanılan kütüphaneler; yoksa boş.</param>
    public AboutDialog(string appName, string description, string dataDir, string libraries = "")
    {
        SuspendLayout();
        int rows = libraries.Length > 0 ? 6 : 5;
        Ui.StyleDialog(this, appName + " hakkında", new Size(480, 148 + rows * 28 + 46 + 56));

        Controls.Add(new LogoBox { Location = new Point(24, 24) });
        Controls.Add(new Label
        {
            Text = appName, Font = Theme.Semibold(14f), AutoSize = true, Location = new Point(110, 24), UseMnemonic = false,
        });
        Controls.Add(new Label
        {
            Text = "Sürüm " + AppInfo.Version, AutoSize = true, Location = new Point(113, 54), ForeColor = Theme.Muted,
        });
        Controls.Add(new Label
        {
            Text = description, Location = new Point(113, 76), Size = new Size(343, 50), ForeColor = Theme.Text, UseMnemonic = false,
        });
        Controls.Add(new Panel { Location = new Point(24, 134), Size = new Size(432, 1), BackColor = Theme.Border });

        AddRow("Yapımcı", AppInfo.Studio, null);
        AddRow("Web sitesi", AppInfo.SiteUrl.Replace("https://", ""), AppInfo.SiteUrl);
        AddRow("Kaynak kod", AppInfo.RepoUrl.Replace("https://", ""), AppInfo.RepoUrl);
        AddRow("Lisans", "MIT  ·  açık kaynak, ücretsiz", null);
        if (libraries.Length > 0) AddRow("Kütüphaneler", libraries, null);
        AddRow("Veriler", dataDir, dataDir);

        Controls.Add(new Label
        {
            Text = $"© 2026 {AppInfo.Studio}  ·  Bu program hiçbir veriyi internete göndermez.",
            AutoSize = true, Location = new Point(24, _rowTop + 10), ForeColor = Theme.Faint,
        });

        var close = Ui.DialogButton("Kapat", ButtonKind.Primary, DialogResult.OK);
        Controls.Add(Ui.ButtonBar(close));
        AcceptButton = close;
        CancelButton = close;
        ResumeLayout(false);
        PerformLayout();
    }

    private void AddRow(string name, string value, string? target)
    {
        Controls.Add(new Label { Text = name, AutoSize = true, Location = new Point(24, _rowTop), ForeColor = Theme.Muted });
        if (target == null)
        {
            Controls.Add(new Label
            {
                Text = value, Location = new Point(124, _rowTop), Size = new Size(332, 20), AutoEllipsis = true, UseMnemonic = false,
            });
        }
        else
        {
            var link = new LinkLabel
            {
                Text = value, Location = new Point(124, _rowTop), Size = new Size(332, 20), AutoEllipsis = true, UseMnemonic = false,
                LinkColor = Theme.Accent, ActiveLinkColor = Theme.AccentPressed, VisitedLinkColor = Theme.Accent,
                LinkBehavior = LinkBehavior.HoverUnderline,
            };
            link.LinkClicked += (_, _) => AppInfo.OpenExternal(target);
            Controls.Add(link);
        }
        _rowTop += 28;
    }

    public static void ShowFor(IWin32Window owner, string appName, string description, string dataDir, string libraries = "")
    {
        using var dlg = new AboutDialog(appName, description, dataDir, libraries);
        dlg.ShowDialog(owner);
    }
}

/// <summary>
/// İlk açılış uyarısı: programın bilgisayarda nereye veri yazdığını ve kullanılmayacaksa silinmesi gerektiğini söyler.
/// </summary>
public sealed class FirstRunDialog : Form
{
    public FirstRunDialog(string appName, string intro, string dataDir, string note)
    {
        SuspendLayout();
        Ui.StyleDialog(this, appName, new Size(520, 326));

        var badge = new IconBadge { Location = new Point(24, 22), Size = new Size(44, 44) };
        badge.Set(Theme.Glyph.Info, Theme.AccentSoft, Theme.Accent);
        Controls.Add(badge);
        Controls.Add(new Label { Text = "Başlamadan önce", Font = Theme.Semibold(12.5f), AutoSize = true, Location = new Point(80, 21) });
        Controls.Add(new Label { Text = "Bu program bilgisayarınızda veri saklar", AutoSize = true, Location = new Point(82, 47), ForeColor = Theme.Muted });

        Controls.Add(new Label { Text = intro, Location = new Point(24, 86), Size = new Size(472, 54), UseMnemonic = false });

        var box = new RoundedPanel(8) { Location = new Point(24, 144), Size = new Size(472, 36) };
        box.SetColors(Theme.Canvas, Theme.Border);
        var path = new LinkLabel
        {
            Text = dataDir, Location = new Point(12, 9), Size = new Size(448, 20), AutoEllipsis = true, UseMnemonic = false,
            BackColor = Theme.Canvas, LinkColor = Theme.AccentText, ActiveLinkColor = Theme.AccentPressed, VisitedLinkColor = Theme.AccentText,
            LinkBehavior = LinkBehavior.HoverUnderline,
        };
        path.LinkClicked += (_, _) => AppInfo.OpenExternal(dataDir);
        box.Controls.Add(path);
        Controls.Add(box);

        Controls.Add(new Label { Text = note, Location = new Point(24, 192), Size = new Size(472, 70), UseMnemonic = false });

        var ok = Ui.DialogButton("Anladım", ButtonKind.Primary, DialogResult.OK);
        Controls.Add(Ui.ButtonBar(ok));
        AcceptButton = ok;
        CancelButton = ok;
        ResumeLayout(false);
        PerformLayout();
    }
}

/// <summary>
/// "Program verileri" bölümü: verilerin durduğu klasör, kapladığı yer, Temizle ve Klasörü aç düğmeleri.
/// </summary>
public sealed class DataPanel : Panel
{
    private readonly string _dataDir;
    private readonly Label _size = new() { TextAlign = ContentAlignment.TopRight, Font = Theme.Semibold(9f), UseMnemonic = false };

    /// <summary>Temizle'ye basıldı. Onayı alıp silen taraf burasıdır; silindiyse true döner.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<bool>? ClearRequested { get; set; }

    /// <param name="what">Saklanan şeyin adı, ör. "Arama dizini ve gruplar".</param>
    public DataPanel(string what, string dataDir)
    {
        _dataDir = dataDir;
        Size = new Size(440, 166);
        BackColor = Theme.Surface;

        var caption = Theme.Caption("PROGRAM VERİLERİ");
        caption.Location = new Point(0, 0);
        Controls.Add(caption);

        var box = new RoundedPanel(8) { Location = new Point(0, 24), Size = new Size(440, 100), Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right };
        box.SetColors(Theme.Canvas, Theme.Border);
        var title = new Label { Text = what, AutoSize = true, Location = new Point(13, 12), Font = Theme.Semibold(9f), BackColor = Theme.Canvas, UseMnemonic = false };
        _size.SetBounds(440 - 14 - 130, 12, 130, 18);
        _size.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _size.BackColor = Theme.Canvas;
        var path = new Label
        {
            Text = dataDir, Location = new Point(13, 33), Size = new Size(414, 18), AutoEllipsis = true, ForeColor = Theme.Muted,
            BackColor = Theme.Canvas, UseMnemonic = false, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right,
        };
        var clear = new FlatButton { Text = "Temizle", Glyph = Theme.Glyph.Delete, Kind = ButtonKind.Secondary, Location = new Point(13, 59), Size = new Size(104, 30) };
        var open = new FlatButton { Text = "Klasörü aç", Glyph = Theme.Glyph.FolderOpen, Kind = ButtonKind.Subtle, Location = new Point(125, 59), Size = new Size(118, 30) };
        clear.Click += (_, _) =>
        {
            if (ClearRequested?.Invoke() == true) RefreshSize();
        };
        open.Click += (_, _) => AppInfo.OpenExternal(_dataDir);
        box.Controls.Add(title);
        box.Controls.Add(_size);
        box.Controls.Add(path);
        box.Controls.Add(clear);
        box.Controls.Add(open);
        Controls.Add(box);

        Controls.Add(new Label
        {
            Text = "Temizlemek dosyalarınıza dokunmaz. Programı tamamen kaldırmak için bu klasörü ve .exe dosyasını silmeniz yeterlidir.",
            Location = new Point(0, 132), Size = new Size(440, 34), ForeColor = Theme.Muted, UseMnemonic = false,
            Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right,
        });
        RefreshSize();
    }

    public void RefreshSize() => _size.Text = Bicim.Boyut(AppInfo.FolderSize(_dataDir));

    /// <summary>Bölümü kendi küçük penceresinde gösterir (ayarlar penceresi olmayan program için).</summary>
    public static Form CreateDialog(DataPanel panel)
    {
        var dlg = new Form();
        dlg.SuspendLayout();
        Ui.StyleDialog(dlg, "Program verileri", new Size(480, 262));
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 18, 20, 0), BackColor = Theme.Surface };
        panel.Dock = DockStyle.Fill;
        body.Controls.Add(panel);
        var close = Ui.DialogButton("Kapat", ButtonKind.Primary, DialogResult.OK);
        dlg.Controls.Add(body);
        dlg.Controls.Add(Ui.ButtonBar(close));
        dlg.AcceptButton = close;
        dlg.CancelButton = close;
        dlg.ResumeLayout(false);
        dlg.PerformLayout();
        return dlg;
    }
}
