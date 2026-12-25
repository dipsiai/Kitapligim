namespace Ortak.Arayuz;

/// <summary>Listedeki bir satır: ya bir grup başlığı ya da bir dosya.</summary>
public abstract class ListRow
{
    public bool Checked;
    public virtual bool IsHeader => false;
    public virtual bool Dimmed => false;
    public abstract string GetText(int column);
}

public sealed class HeaderRow : ListRow
{
    public string Text = "";
    public object? Tag;
    public override bool IsHeader => true;
    public override string GetText(int column) => column == 0 ? Text : "";
}

/// <summary>
/// Grup başlıklı, isteğe bağlı onay kutulu liste. Sanal kipte çalışır: yüz binlerce satırda bile
/// yalnızca ekranda görünen satırlar için iş yapılır.
/// </summary>
public sealed class GroupedList : DataGridView
{
    private const TextFormatFlags CellFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    private readonly bool _checks;
    private readonly HashSet<int> _pathColumns = new();
    private readonly Font _headerFont = Theme.Semibold(8.25f);
    private IReadOnlyList<ListRow> _rows = Array.Empty<ListRow>();
    private string _emptyText = "", _emptyGlyph = "";
    private Font? _bold;
    private int _hotRow = -1;

    // Tekerlekle kaydırma: liste hedefe bir anda sıçramaz, kısa sürede yavaşlayarak varır.
    private const int WheelGlideMs = 240;
    private readonly System.Windows.Forms.Timer _glide = new() { Interval = 15 };
    private double _glideFrom, _glideTo;
    private long _glideStart;

    /// <summary>Bir onay kutusu değişti.</summary>
    public event Action? ChecksChanged;

    /// <summary>Satıra çift tıklandı ya da Enter'a basıldı.</summary>
    public event Action<ListRow>? RowActivated;

    public GroupedList(bool withCheckboxes)
    {
        _checks = withCheckboxes;
        _glide.Tick += (_, _) => GlideStep();
        VirtualMode = true;
        ReadOnly = true;
        AllowUserToAddRows = false;
        AllowUserToDeleteRows = false;
        AllowUserToResizeRows = false;
        AllowUserToOrderColumns = false;
        RowHeadersVisible = false;
        MultiSelect = true;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        BackgroundColor = Theme.Surface;
        BorderStyle = BorderStyle.None;
        CellBorderStyle = DataGridViewCellBorderStyle.None;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        StandardTab = true;
        ShowCellToolTips = true;
        DoubleBuffered = true;
        DefaultCellStyle.BackColor = Theme.Surface;
        DefaultCellStyle.ForeColor = Theme.Text;
        DefaultCellStyle.SelectionBackColor = Theme.AccentSoft;
        DefaultCellStyle.SelectionForeColor = Theme.Text;
        DefaultCellStyle.Padding = new Padding(6, 0, 4, 0);
        // Sütun başlıkları elle çizilir (OnCellPainting): beyaz zemin, soluk yazı, altında ince çizgi.
        EnableHeadersVisualStyles = false;
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        ColumnHeadersDefaultCellStyle.BackColor = Theme.Surface;
        ColumnHeadersDefaultCellStyle.ForeColor = Theme.Muted;
        ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.Surface;
        ColumnHeadersDefaultCellStyle.SelectionForeColor = Theme.Muted;
        GridColor = Theme.Border;

        if (withCheckboxes)
        {
            Columns.Add(new DataGridViewCheckBoxColumn
            {
                HeaderText = "",
                Width = 36,
                Resizable = DataGridViewTriState.False,
                SortMode = DataGridViewColumnSortMode.NotSortable,
            });
        }
    }

    public IReadOnlyList<ListRow> Items => _rows;

    /// <param name="fillWeight">0 ise sabit genişlik; değilse kalan yeri bu ağırlıkla paylaşır (genişlik en küçük değer olur).</param>
    /// <param name="path">Klasör yolu sütunu: sığmayınca sondan değil ortadan kısaltılır, son klasör hep görünür.</param>
    public void AddTextColumn(string title, int width, bool rightAlign = false, int fillWeight = 0, bool path = false)
    {
        var col = new DataGridViewTextBoxColumn
        {
            HeaderText = title,
            Width = LogicalToDeviceUnits(width),
            SortMode = DataGridViewColumnSortMode.Programmatic,
        };
        if (fillWeight > 0)
        {
            col.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            col.MinimumWidth = LogicalToDeviceUnits(width);
            col.FillWeight = fillWeight;
        }
        if (rightAlign)
        {
            col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            col.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
        }
        Columns.Add(col);
        if (path) _pathColumns.Add(col.Index);
    }

    /// <summary>Liste boşken ortada gösterilecek yazı ve (istenirse) üstündeki büyük simge.</summary>
    public void SetEmptyText(string text, string glyph = "")
    {
        if (text == _emptyText && glyph == _emptyGlyph) return;
        _emptyText = text;
        _emptyGlyph = glyph;
        if (_rows.Count == 0) Invalidate();
    }

    public void SetRows(IReadOnlyList<ListRow> rows)
    {
        _glide.Stop();
        _rows = Array.Empty<ListRow>();
        Rows.Clear();   // RowCount'u küçültmek satırları tek tek sildiği için yavaş; önce temizle
        _rows = rows;
        _hotRow = -1;
        if (rows.Count > 0) RowCount = rows.Count;
        ClearSelection();
        Invalidate();
    }

    public void SetColumnVisible(int dataColumn, bool visible)
    {
        var col = Columns[dataColumn + (_checks ? 1 : 0)];
        if (col.Visible != visible) col.Visible = visible;
    }

    /// <summary>Verilen satırı seçer ve üzerine gelir.</summary>
    public void SelectRow(int index)
    {
        if (index < 0 || index >= _rows.Count) return;
        int column = Columns.GetFirstColumn(DataGridViewElementStates.Visible)?.Index ?? 0;
        ClearSelection();
        CurrentCell = this[column, index];
        SetSelectedRowCore(index, true);   // geçerli hücre zaten buysa seçim kendiliğinden oluşmaz
    }

    /// <summary>Satır kümesi aynı kaldı, yalnızca içerikleri değişti.</summary>
    public void RefreshRows() => Invalidate();

    /// <summary>Seçili dosya satırları (başlıklar hariç), ekrandaki sırayla.</summary>
    public List<ListRow> SelectedItems()
    {
        var indexes = new List<int>();
        foreach (DataGridViewRow r in SelectedRows) indexes.Add(r.Index);
        indexes.Sort();
        var list = new List<ListRow>(indexes.Count);
        foreach (int i in indexes)
            if (i >= 0 && i < _rows.Count && !_rows[i].IsHeader) list.Add(_rows[i]);
        return list;
    }

    /// <summary>Üzerinde bulunulan satır (başlık da olabilir).</summary>
    public ListRow? CurrentItem()
    {
        int y = CurrentCellAddress.Y;
        return y >= 0 && y < _rows.Count ? _rows[y] : null;
    }

    public void SetSortGlyph(int dataColumn, SortOrder order)
    {
        int offset = _checks ? 1 : 0;
        for (int i = offset; i < Columns.Count; i++)
            Columns[i].HeaderCell.SortGlyphDirection = i - offset == dataColumn ? order : SortOrder.None;
    }

    /// <summary>Tıklanan sütun başlığının veri sütunu numarası (onay sütunu sayılmaz); yoksa -1.</summary>
    public int DataColumn(int gridColumn) => gridColumn - (_checks ? 1 : 0);

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        _bold?.Dispose();
        _bold = null;
        ApplyRowHeight();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyRowHeight();
    }

    private void ApplyRowHeight()
    {
        int h = Font.Height + LogicalToDeviceUnits(13);
        RowTemplate.Height = h;
        ColumnHeadersHeight = h + LogicalToDeviceUnits(4);
    }

    protected override void OnCellValueNeeded(DataGridViewCellValueEventArgs e)
    {
        if (e.RowIndex >= 0 && e.RowIndex < _rows.Count)
        {
            var row = _rows[e.RowIndex];
            if (_checks && e.ColumnIndex == 0) e.Value = row.Checked;
            else e.Value = row.GetText(e.ColumnIndex - (_checks ? 1 : 0));
        }
        base.OnCellValueNeeded(e);
    }

    protected override void OnCellFormatting(DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex >= 0 && e.RowIndex < _rows.Count && e.CellStyle != null)
        {
            if (_rows[e.RowIndex].Dimmed) e.CellStyle.ForeColor = Theme.Faint;
            if (e.RowIndex == _hotRow) e.CellStyle.BackColor = Theme.Hover;
        }
        base.OnCellFormatting(e);
    }

    private void SetHotRow(int index)
    {
        if (index == _hotRow) return;
        int old = _hotRow;
        _hotRow = index;
        if (old >= 0 && old < RowCount) InvalidateRow(old);
        if (index >= 0 && index < RowCount) InvalidateRow(index);
    }

    protected override void OnCellMouseEnter(DataGridViewCellEventArgs e)
    {
        base.OnCellMouseEnter(e);
        SetHotRow(e.RowIndex >= 0 && e.RowIndex < _rows.Count && !_rows[e.RowIndex].IsHeader ? e.RowIndex : -1);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetHotRow(-1);
    }

    protected override void OnRowPrePaint(DataGridViewRowPrePaintEventArgs e)
    {
        base.OnRowPrePaint(e);
        if (e.RowIndex < 0 || e.RowIndex >= _rows.Count) return;
        var row = _rows[e.RowIndex];
        if (!row.IsHeader)
        {
            e.PaintParts &= ~DataGridViewPaintParts.Focus;   // noktalı odak çerçevesi kalabalık yapıyor
            return;
        }

        // Grup başlığı: bütün satır boyunca tek parça. "Ad  ·  ayrıntı" biçimindeyse ad kalın, gerisi soluk yazılır.
        bool selected = (e.State & DataGridViewElementStates.Selected) != 0;
        var bounds = new Rectangle(0, e.RowBounds.Top, Math.Max(ClientSize.Width, e.RowBounds.Width), e.RowBounds.Height);
        using (var back = new SolidBrush(selected ? Theme.AccentSoft : Theme.GroupRow))
            e.Graphics.FillRectangle(back, bounds);
        using (var line = new Pen(Theme.Border))
        {
            if (e.RowIndex > 0) e.Graphics.DrawLine(line, bounds.Left, bounds.Top, bounds.Right, bounds.Top);
            e.Graphics.DrawLine(line, bounds.Left, bounds.Bottom - 1, bounds.Right, bounds.Bottom - 1);
        }
        _bold ??= new Font(Font, FontStyle.Bold);
        int pad = LogicalToDeviceUnits(12);
        string text = row.GetText(0);
        int cut = text.IndexOf("  ·  ", StringComparison.Ordinal);
        string head = cut > 0 ? text[..cut] : text;
        var area = new Rectangle(bounds.Left + pad, bounds.Top, bounds.Width - 2 * pad, bounds.Height);
        TextRenderer.DrawText(e.Graphics, head, _bold, area, Theme.Text, CellFlags | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        if (cut > 0)
        {
            int used = TextRenderer.MeasureText(e.Graphics, head, _bold, Size.Empty, CellFlags | TextFormatFlags.NoPadding).Width + LogicalToDeviceUnits(4);
            if (area.Width - used > LogicalToDeviceUnits(40))
                TextRenderer.DrawText(e.Graphics, text[cut..], Font, new Rectangle(area.Left + used, area.Top, area.Width - used, area.Height),
                    Theme.Muted, CellFlags | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
        e.Handled = true;
    }

    /// <summary>Sütun başlığı: sade yazı, sıralama oku ve altta ince çizgi.</summary>
    private void PaintColumnHeader(DataGridViewCellPaintingEventArgs e)
    {
        var g = e.Graphics!;
        var bounds = e.CellBounds;
        using (var back = new SolidBrush(Theme.Surface)) g.FillRectangle(back, bounds);
        using (var line = new Pen(Theme.Border)) g.DrawLine(line, bounds.Left, bounds.Bottom - 1, bounds.Right, bounds.Bottom - 1);
        string text = e.FormattedValue as string ?? "";
        if (text.Length > 0)
        {
            var column = Columns[e.ColumnIndex];
            bool right = column.HeaderCell.Style.Alignment == DataGridViewContentAlignment.MiddleRight;
            var order = column.HeaderCell.SortGlyphDirection;
            int padLeft = LogicalToDeviceUnits(9), padRight = LogicalToDeviceUnits(7), arrow = LogicalToDeviceUnits(12);
            var area = new Rectangle(bounds.Left + padLeft, bounds.Top, bounds.Width - padLeft - padRight, bounds.Height - 1);
            int textWidth = TextRenderer.MeasureText(g, text, _headerFont, Size.Empty, CellFlags | TextFormatFlags.NoPadding).Width;
            bool sorted = order != SortOrder.None && area.Width >= textWidth + arrow;
            var color = sorted ? Theme.Text : Theme.Muted;
            if (right)
            {
                var textArea = sorted ? new Rectangle(area.Left, area.Top, area.Width - arrow, area.Height) : area;
                TextRenderer.DrawText(g, text, _headerFont, textArea, color, CellFlags | TextFormatFlags.NoPadding | TextFormatFlags.Right | TextFormatFlags.EndEllipsis);
                if (sorted) DrawSortArrow(g, new Rectangle(area.Right - arrow, area.Top, arrow, area.Height), order);
            }
            else
            {
                TextRenderer.DrawText(g, text, _headerFont, area, color, CellFlags | TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
                if (sorted) DrawSortArrow(g, new Rectangle(area.Left + textWidth + LogicalToDeviceUnits(2), area.Top, arrow, area.Height), order);
            }
        }
        e.Handled = true;
    }

    private void DrawSortArrow(Graphics g, Rectangle area, SortOrder order) =>
        Theme.DrawGlyph(g, order == SortOrder.Ascending ? Theme.Glyph.ChevronUp : Theme.Glyph.ChevronDown, area, Theme.Accent, LogicalToDeviceUnits(8));

    protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e)
    {
        if (e.Graphics != null && e.RowIndex == -1 && e.ColumnIndex >= 0)
        {
            PaintColumnHeader(e);
            return;
        }
        if (e.Graphics != null && e.CellStyle != null && e.RowIndex >= 0 && e.RowIndex < _rows.Count
            && _pathColumns.Contains(e.ColumnIndex) && !_rows[e.RowIndex].IsHeader)
        {
            // Yol sütunu: iki kopyayı ayırt ettiren kısım çoğunlukla yolun sonudur; o yüzden ortadan kısaltılır.
            var row = _rows[e.RowIndex];
            bool selected = (e.State & DataGridViewElementStates.Selected) != 0;
            e.Paint(e.CellBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.SelectionBackground);
            var color = row.Dimmed ? Theme.Faint : selected ? e.CellStyle.SelectionForeColor : Theme.Muted;
            var pad = e.CellStyle.Padding;
            var area = new Rectangle(e.CellBounds.Left + pad.Left, e.CellBounds.Top,
                e.CellBounds.Width - pad.Horizontal - 1, e.CellBounds.Height);
            if (area.Width > 0)
                TextRenderer.DrawText(e.Graphics, row.GetText(e.ColumnIndex - (_checks ? 1 : 0)), e.CellStyle.Font ?? Font, area, color,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.PathEllipsis
                    | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            e.Handled = true;
            return;
        }
        base.OnCellPainting(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_rows.Count != 0 || _emptyText.Length == 0) return;
        var area = ClientRectangle;
        area.Y += ColumnHeadersHeight;
        area.Height -= ColumnHeadersHeight;
        area.Inflate(-LogicalToDeviceUnits(24), -LogicalToDeviceUnits(16));
        if (area.Width <= 0 || area.Height <= 0) return;
        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
        var size = TextRenderer.MeasureText(e.Graphics, _emptyText, Font, new Size(area.Width, int.MaxValue), flags);
        int icon = _emptyGlyph.Length > 0 && area.Height > LogicalToDeviceUnits(150) ? LogicalToDeviceUnits(44) : 0;
        int gap = icon > 0 ? LogicalToDeviceUnits(14) : 0;
        int top = area.Top + Math.Max(0, (area.Height - icon - gap - size.Height) / 2);
        if (icon > 0)
            Theme.DrawGlyph(e.Graphics, _emptyGlyph, new RectangleF(area.Left, top, area.Width, icon), Theme.BorderStrong, icon);
        TextRenderer.DrawText(e.Graphics, _emptyText, Font, new Rectangle(area.Left, top + icon + gap, area.Width, area.Bottom - top - icon - gap), Theme.Muted, flags);
    }

    protected override void OnCellMouseDown(DataGridViewCellMouseEventArgs e)
    {
        if (e.RowIndex >= 0 && e.RowIndex < _rows.Count)
        {
            if (_checks && e.Button == MouseButtons.Left && e.ColumnIndex == 0 && !_rows[e.RowIndex].IsHeader)
            {
                _rows[e.RowIndex].Checked = !_rows[e.RowIndex].Checked;
                InvalidateRow(e.RowIndex);
                ChecksChanged?.Invoke();
            }
            // Sağ tık, seçili olmayan bir satıra geldiyse önce onu seç (Gezgin'deki gibi).
            if (e.Button == MouseButtons.Right && (Rows.GetRowState(e.RowIndex) & DataGridViewElementStates.Selected) == 0)
            {
                ClearSelection();
                CurrentCell = this[Math.Max(e.ColumnIndex, 0), e.RowIndex];
                SetSelectedRowCore(e.RowIndex, true);
            }
        }
        base.OnCellMouseDown(e);
    }

    protected override void OnCellDoubleClick(DataGridViewCellEventArgs e)
    {
        base.OnCellDoubleClick(e);
        if (e.RowIndex < 0 || e.RowIndex >= _rows.Count) return;
        if (_checks && e.ColumnIndex == 0) return;
        RowActivated?.Invoke(_rows[e.RowIndex]);
    }

    protected override bool ProcessDataGridViewKey(KeyEventArgs e)
    {
        if (HandleKey(e.KeyData)) return true;
        return base.ProcessDataGridViewKey(e);
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        if (HandleKey(keyData)) return true;
        return base.ProcessDialogKey(keyData);
    }

    private bool HandleKey(Keys keyData)
    {
        if (keyData == Keys.Enter)
        {
            var row = CurrentItem();
            if (row != null) RowActivated?.Invoke(row);
            return true;   // Enter bir alt satıra inmesin
        }
        if (_checks && keyData == Keys.Space)
        {
            var selected = SelectedItems();
            if (selected.Count == 0) return true;
            bool value = !selected.All(r => r.Checked);
            foreach (var r in selected) r.Checked = value;
            Invalidate();
            ChecksChanged?.Invoke();
            return true;
        }
        return false;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
        WheelBy(e.Delta);
    }

    /// <summary>
    /// Tekerleğin bir hareketini uygular (120 = bir çentik). Hedef satır hemen belirlenir ama liste oraya
    /// yavaşlayarak kayar; art arda çentikler hedefi öteler, hareket kesilmeden sürer.
    /// </summary>
    public void WheelBy(int delta)
    {
        int first = FirstDisplayedScrollingRowIndex;
        if (RowCount == 0 || first < 0 || delta == 0) return;
        int lines = SystemInformation.MouseWheelScrollLines;
        if (lines <= 0) lines = Math.Max(1, DisplayedRowCount(false) - 1);   // "her seferinde bir sayfa" ayarı
        int last = Math.Max(0, RowCount - Math.Max(1, DisplayedRowCount(false)));
        double from = _glide.Enabled ? _glideTo : first;
        _glideTo = Math.Clamp(from - delta / 120.0 * lines, 0, Math.Max(first, last));
        _glideFrom = first;
        _glideStart = Environment.TickCount64;
        if (!_glide.Enabled) _glide.Start();
        GlideStep();
    }

    private void GlideStep()
    {
        double t = Math.Min(1.0, (Environment.TickCount64 - _glideStart) / (double)WheelGlideMs);
        double eased = 1 - Math.Pow(1 - t, 3);   // hızlı başlar, yavaşlayarak durur
        int row = (int)Math.Round(_glideFrom + (_glideTo - _glideFrom) * eased);
        if (t >= 1.0) _glide.Stop();
        row = Math.Clamp(row, 0, Math.Max(0, RowCount - 1));
        if (RowCount == 0 || row == FirstDisplayedScrollingRowIndex) return;
        try
        {
            FirstDisplayedScrollingRowIndex = row;
        }
        catch (InvalidOperationException)
        {
            _glide.Stop();   // liste o an yeniden kuruluyorsa kaydırma bırakılır
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _glide.Dispose();
            _bold?.Dispose();
            _headerFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
