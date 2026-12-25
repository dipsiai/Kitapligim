using System.Windows.Forms.VisualStyles;

namespace Ortak.Arayuz;

/// <summary>
/// Sol taraftaki gezinme ağacı: her satırın simgesi, seçili satırın yumuşak zemini ve sağa yaslı sayısı elle çizilir.
/// Düğüm yazısı "Ad (12)" biçimindeyse sondaki sayı ayrılıp soluk renkle sağa yazılır.
/// </summary>
public sealed class NavTree : TreeView
{
    private const TextFormatFlags TextFlags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
    private TreeNode? _hot;
    private Font? _bold;

    /// <summary>Düğümün simgesi (Theme.Glyph); boş dönerse simge çizilmez.</summary>
    public Func<TreeNode, string>? GlyphFor;

    public NavTree()
    {
        DrawMode = TreeViewDrawMode.OwnerDrawAll;
        FullRowSelect = true;
        ShowLines = false;
        ShowRootLines = true;
        HideSelection = false;
        BorderStyle = BorderStyle.None;
        BackColor = Theme.Surface;
        ForeColor = Theme.Text;
        ItemHeight = 28;
        Indent = 18;
        DoubleBuffered = true;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style |= 0x8000;   // TVS_NOHSCROLL: uzun adlar kaydırma çubuğu yerine üç noktayla kısaltılır
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ItemHeight = LogicalToDeviceUnits(28);
        Indent = LogicalToDeviceUnits(18);
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        _bold?.Dispose();
        _bold = null;
    }

    private Rectangle RowOf(TreeNode node) => new(0, node.Bounds.Top, ClientSize.Width, node.Bounds.Height);

    private void SetHot(TreeNode? node)
    {
        if (node == _hot) return;
        var old = _hot;
        _hot = node;
        if (old?.TreeView == this && old.IsVisible) Invalidate(RowOf(old));
        if (node != null) Invalidate(RowOf(node));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        SetHot(GetNodeAt(e.Location));
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetHot(null);
    }

    /// <summary>"Ad (12)" → ("Ad", "12"); sonda sayı yoksa ikinci parça boş.</summary>
    private static (string Name, string Count) Split(string text)
    {
        if (text.Length < 4 || text[^1] != ')') return (text, "");
        int open = text.LastIndexOf(" (", StringComparison.Ordinal);
        if (open <= 0) return (text, "");
        return (text[..open], text[(open + 2)..^1]);
    }

    protected override void OnDrawNode(DrawTreeNodeEventArgs e)
    {
        var node = e.Node;
        if (node == null || e.Bounds.Height <= 0 || e.Bounds.Width <= 0) return;
        var g = e.Graphics;
        float s = Theme.Scale(this);
        var row = new Rectangle(0, e.Bounds.Top, ClientSize.Width, e.Bounds.Height);
        using (var back = new SolidBrush(BackColor)) g.FillRectangle(back, row);

        bool selected = node.IsSelected;
        var pill = Rectangle.Inflate(row, -(int)(6 * s), -(int)Math.Max(1, s));
        if (selected)
        {
            Theme.FillRounded(g, pill, 5 * s, Theme.AccentSoft, null, 0f);
            int barH = pill.Height / 2;
            Theme.FillRounded(g, new Rectangle(pill.Left, pill.Top + (pill.Height - barH) / 2, (int)Math.Max(3, 3 * s), barH), 1.5f * s, Theme.Accent, null, 0f);
        }
        else if (node == _hot) Theme.FillRounded(g, pill, 5 * s, Theme.Hover, null, 0f);

        int labelLeft = node.Bounds.Left;
        if (node.Nodes.Count > 0)
            Theme.DrawGlyph(g, node.IsExpanded ? Theme.Glyph.ChevronDown : Theme.Glyph.ChevronRight,
                new RectangleF(labelLeft - Indent + 4 * s, row.Top, Indent, row.Height), selected ? Theme.Accent : Theme.Muted, 9 * s);

        var fore = selected ? Theme.AccentText : ForeColor;
        int x = labelLeft + (int)(2 * s);
        string glyph = GlyphFor?.Invoke(node) ?? "";
        if (glyph.Length > 0)
        {
            int size = (int)(18 * s);
            Theme.DrawGlyph(g, glyph, new RectangleF(x, row.Top, size, row.Height), selected ? Theme.Accent : Theme.Muted, 15 * s);
            x += size + (int)(7 * s);
        }

        var (name, count) = Split(node.Text);
        int right = pill.Right - (int)(8 * s);
        if (count.Length > 0)
        {
            int width = TextRenderer.MeasureText(g, count, Font, Size.Empty, TextFlags).Width;
            TextRenderer.DrawText(g, count, Font, new Rectangle(right - width, row.Top, width + 1, row.Height), selected ? Theme.AccentText : Theme.Faint, TextFlags | TextFormatFlags.Left);
            right -= width + (int)(8 * s);
        }
        if (right > x)
        {
            var font = selected ? _bold ??= new Font(Font, FontStyle.Bold) : Font;
            TextRenderer.DrawText(g, name, font, new Rectangle(x, row.Top, right - x, row.Height), fore, TextFlags | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _bold?.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>
/// Taranacak yerlerin listesi: her satırda onay kutusu, disk ya da klasör simgesi, ad ve altında kısa bilgi
/// (diskte doluluk, klasörde tam yol).
/// </summary>
public sealed class RootList : ListBox
{
    public sealed class Entry
    {
        public string Path = "";
        public bool Checked;
        public bool IsDrive;
        public string Title = "";
        public string Info = "";

        /// <summary>Ekran okuyucular ve klavyeyle arama için.</summary>
        public override string ToString() => Path;
    }

    private const TextFormatFlags TextFlags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.Left;
    private Font? _bold;

    /// <summary>Bir satırın onayı değişti.</summary>
    public event Action? CheckChanged;

    public RootList()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        BorderStyle = BorderStyle.None;
        IntegralHeight = false;
        ItemHeight = 42;
        BackColor = Theme.Surface;
        ForeColor = Theme.Text;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ItemHeight = LogicalToDeviceUnits(42);
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        _bold?.Dispose();
        _bold = null;
    }

    public void Add(string path, bool isChecked) => Items.Add(Describe(path, isChecked));

    public IEnumerable<Entry> Entries => Items.Cast<Entry>();

    public int Find(string path)
    {
        for (int i = 0; i < Items.Count; i++)
            if (string.Equals(((Entry)Items[i]).Path, path, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    public void SetChecked(int index, bool value)
    {
        if (index < 0 || index >= Items.Count) return;
        var entry = (Entry)Items[index];
        if (entry.Checked == value) return;
        entry.Checked = value;
        Invalidate(GetItemRectangle(index));
        CheckChanged?.Invoke();
    }

    private static Entry Describe(string path, bool isChecked)
    {
        var entry = new Entry { Path = path, Checked = isChecked, Title = path };
        string root = System.IO.Path.GetPathRoot(path) ?? "";
        entry.IsDrive = root.Length > 0 && string.Equals(root.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        try
        {
            if (entry.IsDrive)
            {
                var drive = new DriveInfo(root);
                if (drive.IsReady)
                {
                    string label = drive.VolumeLabel;
                    if (string.IsNullOrWhiteSpace(label)) label = drive.DriveType == DriveType.Removable ? "Çıkarılabilir Disk" : "Yerel Disk";
                    entry.Title = $"{label} ({root.TrimEnd('\\')})";
                    entry.Info = $"{Bicim.Boyut(drive.TotalSize - drive.TotalFreeSpace)} dolu  ·  {Bicim.Boyut(drive.TotalSize)}";
                }
                else entry.Info = "Takılı değil";
            }
            else
            {
                string name = System.IO.Path.GetFileName(path.TrimEnd('\\'));
                if (name.Length > 0) entry.Title = name;
                entry.Info = Directory.Exists(path) ? path : "Bulunamadı  ·  " + path;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            entry.Info = path;
        }
        return entry;
    }

    private int CheckZone => LogicalToDeviceUnits(34);

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count) return;
        var entry = (Entry)Items[e.Index];
        var g = e.Graphics;
        float s = Theme.Scale(this);
        using (var back = new SolidBrush(BackColor)) g.FillRectangle(back, e.Bounds);
        bool selected = (e.State & DrawItemState.Selected) != 0;
        if (selected)
            Theme.FillRounded(g, Rectangle.Inflate(e.Bounds, -(int)(2 * s), -(int)Math.Max(1, s)), 5 * s, Theme.AccentSoft, null, 0f);

        var state = entry.Checked ? CheckBoxState.CheckedNormal : CheckBoxState.UncheckedNormal;
        var box = CheckBoxRenderer.GetGlyphSize(g, state);
        CheckBoxRenderer.DrawCheckBox(g, new Point(e.Bounds.Left + (int)(10 * s), e.Bounds.Top + (e.Bounds.Height - box.Height) / 2), state);

        int x = e.Bounds.Left + CheckZone;
        int icon = (int)(20 * s);
        Theme.DrawGlyph(g, entry.IsDrive ? Theme.Glyph.Drive : Theme.Glyph.Folder, new RectangleF(x, e.Bounds.Top, icon, e.Bounds.Height),
            entry.Checked ? Theme.Accent : Theme.Faint, 17 * s);
        x += icon + (int)(9 * s);

        int width = Math.Max(10, e.Bounds.Right - x - (int)(8 * s));
        int titleH = Font.Height, infoH = Font.Height;
        int top = e.Bounds.Top + (e.Bounds.Height - titleH - infoH) / 2;
        TextRenderer.DrawText(g, entry.Title, _bold ??= new Font(Font, FontStyle.Bold), new Rectangle(x, top, width, titleH),
            entry.Checked ? ForeColor : Theme.Muted, TextFlags | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, entry.Info, Font, new Rectangle(x, top + titleH, width, infoH), Theme.Muted,
            TextFlags | (entry.IsDrive ? TextFormatFlags.EndEllipsis : TextFormatFlags.PathEllipsis));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int index = IndexFromPoint(e.Location);
        if (e.Button == MouseButtons.Left && index >= 0 && e.X < CheckZone) SetChecked(index, !((Entry)Items[index]).Checked);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        int index = IndexFromPoint(e.Location);
        if (index >= 0 && e.X >= CheckZone) SetChecked(index, !((Entry)Items[index]).Checked);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Space && SelectedIndex >= 0)
        {
            SetChecked(SelectedIndex, !((Entry)Items[SelectedIndex]).Checked);
            e.Handled = true;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _bold?.Dispose();
        base.Dispose(disposing);
    }
}
