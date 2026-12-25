using Ortak;
using Ortak.Arayuz;
using PdfCekirdek;

namespace Kitapligim;

public sealed class AppSettings
{
    public ScanSettings Scan { get; set; } = new();
    public bool AutoScan { get; set; } = true;
    /// <summary>Benzer içerik kümeleri için eşik (yüzde).</summary>
    public int Threshold { get; set; } = 50;
    public string LastMoveFolder { get; set; } = "";
    /// <summary>İlk açılış uyarısı gösterildi mi.</summary>
    public bool Welcomed { get; set; }
    /// <summary>Kitaplığa alınan belge türleri (DocKinds anahtarları). Varsayılan: yalnızca PDF.</summary>
    public List<string> Kinds { get; set; } = new() { DocKinds.Pdf };
}

internal enum ViewKind
{
    All, Kinds, Kind, Search, Similar, SimilarTo, Groups, Group, Ungrouped, Folders, Folder, Problems, NoText, Errors,
}

/// <summary>Soldaki ağaçta seçilen görünüm.</summary>
internal sealed record ViewKey(ViewKind Kind, long Id = 0, string? Path = null);

internal sealed class DocRow : ListRow
{
    public readonly PdfDoc Doc;
    public string Groups = "";
    public string Info = "";
    /// <summary>"Bilgi" sütunu gizliyken, başlığı olmayan sorunlu dosyanın durumu "Başlık" sütununda gösterilir.</summary>
    public bool StatusInTitle;
    /// <summary>Hesaplaması pahalı bilgi (alıntı, ortak kelimeler) satır ilk kez ekrana geldiğinde üretilir.</summary>
    public Func<DocRow, string>? LazyInfo;

    public DocRow(PdfDoc doc) => Doc = doc;

    public override bool Dimmed => Doc.Offline;

    public override string GetText(int column) => column switch
    {
        0 => Doc.Name,
        1 => InfoText(),
        2 => Doc.Title is { Length: > 0 } title ? title : StatusInTitle ? StatusText(Doc) : "",
        3 => Doc.Pages > 0 ? Doc.Pages.ToString() : "",
        4 => Bicim.Boyut(Doc.Size),
        5 => Bicim.Tarih(Doc.ModifiedUtc),
        6 => Doc.Dir,
        7 => Groups,
        _ => "",
    };

    private string InfoText()
    {
        if (LazyInfo != null)
        {
            Info = LazyInfo(this);
            LazyInfo = null;
        }
        return Info.Length > 0 ? Info : StatusText(Doc);
    }

    public static string StatusText(PdfDoc d)
    {
        if (d.Offline) return "Disk takılı değil";
        return d.Status switch
        {
            DocStatus.Pending => "Okunmayı bekliyor",
            DocStatus.Working => "Okunuyor…",
            DocStatus.NoText => "İçinde metin yok (taranmış sayfa olabilir)",
            DocStatus.Error => d.Error ?? "Okunamadı",
            _ => d.Error ?? "",
        };
    }
}

public sealed class AnaForm : Form
{
    private static readonly (string Name, int Percent)[] Thresholds =
    {
        ("Gevşek (%35 ve üzeri)", 35), ("Orta (%50 ve üzeri)", 50), ("Sıkı (%70 ve üzeri)", 70), ("Neredeyse aynı (%90 ve üzeri)", 90),
    };

    private readonly string _settingsFile;
    private readonly AppSettings _settings;
    private readonly StartOptions _options;
    private readonly Library _lib;

    private readonly AppHeader _header = new(Program.AppName, "", blockWidth: 264);
    private readonly FooterBar _footer = new();
    private readonly TextField _searchBox = new(Theme.Glyph.Search, "Belgelerin içinde ara…   ör.  fatura 2025   ya da   \"son ödeme tarihi\"", clearable: true);
    private readonly FlatButton _settingsBtn = new() { Text = "Ayarlar", Glyph = Theme.Glyph.Settings, Kind = ButtonKind.Subtle, Size = new Size(98, 34) };
    private readonly FlatButton _scanBtn = new() { Text = "Yeniden tara", Glyph = Theme.Glyph.Refresh, Kind = ButtonKind.Secondary, Size = new Size(134, 34) };
    private readonly ToolStrip _tools = new() { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top, BackColor = Theme.Surface, Padding = new Padding(8, 5, 8, 5) };
    private readonly NavTree _nav = new() { Dock = DockStyle.Fill, ShowNodeToolTips = true };
    private readonly GroupedList _list = new(withCheckboxes: false) { Dock = DockStyle.Fill };
    private readonly RichTextBox _detail = new() { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Theme.Surface, ForeColor = Theme.Text, DetectUrls = false, TabStop = false };
    private readonly SplitContainer _split = new() { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, BackColor = Theme.Canvas, SplitterWidth = 8 };
    private readonly SplitContainer _right = new() { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, FixedPanel = FixedPanel.Panel2, BackColor = Theme.Canvas, SplitterWidth = 8 };
    private Label _status => _footer.Status;
    private ThinProgress _progress => _footer.Progress;
    private readonly ContextMenuStrip _rowMenu = new();
    private readonly ContextMenuStrip _navMenu = new();
    /// <summary>İçerik okumanın başladığı an (kalan süre tahmini için); 0 = henüz başlamadı.</summary>
    private long _indexStartMs;
    /// <summary>Kullanıcının soldaki ağaçta elle açtığı ve kapattığı dallar; ağaç yeniden kurulunca aynı kalsınlar.</summary>
    private readonly HashSet<ViewKey> _navExpanded = new();
    private readonly HashSet<ViewKey> _navCollapsed = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 300 };
    private readonly System.Windows.Forms.Timer _searchDelay = new() { Interval = 220 };
    private readonly System.Windows.Forms.Timer _detailDelay = new() { Interval = 90 };

    private ToolStripButton _openBtn = null!, _revealBtn = null!, _removeFromGroupBtn = null!, _moveBtn = null!, _renameBtn = null!,
        _deleteBtn = null!, _undoBtn = null!;
    private ToolStripDropDownButton _groupBtn = null!;
    private ToolStripChoice _threshold = null!;
    private Font _boldFont = null!, _titleFont = null!;

    private List<PdfDoc> _docs = new();
    private Dictionary<long, PdfDoc> _byId = new();
    private List<DocGroup> _groups = new();
    private Dictionary<long, string> _groupNames = new();
    private ViewKey _view = new(ViewKind.All);
    private ViewKey _viewBeforeSearch = new(ViewKind.All);
    private SearchQuery? _query;
    private SearchResult? _search;
    private int _searchSeq;
    private SimilarityModel? _sim;
    private List<SimCluster> _clusters = new();
    private bool _simStale = true, _simBuilding;
    private int _sortColumn = -1;
    private bool _sortAscending = true;
    private bool _navLoading;
    private bool _closing;
    private MoveResult? _lastMove;

    private enum Phase { None, Listing, Indexing }
    private Phase _phase;
    private CancellationTokenSource? _cts;
    private ScanStatus _scanStatus = new();
    private IndexProgress _indexProgress = new();
    private int _versionSeen;

    private readonly string _dataDir;
    private const string About = "Bilgisayarınızdaki PDF, Word, Excel gibi belgeleri bulur, içlerinde arama yapar, benzer içerikleri gösterir; belgeleri gruplamanızı ve taşımanızı sağlar.";
    private const string Libraries = "PdfPig (Apache-2.0)  ·  SQLite  ·  Microsoft.Data.Sqlite (MIT)";

    internal AnaForm(string dataDir, StartOptions options)
    {
        _options = options;
        _settingsFile = Path.Combine(dataDir, "ayarlar.json");
        _settings = JsonStore.Load<AppSettings>(_settingsFile);
        if (options.Roots.Count > 0)
            _settings.Scan.Roots = options.Roots.Select(r => new RootEntry { Path = ScanFilter.Normalize(r) }).ToList();
        else
            _settings.Scan.EnsureDrives();
        if (options.Kinds != null) _settings.Kinds = options.Kinds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        _dataDir = dataDir;
        _lib = new Library(Path.Combine(dataDir, "dizin.db"));

        BuildUi();
        ReloadAll();
        _status.Text = _docs.Count == 0
            ? "Henüz belge taranmadı."
            : $"{Bicim.Sayi(_docs.Count)} belge kayıtlı.";
    }

    // ================================================================ arayüz kurulumu

    private void BuildUi()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = Program.AppName;
        Font = Ui.BaseFont();
        Ui.UseAppIcon(this);
        if (_options.Screenshot != null) Ui.AllowOversize(this);
        ClientSize = new Size(1400, 840);
        MinimumSize = new Size(960, 600);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        BackColor = Theme.Canvas;
        ForeColor = Theme.Text;
        _boldFont = new Font(Font, FontStyle.Bold);
        _titleFont = Theme.Semibold(11.5f);

        // Üst şerit: program adı, arama kutusu, Ayarlar ve Yeniden tara
        _searchBox.Font = new Font("Segoe UI", 10.5f);
        _header.SetCenter(_searchBox, height: 38, maxWidth: 720);
        var aboutBtn = new FlatButton { Text = "Hakkında", Glyph = Theme.Glyph.Info, Kind = ButtonKind.Subtle, Size = new Size(104, 34) };
        _header.AddAction(_settingsBtn);
        _header.AddAction(aboutBtn);
        _header.AddAction(_scanBtn);
        aboutBtn.Click += (_, _) => AboutDialog.ShowFor(this, Program.AppName, About, _dataDir, Libraries);
        _footer.BrandClicked += () => AboutDialog.ShowFor(this, Program.AppName, About, _dataDir, Libraries);
        var tips = new ToolTip();
        tips.SetToolTip(_settingsBtn, "Nerede aranacağını ve nelerin atlanacağını seç");
        tips.SetToolTip(_scanBtn, "Yeni, değişen ve silinen belgeleri bul (F5)");
        _settingsBtn.Click += (_, _) => OpenSettings();
        _scanBtn.Click += (_, _) => { if (_phase != Phase.None) _cts?.Cancel(); else StartScan(); };

        Ui.UseFont(Font, _tools, _rowMenu, _navMenu);
        BuildToolbar();

        // Sol: görünümler. Sağ: liste + ayrıntı.
        _nav.GlyphFor = node => node.Tag is ViewKey key ? NavGlyph(key) : "";
        _list.AddTextColumn("Ad", 210);
        // Esnek sütunların ağırlığı en küçük genişlikleriyle aynı: böylece yer yettikçe hiçbiri kırpılıp taşmaz.
        _list.AddTextColumn("Bilgi", 200, fillWeight: 200);
        _list.AddTextColumn("Başlık", 150, fillWeight: 150);
        _list.AddTextColumn("Sayfa", 56, rightAlign: true);
        _list.AddTextColumn("Boyut", 74, rightAlign: true);
        _list.AddTextColumn("Değiştirilme", 118);
        _list.AddTextColumn("Klasör", 150, fillWeight: 150, path: true);
        _list.AddTextColumn("Grup", 100);
        _list.SetEmptyText("Burada gösterilecek belge yok.", Theme.Glyph.Document);
        _list.ContextMenuStrip = _rowMenu;

        var navFrame = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 6), BackColor = Theme.Surface };
        navFrame.Controls.Add(_nav);
        var navCard = new Card { Dock = DockStyle.Fill };
        navCard.Controls.Add(navFrame);
        var listCard = new Card { Dock = DockStyle.Fill };
        listCard.Controls.Add(_list);
        listCard.Controls.Add(new Hairline(DockStyle.Top));
        listCard.Controls.Add(_tools);
        var detailFrame = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 12, 6, 8), BackColor = Theme.Surface };
        detailFrame.Controls.Add(_detail);
        var detailCard = new Card { Dock = DockStyle.Fill };
        detailCard.Controls.Add(detailFrame);
        _split.Panel1.Controls.Add(navCard);
        _right.Panel1.Controls.Add(listCard);
        _right.Panel2.Controls.Add(detailCard);
        _split.Panel2.Controls.Add(_right);
        var content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Canvas, Padding = new Padding(12, 12, 12, 10) };
        content.Controls.Add(_split);

        // Dock sırası: en son eklenen önce yerleşir.
        Controls.Add(content);
        Controls.Add(_footer);
        Controls.Add(_header);

        BuildMenus();

        _searchBox.TextChanged += (_, _) => { _searchDelay.Stop(); _searchDelay.Start(); };
        _searchBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { _searchBox.Clear(); e.SuppressKeyPress = true; }
            else if (e.KeyCode is Keys.Down or Keys.Enter) { _list.Focus(); e.SuppressKeyPress = true; }
        };
        _searchDelay.Tick += (_, _) => { _searchDelay.Stop(); RunSearch(); };
        _detailDelay.Tick += (_, _) => { _detailDelay.Stop(); ShowDetail(); UpdateActions(); };
        _timer.Tick += (_, _) => OnTimer();
        _nav.AfterExpand += (_, e) =>
        {
            if (_navLoading || e.Node?.Tag is not ViewKey key) return;
            _navExpanded.Add(key);
            _navCollapsed.Remove(key);
        };
        _nav.AfterCollapse += (_, e) =>
        {
            if (_navLoading || e.Node?.Tag is not ViewKey key) return;
            _navCollapsed.Add(key);
            _navExpanded.Remove(key);
        };
        _nav.AfterSelect += (_, e) =>
        {
            if (_navLoading || e.Node?.Tag is not ViewKey key) return;
            SetView(key);
        };
        _nav.NodeMouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Right || e.Node == null) return;
            _nav.SelectedNode = e.Node;
            ShowNavMenu(e.Node, e.Location);
        };
        _list.SelectionChanged += (_, _) => { _detailDelay.Stop(); _detailDelay.Start(); };
        _list.RowActivated += row => { if (row is DocRow d) OpenDoc(d.Doc); };
        _list.ColumnHeaderMouseClick += (_, e) => SortBy(_list.DataColumn(e.ColumnIndex));
        _timer.Start();

        ResumeLayout(false);
        PerformLayout();
    }

    private static readonly Dictionary<(string, Color), Image> MenuIcons = new();

    /// <summary>Menü simgesi; aynı simge her seferinde yeniden çizilmesin diye saklanır.</summary>
    private static Image MenuIcon(string glyph, Color? color = null)
    {
        var key = (glyph, color ?? Theme.Muted);
        if (!MenuIcons.TryGetValue(key, out var image)) MenuIcons[key] = image = Theme.GlyphBitmap(glyph, 16, key.Item2);
        return image;
    }

    private static string NavGlyph(ViewKey key) => key.Kind switch
    {
        ViewKind.All => Theme.Glyph.Library,
        ViewKind.Kinds => Theme.Glyph.Filter,
        ViewKind.Kind => Theme.Glyph.Document,
        ViewKind.Search => Theme.Glyph.Search,
        ViewKind.Similar or ViewKind.SimilarTo => Theme.Glyph.Copy,
        ViewKind.Groups or ViewKind.Group => Theme.Glyph.Tag,
        ViewKind.Ungrouped => Theme.Glyph.Page,
        ViewKind.Folders => Theme.Glyph.FolderOpen,
        ViewKind.Folder => key.Path is { Length: <= 3 } ? Theme.Glyph.Drive : Theme.Glyph.Folder,
        ViewKind.Problems or ViewKind.Errors => Theme.Glyph.Warning,
        ViewKind.NoText => Theme.Glyph.Page,
        _ => "",
    };

    private void BuildToolbar()
    {
        int iconSize = LogicalToDeviceUnits(16);
        Image Icon(string glyph, Color? color = null) => Theme.GlyphBitmap(glyph, iconSize, color ?? Theme.Muted);
        ToolStripButton Button(string text, string glyph, string tip, Action action, Color? color = null)
        {
            var b = new ToolStripButton(text, Icon(glyph, color))
            {
                DisplayStyle = ToolStripItemDisplayStyle.ImageAndText, ToolTipText = tip, Margin = new Padding(1, 0, 1, 0), Padding = new Padding(4, 4, 5, 4),
            };
            b.Click += (_, _) => action();
            return b;
        }

        _tools.ImageScalingSize = new Size(iconSize, iconSize);
        _openBtn = Button("Aç", Theme.Glyph.Open, "Seçili belgeyi aç (Enter)", () => WithCurrent(OpenDoc));
        _revealBtn = Button("Klasörde göster", Theme.Glyph.FolderOpen, "Dosyayı Windows Gezgini'nde göster", () => WithCurrent(d => Run(() => Shell.RevealInExplorer(d.Path))));
        _groupBtn = new ToolStripDropDownButton("Gruba ekle", Icon(Theme.Glyph.Tag))
        {
            DisplayStyle = ToolStripItemDisplayStyle.ImageAndText, ToolTipText = "Seçili belgeleri bir gruba koy (dosyalar yerinden oynamaz)",
            Margin = new Padding(1, 0, 1, 0), Padding = new Padding(4, 4, 5, 4),
        };
        _groupBtn.DropDownOpening += (_, _) => FillGroupMenu(_groupBtn.DropDownItems);
        _removeFromGroupBtn = Button("Gruptan çıkar", Theme.Glyph.Cancel, "Seçili belgeleri bu gruptan çıkar (dosyalar silinmez)", RemoveFromGroup);
        _moveBtn = Button("Taşı…", Theme.Glyph.Move, "Seçili belgeleri bir klasöre taşı", () => MoveDocs(SelectedDocs(), null));
        _undoBtn = Button("Taşımayı geri al", Theme.Glyph.Undo, "Son taşımayı geri al", UndoMove);
        _renameBtn = Button("Yeniden adlandır", Theme.Glyph.Rename, "Dosyanın adını değiştir (F2)", RenameCurrent);
        _deleteBtn = Button("Sil", Theme.Glyph.Delete, "Seçili belgeleri Geri Dönüşüm Kutusu'na taşı (Delete)", DeleteDocs, Theme.Danger);

        _threshold = new ToolStripChoice("Benzerlik:  ") { Alignment = ToolStripItemAlignment.Right, ToolTipText = "İki belgenin aynı kümeye girmesi için içeriklerinin ne kadar benzemesi gerektiği", Margin = new Padding(1, 0, 1, 0), Padding = new Padding(4, 4, 5, 4) };
        _threshold.SetItems(Thresholds.Select(t => t.Name));
        int ti = Array.FindIndex(Thresholds, t => t.Percent == _settings.Threshold);
        _threshold.SelectedIndex = ti >= 0 ? ti : 1;
        _threshold.SelectedIndexChanged += (_, _) =>
        {
            _settings.Threshold = Thresholds[Math.Max(0, _threshold.SelectedIndex)].Percent;
            SaveSettings();
            RecomputeClusters();
            RebuildNav();
            RebuildRows();
        };

        _tools.Items.AddRange(new ToolStripItem[]
        {
            _openBtn, _revealBtn, new ToolStripSeparator(), _groupBtn, _removeFromGroupBtn, _moveBtn, _undoBtn, _renameBtn, _deleteBtn, _threshold,
        });
        _undoBtn.Visible = false;
    }

    private void BuildMenus()
    {
        var open = _rowMenu.Items.Add("Aç", MenuIcon(Theme.Glyph.Open), (_, _) => WithCurrent(OpenDoc));
        open.Font = new Font(open.Font, FontStyle.Bold);
        _rowMenu.Items.Add("Klasörde göster", MenuIcon(Theme.Glyph.FolderOpen), (_, _) => WithCurrent(d => Run(() => Shell.RevealInExplorer(d.Path))));
        _rowMenu.Items.Add("Yolu kopyala", MenuIcon(Theme.Glyph.Copy), (_, _) => WithCurrent(d => Run(() => Clipboard.SetText(d.Path))));
        _rowMenu.Items.Add(new ToolStripSeparator());
        var similar = _rowMenu.Items.Add("Buna benzeyenleri göster", MenuIcon(Theme.Glyph.Search), (_, _) => WithCurrent(d => ShowSimilarTo(d.Id)));
        var clusterToGroup = _rowMenu.Items.Add("Bu kümeyi grup yap…", MenuIcon(Theme.Glyph.Add), (_, _) => ClusterToGroup());
        var addMenu = new ToolStripMenuItem("Gruba ekle", MenuIcon(Theme.Glyph.Tag));
        addMenu.DropDownOpening += (_, _) => FillGroupMenu(addMenu.DropDownItems);
        addMenu.DropDownItems.Add("…");   // alt menü oku görünsün; açılırken doldurulur
        _rowMenu.Items.Add(addMenu);
        var remove = _rowMenu.Items.Add("Bu gruptan çıkar", MenuIcon(Theme.Glyph.Cancel), (_, _) => RemoveFromGroup());
        _rowMenu.Items.Add(new ToolStripSeparator());
        var move = _rowMenu.Items.Add("Taşı…", MenuIcon(Theme.Glyph.Move), (_, _) => MoveDocs(SelectedDocs(), null));
        var rename = _rowMenu.Items.Add("Yeniden adlandır", MenuIcon(Theme.Glyph.Rename), (_, _) => RenameCurrent());
        var delete = _rowMenu.Items.Add("Geri Dönüşüm Kutusu'na taşı", MenuIcon(Theme.Glyph.Delete, Theme.Danger), (_, _) => DeleteDocs());

        _rowMenu.Opening += (_, e) =>
        {
            var current = _list.CurrentItem();
            bool clusterHeader = current is HeaderRow { Tag: SimCluster };
            bool doc = current is DocRow;
            if (!clusterHeader && !doc)
            {
                e.Cancel = true;   // boş yer ya da sıradan bölüm başlığı: gösterilecek komut yok
                return;
            }
            foreach (ToolStripItem item in _rowMenu.Items) item.Visible = doc;
            clusterToGroup.Visible = clusterHeader || (doc && _view.Kind == ViewKind.Similar);
            remove.Visible = doc && _view.Kind == ViewKind.Group;
            similar.Visible = doc;
            rename.Enabled = SelectedDocs().Count == 1;
            move.Enabled = delete.Enabled = _phase == Phase.None;
        };
    }

    // ================================================================ veri ve görünümler

    /// <summary>Kitaplıktan belgeleri ve grupları yeniden alır, ağacı ve listeyi baştan kurar.</summary>
    private void ReloadAll()
    {
        _versionSeen = _lib.Version;
        _docs = _lib.Snapshot();
        _byId = _docs.ToDictionary(d => d.Id);
        _groups = _lib.Groups();
        _groupNames = new Dictionary<long, string>();
        foreach (var g in _groups)
        {
            foreach (long id in g.DocIds)
                _groupNames[id] = _groupNames.TryGetValue(id, out var names) ? names + ", " + g.Name : g.Name;
        }
        RebuildNav();
        RebuildRows();
        _header.SetSubtitle(_docs.Count == 0 ? "Henüz belge yok" : $"{Bicim.Sayi(_docs.Count)} belge  ·  {Bicim.Boyut(_docs.Sum(d => d.Size))}");
    }

    private void RebuildNav()
    {
        _navLoading = true;
        var topKey = _nav.TopNode?.Tag as ViewKey;   // kaydırma yeri korunsun
        _nav.BeginUpdate();
        _nav.Nodes.Clear();

        TreeNode Node(TreeNodeCollection parent, string text, ViewKey key)
        {
            var n = parent.Add(text);
            n.Tag = key;
            return n;
        }

        Node(_nav.Nodes, $"Tüm belgeler ({Bicim.Sayi(_docs.Count)})", new ViewKey(ViewKind.All));
        // Türler: yalnızca birden çok tür varsa (ya da seçiliyse) gösterilir.
        var byKind = _docs.GroupBy(d => DocKinds.Of(d.Path)?.Key ?? DocKinds.Pdf).ToDictionary(g => g.Key, g => g.Count());
        if (byKind.Count > 1 || _settings.Kinds.Count > 1)
        {
            var kindsNode = Node(_nav.Nodes, $"Türler ({byKind.Count})", new ViewKey(ViewKind.Kinds));
            foreach (var kind in DocKinds.All)
                if (byKind.TryGetValue(kind.Key, out int n)) Node(kindsNode.Nodes, $"{kind.Name} ({Bicim.Sayi(n)})", new ViewKey(ViewKind.Kind, Path: kind.Key));
        }
        if (_query != null)
        {
            int found = _search == null ? 0 : _search.Hits.Keys.Union(_search.NameHits).Count(_byId.ContainsKey);
            Node(_nav.Nodes, $"Arama sonuçları ({Bicim.Sayi(found)})", new ViewKey(ViewKind.Search));
        }
        string simText = _sim == null
            ? (_simBuilding ? "Benzer içerikler (hesaplanıyor…)" : "Benzer içerikler")
            : $"Benzer içerikler ({Bicim.Sayi(_clusters.Count)} küme)";
        Node(_nav.Nodes, simText, new ViewKey(ViewKind.Similar));
        if (_view.Kind == ViewKind.SimilarTo && _byId.TryGetValue(_view.Id, out var pivot))
            Node(_nav.Nodes, "Benzerleri: " + pivot.Name, _view);

        var groupsNode = Node(_nav.Nodes, $"Gruplarım ({_groups.Count})", new ViewKey(ViewKind.Groups));
        foreach (var g in _groups)
            Node(groupsNode.Nodes, $"{g.Name} ({g.DocIds.Count(_byId.ContainsKey)})", new ViewKey(ViewKind.Group, g.Id));
        Node(groupsNode.Nodes, $"Gruplanmamış ({Bicim.Sayi(_docs.Count(d => !_groupNames.ContainsKey(d.Id)))})", new ViewKey(ViewKind.Ungrouped));

        int folderCount = _docs.Select(d => d.Dir).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var foldersNode = Node(_nav.Nodes, $"Klasörler ({Bicim.Sayi(folderCount)})", new ViewKey(ViewKind.Folders));
        AddFolderTree(foldersNode);

        int noText = _docs.Count(d => d.Status == DocStatus.NoText);
        int errors = _docs.Count(d => d.Status == DocStatus.Error);
        if (noText + errors > 0)
        {
            var problems = Node(_nav.Nodes, $"Sorunlu dosyalar ({Bicim.Sayi(noText + errors)})", new ViewKey(ViewKind.Problems));
            if (noText > 0) Node(problems.Nodes, $"Metni olmayanlar ({Bicim.Sayi(noText)})", new ViewKey(ViewKind.NoText));
            if (errors > 0) Node(problems.Nodes, $"Okunamayanlar ({Bicim.Sayi(errors)})", new ViewKey(ViewKind.Errors));
        }

        // Dallar: "Gruplarım" ve "Klasörler" açık gelir, klasör azsa ilk düzey de; kullanıcının elle açıp
        // kapattıkları ise olduğu gibi kalır.
        void ApplyExpansion(TreeNodeCollection nodes, bool topFolders)
        {
            foreach (TreeNode n in nodes)
            {
                if (n.Nodes.Count == 0 || n.Tag is not ViewKey key) continue;
                bool byDefault = key.Kind is ViewKind.Groups or ViewKind.Folders or ViewKind.Kinds || (topFolders && folderCount <= 40);
                if (_navExpanded.Contains(key) || (byDefault && !_navCollapsed.Contains(key))) n.Expand();
                ApplyExpansion(n.Nodes, topFolders: key.Kind == ViewKind.Folders);
            }
        }
        ApplyExpansion(_nav.Nodes, topFolders: false);

        // Seçili görünümü geri bul; artık yoksa (silinen grup, boşalan klasör) "Tüm belgeler"e dön.
        var selected = FindNode(_nav.Nodes, _view);
        if (selected == null)
        {
            _view = new ViewKey(ViewKind.All);
            selected = _nav.Nodes[0];
        }
        _nav.SelectedNode = selected;
        _nav.EndUpdate();
        var top = topKey == null ? null : FindNode(_nav.Nodes, topKey);
        bool reachable = top != null;   // kapalı bir dalın içindeyse en üste alınamaz (dalı açmak gerekirdi)
        for (var parent = top?.Parent; parent != null && reachable; parent = parent.Parent) reachable = parent.IsExpanded;
        if (reachable) _nav.TopNode = top;
        else selected.EnsureVisible();
        _navLoading = false;
    }

    private sealed class FolderNode
    {
        public string Name = "";
        public string FullPath = "";
        /// <summary>Bu klasörde ve alt klasörlerinde kaç belge var.</summary>
        public int Total;
        /// <summary>Doğrudan bu klasörün içinde belge var mı.</summary>
        public bool HasDirect;
        public readonly Dictionary<string, FolderNode> Children = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Belge bulunan klasörleri ağaç olarak ekler; bir klasöre tıklayınca alt klasörleriyle birlikte gösterilir.</summary>
    private void AddFolderTree(TreeNode parent)
    {
        var root = new FolderNode();
        foreach (var d in _docs)
        {
            string dir = d.Dir;
            string drive = Path.GetPathRoot(dir) ?? "";
            var parts = new List<string> { drive.TrimEnd('\\') };
            parts.AddRange(dir[drive.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries));
            var node = root;
            string path = "";
            for (int i = 0; i < parts.Count; i++)
            {
                path = i == 0 ? drive : Path.Combine(path, parts[i]);
                if (!node.Children.TryGetValue(parts[i], out var child))
                    node.Children[parts[i]] = child = new FolderNode { Name = parts[i], FullPath = path };
                child.Total++;
                node = child;
            }
            node.HasDirect = true;
        }
        foreach (var child in root.Children.Values.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
            AddFolder(parent.Nodes, child);
    }

    private static void AddFolder(TreeNodeCollection nodes, FolderNode folder)
    {
        // İçinde belge olmayan, tek alt klasörlü zincirler tek satırda birleştirilir: C:\Users\Ayse\Belgeler
        string label = folder.Name;
        while (!folder.HasDirect && folder.Children.Count == 1)
        {
            folder = folder.Children.Values.First();
            label += "\\" + folder.Name;
        }
        var node = nodes.Add($"{label} ({folder.Total})");
        node.Tag = new ViewKey(ViewKind.Folder, Path: folder.FullPath);
        node.ToolTipText = folder.FullPath;
        foreach (var child in folder.Children.Values.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
            AddFolder(node.Nodes, child);
    }

    private static bool InFolder(PdfDoc doc, string? folder)
    {
        if (folder == null) return false;
        string prefix = folder.EndsWith('\\') ? folder : folder + "\\";
        return string.Equals(doc.Dir, folder, StringComparison.OrdinalIgnoreCase)
               || doc.Dir.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static TreeNode? FindNode(TreeNodeCollection nodes, ViewKey key)
    {
        foreach (TreeNode n in nodes)
        {
            if (n.Tag is ViewKey k && k == key) return n;
            var inner = FindNode(n.Nodes, key);
            if (inner != null) return inner;
        }
        return null;
    }

    private void SetView(ViewKey key)
    {
        if (key == _view) return;
        bool wasSimilarTo = _view.Kind == ViewKind.SimilarTo;
        _view = key;
        if (key.Kind is ViewKind.Similar or ViewKind.SimilarTo) EnsureSimilarity();
        if (wasSimilarTo) RebuildNav();   // geçici "Benzerleri: …" düğümü kalksın
        RebuildRows();
    }

    private DocRow Row(PdfDoc doc) => new(doc) { Groups = _groupNames.GetValueOrDefault(doc.Id, "") };

    /// <summary>Seçili görünüme göre listeyi kurar.</summary>
    private void RebuildRows()
    {
        var rows = new List<ListRow>();
        string empty = "Burada gösterilecek belge yok.";

        void Section(string title, IEnumerable<PdfDoc> docs, object? tag = null)
        {
            var list = Sorted(docs).ToList();
            if (list.Count == 0) return;
            rows.Add(new HeaderRow { Text = $"{title}  ·  {Bicim.Sayi(list.Count)} belge", Tag = tag });
            rows.AddRange(list.Select(Row));
        }

        switch (_view.Kind)
        {
            case ViewKind.All:
                rows.AddRange(Sorted(_docs).Select(Row));
                if (_docs.Count == 0) empty = _phase == Phase.None
                    ? "Henüz belge bulunmadı. \"Yeniden tara\" ile bilgisayarınızdaki belgeleri bulabilirsiniz."
                    : "Belgeler aranıyor…";
                break;

            case ViewKind.Kinds:
                foreach (var kind in DocKinds.All) Section(kind.Name, _docs.Where(d => (DocKinds.Of(d.Path)?.Key ?? DocKinds.Pdf) == kind.Key));
                break;

            case ViewKind.Kind:
                rows.AddRange(Sorted(_docs.Where(d => (DocKinds.Of(d.Path)?.Key ?? DocKinds.Pdf) == _view.Path)).Select(Row));
                break;

            case ViewKind.Search:
                BuildSearchRows(rows);
                empty = "Aramayla eşleşen belge yok.";
                break;

            case ViewKind.Similar:
                BuildSimilarRows(rows);
                empty = _sim == null
                    ? "Benzer içerikler hesaplanıyor…"
                    : "Bu eşikte birbirine benzeyen belge bulunamadı. Araç çubuğundan daha gevşek bir benzerlik seçebilirsiniz.";
                break;

            case ViewKind.SimilarTo:
                BuildSimilarToRows(rows);
                empty = "Benzerleri hesaplanıyor…";
                break;

            case ViewKind.Groups:
                foreach (var g in _groups) Section(g.Name, g.DocIds.Select(id => _byId.GetValueOrDefault(id)).OfType<PdfDoc>());
                empty = "Henüz grup yok. Belgeleri seçip \"Gruba ekle\" ile kendi gruplarınızı oluşturabilirsiniz.";
                break;

            case ViewKind.Group:
                var group = _groups.FirstOrDefault(g => g.Id == _view.Id);
                if (group != null) rows.AddRange(Sorted(group.DocIds.Select(id => _byId.GetValueOrDefault(id)).OfType<PdfDoc>()).Select(Row));
                empty = "Bu grup boş. Belgeleri seçip \"Gruba ekle\" ile buraya koyabilirsiniz.";
                break;

            case ViewKind.Ungrouped:
                rows.AddRange(Sorted(_docs.Where(d => !_groupNames.ContainsKey(d.Id))).Select(Row));
                empty = "Bütün belgeler bir gruba konmuş.";
                break;

            case ViewKind.Folders:
                foreach (var f in _docs.GroupBy(d => d.Dir, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
                    Section(f.Key, f);
                break;

            case ViewKind.Folder:
                rows.AddRange(Sorted(_docs.Where(d => InFolder(d, _view.Path))).Select(Row));
                break;

            case ViewKind.Problems:
                Section("Metni olmayanlar (taranmış sayfa olabilir; içinde arama yapılamaz)", _docs.Where(d => d.Status == DocStatus.NoText));
                Section("Okunamayanlar", _docs.Where(d => d.Status == DocStatus.Error));
                break;

            case ViewKind.NoText:
                rows.AddRange(Sorted(_docs.Where(d => d.Status == DocStatus.NoText)).Select(Row));
                break;

            case ViewKind.Errors:
                rows.AddRange(Sorted(_docs.Where(d => d.Status == DocStatus.Error)).Select(Row));
                break;
        }

        // "Bilgi" sütunu yalnızca söyleyecek bir şeyi olan görünümlerde açılır: alıntı, benzerlik, okunma durumu.
        // Öbür görünümlerde birkaç sorunlu dosya için koca bir sütun boş durmasın diye durum "Başlık" sütununa yazılır.
        bool info = _view.Kind is ViewKind.Search or ViewKind.Similar or ViewKind.SimilarTo or ViewKind.Problems or ViewKind.NoText or ViewKind.Errors
                    || _phase != Phase.None;
        foreach (var r in rows.OfType<DocRow>()) r.StatusInTitle = !info;
        _list.SetColumnVisible(1, info);
        _list.SetEmptyText(empty, _view.Kind switch
        {
            ViewKind.Search => Theme.Glyph.Search,
            ViewKind.Similar or ViewKind.SimilarTo => Theme.Glyph.Copy,
            ViewKind.Groups or ViewKind.Group or ViewKind.Ungrouped => Theme.Glyph.Tag,
            _ => Theme.Glyph.Document,
        });
        _list.SetRows(rows);
        // Aramada ilk sonuç seçili gelsin: aranan kelimenin geçtiği yerler alttaki panelde hemen görünür.
        if (_view.Kind == ViewKind.Search && rows.Count > 0) _list.SelectRow(0);
        _threshold.Visible = _view.Kind == ViewKind.Similar;
        ShowDetail();
        UpdateActions();
    }

    private void BuildSearchRows(List<ListRow> rows)
    {
        if (_search == null) return;
        var search = _search;
        var query = _query!;
        var docs = _docs.Where(d => search.Hits.ContainsKey(d.Id) || search.NameHits.Contains(d.Id));
        // Varsayılan sıra: içeriğinde en çok geçen en üstte; yalnızca adında geçenler sonda.
        docs = _sortColumn >= 0
            ? Sorted(docs)
            : docs.OrderByDescending(d => search.Hits.TryGetValue(d.Id, out var h) ? h.Score : -1).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase);
        foreach (var d in docs)
        {
            var row = Row(d);
            row.LazyInfo = r => SearchInfo(r.Doc, search, query);
            rows.Add(row);
        }
    }

    private string SearchInfo(PdfDoc doc, SearchResult search, SearchQuery query)
    {
        if (!search.Hits.TryGetValue(doc.Id, out var hit)) return "Adında ya da başlığında geçiyor";
        int page = hit.Pages[0];
        string text = _lib.PageTexts(doc.Id, new[] { page }).GetValueOrDefault(page, "");
        var matches = query.FindMatches(TextFold.Fold(text), 20);
        string where = hit.PageCount == 1 ? $"s. {page}" : $"{Bicim.Sayi(hit.PageCount)} sayfada";
        return $"{where}:  {Snippet.Around(text, matches, 0, before: 30, after: 110).Text}";
    }

    private void BuildSimilarRows(List<ListRow> rows)
    {
        if (_sim == null) return;
        var sim = _sim;
        foreach (var c in _clusters)
        {
            var members = c.Members.Where(m => _byId.ContainsKey(m.Id)).ToList();
            if (members.Count < 2) continue;
            string title = c.Kind switch
            {
                ClusterKind.SameFile => $"Aynı dosya, farklı ad ya da yer  ·  {members.Count} kopya",
                ClusterKind.SameText => $"Aynı metin, farklı dosya  ·  {members.Count} belge",
                _ => $"Benzer içerik  ·  {members.Count} belge  ·  en az %{c.MinSim * 100:0} benzer",
            };
            rows.Add(new HeaderRow { Text = title, Tag = c });
            long center = members[0].Id;
            for (int i = 0; i < members.Count; i++)
            {
                var (id, s) = members[i];
                var row = Row(_byId[id]);
                if (i == 0) row.Info = "Kümenin merkezi";
                else row.LazyInfo = _ => RelationText(sim, center, id, s);
                rows.Add(row);
            }
        }
    }

    private void BuildSimilarToRows(List<ListRow> rows)
    {
        if (_sim == null || !_byId.TryGetValue(_view.Id, out var pivot)) return;
        var sim = _sim;
        var near = sim.Neighbors(pivot.Id).Where(n => _byId.ContainsKey(n.Id)).ToList();
        rows.Add(new HeaderRow { Text = near.Count == 0 ? "Bu belgeye benzeyen başka belge bulunamadı" : $"Bu belgeye benzeyenler  ·  {near.Count} belge" });
        var first = Row(pivot);
        first.Info = "Karşılaştırılan belge";
        rows.Add(first);
        foreach (var (id, s) in near)
        {
            var row = Row(_byId[id]);
            row.LazyInfo = _ => RelationText(sim, pivot.Id, id, s);
            rows.Add(row);
        }
    }

    private static string RelationText(SimilarityModel sim, long center, long id, float similarity)
    {
        switch (sim.Relation(center, id))
        {
            case ClusterKind.SameFile: return "Aynı dosya";
            case ClusterKind.SameText: return "Aynı metin";
        }
        var shared = sim.SharedTerms(center, id, 6);
        string text = $"%{similarity * 100:0} benzer";
        return shared.Count > 0 ? text + "  ·  ortak: " + string.Join(", ", shared) : text;
    }

    private IEnumerable<PdfDoc> Sorted(IEnumerable<PdfDoc> docs)
    {
        var text = StringComparer.CurrentCultureIgnoreCase;
        IOrderedEnumerable<PdfDoc> ordered = _sortColumn switch
        {
            1 => docs.OrderBy(d => (int)d.Status),
            2 => docs.OrderBy(d => d.Title ?? "", text),
            3 => docs.OrderBy(d => d.Pages),
            4 => docs.OrderBy(d => d.Size),
            5 => docs.OrderBy(d => d.MTime),
            6 => docs.OrderBy(d => d.Dir, text),
            7 => docs.OrderBy(d => _groupNames.GetValueOrDefault(d.Id, ""), text),
            _ => docs.OrderBy(d => d.Name, text),
        };
        return _sortColumn >= 0 && !_sortAscending ? ordered.Reverse() : ordered;
    }

    private void SortBy(int column)
    {
        if (column < 0) return;
        if (_sortColumn == column) _sortAscending = !_sortAscending;
        else
        {
            _sortColumn = column;
            _sortAscending = true;
        }
        _list.SetSortGlyph(column, _sortAscending ? SortOrder.Ascending : SortOrder.Descending);
        RebuildRows();
    }

    // ================================================================ arama

    private void RunSearch()
    {
        var query = SearchQuery.Parse(_searchBox.Text);
        int seq = ++_searchSeq;
        if (query.IsEmpty)
        {
            bool was = _query != null;
            _query = null;
            _search = null;
            _searchBox.SetHint("");
            if (was)
            {
                if (_view.Kind == ViewKind.Search) _view = _viewBeforeSearch;
                RebuildNav();
                RebuildRows();
            }
            return;
        }

        Task.Run(() => _lib.Search(query)).ContinueWith(t =>
        {
            if (seq != _searchSeq || IsDisposed || t.IsFaulted) return;   // bu arada yeni bir şey yazıldı
            ApplySearch(query, t.Result);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void ApplySearch(SearchQuery query, SearchResult result)
    {
        if (_view.Kind != ViewKind.Search) _viewBeforeSearch = _view;
        _query = query;
        _search = result;
        _view = new ViewKey(ViewKind.Search);
        int total = result.Hits.Keys.Union(result.NameHits).Count(_byId.ContainsKey);
        _searchBox.SetHint(total == 0 ? "Sonuç yok" : $"{Bicim.Sayi(total)} belgede bulundu");
        RebuildNav();
        RebuildRows();
    }

    // ================================================================ benzerlik

    private void RecomputeClusters()
    {
        _clusters = _sim?.Clusters(_settings.Threshold / 100f) ?? new List<SimCluster>();
    }

    /// <summary>Benzerlik modeli yoksa ya da eskidiyse arka planda yeniden hesaplar.</summary>
    private async void EnsureSimilarity()
    {
        if (_simBuilding || _phase != Phase.None || (!_simStale && _sim != null)) return;
        _simBuilding = true;
        _simStale = false;
        if (_sim == null) RebuildNav();
        try
        {
            var model = await Task.Run(() => _lib.BuildSimilarity());
            if (IsDisposed) return;
            _sim = model;
            RecomputeClusters();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            _status.Text = "Benzerlik hesaplanamadı: " + e.Message;
        }
        finally
        {
            _simBuilding = false;
        }
        RebuildNav();
        if (_view.Kind is ViewKind.Similar or ViewKind.SimilarTo) RebuildRows();
    }

    private void ShowSimilarTo(long docId)
    {
        _view = new ViewKey(ViewKind.SimilarTo, docId);
        EnsureSimilarity();
        RebuildNav();
        RebuildRows();
    }

    // ================================================================ tarama ve içerik okuma

    private async void StartScan()
    {
        if (_phase != Phase.None) return;
        var roots = _settings.Scan.ActiveRoots();
        if (roots.Count == 0)
        {
            Ui.Info(this, "Taranacak en az bir yer seçin (Ayarlar).", Program.AppName);
            return;
        }

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var scanStatus = _scanStatus = new ScanStatus();
        var indexProgress = _indexProgress = new IndexProgress();
        _phase = Phase.Listing;
        _scanBtn.Text = "Durdur";
        _scanBtn.Glyph = Theme.Glyph.Stop;
        _settingsBtn.Enabled = false;
        _progress.Style = ProgressBarStyle.Marquee;
        _progress.Visible = true;
        string outcome;
        try
        {
            var summary = await Task.Run(() => _lib.Sync(_settings.Scan, roots, scanStatus, token, DocKinds.Extensions(_settings.Kinds)));
            ReloadAll();
            _phase = Phase.Indexing;
            _indexStartMs = 0;
            await Task.Run(() => _lib.IndexPending(indexProgress, token));
            outcome = Describe(summary, indexProgress);
        }
        catch (OperationCanceledException)
        {
            outcome = "Tarama durduruldu. Kalan belgeler bir sonraki taramada okunur.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or AggregateException)
        {
            outcome = "Tarama tamamlanamadı: " + (e.InnerException ?? e).Message;
        }
        finally
        {
            _phase = Phase.None;
            _cts?.Dispose();
            _cts = null;
        }
        if (IsDisposed) return;
        if (_closing)
        {
            Close();   // kapanış, arka plandaki iş düzgünce durana kadar bekletilmişti
            return;
        }

        _scanBtn.Text = "Yeniden tara";
        _scanBtn.Glyph = Theme.Glyph.Refresh;
        _settingsBtn.Enabled = true;
        _progress.Visible = false;
        _simStale = true;
        ReloadAll();
        _status.Text = outcome;
        if (_query != null) RunSearch();   // yeni okunan içerik arama sonucuna girsin
        EnsureSimilarity();
    }

    private static string Describe(SyncSummary s, IndexProgress p)
    {
        var parts = new List<string> { $"{Bicim.Sayi(s.Found)} belge bulundu" };
        if (s.Added > 0) parts.Add($"{Bicim.Sayi(s.Added)} yeni");
        if (s.Changed > 0) parts.Add($"{Bicim.Sayi(s.Changed)} değişmiş");
        if (s.Moved > 0) parts.Add($"{Bicim.Sayi(s.Moved)} taşınmış");
        if (s.Removed > 0) parts.Add($"{Bicim.Sayi(s.Removed)} silinmiş");
        if (p.Failed > 0) parts.Add($"{Bicim.Sayi(p.Failed)} okunamadı");
        return "Tarama bitti: " + string.Join(", ", parts) + ".";
    }

    private void OnTimer()
    {
        switch (_phase)
        {
            case Phase.Listing:
                _status.Text = $"Belgeler aranıyor…  {Bicim.Sayi(Interlocked.Read(ref _scanStatus.FilesSeen))} bulundu  ·  {_scanStatus.CurrentPath}";
                break;
            case Phase.Indexing:
                int total = _indexProgress.Total, done = _indexProgress.Done;
                long bytesTotal = Interlocked.Read(ref _indexProgress.BytesTotal), bytesDone = Interlocked.Read(ref _indexProgress.BytesDone);
                if (_indexStartMs == 0) _indexStartMs = Environment.TickCount64;
                string remaining = "";
                if (total > 0)
                {
                    // Küçük dosyalar önce okunur; çubuk ve kalan süre bu yüzden sayıya değil boyuta göre ilerler.
                    _progress.Style = ProgressBarStyle.Blocks;
                    _progress.Value = bytesTotal > 0 ? (int)Math.Clamp(bytesDone * 1000 / bytesTotal, 0, 1000) : 0;
                    long elapsedMs = Environment.TickCount64 - _indexStartMs;
                    if (elapsedMs >= 10_000 && bytesDone > 0 && bytesTotal > bytesDone)
                    {
                        int minutes = (int)Math.Ceiling(elapsedMs / 60000.0 * (bytesTotal - bytesDone) / bytesDone);
                        remaining = minutes < 60 ? $"  ·  yaklaşık {minutes} dk kaldı" : $"  ·  yaklaşık {minutes / 60} sa {minutes % 60} dk kaldı";
                    }
                }
                _status.Text = $"İçerikler okunuyor (arama şimdiden kullanılabilir)…  {Bicim.Sayi(done)} / {Bicim.Sayi(total)}{remaining}  ·  {Path.GetFileName(_indexProgress.Current)}";
                // Satır kümesi aynı, yalnızca durumlar değişti: listeyi baştan kurmadan yeniden çiz.
                if (_lib.Version != _versionSeen)
                {
                    _versionSeen = _lib.Version;
                    _list.RefreshRows();
                }
                break;
        }
    }

    // ================================================================ ayrıntı paneli

    private void AppendDetail(string text, Font? font = null, Color? color = null, Color? back = null)
    {
        _detail.SelectionStart = _detail.TextLength;
        _detail.SelectionLength = 0;
        _detail.SelectionFont = font ?? _detail.Font;
        _detail.SelectionColor = color ?? Theme.Text;
        _detail.SelectionBackColor = back ?? _detail.BackColor;
        _detail.AppendText(text);
    }

    private void ShowDetail()
    {
        _detail.Clear();
        if (_list.CurrentItem() is not DocRow row || _list.SelectedRows.Count == 0)
        {
            AppendDetail(_docs.Count == 0 ? "" : "Ayrıntısını görmek için bir belge seçin.", color: Theme.Faint);
            return;
        }
        var doc = row.Doc;
        var gray = Theme.Muted;

        AppendDetail(doc.Name + "\n", _titleFont);
        if (!string.IsNullOrEmpty(doc.Title)) AppendDetail(doc.Title + (string.IsNullOrEmpty(doc.Author) ? "" : "  ·  " + doc.Author) + "\n");
        var facts = new List<string> { doc.Dir };
        if (doc.Pages > 0) facts.Add($"{doc.Pages} sayfa");
        facts.Add(Bicim.Boyut(doc.Size));
        facts.Add(Bicim.Tarih(doc.ModifiedUtc));
        if (_groupNames.TryGetValue(doc.Id, out var groups)) facts.Add("Grup: " + groups);
        AppendDetail(string.Join("  ·  ", facts) + "\n", color: gray);
        string status = DocRow.StatusText(doc);
        if (status.Length > 0) AppendDetail(status + "\n", color: Theme.Warn);

        if (_view.Kind == ViewKind.Search && _query != null && _search != null && _search.Hits.TryGetValue(doc.Id, out var hit))
        {
            AppendDetail($"\nAranan, {Bicim.Sayi(hit.PageCount)} sayfada geçiyor:\n", _boldFont);
            var pages = hit.Pages.Take(40).ToList();
            var texts = _lib.PageTexts(doc.Id, pages);
            foreach (int page in pages)
            {
                if (!texts.TryGetValue(page, out var text)) continue;
                var matches = _query.FindMatches(TextFold.Fold(text), 50);
                if (matches.Count == 0) continue;
                AppendDetail($"Sayfa {page}   ", _boldFont, Theme.Accent);
                AppendSnippet(Snippet.Around(text, matches, 0, before: 90, after: 260));
                AppendDetail("\n");
            }
            if (hit.PageCount > pages.Count) AppendDetail($"… ve {Bicim.Sayi(hit.PageCount - pages.Count)} sayfa daha\n", color: gray);
        }
        else if (doc.Status == DocStatus.Ok)
        {
            string preview = string.Join(" ", _lib.PageTexts(doc.Id, limit: 2).OrderBy(kv => kv.Key).Select(kv => kv.Value)).Replace('\n', ' ');
            if (preview.Length > 900) preview = preview[..900] + "…";
            if (preview.Length > 0)
            {
                AppendDetail("\nBaşlangıcı:  ", _boldFont);
                AppendDetail(preview + "\n", color: Color.FromArgb(62, 70, 86));
            }
        }

        if (_sim != null)
        {
            var near = _sim.Neighbors(doc.Id).Where(n => _byId.ContainsKey(n.Id)).Take(6).ToList();
            if (near.Count > 0)
            {
                AppendDetail("\nBenzerleri:  ", _boldFont);
                AppendDetail(string.Join("   ·   ", near.Select(n => $"{_byId[n.Id].Name} (%{n.Sim * 100:0})")) + "\n");
            }
        }
        _detail.SelectionStart = 0;
        _detail.ScrollToCaret();
    }

    private void AppendSnippet(Snippet s)
    {
        int at = 0;
        foreach (var (start, length) in s.Highlights)
        {
            if (start < at || start + length > s.Text.Length) continue;
            AppendDetail(s.Text[at..start]);
            AppendDetail(s.Text.Substring(start, length), _boldFont, back: Color.FromArgb(255, 233, 140));
            at = start + length;
        }
        AppendDetail(s.Text[at..]);
    }

    // ================================================================ işlemler

    private List<PdfDoc> SelectedDocs() => _list.SelectedItems().OfType<DocRow>().Select(r => r.Doc).ToList();

    private void WithCurrent(Action<PdfDoc> action)
    {
        if (_list.CurrentItem() is DocRow row) action(row.Doc);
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

    private void OpenDoc(PdfDoc doc)
    {
        if (!File.Exists(doc.Path))
        {
            Ui.Warn(this, "Dosya yerinde değil; taşınmış ya da silinmiş olabilir. \"Yeniden tara\" ile liste güncellenir.\n\n" + doc.Path, Program.AppName);
            return;
        }
        Run(() => Shell.Open(doc.Path));
    }

    private void UpdateActions()
    {
        int n = SelectedDocs().Count;
        _openBtn.Enabled = _revealBtn.Enabled = _renameBtn.Enabled = n == 1;
        _groupBtn.Enabled = _moveBtn.Enabled = _deleteBtn.Enabled = n > 0;
        _removeFromGroupBtn.Visible = _view.Kind == ViewKind.Group;
        _removeFromGroupBtn.Enabled = n > 0;
        _undoBtn.Visible = _lastMove != null;
    }

    private void FillGroupMenu(ToolStripItemCollection items)
    {
        items.Clear();
        var docs = SelectedDocs();
        foreach (var g in _groups)
        {
            long id = g.Id;
            items.Add(g.Name, null, (_, _) => AddToGroup(id, docs));
        }
        if (_groups.Count > 0) items.Add(new ToolStripSeparator());
        items.Add("Yeni grup…", null, (_, _) => NewGroup(docs, null));
    }

    private void AddToGroup(long groupId, List<PdfDoc> docs)
    {
        if (docs.Count == 0) return;
        _lib.AddToGroup(groupId, docs.Select(d => d.Id).ToList());
        ReloadAll();
        var name = _groups.FirstOrDefault(g => g.Id == groupId)?.Name;
        _status.Text = $"{Bicim.Sayi(docs.Count)} belge \"{name}\" grubuna eklendi.";
    }

    private void NewGroup(List<PdfDoc> docs, string? suggestion)
    {
        string? name = Ui.Prompt(this, "Yeni grup", "Grubun adı:", suggestion ?? "");
        if (name == null) return;
        long id = _lib.CreateGroup(name);
        if (docs.Count > 0) _lib.AddToGroup(id, docs.Select(d => d.Id).ToList());
        ReloadAll();
        _status.Text = docs.Count > 0 ? $"{Bicim.Sayi(docs.Count)} belge \"{name}\" grubuna eklendi." : $"\"{name}\" grubu oluşturuldu.";
    }

    /// <summary>Benzer içerik kümesinin tamamını, kullanıcının vereceği adla bir gruba çevirir.</summary>
    private void ClusterToGroup()
    {
        // Üzerinde durulan satırın kümesi: başlıksa kendisi, dosyaysa yukarı doğru ilk başlık.
        var items = _list.Items;
        int at = -1;
        var current = _list.CurrentItem();
        for (int i = 0; i < items.Count; i++)
            if (ReferenceEquals(items[i], current)) { at = i; break; }
        while (at >= 0 && items[at] is not HeaderRow) at--;
        if (at < 0 || items[at] is not HeaderRow { Tag: SimCluster cluster }) return;
        var docs = cluster.Members.Select(m => _byId.GetValueOrDefault(m.Id)).OfType<PdfDoc>().ToList();
        string suggestion = docs.Count > 0 ? docs[0].Title ?? Path.GetFileNameWithoutExtension(docs[0].Name) : "";
        NewGroup(docs, suggestion.Length > 60 ? suggestion[..60] : suggestion);
    }

    private void RemoveFromGroup()
    {
        if (_view.Kind != ViewKind.Group) return;
        var docs = SelectedDocs();
        if (docs.Count == 0) return;
        _lib.RemoveFromGroup(_view.Id, docs.Select(d => d.Id).ToList());
        ReloadAll();
        _status.Text = $"{Bicim.Sayi(docs.Count)} belge gruptan çıkarıldı (dosyalar yerinde duruyor).";
    }

    private void MoveDocs(List<PdfDoc> docs, string? suggestedSubfolder)
    {
        if (docs.Count == 0) return;
        if (_phase != Phase.None)
        {
            Ui.Info(this, "Tarama sürerken dosya taşınamaz. Tarama bitince ya da durdurunca yeniden deneyin.", Program.AppName);
            return;
        }
        string initial = _settings.LastMoveFolder.Length > 0 ? _settings.LastMoveFolder
            : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        using var dlg = new MoveDialog(docs.Count, initial, suggestedSubfolder);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _settings.LastMoveFolder = dlg.BaseFolder;
        SaveSettings();

        Cursor = Cursors.WaitCursor;
        MoveResult result;
        try
        {
            result = _lib.Move(docs.Select(d => d.Id).ToList(), dlg.ResultPath);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
        if (result.Moved.Count > 0) _lastMove = result;
        ReloadAll();
        _status.Text = $"{Bicim.Sayi(result.Moved.Count)} belge şuraya taşındı: {dlg.ResultPath}";
        ReportFailures("taşınamadı", result.Failed);
    }

    private void UndoMove()
    {
        if (_lastMove == null || _phase != Phase.None) return;
        var result = _lib.UndoMove(_lastMove);
        _lastMove = null;
        ReloadAll();
        _status.Text = $"{Bicim.Sayi(result.Moved.Count)} belge eski yerine geri taşındı.";
        ReportFailures("geri taşınamadı", result.Failed);
    }

    private void ReportFailures(string what, List<(string Path, string Error)> failed)
    {
        if (failed.Count == 0) return;
        string lines = string.Join("\n", failed.Take(8).Select(f => $"{Path.GetFileName(f.Path)}: {f.Error}"));
        Ui.Warn(this, $"{Bicim.Sayi(failed.Count)} dosya {what}:\n\n{lines}" + (failed.Count > 8 ? "\n…" : ""), Program.AppName);
    }

    private void RenameCurrent()
    {
        var docs = SelectedDocs();
        if (docs.Count != 1 || _phase != Phase.None) return;
        var doc = docs[0];
        string? name = Ui.Prompt(this, "Yeniden adlandır", "Yeni ad:", Path.GetFileNameWithoutExtension(doc.Name));
        if (name == null) return;
        string? error = _lib.Rename(doc.Id, name);
        if (error != null)
        {
            Ui.Warn(this, error, Program.AppName);
            return;
        }
        ReloadAll();
    }

    private void DeleteDocs()
    {
        var docs = SelectedDocs();
        if (docs.Count == 0 || _phase != Phase.None) return;
        string what = docs.Count == 1 ? $"\"{docs[0].Name}\"" : $"{Bicim.Sayi(docs.Count)} belge ({Bicim.Boyut(docs.Sum(d => d.Size))})";
        if (!Ui.Confirm(this, $"{what} Geri Dönüşüm Kutusu'na taşınacak. İsterseniz oradan geri alabilirsiniz.\n\nDevam edilsin mi?", Program.AppName)) return;
        var failed = _lib.Recycle(docs.Select(d => d.Id).ToList(), Handle);
        _simStale = true;
        ReloadAll();
        _status.Text = $"{Bicim.Sayi(docs.Count - failed.Count)} belge Geri Dönüşüm Kutusu'na taşındı.";
        if (failed.Count > 0)
            Ui.Warn(this, $"{Bicim.Sayi(failed.Count)} dosya taşınamadı (kullanımda olabilir):\n\n" + string.Join("\n", failed.Take(8)), Program.AppName);
    }

    // ================================================================ sol ağacın menüsü

    private void ShowNavMenu(TreeNode node, Point location)
    {
        _navMenu.Items.Clear();
        if (node.Tag is not ViewKey key) return;
        switch (key.Kind)
        {
            case ViewKind.Groups:
                _navMenu.Items.Add("Yeni grup…", MenuIcon(Theme.Glyph.Add), (_, _) => NewGroup(new List<PdfDoc>(), null));
                break;
            case ViewKind.Group:
                var group = _groups.FirstOrDefault(g => g.Id == key.Id);
                if (group == null) return;
                _navMenu.Items.Add("Yeniden adlandır…", MenuIcon(Theme.Glyph.Rename), (_, _) => RenameGroup(group));
                _navMenu.Items.Add("Bu gruptakileri bir klasöre taşı…", MenuIcon(Theme.Glyph.Move), (_, _) =>
                    MoveDocs(group.DocIds.Select(id => _byId.GetValueOrDefault(id)).OfType<PdfDoc>().ToList(), group.Name));
                _navMenu.Items.Add(new ToolStripSeparator());
                _navMenu.Items.Add("Grubu sil (dosyalar durur)", MenuIcon(Theme.Glyph.Delete, Theme.Danger), (_, _) => DeleteGroup(group));
                break;
            case ViewKind.Folder:
                _navMenu.Items.Add("Klasörü Gezgin'de aç", MenuIcon(Theme.Glyph.FolderOpen), (_, _) => Run(() => Shell.Open(key.Path!)));
                _navMenu.Items.Add(new ToolStripSeparator());
                _navMenu.Items.Add("Bu klasörü taramalardan hariç tut", MenuIcon(Theme.Glyph.Cancel), (_, _) => ExcludeFolder(key.Path!)).Enabled = _phase == Phase.None;
                break;
            case ViewKind.Errors:
            case ViewKind.Problems:
                _navMenu.Items.Add("Okunamayanları yeniden dene", MenuIcon(Theme.Glyph.Refresh), (_, _) =>
                {
                    if (_lib.RetryFailed() > 0) StartScan();
                });
                break;
            default:
                return;
        }
        _navMenu.Show(_nav, location);
    }

    /// <summary>Klasörü kitaplığın dışına alır: içindeki belgeler listeden kalkar, dosyalara dokunulmaz.</summary>
    private void ExcludeFolder(string folder)
    {
        if (_phase != Phase.None) return;
        int count = _docs.Count(d => InFolder(d, folder));
        if (!Ui.Confirm(this,
                $"Bu klasör ve alt klasörleri artık taranmasın mı?\n\n{folder}\n\n" +
                $"İçindeki {Bicim.Sayi(count)} belge listeden kalkar; dosyalara dokunulmaz. " +
                "Ayarlar'daki hariç tutulan klasörler listesinden geri alabilirsiniz.", Program.AppName)) return;
        if (!_settings.Scan.ExcludedPaths.Contains(folder, StringComparer.OrdinalIgnoreCase))
            _settings.Scan.ExcludedPaths.Add(folder);
        SaveSettings();
        StartScan();
    }

    private void RenameGroup(DocGroup group)
    {
        string? name = Ui.Prompt(this, "Grubu yeniden adlandır", "Grubun adı:", group.Name);
        if (name == null || name == group.Name) return;
        if (!_lib.RenameGroup(group.Id, name))
        {
            Ui.Warn(this, "Bu adda başka bir grup var.", Program.AppName);
            return;
        }
        ReloadAll();
    }

    private void DeleteGroup(DocGroup group)
    {
        if (!Ui.Confirm(this, $"\"{group.Name}\" grubu silinsin mi?\n\nYalnızca grup silinir; içindeki {group.DocIds.Count} belge yerinde durur.", Program.AppName)) return;
        _lib.DeleteGroup(group.Id);
        ReloadAll();
    }

    // ================================================================ ayarlar, açılış, kapanış

    private void SaveSettings() => JsonStore.Save(_settingsFile, _settings);

    private void OpenSettings()
    {
        if (_phase != Phase.None) return;
        bool cleared = false;
        using var dlg = new SettingsDialog(_settings, _dataDir, owner => cleared |= ClearIndex(owner));
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        dlg.SaveTo(_settings);
        SaveSettings();
        // Kapsam değişmiş olabilir: liste yeni ayarlara göre güncellensin. Dizin az önce temizlendiyse
        // kendiliğinden yeniden oluşturulmaz; kullanıcı isterse Yeniden tara'ya basar.
        if (!cleared) StartScan();
    }

    /// <summary>Arama dizinini onay alarak siler. Silindiyse true döner.</summary>
    private bool ClearIndex(IWin32Window owner)
    {
        if (_phase != Phase.None || _simBuilding)
        {
            Ui.Warn(owner, "Tarama ya da benzerlik hesabı sürerken dizin temizlenemez. Bitmesini bekleyin ya da taramayı durdurun.", Program.AppName);
            return false;
        }
        if (!Ui.Confirm(owner, "Arama dizini silinecek: okunan belge metinleri, benzerlik verileri ve oluşturduğunuz gruplar gider. " +
                               "Dosyalarınıza dokunulmaz.\n\nYeniden tara'ya bastığınızda dizin baştan oluşturulur. Devam edilsin mi?", Program.AppName)) return false;
        try
        {
            _lib.Clear();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ReloadAll();
            Ui.Warn(owner, "Dizin silinemedi: " + ex.Message, Program.AppName);
            return false;
        }
        _sim = null;
        _simStale = true;
        _lastMove = null;
        _view = new ViewKey(ViewKind.All);
        ReloadAll();
        _status.Text = "Dizin temizlendi. Yeniden tara'ya basınca baştan oluşturulur.";
        return true;
    }

    private static FirstRunDialog CreateFirstRun(string dataDir) => new(Program.AppName,
        "Kitaplığım, içlerinde arama yapabilmeniz için belgelerinizdeki yazıları okur ve bilgisayarınızda bir arama dizini " +
        "oluşturur (başlangıçta yalnızca PDF; öbür türler Ayarlar'dan eklenir). İlk tarama uzun sürebilir. Dizin şu klasörde durur:",
        dataDir,
        "Dizin belgelerin metnini de sakladığı için büyüyebilir (binlerce belgede 1 GB'ı aşabilir). Programı kullanmayı " +
        "bırakırsanız dizini silmeyi unutmayın: Ayarlar › Program verileri › Temizle. Hiçbir veri internete gönderilmez.");

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // Bölme çubuklarının yeri ancak pencerenin gerçek boyutu belli olunca ayarlanabilir.
        _split.SplitterDistance = Math.Clamp(LogicalToDeviceUnits(270), _split.Panel1MinSize, Math.Max(_split.Panel1MinSize, _split.Width - _split.Panel2MinSize - _split.SplitterWidth));
        int detail = LogicalToDeviceUnits(190);
        _right.SplitterDistance = Math.Clamp(_right.Height - detail - _right.SplitterWidth, _right.Panel1MinSize, Math.Max(_right.Panel1MinSize, _right.Height - _right.Panel2MinSize - _right.SplitterWidth));
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_options.Screenshot == null && !_settings.Welcomed)
        {
            using (var dlg = CreateFirstRun(_dataDir)) dlg.ShowDialog(this);
            _settings.Welcomed = true;
            SaveSettings();
        }
        _searchBox.Focus();
        if (_lib.Interrupted > 0)
            _status.Text = $"Önceki sefer okunurken programın kapandığı {_lib.Interrupted} belge \"Okunamayanlar\"a alındı.";
        if (_settings.AutoScan || _docs.Count == 0 || _options.Screenshot != null) StartScan();
        else EnsureSimilarity();

        if (_options.Screenshot != null) await TakeScreenshotWhenReady(_options.Screenshot);
    }

    /// <summary>Deneme kipi: tarama ve benzerlik bitince istenen arama/görünümü açıp pencerenin görüntüsünü kaydeder.</summary>
    private async Task TakeScreenshotWhenReady(string file)
    {
        while (_phase != Phase.None || _simBuilding || _sim == null) await Task.Delay(100);
        if (_options.Search != null)
        {
            var query = SearchQuery.Parse(_options.Search);
            _searchBox.Text = _options.Search;
            _searchDelay.Stop();
            ApplySearch(query, _lib.Search(query));
        }
        else if (_options.View == "benzer") SetView(new ViewKey(ViewKind.Similar));
        else if (_options.View == "gruplar") SetView(new ViewKey(ViewKind.Groups));
        else if (_options.View == "menu")
        {
            // Menülerin ve ad sorma penceresinin çizimi: her biri ayrı dosyaya.
            string stem = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, Path.GetFileNameWithoutExtension(file));
            SetView(new ViewKey(ViewKind.Similar));
            if (_list.Items.Count > 1) _list.SelectRow(1);
            await Task.Delay(300);
            _rowMenu.Show(new Point(40, 40));
            await Task.Delay(300);
            Ui.SaveScreenshot(_rowMenu, file);
            _rowMenu.Close();
            _threshold.ShowDropDown();
            await Task.Delay(300);
            Ui.SaveScreenshot(_threshold.DropDown, stem + "-2.png");
            _threshold.HideDropDown();
            using var prompt = Ui.CreatePrompt("Yeni grup", "Grubun adı:", "Faturalar", out _);
            prompt.StartPosition = FormStartPosition.Manual;
            prompt.Location = new Point(0, 0);
            prompt.Show();
            await Task.Delay(300);
            Ui.SaveScreenshot(prompt, stem + "-3.png");
            prompt.Close();
            Close();
            return;
        }
        else if (_options.View is "tasi" or "ayarlar" or "hakkinda" or "karsilama")
        {
            using Form dialog = _options.View switch
            {
                "tasi" => new MoveDialog(3, @"D:\Belgeler", "Faturalar"),
                "hakkinda" => new AboutDialog(Program.AppName, About, _dataDir, Libraries),
                "karsilama" => CreateFirstRun(_dataDir),
                _ => new SettingsDialog(_settings, _dataDir, _ => false),
            };
            dialog.StartPosition = FormStartPosition.Manual;
            dialog.Location = new Point(0, 0);
            dialog.Show();   // sahipli Show ekransız oturumda çalışmaz
            await Task.Delay(400);
            Ui.SaveScreenshot(dialog, file);
            dialog.Close();
            Close();
            return;
        }
        RebuildNav();
        if (_list.Items.Count > 0) _list.SelectRow(_list.Items[0].IsHeader && _list.Items.Count > 1 ? 1 : 0);
        await Task.Delay(400);
        ShowDetail();
        Ui.SaveScreenshot(this, file);
        Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.F:
                _searchBox.Focus();
                _searchBox.SelectAll();
                return true;
            case Keys.F5:
                if (_phase == Phase.None) StartScan();
                return true;
            case Keys.F2 when _list.Focused:
                RenameCurrent();
                return true;
            case Keys.Delete when _list.Focused:
                DeleteDocs();
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        SaveSettings();
        if (_phase != Phase.None && !_closing)
        {
            // Okuma sürerken dizin kapatılırsa yarım kalan belgeler "okunurken program kapandı" diye işaretlenir.
            // Önce işi durdur; durunca StartScan pencereyi kapatır.
            _closing = true;
            _cts?.Cancel();
            _status.Text = "Kapatılıyor…";
            Enabled = false;
            e.Cancel = true;
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _searchDelay.Dispose();
            _detailDelay.Dispose();
            _boldFont?.Dispose();
            _titleFont?.Dispose();
            _lib.Dispose();
        }
        base.Dispose(disposing);
    }
}
