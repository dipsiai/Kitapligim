namespace Ortak.Arayuz;

/// <summary>
/// "Nerede aranacak, neler atlanacak" ayarlarının paneli. İki programda da aynısı kullanılır.
/// </summary>
public sealed class ScopePanel : UserControl
{
    private readonly RootList _roots = new() { Dock = DockStyle.Fill };
    private readonly FlatButton _add = new() { Text = "Klasör ekle", Glyph = Theme.Glyph.Add, Kind = ButtonKind.Secondary, Size = new Size(124, 30) };
    private readonly FlatButton _remove = new() { Text = "Kaldır", Kind = ButtonKind.Subtle, Size = new Size(72, 30) };
    private readonly CheckBox _system = new() { Text = "Sistem klasörlerini atla", AutoSize = true };
    private readonly CheckBox _hidden = new() { Text = "Gizli dosya ve klasörleri atla", AutoSize = true };
    private readonly CheckBox _dev = new() { Text = "Program önbelleklerini atla", AutoSize = true };
    private readonly LinkLabel _excluded = new()
    {
        AutoSize = true, LinkBehavior = LinkBehavior.HoverUnderline, LinkColor = Theme.Accent, ActiveLinkColor = Theme.AccentPressed,
        DisabledLinkColor = Theme.Faint,
    };
    private readonly ToolTip _tip = new();
    private List<string> _excludedPaths = new();
    private bool _loading;

    /// <summary>Kullanıcı bir ayarı değiştirdi.</summary>
    public event Action? Changed;

    public ScopePanel()
    {
        BackColor = Theme.Surface;
        ForeColor = Theme.Text;
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(0), BackColor = Theme.Surface };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var title = Theme.Caption("TARANACAK YERLER");
        title.Margin = new Padding(0, 0, 0, 6);

        var rootsCard = new Card { Dock = DockStyle.Fill, Margin = Padding.Empty };
        rootsCard.Controls.Add(_roots);

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 14), WrapContents = false, BackColor = Theme.Surface };
        _add.Margin = new Padding(0, 0, 6, 0);
        _remove.Margin = new Padding(0);
        buttons.Controls.Add(_add);
        buttons.Controls.Add(_remove);

        var skipTitle = Theme.Caption("ATLANACAKLAR");
        skipTitle.Margin = new Padding(0, 0, 0, 4);

        foreach (var c in new Control[] { _system, _hidden, _dev }) c.Margin = new Padding(1, 2, 0, 2);
        _excluded.Margin = new Padding(0, 6, 0, 0);

        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (int i = 0; i < 6; i++) table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(title, 0, 0);
        table.Controls.Add(rootsCard, 0, 1);
        table.Controls.Add(buttons, 0, 2);
        table.Controls.Add(skipTitle, 0, 3);
        table.Controls.Add(_system, 0, 4);
        table.Controls.Add(_hidden, 0, 5);
        table.Controls.Add(_dev, 0, 6);
        table.Controls.Add(_excluded, 0, 7);
        Controls.Add(table);

        _tip.SetToolTip(_system, "Windows, Program Files, ProgramData, AppData gibi\nkendi dosyalarınızı koymadığınız klasörlere girilmez.");
        _tip.SetToolTip(_hidden, "Gizli olarak işaretlenmiş dosya ve klasörler sayılmaz.");
        _tip.SetToolTip(_dev, ".git, node_modules ve Unity projelerindeki Library/Temp gibi,\nprogramların kendi ürettiği klasörlere girilmez.");

        _roots.CheckChanged += RaiseChanged;
        _roots.SelectedIndexChanged += (_, _) => _remove.Enabled = _roots.SelectedIndex >= 0;
        _system.CheckedChanged += (_, _) => RaiseChanged();
        _hidden.CheckedChanged += (_, _) => RaiseChanged();
        _dev.CheckedChanged += (_, _) => RaiseChanged();
        _add.Click += (_, _) => AddFolder();
        _remove.Click += (_, _) => RemoveSelected();
        _excluded.LinkClicked += (_, _) => EditExcluded();
        _remove.Enabled = false;
    }

    /// <summary>Ayarları panele yükler.</summary>
    public void LoadFrom(ScanSettings s)
    {
        _loading = true;
        _roots.Items.Clear();
        foreach (var r in s.Roots) _roots.Add(r.Path, r.Enabled);
        _system.Checked = s.SkipSystemFolders;
        _hidden.Checked = s.SkipHidden;
        _dev.Checked = s.SkipDevCaches;
        _excludedPaths = s.ExcludedPaths.ToList();
        UpdateExcludedLabel();
        _loading = false;
    }

    /// <summary>Paneldeki durumu ayarlara yazar.</summary>
    public void SaveTo(ScanSettings s)
    {
        s.Roots = new List<RootEntry>();
        foreach (var entry in _roots.Entries)
            s.Roots.Add(new RootEntry { Path = entry.Path, Enabled = entry.Checked });
        s.SkipSystemFolders = _system.Checked;
        s.SkipHidden = _hidden.Checked;
        s.SkipDevCaches = _dev.Checked;
        s.ExcludedPaths = _excludedPaths.ToList();
    }

    /// <summary>Dışarıdan (sağ tık menüsünden) hariç tutulan bir klasör ekler.</summary>
    public void AddExcluded(string path)
    {
        if (_excludedPaths.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
        _excludedPaths.Add(path);
        UpdateExcludedLabel();
        RaiseChanged();
    }

    private void RaiseChanged()
    {
        if (!_loading) Changed?.Invoke();
    }

    private void AddFolder()
    {
        using var dlg = new FolderBrowserDialog { Description = "Taranacak klasörü seçin", UseDescriptionForTitle = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string path = ScanFilter.Normalize(dlg.SelectedPath);
        int existing = _roots.Find(path);
        if (existing >= 0)
        {
            _roots.SetChecked(existing, true);
            _roots.SelectedIndex = existing;
            return;
        }
        _roots.Add(path, true);
        _roots.SelectedIndex = _roots.Items.Count - 1;
        RaiseChanged();
    }

    private void RemoveSelected()
    {
        int i = _roots.SelectedIndex;
        if (i < 0) return;
        _roots.Items.RemoveAt(i);
        RaiseChanged();
    }

    private void UpdateExcludedLabel()
    {
        _excluded.Text = _excludedPaths.Count == 0
            ? "Ayrıca hariç tutulan klasör yok"
            : $"Ayrıca hariç tutulan {_excludedPaths.Count} klasör…";
        _excluded.Enabled = _excludedPaths.Count > 0;
    }

    private void EditExcluded()
    {
        using var dlg = new Form { MinimumSize = new Size(LogicalToDeviceUnits(380), LogicalToDeviceUnits(240)) };
        Ui.StyleDialog(dlg, "Hariç tutulan klasörler", new Size(540, 340), sizable: true);
        var list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, SelectionMode = SelectionMode.MultiExtended, BorderStyle = BorderStyle.None, BackColor = Theme.Surface };
        foreach (var p in _excludedPaths) list.Items.Add(p);
        var card = new Card { Dock = DockStyle.Fill };
        card.Controls.Add(list);
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16), BackColor = Theme.Surface };
        body.Controls.Add(card);
        var close = Ui.DialogButton("Kapat", ButtonKind.Primary, DialogResult.OK);
        var remove = Ui.DialogButton("Listeden çıkar", ButtonKind.Secondary, width: 124);
        remove.Click += (_, _) =>
        {
            foreach (var item in list.SelectedItems.Cast<string>().ToList()) list.Items.Remove(item);
        };
        dlg.Controls.Add(body);
        dlg.Controls.Add(Ui.ButtonBar(remove, close));
        dlg.AcceptButton = close;
        dlg.ShowDialog(this);

        var kept = list.Items.Cast<string>().ToList();
        if (kept.Count == _excludedPaths.Count) return;
        _excludedPaths = kept;
        UpdateExcludedLabel();
        RaiseChanged();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tip.Dispose();
        base.Dispose(disposing);
    }
}
