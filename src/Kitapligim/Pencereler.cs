using Ortak;
using Ortak.Arayuz;

using PdfCekirdek;

namespace Kitapligim;

/// <summary>"Şu belgeleri şuraya taşı" penceresi: hedef klasör ve isteğe bağlı yeni alt klasör.</summary>
internal sealed class MoveDialog : Form
{
    private readonly TextField _target = new(Theme.Glyph.Folder) { Dock = DockStyle.Fill, Height = 32 };
    private readonly FlatButton _browse = new() { Text = "Gözat…", Kind = ButtonKind.Secondary, Size = new Size(88, 32) };
    private readonly CheckBox _useSub = new() { Text = "İçinde şu adla yeni bir klasör aç:", AutoSize = true };
    private readonly TextField _sub = new(Theme.Glyph.Folder) { Dock = DockStyle.Fill, Height = 32 };
    private readonly Label _preview = new() { AutoSize = false, AutoEllipsis = true, Dock = DockStyle.Fill, ForeColor = Theme.Muted, UseMnemonic = false };
    private readonly FlatButton _ok = Ui.DialogButton("Taşı", ButtonKind.Primary);
    private readonly FlatButton _cancel = Ui.DialogButton("Vazgeç", ButtonKind.Secondary, DialogResult.Cancel);

    /// <summary>Dosyaların taşınacağı klasörün tam yolu (Tamam'a basıldıysa).</summary>
    public string ResultPath { get; private set; } = "";

    /// <summary>Alt klasör dışındaki, kullanıcının seçtiği üst klasör (bir dahaki sefere hatırlamak için).</summary>
    public string BaseFolder => _target.Text.Trim();

    public MoveDialog(int fileCount, string initialFolder, string? suggestedSubfolder)
    {
        SuspendLayout();
        Ui.StyleDialog(this, $"{Bicim.Sayi(fileCount)} belgeyi taşı", new Size(580, 262));

        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 6, BackColor = Theme.Surface };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var label = new Label { Text = "Hedef klasör (yoksa oluşturulur)", AutoSize = true, Margin = new Padding(0, 0, 0, 6), UseMnemonic = false };
        _target.Margin = new Padding(0, 0, 8, 14);
        _browse.Margin = new Padding(0, 0, 0, 14);
        _useSub.Margin = new Padding(1, 0, 0, 6);
        _sub.Margin = new Padding(0, 0, 8, 12);
        _preview.Margin = new Padding(0, 2, 0, 0);

        table.Controls.Add(label, 0, 0);
        table.SetColumnSpan(label, 2);
        table.Controls.Add(_target, 0, 1);
        table.Controls.Add(_browse, 1, 1);
        table.Controls.Add(_useSub, 0, 2);
        table.SetColumnSpan(_useSub, 2);
        table.Controls.Add(_sub, 0, 3);
        table.Controls.Add(_preview, 0, 4);
        table.SetColumnSpan(_preview, 2);
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 18, 20, 6), BackColor = Theme.Surface };
        body.Controls.Add(table);
        Controls.Add(body);
        Controls.Add(Ui.ButtonBar(_cancel, _ok));

        _target.Text = initialFolder;
        _sub.Text = suggestedSubfolder ?? "";
        _useSub.Checked = !string.IsNullOrWhiteSpace(suggestedSubfolder);
        _sub.Enabled = _useSub.Checked;
        AcceptButton = _ok;
        CancelButton = _cancel;

        _browse.Click += (_, _) => Browse();
        _useSub.CheckedChanged += (_, _) =>
        {
            _sub.Enabled = _useSub.Checked;
            UpdatePreview();
        };
        _target.TextChanged += (_, _) => UpdatePreview();
        _sub.TextChanged += (_, _) => UpdatePreview();
        _ok.Click += (_, _) => Accept();
        UpdatePreview();

        ResumeLayout(false);
        PerformLayout();
    }

    private void Browse()
    {
        using var dlg = new FolderBrowserDialog { Description = "Belgelerin taşınacağı klasör", UseDescriptionForTitle = true, ShowNewFolderButton = true };
        if (Directory.Exists(_target.Text.Trim())) dlg.SelectedPath = _target.Text.Trim();
        if (dlg.ShowDialog(this) == DialogResult.OK) _target.Text = dlg.SelectedPath;
    }

    /// <summary>Girilenlerden hedef yolu kurar; geçersizse null döner ve nedenini verir.</summary>
    private string? Compose(out string problem)
    {
        problem = "";
        string folder = _target.Text.Trim().Trim('"');
        if (folder.Length == 0)
        {
            problem = "Bir hedef klasör yazın ya da Gözat ile seçin.";
            return null;
        }
        if (!Path.IsPathFullyQualified(folder))
        {
            problem = "Klasör yolu disk harfiyle başlamalı (ör. D:\\pdf).";
            return null;
        }
        if (_useSub.Checked)
        {
            string sub = _sub.Text.Trim();
            if (sub.Length == 0)
            {
                problem = "Yeni klasörün adını yazın ya da kutunun işaretini kaldırın.";
                return null;
            }
            if (sub.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                problem = "Klasör adında şu karakterler olamaz: \\ / : * ? \" < > |";
                return null;
            }
            folder = Path.Combine(folder, sub);
        }
        try
        {
            return Path.GetFullPath(folder);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            problem = "Klasör yolu geçerli değil.";
            return null;
        }
    }

    private void UpdatePreview()
    {
        string? path = Compose(out string problem);
        _preview.Text = path != null ? "Dosyalar şuraya taşınacak:  " + path : problem;
        _ok.Enabled = path != null;
    }

    private void Accept()
    {
        string? path = Compose(out _);
        if (path == null) return;
        ResultPath = path;
        DialogResult = DialogResult.OK;
    }
}

/// <summary>Tarama ayarları penceresi: nerede aranacak, neler atlanacak.</summary>
internal sealed class SettingsDialog : Form
{
    private readonly ScopePanel _scope = new() { Dock = DockStyle.Fill };
    private readonly List<CheckBox> _kinds = new();
    private readonly CheckBox _autoScan = new() { Text = "Program açılınca yeni ve değişen belgeleri kendiliğinden tara", AutoSize = true, Dock = DockStyle.Bottom };

    /// <param name="clearIndex">Program verileri bölümündeki Temizle: onayı alıp dizini siler, silindiyse true döner.</param>
    public SettingsDialog(AppSettings settings, string dataDir, Func<IWin32Window, bool> clearIndex)
    {
        SuspendLayout();
        Ui.StyleDialog(this, "Ayarlar", new Size(480, 760), sizable: true);
        MinimumSize = new Size(440, 680);
        var data = new DataPanel("Arama dizini ve gruplar", dataDir) { Dock = DockStyle.Bottom };
        data.ClearRequested = () => clearIndex(this);
        var gap = new Panel { Dock = DockStyle.Bottom, Height = 18, BackColor = Theme.Surface };

        // Okunacak türler: PDF hep ilk; öbürleri işaretlenince kitaplığa katılır.
        var kinds = new Panel { Size = new Size(440, 104), Dock = DockStyle.Top, BackColor = Theme.Surface };   // çocuklar bu genişliğe göre bağlanır
        var kindsCaption = Theme.Caption("OKUNACAK TÜRLER");
        kindsCaption.Location = new Point(0, 0);
        var kindsFlow = new FlowLayoutPanel
        {
            Location = new Point(0, 22), Size = new Size(440, 52), BackColor = Theme.Surface, Margin = Padding.Empty,
            Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right,
        };
        foreach (var kind in DocKinds.All)
        {
            var box = new CheckBox { Text = kind.Label, AutoSize = true, Tag = kind.Key, Margin = new Padding(1, 2, 18, 4), Checked = settings.Kinds.Contains(kind.Key, StringComparer.OrdinalIgnoreCase) };
            _kinds.Add(box);
            kindsFlow.Controls.Add(box);
        }
        if (!_kinds.Any(b => b.Checked)) _kinds[0].Checked = true;
        kinds.Controls.Add(kindsCaption);
        kinds.Controls.Add(kindsFlow);
        kinds.Controls.Add(new Label
        {
            Text = "Eski .doc, .xls ve .ppt dosyaları okunmaz.",
            Location = new Point(0, 76), Size = new Size(440, 18), ForeColor = Theme.Muted, AutoEllipsis = true, UseMnemonic = false,
            Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right,
        });

        var ok = Ui.DialogButton("Kaydet", ButtonKind.Primary, DialogResult.OK);
        var cancel = Ui.DialogButton("Vazgeç", ButtonKind.Secondary, DialogResult.Cancel);
        _autoScan.Padding = new Padding(1, 12, 0, 0);
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 18, 20, 14), BackColor = Theme.Surface };
        body.Controls.Add(_scope);
        body.Controls.Add(_autoScan);
        body.Controls.Add(kinds);
        body.Controls.Add(gap);
        body.Controls.Add(data);
        Controls.Add(body);
        Controls.Add(Ui.ButtonBar(cancel, ok));
        AcceptButton = ok;
        CancelButton = cancel;

        _scope.LoadFrom(settings.Scan);
        _autoScan.Checked = settings.AutoScan;
        ResumeLayout(false);
        PerformLayout();
    }

    public void SaveTo(AppSettings settings)
    {
        _scope.SaveTo(settings.Scan);
        settings.AutoScan = _autoScan.Checked;
        var chosen = _kinds.Where(b => b.Checked).Select(b => (string)b.Tag!).ToList();
        settings.Kinds = chosen.Count > 0 ? chosen : new List<string> { DocKinds.Pdf };
    }
}
