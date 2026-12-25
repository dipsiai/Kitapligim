using System.ComponentModel;

namespace Ortak.Arayuz;

/// <summary>Araç çubuğu ve menülerin sade çizimi: düz beyaz zemin, üzerine gelince yuvarlak köşeli vurgu.</summary>
public sealed class FlatRenderer : ToolStripProfessionalRenderer
{
    public FlatRenderer() : base(new FlatColors())
    {
        RoundedEdges = false;
    }

    private static float ScaleOf(ToolStrip? strip) => strip == null ? 1f : strip.DeviceDpi / 96f;

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(Theme.Surface);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (e.ToolStrip is not ToolStripDropDown) return;   // araç çubuğunun kendi çerçevesi yok
        using var pen = new Pen(Theme.BorderStrong);
        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        // Menülerin solundaki gri şerit çizilmez.
    }

    private static void Highlight(ToolStripItemRenderEventArgs e, bool pressed, bool selected, bool isChecked)
    {
        if (!e.Item.Enabled || !(pressed || selected || isChecked)) return;
        float s = ScaleOf(e.ToolStrip);
        var bounds = new Rectangle(Point.Empty, e.Item.Size);
        var fill = pressed ? Theme.Pressed : isChecked ? Theme.AccentSoft : Theme.Hover;
        Theme.FillRounded(e.Graphics, bounds, 5 * s, fill, isChecked && !pressed ? Theme.AccentSoftBorder : null);
    }

    protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
    {
        var button = e.Item as ToolStripButton;
        Highlight(e, e.Item.Pressed, e.Item.Selected, button?.Checked == true);
    }

    protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) =>
        Highlight(e, e.Item.Pressed, e.Item.Selected, false);

    protected override void OnRenderOverflowButtonBackground(ToolStripItemRenderEventArgs e)
    {
        Highlight(e, e.Item.Pressed, e.Item.Selected, false);
        float s = ScaleOf(e.ToolStrip);
        Theme.DrawGlyph(e.Graphics, Theme.Glyph.ChevronDown, new RectangleF(0, 0, e.Item.Width, e.Item.Height), Theme.Muted, 9 * s);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Enabled || !(e.Item.Selected || e.Item.Pressed)) return;
        float s = ScaleOf(e.ToolStrip);
        var bounds = new Rectangle((int)(3 * s), 0, e.Item.Width - (int)(6 * s), e.Item.Height);
        Theme.FillRounded(e.Graphics, bounds, 4 * s, Theme.Hover, null, 0f);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(Theme.Border);
        float s = ScaleOf(e.ToolStrip);
        if (e.Vertical)
        {
            int x = e.Item.Width / 2;
            e.Graphics.DrawLine(pen, x, (int)(6 * s), x, e.Item.Height - (int)(6 * s));
        }
        else
        {
            int y = e.Item.Height / 2;
            e.Graphics.DrawLine(pen, (int)(8 * s), y, e.Item.Width - (int)(8 * s), y);
        }
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Faint;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        float s = ScaleOf(e.Item?.Owner);
        bool enabled = e.Item?.Enabled != false;
        string glyph = e.Direction == ArrowDirection.Right ? Theme.Glyph.ChevronRight : Theme.Glyph.ChevronDown;
        Theme.DrawGlyph(e.Graphics, glyph, e.ArrowRectangle, enabled ? Theme.Muted : Theme.Faint, 8 * s);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        float s = ScaleOf(e.ToolStrip);
        Theme.DrawGlyph(e.Graphics, Theme.Glyph.Check, e.ImageRectangle, Theme.Accent, 12 * s);
    }

    private sealed class FlatColors : ProfessionalColorTable
    {
        public FlatColors() => UseSystemColors = false;
        public override Color ToolStripDropDownBackground => Theme.Surface;
        public override Color MenuBorder => Theme.BorderStrong;
        public override Color MenuItemBorder => Theme.Hover;
        public override Color MenuItemSelected => Theme.Hover;
        public override Color ImageMarginGradientBegin => Theme.Surface;
        public override Color ImageMarginGradientMiddle => Theme.Surface;
        public override Color ImageMarginGradientEnd => Theme.Surface;
        public override Color SeparatorDark => Theme.Border;
        public override Color SeparatorLight => Theme.Surface;
        public override Color ToolStripBorder => Theme.Surface;
        public override Color ToolStripGradientBegin => Theme.Surface;
        public override Color ToolStripGradientMiddle => Theme.Surface;
        public override Color ToolStripGradientEnd => Theme.Surface;
    }
}

/// <summary>Araç çubuğunda açılır seçim: seçili değeri gösterir, menüden değiştirilir.</summary>
public sealed class ToolStripChoice : ToolStripDropDownButton
{
    private readonly List<string> _items = new();
    private readonly string _caption;
    private int _index = -1;

    public event EventHandler? SelectedIndexChanged;

    public ToolStripChoice(string caption)
    {
        _caption = caption;
        DisplayStyle = ToolStripItemDisplayStyle.Text;
        DropDownItems.Add("…");   // ok görünsün; açılırken doldurulur
        DropDownOpening += (_, _) => Fill();
    }

    public void SetItems(IEnumerable<string> items)
    {
        _items.Clear();
        _items.AddRange(items);
        if (_index >= _items.Count) _index = -1;
        UpdateText();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _index;
        set
        {
            if (value == _index || value < -1 || value >= _items.Count) return;
            _index = value;
            UpdateText();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void UpdateText() => Text = _caption + (_index >= 0 ? _items[_index] : "");

    private void Fill()
    {
        DropDownItems.Clear();
        for (int i = 0; i < _items.Count; i++)
        {
            int index = i;
            var item = new ToolStripMenuItem(_items[i]) { Checked = i == _index };
            item.Click += (_, _) => SelectedIndex = index;
            DropDownItems.Add(item);
        }
    }
}
