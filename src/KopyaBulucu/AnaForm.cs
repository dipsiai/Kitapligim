using Ortak;
using Ortak.Arayuz;

namespace KopyaBulucu;

public sealed class AppSettings
{
    public ScanSettings Scan { get; set; } = new();
    public long MinSize { get; set; } = 1024;
    public int TypeIndex { get; set; }
    public bool AutoScan { get; set; } = true;
    /// <summary>İlk açılış uyarısı gösterildi mi.</summary>
    public bool Welcomed { get; set; }
}

/// <summary>Sonuç listesindeki bir kopya grubu: başlık satırı + dosya satırları.</summary>
internal sealed class GroupView
{
    public readonly HeaderRow Header = new();
    public readonly List<FileRow> Rows = new();
    public long Size;
    public long Wasted => Size * (Rows.Count - 1);

    public void UpdateHeader() =>
        Header.Text = $"{Rows.Count} kopya  ·  her biri {Bicim.Boyut(Size)}  ·  {Bicim.Boyut(Wasted)} boşa gidiyor";
}

internal sealed class FileRow : ListRow
{
    public readonly FileItem File;
    public readonly GroupView Group;

    public FileRow(FileItem file, GroupView group)
    {
        File = file;
        Group = group;
    }

    public override string GetText(int column) => column switch
    {
        0 => File.Name,
        1 => File.Dir,
        2 => Bicim.Boyut(File.Size),
        3 => Bicim.Tarih(File.ModifiedUtc),
        _ => "",
    };
}

public sealed class AnaForm : Form
{
    private static readonly (string Name, long Bytes)[] Sizes =
    {
        ("Boş olmayan her dosya", 1),
        ("1 KB ve üzeri", 1024),
        ("100 KB ve üzeri", 100 * 1024),
        ("1 MB ve üzeri", 1024 * 1024),
        ("10 MB ve üzeri", 10 * 1024 * 1024),
        ("100 MB ve üzeri", 100 * 1024 * 1024),
    };

    private static readonly (string Name, string[]? Extensions)[] Types =
    {
        ("Bütün dosyalar", null),
        ("Resimler", new[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic", ".raw", ".cr2", ".nef", ".arw", ".dng", ".psd", ".svg" }),
        ("Videolar", new[] { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".m4v", ".mpg", ".mpeg", ".3gp", ".ts" }),
        ("Müzik ve ses", new[] { ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a", ".wma", ".opus" }),
        ("Belgeler", new[] { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".rtf", ".odt", ".ods", ".odp", ".epub", ".csv" }),
        ("Arşivler", new[] { ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".iso" }),
    };

    private static readonly string[] SortNames =
    {
        "Boşa giden alana göre", "Dosya boyutuna göre", "Kopya sayısına göre", "Ada göre",
    };

    private readonly string _settingsFile;
    private readonly AppSettings _settings;
    private readonly HashCache _cache;
    private readonly string? _screenshot;
    /// <summary>Deneme kipi: tarama yapmadan belirli bir durumun görüntüsü alınır ("bos", "tarama", "temiz").</summary>
    private readonly string? _pose;
    private readonly string _dataDir;
    private const string About = "Bilgisayarınızdaki içeriği birebir aynı dosyaları bulur; gereksiz kopyaları Geri Dönüşüm Kutusu'na taşıyarak yer açmanızı sağlar.";

    private readonly AppHeader _header = new(Program.AppName, "Aynı dosyaları bulur, boşa giden yeri geri kazandırır", blockWidth: 640);
    private readonly FooterBar _footer = new();
    private readonly RoundedPanel _banner = new(10) { Dock = DockStyle.Top, Height = 96, Padding = new Padding(18, 12, 18, 12) };
    private readonly IconBadge _badge = new() { Size = new Size(46, 46), Anchor = AnchorStyles.None, Margin = new Padding(0, 0, 16, 0) };
    private readonly Label _headline = new() { AutoSize = false, AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomLeft, UseMnemonic = false, Margin = Padding.Empty };
    private readonly Label _detail = new() { AutoSize = false, AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopLeft, UseMnemonic = false, Margin = new Padding(1, 1, 0, 0) };
    private readonly FlatButton _scanButton = new() { Text = "Tara", Kind = ButtonKind.Primary, Glyph = Theme.Glyph.Search, Size = new Size(128, 40), Anchor = AnchorStyles.None, Margin = new Padding(18, 0, 0, 0) };
    private readonly ThinProgress _progress = new() { Dock = DockStyle.Top, Height = 4, Maximum = 1000, Margin = new Padding(2, 2, 0, 0) };
    private readonly ScopePanel _scope = new() { Dock = DockStyle.Fill };
    private readonly ChoiceButton _minSize = new("En küçük boyut:  ") { Dock = DockStyle.Fill, Height = 32, Margin = new Padding(0, 0, 0, 8) };
    private readonly ChoiceButton _type = new("Dosya türü:  ") { Dock = DockStyle.Fill, Height = 32, Margin = new Padding(0, 0, 0, 10) };
    private readonly CheckBox _autoScan = new() { Text = "Program açılınca kendiliğinden tara", AutoSize = true, Margin = new Padding(1, 0, 0, 0) };
    private readonly TextField _filter = new(Theme.Glyph.Search, "Sonuçlarda ara (ad ya da klasör)", clearable: true) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0) };
    private readonly ChoiceButton _sort = new("Sırala:  ") { Dock = DockStyle.Fill, Margin = Padding.Empty };
    private readonly GroupedList _list = new(withCheckboxes: true) { Dock = DockStyle.Fill };
    private readonly Label _checkedInfo = new() { AutoSize = false, AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted, UseMnemonic = false, Margin = Padding.Empty };
    private readonly FlatButton _smart = new() { Text = "Akıllı seçim", Glyph = Theme.Glyph.Wand, DropDown = true, AutoSize = true, Anchor = AnchorStyles.None, Margin = new Padding(8, 0, 0, 0) };
    private readonly FlatButton _clear = new() { Text = "İşaretleri temizle", Kind = ButtonKind.Subtle, AutoSize = true, Anchor = AnchorStyles.None, Margin = new Padding(8, 0, 0, 0) };
    private readonly FlatButton _delete = new() { Text = "Geri Dönüşüm Kutusu'na taşı", Glyph = Theme.Glyph.Delete, Kind = ButtonKind.Danger, AutoSize = true, Anchor = AnchorStyles.None, Margin = new Padding(8, 0, 0, 0) };
    private readonly ContextMenuStrip _smartMenu = new();
    private readonly ContextMenuStrip _rowMenu = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 150 };

    private List<GroupView> _groups = new();
    private List<GroupView> _visible = new();
    private DuplicateScanResult? _lastResult;
    private ScanStatus? _status;
    /// <summary>Kalan süre tahmini için: şu anki aşama ve ne zaman başladığı.</summary>
    private ScanPhase _phaseSeen;
    private long _phaseStartMs;
    private CancellationTokenSource? _cts;
    private bool _scanning;

    public AnaForm(string dataDir, List<string> rootOverride, string? screenshot, string? pose = null)
    {
        _screenshot = screenshot;
        _pose = pose;
        _settingsFile = Path.Combine(dataDir, "ayarlar.json");
        _settings = JsonStore.Load<AppSettings>(_settingsFile);
        if (rootOverride.Count > 0)
            _settings.Scan.Roots = rootOverride.Select(r => new RootEntry { Path = ScanFilter.Normalize(r) }).ToList();
        else
            _settings.Scan.EnsureDrives();
        _dataDir = dataDir;
        _cache = new HashCache(Path.Combine(dataDir, "ozetler.bin"));

        BuildUi();
        LoadSettingsToUi();
        SetBanner(BannerKind.Idle, "Taramaya hazır", "Bilgisayarınızdaki aynı dosyaları bulmak için Tara'ya basın.");
        UpdateCheckedInfo();
    }

    // ---------------------------------------------------------------- arayüz kurulumu

    private void BuildUi()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = Program.AppName;
        Font = Ui.BaseFont();
        Ui.UseAppIcon(this);
        if (_screenshot != null) Ui.AllowOversize(this);
        ClientSize = new Size(1200, 760);
        MinimumSize = new Size(900, 560);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Canvas;
        ForeColor = Theme.Text;

        // Üst şeridin sağı: Veriler ve Hakkında
        var dataBtn = new FlatButton { Text = "Veriler", Glyph = Theme.Glyph.Drive, Kind = ButtonKind.Subtle, Size = new Size(94, 34) };
        var aboutBtn = new FlatButton { Text = "Hakkında", Glyph = Theme.Glyph.Info, Kind = ButtonKind.Subtle, Size = new Size(104, 34) };
        _header.AddAction(dataBtn);
        _header.AddAction(aboutBtn);
        var tips = new ToolTip();
        tips.SetToolTip(dataBtn, "Programın sakladığı verileri gör ya da temizle");
        dataBtn.Click += (_, _) =>
        {
            using var dlg = DataPanel.CreateDialog(CreateDataPanel());
            dlg.ShowDialog(this);
        };
        aboutBtn.Click += (_, _) => AboutDialog.ShowFor(this, Program.AppName, About, _dataDir);
        _footer.BrandClicked += () => AboutDialog.ShowFor(this, Program.AppName, About, _dataDir);

        // Durum kartı: asıl "uyarı" burada; sağında Tara düğmesi, altında ilerleme çizgisi.
        _headline.Font = Theme.Semibold(12.5f);
        _scanButton.Font = Theme.Semibold(9.75f);
        var bannerTable = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 3, Margin = Padding.Empty };
        bannerTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bannerTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bannerTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bannerTable.RowStyles.Add(new RowStyle(SizeType.Percent, 54));
        bannerTable.RowStyles.Add(new RowStyle(SizeType.Percent, 46));
        bannerTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 8));
        bannerTable.Controls.Add(_badge, 0, 0);
        bannerTable.SetRowSpan(_badge, 3);
        bannerTable.Controls.Add(_headline, 1, 0);
        bannerTable.Controls.Add(_detail, 1, 1);
        bannerTable.Controls.Add(_progress, 1, 2);
        bannerTable.Controls.Add(_scanButton, 2, 0);
        bannerTable.SetRowSpan(_scanButton, 3);
        _banner.Controls.Add(bannerTable);

        // Sol panel: nerede aranacak + seçenekler
        var left = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface, Padding = new Padding(16, 16, 16, 14) };
        var options = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 1, BackColor = Theme.Surface, Padding = new Padding(0, 14, 0, 0) };
        options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var optionsTitle = Theme.Caption("SEÇENEKLER");
        optionsTitle.Margin = new Padding(0, 0, 0, 6);
        _minSize.SetItems(Sizes.Select(x => x.Name));
        _type.SetItems(Types.Select(x => x.Name));
        options.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        options.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        options.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        options.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        options.Controls.Add(optionsTitle, 0, 0);
        options.Controls.Add(_minSize, 0, 1);
        options.Controls.Add(_type, 0, 2);
        options.Controls.Add(_autoScan, 0, 3);
        left.Controls.Add(_scope);
        left.Controls.Add(options);
        var sidebar = new Panel { Dock = DockStyle.Left, Width = 305, BackColor = Theme.Surface };
        sidebar.Controls.Add(left);
        sidebar.Controls.Add(new Hairline(DockStyle.Right));

        // Orta: durum kartı + süzgeç + liste + işlem çubuğu
        var main = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Canvas, Padding = new Padding(16, 16, 16, 0) };
        var filterBar = new TableLayoutPanel { Dock = DockStyle.Top, Height = 52, ColumnCount = 2, RowCount = 1, Padding = new Padding(0, 12, 0, 8) };
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 250));
        filterBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _sort.SetItems(SortNames);
        _sort.SelectedIndex = 0;
        filterBar.Controls.Add(_filter, 0, 0);
        filterBar.Controls.Add(_sort, 1, 0);

        _list.AddTextColumn("Ad", 250);
        _list.AddTextColumn("Klasör", 220, fillWeight: 100, path: true);
        _list.AddTextColumn("Boyut", 90, rightAlign: true);
        _list.AddTextColumn("Değiştirilme", 136);
        _list.SetEmptyText("Henüz tarama yapılmadı.", Theme.Glyph.Copy);
        _list.ContextMenuStrip = _rowMenu;

        var actionBar = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 56, ColumnCount = 4, RowCount = 1, Padding = new Padding(2, 0, 0, 0) };
        actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actionBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actionBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        actionBar.Controls.Add(_checkedInfo, 0, 0);
        actionBar.Controls.Add(_smart, 1, 0);
        actionBar.Controls.Add(_clear, 2, 0);
        actionBar.Controls.Add(_delete, 3, 0);

        var listFrame = new Card { Dock = DockStyle.Fill };
        listFrame.Controls.Add(_list);
        main.Controls.Add(listFrame);
        main.Controls.Add(filterBar);
        main.Controls.Add(_banner);
        main.Controls.Add(actionBar);

        _footer.Status.Text = "Silinen dosyalar Geri Dönüşüm Kutusu'na gider; isterseniz oradan geri alabilirsiniz.";

        // Dock sırası: en son eklenen önce yerleşir (üst ve alt şerit tam genişlikte kalır).
        Controls.Add(main);
        Controls.Add(sidebar);
        Controls.Add(_footer);
        Controls.Add(_header);

        Ui.UseFont(Font, _smartMenu, _rowMenu);
        BuildMenus();

        _scanButton.Click += (_, _) => { if (_scanning) _cts?.Cancel(); else StartScan(); };
        _timer.Tick += (_, _) => UpdateProgress();
        _filter.TextChanged += (_, _) => RebuildRows();
        _sort.SelectedIndexChanged += (_, _) => RebuildRows();
        _list.ChecksChanged += UpdateCheckedInfo;
        _list.RowActivated += row => { if (row is FileRow f) Run(() => Shell.Open(f.File.FullPath)); };
        _smart.Click += (_, _) => _smartMenu.Show(_smart, new Point(0, -2), ToolStripDropDownDirection.AboveRight);
        _clear.Click += (_, _) => SetChecks(_groups, _ => null, clear: true);
        _delete.Click += (_, _) => DeleteChecked();
        _scope.Changed += OnOptionsChanged;
        _minSize.SelectedIndexChanged += (_, _) => OnOptionsChanged();
        _type.SelectedIndexChanged += (_, _) => OnOptionsChanged();
        _autoScan.CheckedChanged += (_, _) => OnOptionsChanged();

        ResumeLayout(false);
        PerformLayout();
    }

    private void BuildMenus()
    {
        _smartMenu.Items.Add("Her grupta en eski dosya kalsın", null, (_, _) =>
            SetChecks(_visible, g => g.Rows.MinBy(r => r.File.MTimeTicks)));
        _smartMenu.Items.Add("Her grupta en yeni dosya kalsın", null, (_, _) =>
            SetChecks(_visible, g => g.Rows.MaxBy(r => r.File.MTimeTicks)));
        _smartMenu.Items.Add("Her grupta yolu en kısa olan kalsın", null, (_, _) =>
            SetChecks(_visible, g => g.Rows.MinBy(r => r.File.FullPath.Length)));

        static Image Icon(string glyph) => Theme.GlyphBitmap(glyph, 16, Theme.Muted);
        var open = _rowMenu.Items.Add("Aç", Icon(Theme.Glyph.Open), (_, _) => WithCurrentFile(f => Shell.Open(f.FullPath)));
        open.Font = new Font(open.Font, FontStyle.Bold);
        _rowMenu.Items.Add("Klasörde göster", Icon(Theme.Glyph.FolderOpen), (_, _) => WithCurrentFile(f => Shell.RevealInExplorer(f.FullPath)));
        _rowMenu.Items.Add("Yolu kopyala", Icon(Theme.Glyph.Copy), (_, _) => WithCurrentFile(f => Clipboard.SetText(f.FullPath)));
        _rowMenu.Items.Add(new ToolStripSeparator());
        _rowMenu.Items.Add("Bu klasördeki kopyaları işaretle", Icon(Theme.Glyph.Check), (_, _) => WithCurrentFile(f => CheckFolder(f.Dir)));
        _rowMenu.Items.Add("Bu klasörü taramalardan hariç tut", Icon(Theme.Glyph.Cancel), (_, _) => WithCurrentFile(f => ExcludeFolder(f.Dir)));
        _rowMenu.Opening += (_, e) => e.Cancel = _list.CurrentItem() is not FileRow;
    }

    private void LoadSettingsToUi()
    {
        _scope.LoadFrom(_settings.Scan);
        int size = Array.FindIndex(Sizes, s => s.Bytes == _settings.MinSize);
        _minSize.SelectedIndex = size >= 0 ? size : 1;
        _type.SelectedIndex = Math.Clamp(_settings.TypeIndex, 0, Types.Length - 1);
        _autoScan.Checked = _settings.AutoScan;
    }

    private void SaveSettingsFromUi()
    {
        _scope.SaveTo(_settings.Scan);
        _settings.MinSize = Sizes[Math.Max(0, _minSize.SelectedIndex)].Bytes;
        _settings.TypeIndex = Math.Max(0, _type.SelectedIndex);
        _settings.AutoScan = _autoScan.Checked;
        JsonStore.Save(_settingsFile, _settings);
    }

    private void OnOptionsChanged()
    {
        if (!IsHandleCreated) return;
        SaveSettingsFromUi();
        if (!_scanning && _lastResult != null)
            _detail.Text = "Ayarlar değişti. Sonuçları güncellemek için yeniden tarayın.";
    }

    private DataPanel CreateDataPanel()
    {
        var panel = new DataPanel("Dosya özetleri önbelleği", _dataDir);
        panel.ClearRequested = () => ClearCache(panel);
        return panel;
    }

    private bool ClearCache(IWin32Window owner)
    {
        if (_scanning)
        {
            Ui.Warn(owner, "Tarama sürerken önbellek temizlenemez. Önce taramayı durdurun.", Program.AppName);
            return false;
        }
        if (!Ui.Confirm(owner, "Dosya özetleri önbelleği silinecek. Dosyalarınıza dokunulmaz; yalnızca bir sonraki tarama, " +
                               "özetler baştan hesaplanacağı için uzun sürer.\n\nDevam edilsin mi?", Program.AppName)) return false;
        try
        {
            _cache.Clear();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Ui.Warn(owner, "Önbellek silinemedi: " + ex.Message, Program.AppName);
            return false;
        }
        return true;
    }

    private static FirstRunDialog CreateFirstRun(string dataDir) => new(Program.AppName,
        "Kopya Bulucu, sonraki taramalar çabuk bitsin diye dosyalarınızın özetlerini (parmak izlerini) saklar. " +
        "Ayarlar ve bu önbellek şu klasörde durur:",
        dataDir,
        "Önbellek genellikle küçüktür (yüz binlerce dosya için onlarca MB). Programı kullanmayı bırakırsanız silmeyi " +
        "unutmayın: sağ üstteki Veriler › Temizle. Hiçbir veri internete gönderilmez.");

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_screenshot != null && _pose is "hakkinda" or "karsilama" or "veriler")
        {
            using Form dialog = _pose == "hakkinda" ? new AboutDialog(Program.AppName, About, _dataDir)
                : _pose == "karsilama" ? CreateFirstRun(_dataDir)
                : DataPanel.CreateDialog(CreateDataPanel());
            dialog.StartPosition = FormStartPosition.Manual;
            dialog.Location = new Point(0, 0);
            dialog.Show();   // sahipli Show ekransız oturumda çalışmaz
            await Task.Delay(400);
            Ui.SaveScreenshot(dialog, _screenshot!);
            dialog.Close();
            Close();
            return;
        }
        if (_screenshot == null && !_settings.Welcomed)
        {
            using (var dlg = CreateFirstRun(_dataDir)) dlg.ShowDialog(this);
            _settings.Welcomed = true;
            JsonStore.Save(_settingsFile, _settings);
        }
        if (_screenshot != null && _pose != null)
        {
            if (_pose == "tarama")
            {
                SetScanButton(scanning: true);
                SetBanner(BannerKind.Busy, "3/3  Olası kopyaların içeriği okunuyor…", "12.480 / 22.297 dosya  ·  148 GB / 321 GB  ·  yaklaşık 6 dk kaldı");
                _progress.Value = 460;
            }
            else if (_pose == "temiz")
            {
                SetBanner(BannerKind.Clean, "Kopya dosya bulunamadı", "359.779 dosya tarandı (2,80 TB)  ·  10 dk 43 sn");
                _list.SetEmptyText("Kopya dosya yok. Diskiniz tertemiz.", Theme.Glyph.Check);
            }
            await Task.Delay(300);
            Ui.SaveScreenshot(this, _screenshot);
            Close();
            return;
        }
        if (_settings.AutoScan || _screenshot != null) StartScan();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _cts?.Cancel();
        SaveSettingsFromUi();
        base.OnFormClosing(e);
    }

    // ---------------------------------------------------------------- tarama

    private async void StartScan()
    {
        if (_scanning) return;
        SaveSettingsFromUi();
        var roots = _settings.Scan.ActiveRoots();
        if (roots.Count == 0)
        {
            Ui.Info(this, "Taranacak en az bir yer işaretleyin.", Program.AppName);
            return;
        }

        var options = new DuplicateScanOptions
        {
            Roots = roots,
            Settings = _settings.Scan,
            MinSize = _settings.MinSize,
            Extensions = Types[_settings.TypeIndex].Extensions,
        };
        _scanning = true;
        _cts = new CancellationTokenSource();
        _status = new ScanStatus();
        var status = _status;
        var token = _cts.Token;
        SetScanButton(scanning: true);
        _phaseSeen = ScanPhase.Idle;
        SetBanner(BannerKind.Busy, "1/3  Dosyalar listeleniyor…", "");
        _progress.Style = ProgressBarStyle.Marquee;
        _timer.Start();

        try
        {
            var result = await Task.Run(() => DuplicateScanner.Scan(options, _cache, status, token));
            ShowResult(result);
        }
        catch (OperationCanceledException)
        {
            SetBanner(BannerKind.Idle, "Tarama durduruldu", "Kaldığı yerden değil, baştan başlar; ama okunan dosyalar hatırlanır.");
        }
        catch (Exception ex)
        {
            SetBanner(BannerKind.Idle, "Tarama tamamlanamadı", ex.Message);
        }
        finally
        {
            _timer.Stop();
            _scanning = false;
            SetScanButton(scanning: false);
            _progress.Style = ProgressBarStyle.Blocks;
            _progress.Value = 0;
            _cts?.Dispose();
            _cts = null;
        }

        if (_screenshot != null)
        {
            Ui.SaveScreenshot(this, _screenshot);
            Close();
        }
    }

    private void UpdateProgress()
    {
        var st = _status;
        if (st == null || !_scanning) return;
        var phase = st.Phase;
        if (phase != _phaseSeen)
        {
            _phaseSeen = phase;
            _phaseStartMs = Environment.TickCount64;
        }
        switch (phase)
        {
            case ScanPhase.Listing:
                _headline.Text = "1/3  Dosyalar listeleniyor…";
                _detail.Text = $"{Bicim.Sayi(Interlocked.Read(ref st.FilesSeen))} dosya  ·  {st.CurrentPath}";
                break;
            case ScanPhase.QuickHash:
            case ScanPhase.FullHash:
                long total = Interlocked.Read(ref st.HashBytesTotal);
                long done = Interlocked.Read(ref st.HashBytesDone);
                _progress.Style = ProgressBarStyle.Blocks;
                _progress.Value = total > 0 ? (int)Math.Clamp(done * 1000 / total, 0, 1000) : 0;
                _headline.Text = phase == ScanPhase.QuickHash
                    ? "2/3  Aynı boyuttaki dosyalar karşılaştırılıyor…"
                    : "3/3  Olası kopyaların içeriği okunuyor…";
                string detail = $"{Bicim.Sayi(Interlocked.Read(ref st.HashFilesDone))} / {Bicim.Sayi(Interlocked.Read(ref st.HashFilesTotal))} dosya"
                                + $"  ·  {Bicim.Boyut(done)} / {Bicim.Boyut(total)}";
                // Kalan süre: bu aşamada şimdiye kadarki okuma hızına göre kaba bir tahmin.
                long elapsedMs = Environment.TickCount64 - _phaseStartMs;
                if (elapsedMs >= 5000 && done > 0 && total > done)
                {
                    double remaining = elapsedMs / 1000.0 * (total - done) / done;
                    int minutes = (int)Math.Ceiling(remaining / 60);
                    detail += remaining < 60 ? "  ·  bir dakikadan az kaldı"
                        : minutes < 60 ? $"  ·  yaklaşık {minutes} dk kaldı"
                        : $"  ·  yaklaşık {minutes / 60} sa {minutes % 60} dk kaldı";
                }
                _detail.Text = detail;
                break;
        }
    }

    private void ShowResult(DuplicateScanResult result)
    {
        _lastResult = result;
        _groups = new List<GroupView>(result.Groups.Count);
        foreach (var g in result.Groups)
        {
            var view = new GroupView { Size = g.Size };
            foreach (var f in g.Files) view.Rows.Add(new FileRow(f, view));
            view.UpdateHeader();
            _groups.Add(view);
        }
        RebuildRows();
        UpdateCheckedInfo();
        UpdateHeadline();
    }

    /// <summary>Tarama sonucunu (ve silmelerden sonra kalan durumu) üst şeride yazar: asıl "uyarı" burasıdır.</summary>
    private void UpdateHeadline()
    {
        if (_lastResult == null) return;
        string scanned = $"{Bicim.Sayi(_lastResult.FilesScanned)} dosya tarandı ({Bicim.Boyut(_lastResult.BytesScanned)})  ·  {Bicim.Sure(_lastResult.Elapsed)}";
        if (_lastResult.Errors > 0) scanned += $"  ·  {Bicim.Sayi(_lastResult.Errors)} dosya okunamadı";

        if (_groups.Count == 0)
        {
            SetBanner(BannerKind.Clean, "Kopya dosya bulunamadı", scanned);
            _list.SetEmptyText("Kopya dosya yok. Diskiniz tertemiz.", Theme.Glyph.Check);
            return;
        }
        long extra = _groups.Sum(g => (long)g.Rows.Count - 1);
        long wasted = _groups.Sum(g => g.Wasted);
        SetBanner(BannerKind.Found,
            $"{Bicim.Sayi(extra)} gereksiz kopya bulundu  ·  {Bicim.Boyut(wasted)} boşa gidiyor",
            $"{Bicim.Sayi(_groups.Count)} grup  ·  {scanned}");
        _list.SetEmptyText("Aramayla eşleşen kopya yok.", Theme.Glyph.Search);
    }

    private enum BannerKind { Idle, Busy, Found, Clean }

    private void SetBanner(BannerKind kind, string headline, string detail)
    {
        (Color fill, Color stroke, Color fore, string glyph, Color badgeFill, Color badgeFore) = kind switch
        {
            BannerKind.Busy => (Theme.AccentSoft, Theme.AccentSoftBorder, Theme.AccentText, Theme.Glyph.Sync, Theme.Accent, Color.White),
            BannerKind.Found => (Theme.WarnSoft, Theme.WarnSoftBorder, Theme.WarnText, Theme.Glyph.Warning, Theme.Warn, Color.White),
            BannerKind.Clean => (Theme.GoodSoft, Theme.GoodSoftBorder, Theme.GoodText, Theme.Glyph.Check, Theme.Good, Color.White),
            _ => (Theme.Surface, Theme.Border, Theme.Text, Theme.Glyph.Copy, Theme.AccentSoft, Theme.Accent),
        };
        _banner.SetColors(fill, stroke);
        _badge.Set(glyph, badgeFill, badgeFore);
        _headline.ForeColor = fore;
        _detail.ForeColor = kind == BannerKind.Idle ? Theme.Muted : Theme.Blend(fore, fill, 0.22f);
        _headline.Text = headline;
        _detail.Text = detail;
    }

    private void SetScanButton(bool scanning)
    {
        _scanButton.Text = scanning ? "Durdur" : "Tara";
        _scanButton.Glyph = scanning ? Theme.Glyph.Stop : Theme.Glyph.Search;
        _scanButton.Kind = scanning ? ButtonKind.Secondary : ButtonKind.Primary;
    }

    // ---------------------------------------------------------------- liste

    private void RebuildRows()
    {
        string needle = _filter.Text.Trim();
        IEnumerable<GroupView> groups = _groups;
        if (needle.Length > 0)
            groups = groups.Where(g => g.Rows.Any(r => r.File.FullPath.Contains(needle, StringComparison.OrdinalIgnoreCase)));
        groups = _sort.SelectedIndex switch
        {
            1 => groups.OrderByDescending(g => g.Size),
            2 => groups.OrderByDescending(g => g.Rows.Count).ThenByDescending(g => g.Wasted),
            3 => groups.OrderBy(g => g.Rows[0].File.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => groups.OrderByDescending(g => g.Wasted),
        };
        _visible = groups.ToList();

        var rows = new List<ListRow>(_visible.Sum(g => g.Rows.Count + 1));
        foreach (var g in _visible)
        {
            rows.Add(g.Header);
            rows.AddRange(g.Rows);
        }
        _list.SetRows(rows);
    }

    private IEnumerable<FileRow> AllRows() => _groups.SelectMany(g => g.Rows);

    private void UpdateCheckedInfo()
    {
        int count = 0;
        long bytes = 0;
        foreach (var r in AllRows())
        {
            if (!r.Checked) continue;
            count++;
            bytes += r.File.Size;
        }
        _checkedInfo.Text = count == 0
            ? "Silmek istediğiniz kopyaları işaretleyin ya da Akıllı seçim'i kullanın."
            : $"İşaretli: {Bicim.Sayi(count)} dosya  ·  {Bicim.Boyut(bytes)}";
        _delete.Enabled = count > 0;
        _clear.Enabled = count > 0;
    }

    /// <summary>Verilen gruplarda, "kalacak" dosya dışındakileri işaretler.</summary>
    private void SetChecks(IEnumerable<GroupView> groups, Func<GroupView, FileRow?> keep, bool clear = false)
    {
        foreach (var g in groups)
        {
            var keeper = clear ? null : keep(g);
            foreach (var r in g.Rows) r.Checked = !clear && r != keeper;
        }
        _list.RefreshRows();
        UpdateCheckedInfo();
    }

    private void CheckFolder(string dir)
    {
        foreach (var g in _groups)
        {
            var inDir = g.Rows.Where(r => string.Equals(r.File.Dir, dir, StringComparison.OrdinalIgnoreCase)).ToList();
            if (inDir.Count == 0) continue;
            foreach (var r in inDir) r.Checked = true;
            // Grubun bütün kopyaları işaretlenmiş olmasın: en az biri kalmalı.
            if (g.Rows.All(r => r.Checked)) inDir[0].Checked = false;
        }
        _list.RefreshRows();
        UpdateCheckedInfo();
    }

    private void ExcludeFolder(string dir)
    {
        if (!Ui.Confirm(this, $"Bu klasör bundan sonraki taramalarda atlanacak:\n\n{dir}\n\nDevam edilsin mi?", Program.AppName)) return;
        _scope.AddExcluded(dir);
        string prefix = dir.EndsWith('\\') ? dir : dir + "\\";
        foreach (var g in _groups)
        {
            g.Rows.RemoveAll(r => string.Equals(r.File.Dir, dir, StringComparison.OrdinalIgnoreCase)
                                  || r.File.Dir.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            g.UpdateHeader();
        }
        _groups.RemoveAll(g => g.Rows.Count < 2);
        RebuildRows();
        UpdateCheckedInfo();
        UpdateHeadline();
    }

    private void WithCurrentFile(Action<FileItem> action)
    {
        if (_list.CurrentItem() is FileRow row) Run(() => action(row.File));
    }

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
                                      or System.Runtime.InteropServices.ExternalException)
        {
            Ui.Warn(this, Shell.Describe(e), Program.AppName);
        }
    }

    // ---------------------------------------------------------------- silme

    private void DeleteChecked()
    {
        if (_scanning) return;
        if (!AllRows().Any(r => r.Checked)) return;

        // Bir grubun bütün kopyaları işaretliyse dosyanın hiç kopyası kalmaz: buna izin verilmez.
        var full = _groups.Where(g => g.Rows.All(r => r.Checked)).ToList();
        if (full.Count > 0)
        {
            if (!Ui.Confirm(this,
                    $"{Bicim.Sayi(full.Count)} grupta bütün kopyalar işaretli. Hepsi silinirse o dosyadan elinizde hiç kalmaz.\n\n" +
                    "Bu gruplarda birer dosyanın işaretini kaldırıp devam edeyim mi?", Program.AppName))
                return;
            foreach (var g in full) g.Rows[0].Checked = false;
            _list.RefreshRows();
        }

        // Taramadan sonra dosyalar değişmiş olabilir: silmeden hemen önce yeniden bak.
        var toDelete = new List<FileRow>();
        int skipped = 0;
        foreach (var g in _groups)
        {
            var marked = g.Rows.Where(r => r.Checked).ToList();
            if (marked.Count == 0) continue;
            // Kalacak kopya gerçekten başka bir dosya olmalı: aynı dosyaya iki ayrı yoldan (subst sürücüsü,
            // sabit bağlantı) ulaşılıyorsa "kopyayı" silmek tek dosyayı silmek olur.
            var keepers = g.Rows.Where(r => !r.Checked && Unchanged(r.File))
                .Select(r => Shell.FileIdentity(r.File.FullPath)).Where(id => id.HasValue).Select(id => id!.Value).ToList();
            foreach (var r in marked)
            {
                var id = Unchanged(r.File) ? Shell.FileIdentity(r.File.FullPath) : null;
                if (id.HasValue && keepers.Any(k => k != id.Value)) toDelete.Add(r);
                else { r.Checked = false; skipped++; }
            }
        }
        if (toDelete.Count == 0)
        {
            Ui.Warn(this, "İşaretli dosyalar taramadan sonra değişmiş, kalacak kopyaları artık yerinde değil ya da hepsi aynı dosyanın farklı yolları. " +
                          "Hiçbir şey silinmedi; yeniden tarayın.", Program.AppName);
            _list.RefreshRows();
            UpdateCheckedInfo();
            return;
        }

        string question = $"{Bicim.Sayi(toDelete.Count)} dosya ({Bicim.Boyut(toDelete.Sum(r => r.File.Size))}) Geri Dönüşüm Kutusu'na taşınacak.\n" +
                          "İsterseniz oradan geri alabilirsiniz.";
        if (skipped > 0) question += $"\n\n{Bicim.Sayi(skipped)} dosya atlanacak (taramadan sonra değişmiş, açılamıyor ya da kalacak kopyayla aynı dosya).";
        if (!Ui.Confirm(this, question + "\n\nDevam edilsin mi?", Program.AppName))
        {
            _list.RefreshRows();
            UpdateCheckedInfo();
            return;
        }

        Cursor = Cursors.WaitCursor;
        List<string> failed;
        try
        {
            failed = Shell.MoveToRecycleBin(toDelete.Select(r => r.File.FullPath).ToList(), Handle);
        }
        finally
        {
            Cursor = Cursors.Default;
        }

        var failedSet = new HashSet<string>(failed, StringComparer.OrdinalIgnoreCase);
        var gone = toDelete.Where(r => !failedSet.Contains(r.File.FullPath)).ToHashSet();
        foreach (var g in _groups)
        {
            g.Rows.RemoveAll(gone.Contains);
            g.UpdateHeader();
        }
        _groups.RemoveAll(g => g.Rows.Count < 2);   // tek kalan dosya artık kopya değil
        RebuildRows();
        UpdateCheckedInfo();
        UpdateHeadline();

        if (failed.Count > 0)
            Ui.Warn(this, $"{Bicim.Sayi(failed.Count)} dosya taşınamadı (kullanımda, izin yok ya da yolu çok uzun olabilir).\n\n" +
                          string.Join("\n", failed.Take(8)) + (failed.Count > 8 ? "\n…" : ""), Program.AppName);
    }

    /// <summary>Dosya taramadaki hâliyle (aynı boyut, aynı tarih) hâlâ yerinde mi?</summary>
    private static bool Unchanged(FileItem f)
    {
        try
        {
            var info = new FileInfo(f.FullPath);
            return info.Exists && info.Length == f.Size && info.LastWriteTimeUtc.Ticks == f.MTimeTicks;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
