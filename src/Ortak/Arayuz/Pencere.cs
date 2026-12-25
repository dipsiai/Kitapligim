using System.Drawing.Imaging;

namespace Ortak.Arayuz;

/// <summary>İki programın pencerelerinde ortak kullanılan küçük yardımcılar.</summary>
public static class Ui
{
    public static readonly Color Accent = Theme.Accent;

    /// <summary>Uygulama başlangıcı: yüksek DPI, görsel stiller, beklenmeyen hata penceresi.</summary>
    public static void Init(string appName)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        ToolStripManager.Renderer = new FlatRenderer();   // bütün menüler ve araç çubukları aynı sade çizimi kullanır
        Application.ThreadException += (_, e) =>
        {
            if (!Environment.UserInteractive)
            {
                // Ekransız deneme oturumu: pencere gösterilemez; hatayı dosyaya yazıp çık.
                try { File.WriteAllText(Path.Combine(Path.GetTempPath(), appName + "-hata.txt"), e.Exception.ToString()); }
                catch (IOException) { }
                Environment.Exit(1);
            }
            MessageBox.Show("Beklenmeyen bir hata oluştu:\n\n" + e.Exception.Message, appName,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
    }

    public static Font BaseFont() => new("Segoe UI", 9f);

    /// <summary>
    /// Menüler ve araç çubukları sistemin menü yazı tipini değil pencereninkini kullansın; menü satırları da
    /// (alt menüler dahil) biraz daha ferah olsun.
    /// </summary>
    public static void UseFont(Font font, params ToolStrip[] strips)
    {
        foreach (var strip in strips)
        {
            strip.Font = font;
            strip.ItemAdded -= OnMenuItemAdded;
            strip.ItemAdded += OnMenuItemAdded;
            foreach (ToolStripItem item in strip.Items) Roomy(item);
        }
    }

    private static void OnMenuItemAdded(object? sender, ToolStripItemEventArgs e) => Roomy(e.Item);

    private static void Roomy(ToolStripItem? item)
    {
        if (item is ToolStripMenuItem menuItem) menuItem.Padding = new Padding(0, 3, 0, 3);
        if (item is not ToolStripDropDownItem parent) return;
        // Alt menüye sonradan eklenenler de aynı ayarı alsın.
        parent.DropDown.ItemAdded -= OnMenuItemAdded;
        parent.DropDown.ItemAdded += OnMenuItemAdded;
        foreach (ToolStripItem child in parent.DropDownItems) Roomy(child);
    }

    /// <summary>Pencerenin başlık çubuğunda ve görev çubuğunda programın kendi simgesi görünsün.</summary>
    public static void UseAppIcon(Form form)
    {
        try
        {
            var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (icon != null) form.Icon = icon;
        }
        catch (Exception e) when (e is IOException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            // Simge alınamazsa varsayılan simgeyle devam edilir.
        }
    }

    public static void Info(IWin32Window owner, string text, string title) =>
        MessageBox.Show(owner, text, title, MessageBoxButtons.OK, MessageBoxIcon.Information);

    public static void Warn(IWin32Window owner, string text, string title) =>
        MessageBox.Show(owner, text, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    public static bool Confirm(IWin32Window owner, string text, string title) =>
        MessageBox.Show(owner, text, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    /// <summary>İletişim kutularının ortak görünümü: sabit boyut, beyaz zemin, programın yazı tipi.</summary>
    public static void StyleDialog(Form dialog, string title, Size clientSize, bool sizable = false)
    {
        dialog.Text = title;
        dialog.StartPosition = FormStartPosition.CenterParent;
        dialog.FormBorderStyle = sizable ? FormBorderStyle.Sizable : FormBorderStyle.FixedDialog;
        dialog.MinimizeBox = false;
        dialog.MaximizeBox = false;
        dialog.ShowInTaskbar = false;
        dialog.ShowIcon = false;
        dialog.Font = BaseFont();
        dialog.BackColor = Theme.Surface;
        dialog.ForeColor = Theme.Text;
        dialog.AutoScaleMode = AutoScaleMode.Dpi;
        dialog.AutoScaleDimensions = new SizeF(96f, 96f);
        dialog.ClientSize = clientSize;
    }

    /// <summary>
    /// İletişim kutusunun altındaki düğme şeridi: gri zemin, üstünde ince çizgi, düğmeler sağa yaslı.
    /// Düğmeler verildikleri sırayla soldan sağa dizilir (asıl düğme en sonda, yani en sağda).
    /// </summary>
    public static Panel ButtonBar(params Control[] buttons)
    {
        var bar = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Theme.Canvas };
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
            Padding = new Padding(12, 12, 12, 0), BackColor = Theme.Canvas,
        };
        for (int i = buttons.Length - 1; i >= 0; i--)
        {
            buttons[i].Margin = new Padding(8, 0, 0, 0);
            flow.Controls.Add(buttons[i]);
        }
        bar.Controls.Add(flow);
        bar.Controls.Add(new Hairline(DockStyle.Top));
        return bar;
    }

    public static FlatButton DialogButton(string text, ButtonKind kind, DialogResult result = DialogResult.None, int width = 96) =>
        new() { Text = text, Kind = kind, DialogResult = result, Size = new Size(width, 32) };

    /// <summary>Tek satırlık yazı sorar; vazgeçilirse null döner.</summary>
    public static string? Prompt(IWin32Window owner, string title, string label, string initial = "")
    {
        using var dlg = CreatePrompt(title, label, initial, out var box);
        if (dlg.ShowDialog(owner) != DialogResult.OK) return null;
        string value = box.Text.Trim();
        return value.Length == 0 ? null : value;
    }

    /// <summary>Prompt'un penceresini kurar (ayrı durması, ekransız denemede görüntüsünün alınabilmesi için).</summary>
    public static Form CreatePrompt(string title, string label, string initial, out TextField box)
    {
        var dlg = new Form { Padding = Padding.Empty };
        StyleDialog(dlg, title, new Size(440, 152));
        var lbl = new Label { Text = label, AutoSize = true, Location = new Point(20, 20), ForeColor = Theme.Text, UseMnemonic = false };
        var field = new TextField { Text = initial, Location = new Point(20, 46), Size = new Size(400, 32) };
        var ok = DialogButton("Tamam", ButtonKind.Primary, DialogResult.OK);
        var cancel = DialogButton("Vazgeç", ButtonKind.Secondary, DialogResult.Cancel);
        dlg.Controls.Add(lbl);
        dlg.Controls.Add(field);
        dlg.Controls.Add(ButtonBar(cancel, ok));
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;
        dlg.Shown += (_, _) =>
        {
            field.Focus();
            field.SelectAll();
        };
        box = field;
        return dlg;
    }

    /// <summary>
    /// Görüntü alma kipinde pencere ekrandan büyük olabilsin: Windows normalde pencereyi ekran boyutuna kırpar,
    /// uzak oturumdaki sanal ekran ise 1024x768'dir.
    /// </summary>
    public static void AllowOversize(Form form) => form.MaximumSize = new Size(4000, 3000);

    /// <summary>Pencerenin (ya da açık bir menünün) görüntüsünü PNG olarak kaydeder (ekran olmadan arayüzü denetlemek için).</summary>
    public static void SaveScreenshot(Control form, string pngPath)
    {
        using var bmp = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bmp, new Rectangle(Point.Empty, form.Size));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(pngPath))!);
        bmp.Save(pngPath, ImageFormat.Png);
    }

    /// <summary>Komut satırında "--ad değer" biçimindeki seçeneğin değerlerini döndürür.</summary>
    public static List<string> Args(string[] args, string name)
    {
        var values = new List<string>();
        for (int i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) values.Add(args[i + 1]);
        return values;
    }
}
