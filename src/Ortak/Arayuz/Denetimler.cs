using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace Ortak.Arayuz;

public enum ButtonKind
{
    /// <summary>Pencerenin asıl işi: dolu, vurgu renginde.</summary>
    Primary,
    /// <summary>Sıradan düğme: beyaz, ince çerçeveli.</summary>
    Secondary,
    /// <summary>Çerçevesiz; yalnızca üzerine gelince belirir.</summary>
    Subtle,
    /// <summary>Geri dönüşü zor iş: dolu, kırmızı.</summary>
    Danger,
}

/// <summary>Yuvarlak köşeli, isteğe bağlı simgeli düğme. Davranışı sıradan Button ile aynıdır; yalnızca çizimi farklı.</summary>
public class FlatButton : Button
{
    private const TextFormatFlags Measure = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
    private bool _hover, _down;
    private ButtonKind _kind = ButtonKind.Secondary;
    private string _glyph = "";
    private bool _dropDown, _stretch;

    public FlatButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Size = new Size(96, 32);
        UseMnemonic = false;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ButtonKind Kind { get => _kind; set { _kind = value; Invalidate(); } }

    /// <summary>Yazının solundaki simge (Theme.Glyph); boş olabilir.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Glyph { get => _glyph; set { _glyph = value; Invalidate(); } }

    /// <summary>Sağda aşağı ok: düğme bir menü açar.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool DropDown { get => _dropDown; set { _dropDown = value; Invalidate(); } }

    /// <summary>Yazı sola yaslanır, ok sağ kenara gider (seçim kutusu görünümü).</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Stretch { get => _stretch; set { _stretch = value; Invalidate(); } }

    public override Size GetPreferredSize(Size proposedSize)
    {
        float s = Theme.Scale(this);
        int pad = (int)(14 * s), gap = (int)(7 * s);
        int width = pad * 2;
        if (_glyph.Length > 0) width += (int)(16 * s);
        if (Text.Length > 0)
        {
            width += TextRenderer.MeasureText(Text, Font, Size.Empty, Measure).Width;
            if (_glyph.Length > 0) width += gap;
        }
        if (_dropDown) width += gap + (int)(10 * s);
        return new Size(width, Math.Max((int)(32 * s), Font.Height + (int)(14 * s)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float s = Theme.Scale(this);
        g.Clear(Theme.BackOf(Parent));

        bool on = Enabled;
        Color fill, fore, stroke = Color.Empty;
        switch (_kind)
        {
            case ButtonKind.Primary:
                fill = !on ? Color.FromArgb(207, 212, 221) : _down ? Theme.AccentPressed : _hover ? Theme.AccentHover : Theme.Accent;
                fore = Color.White;
                break;
            case ButtonKind.Danger:
                fill = !on ? Color.FromArgb(207, 212, 221) : _down || _hover ? Theme.DangerHover : Theme.Danger;
                fore = Color.White;
                break;
            case ButtonKind.Subtle:
                fill = !on ? Color.Empty : _down ? Theme.Pressed : _hover ? Theme.Hover : Color.Empty;
                fore = on ? Theme.Text : Theme.Faint;
                break;
            default:
                fill = !on ? Color.FromArgb(248, 249, 251) : _down ? Theme.Pressed : _hover ? Theme.Hover : Theme.Surface;
                stroke = on ? Theme.BorderStrong : Theme.Border;
                fore = on ? Theme.Text : Theme.Faint;
                break;
        }
        Theme.FillRounded(g, ClientRectangle, 6 * s, fill, stroke.IsEmpty ? null : stroke);
        if (Focused && ShowFocusCues)
        {
            var ring = Rectangle.Inflate(ClientRectangle, -(int)(2 * s), -(int)(2 * s));
            bool filled = _kind is ButtonKind.Primary or ButtonKind.Danger;
            Theme.FillRounded(g, ring, 4 * s, Color.Empty, filled ? Color.FromArgb(200, Color.White) : Theme.Accent);
        }

        int pad = (int)(12 * s), gap = (int)(7 * s);
        int glyphW = _glyph.Length > 0 ? (int)(16 * s) : 0;
        int chevW = _dropDown ? (int)(10 * s) : 0;
        var textSize = Text.Length > 0 ? TextRenderer.MeasureText(g, Text, Font, Size.Empty, Measure) : Size.Empty;
        int contentW = glyphW + (glyphW > 0 && textSize.Width > 0 ? gap : 0) + textSize.Width + (chevW > 0 ? gap + chevW : 0);
        int x = _stretch ? pad : Math.Max(pad / 2, (Width - contentW) / 2);
        if (glyphW > 0)
        {
            Theme.DrawGlyph(g, _glyph, new RectangleF(x, 0, glyphW, Height), fore, 15 * s);
            x += glyphW + (textSize.Width > 0 ? gap : 0);
        }
        int chevLeft = _stretch ? Width - pad - chevW : x + textSize.Width + gap;
        if (textSize.Width > 0)
        {
            int limit = (chevW > 0 ? chevLeft - gap : Width - pad / 2) - x;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Math.Max(0, Math.Min(textSize.Width + 2, limit)), Height), fore,
                Measure | TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
        if (chevW > 0)
            Theme.DrawGlyph(g, Theme.Glyph.ChevronDown, new RectangleF(chevLeft, 1, chevW, Height), on ? (fore == Color.White ? fore : Theme.Muted) : Theme.Faint, 9 * s);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _down = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs mevent) { base.OnMouseDown(mevent); if (mevent.Button == MouseButtons.Left) { _down = true; Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs mevent) { base.OnMouseUp(mevent); _down = false; Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
}

/// <summary>Açılır seçim kutusunun yerine geçen düğme: seçili değeri gösterir, tıklanınca seçenekleri menü olarak açar.</summary>
public sealed class ChoiceButton : FlatButton
{
    private readonly List<string> _items = new();
    private readonly ContextMenuStrip _menu = new() { ShowImageMargin = false, ShowCheckMargin = true };
    private readonly string _caption;
    private int _index = -1;

    public event EventHandler? SelectedIndexChanged;

    /// <param name="caption">Değerin önüne yazılacak söz ("Sırala: " gibi); boş olabilir.</param>
    public ChoiceButton(string caption = "")
    {
        _caption = caption;
        DropDown = true;
        Stretch = true;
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

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        _menu.Items.Clear();
        Ui.UseFont(Font, _menu);
        for (int i = 0; i < _items.Count; i++)
        {
            int index = i;
            var item = new ToolStripMenuItem(_items[i]) { Checked = i == _index };
            item.Click += (_, _) => SelectedIndex = index;
            _menu.Items.Add(item);
        }
        _menu.MinimumSize = new Size(Width, 0);
        _menu.Show(this, new Point(0, Height + 2));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _menu.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>Yuvarlak çerçeveli yazı kutusu: solda simge, sağda temizleme düğmesi ve küçük bir bilgi yazısı olabilir.</summary>
public sealed class TextField : Control
{
    private readonly HintBox _box = new() { BorderStyle = BorderStyle.None, BackColor = Theme.Surface, ForeColor = Theme.Text };
    private readonly string _glyph;
    private readonly bool _clearable;
    private string _hint = "";
    private bool _focused;
    private Rectangle _clearRect;

    public TextField(string glyph = "", string placeholder = "", bool clearable = false)
    {
        _glyph = glyph;
        _clearable = clearable;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);   // odak içteki kutuya gider
        TabStop = false;
        BackColor = Theme.Surface;
        Size = new Size(220, 32);
        Cursor = Cursors.IBeam;
        _box.Hint = placeholder;
        Controls.Add(_box);
        _box.TextChanged += (_, _) =>
        {
            Arrange();
            Invalidate();
            base.OnTextChanged(EventArgs.Empty);
        };
        _box.KeyDown += (_, e) => OnKeyDown(e);
        _box.GotFocus += (_, _) => { _focused = true; Invalidate(); };
        _box.LostFocus += (_, _) => { _focused = false; Invalidate(); };
    }

    [AllowNull]
    public override string Text
    {
        get => _box.Text;
        set => _box.Text = value ?? "";
    }

    public new bool Focus() => _box.Focus();
    public void SelectAll() => _box.SelectAll();
    public void Clear() => _box.Clear();

    /// <summary>Kutunun sağında, yazının yanında gösterilen küçük bilgi ("4 PDF'te bulundu" gibi).</summary>
    public void SetHint(string hint)
    {
        if (hint == _hint) return;
        _hint = hint;
        Arrange();
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        Arrange();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        Arrange();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        _box.BackColor = Enabled ? Theme.Surface : Color.FromArgb(248, 249, 251);
        Invalidate();
    }

    private int HintWidth() => _hint.Length == 0 ? 0
        : TextRenderer.MeasureText(_hint, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;

    private void Arrange()
    {
        float s = Theme.Scale(this);
        int pad = (int)(10 * s);
        int left = pad + (_glyph.Length > 0 ? (int)(24 * s) : 0);
        int right = pad;
        bool clear = _clearable && _box.TextLength > 0;
        if (clear)
        {
            int size = (int)(20 * s);
            _clearRect = new Rectangle(Width - pad / 2 - size, (Height - size) / 2, size, size);
            right = Width - _clearRect.Left + (int)(4 * s);
        }
        else _clearRect = Rectangle.Empty;
        int hint = HintWidth();
        if (hint > 0) right += hint + (int)(10 * s);
        _box.SetBounds(left, Math.Max(1, (Height - _box.Height) / 2), Math.Max(10, Width - left - right), _box.Height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float s = Theme.Scale(this);
        g.Clear(Theme.BackOf(Parent));
        Theme.FillRounded(g, ClientRectangle, 6 * s, _box.BackColor, _focused ? Theme.Accent : Theme.BorderStrong, _focused ? Math.Max(1.5f, 1.5f * s) : 1f);
        if (_glyph.Length > 0)
            Theme.DrawGlyph(g, _glyph, new RectangleF((int)(9 * s), 0, (int)(18 * s), Height), _focused ? Theme.Accent : Theme.Muted, 14 * s);
        if (!_clearRect.IsEmpty)
            Theme.DrawGlyph(g, Theme.Glyph.Cancel, _clearRect, Theme.Muted, 10 * s);
        if (_hint.Length > 0)
        {
            int width = HintWidth();
            int rightEdge = (_clearRect.IsEmpty ? Width - (int)(10 * s) : _clearRect.Left - (int)(4 * s));
            TextRenderer.DrawText(g, _hint, Font, new Rectangle(rightEdge - width, 0, width + 2, Height), Theme.Muted,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = _clearRect.Contains(e.Location) ? Cursors.Default : Cursors.IBeam;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_clearRect.Contains(e.Location)) _box.Clear();
        _box.Focus();
    }
}

/// <summary>
/// Boşken soluk bir ipucu yazısı gösteren yazı kutusu. Windows'un kendi ipucu, kutu odaktayken kaybolur;
/// burada kullanıcı yazmaya başlayana kadar görünür kalır.
/// </summary>
internal sealed class HintBox : TextBox
{
    private const int WmPaint = 0x000F, WmPrintClient = 0x0318;
    private const TextFormatFlags Flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding
                                          | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
    private bool _wasEmpty = true;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Hint { get; set; } = "";

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        bool empty = TextLength == 0;
        if (empty != _wasEmpty) Invalidate();   // ipucu görünecek ya da kaybolacak
        _wasEmpty = empty;
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        // Önce ileti türüne bakılır: TextLength de bir ileti gönderdiği için her iletide sorulursa kendini çağırır.
        if (m.Msg != WmPaint && m.Msg != WmPrintClient) return;
        if (Hint.Length == 0 || !_wasEmpty) return;
        if (m.Msg == WmPaint)
        {
            using var g = CreateGraphics();
            DrawHint(g);
        }
        else if (m.WParam != 0)
        {
            using var g = Graphics.FromHdc(m.WParam);
            DrawHint(g);
        }
    }

    private void DrawHint(Graphics g) =>
        TextRenderer.DrawText(g, Hint, Font, new Rectangle(1, 0, Math.Max(0, Width - 2), Height), Theme.Faint, BackColor, Flags);
}

/// <summary>İnce, yuvarlak uçlu ilerleme çizgisi. Değer biliniyorsa dolar; bilinmiyorsa bir parça gidip gelir.</summary>
public sealed class ThinProgress : Control
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 30 };
    private double _value;
    private bool _marquee;
    private float _offset;

    public ThinProgress()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Size = new Size(160, 4);
        _timer.Tick += (_, _) =>
        {
            _offset += 0.018f;
            if (_offset > 1.3f) _offset = 0f;
            Invalidate();
        };
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Maximum { get; set; } = 1000;

    /// <summary>0 ile Maximum arası; ProgressBar ile aynı kullanım.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => (int)Math.Round(_value * Maximum);
        set
        {
            double v = Math.Clamp(value / (double)Math.Max(1, Maximum), 0, 1);
            if (Math.Abs(v - _value) < 0.0005) return;
            _value = v;
            Invalidate();
        }
    }

    /// <summary>Marquee: değer bilinmiyor, çizgi gidip gelir.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ProgressBarStyle Style
    {
        get => _marquee ? ProgressBarStyle.Marquee : ProgressBarStyle.Blocks;
        set
        {
            bool marquee = value == ProgressBarStyle.Marquee;
            if (marquee == _marquee) return;
            _marquee = marquee;
            _offset = 0f;
            UpdateTimer();
            Invalidate();
        }
    }

    private void UpdateTimer() => _timer.Enabled = _marquee && Visible && IsHandleCreated;

    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); UpdateTimer(); }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); UpdateTimer(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var back = Theme.BackOf(Parent);
        g.Clear(back);
        if (!_marquee && _value <= 0) return;   // boştayken hiç görünmez
        float radius = Height / 2f;
        Theme.FillRounded(g, ClientRectangle, radius, Theme.Blend(Theme.Accent, back, 0.84f), null, 0f);
        Rectangle bar = _marquee
            ? Rectangle.Intersect(ClientRectangle, new Rectangle((int)((_offset - 0.3f) * Width), 0, (int)(0.3f * Width), Height))
            : new Rectangle(0, 0, Math.Max(Height, (int)Math.Round(_value * Width)), Height);
        Theme.FillRounded(g, bar, radius, Theme.Accent, null, 0f);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>Yuvarlak köşeli, renkli zemin (durum kartı gibi). İçindekiler kenardan içeride durmalıdır.</summary>
public class RoundedPanel : Panel
{
    private Color _stroke = Theme.Border;
    private readonly int _radius;

    public RoundedPanel(int radius = 10)
    {
        _radius = radius;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Surface;
    }

    public void SetColors(Color fill, Color stroke)
    {
        _stroke = stroke;
        BackColor = fill;
        Invalidate(true);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Theme.BackOf(Parent));
        Theme.FillRounded(e.Graphics, ClientRectangle, _radius * Theme.Scale(this), BackColor, _stroke);
    }
}

/// <summary>Beyaz yüzey, ince çerçeve. İçerik bir piksel içeriden başlar.</summary>
public sealed class Card : Panel
{
    public Card()
    {
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = Theme.Surface;
        Padding = new Padding(1);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Theme.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }
}

/// <summary>Bir piksellik ayırıcı çizgi.</summary>
public sealed class Hairline : Control
{
    public Hairline(DockStyle dock)
    {
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Dock = dock;
        BackColor = Theme.Border;
        Size = new Size(1, 1);
    }

    // Ölçekleme çizgiyi kalınlaştırmasın.
    protected override void ScaleControl(SizeF factor, BoundsSpecified specified) { }
}

/// <summary>Daire içinde simge (durum kartının solundaki işaret).</summary>
public sealed class IconBadge : Control
{
    private string _glyph = "";
    private Color _fill = Theme.Hover, _fore = Theme.Muted;

    public IconBadge()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Size = new Size(44, 44);
    }

    public void Set(string glyph, Color fill, Color fore)
    {
        _glyph = glyph;
        _fill = fill;
        _fore = fore;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.BackOf(Parent));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int size = Math.Min(Width, Height) - 1;
        var circle = new RectangleF((Width - size) / 2f, (Height - size) / 2f, size, size);
        using (var brush = new SolidBrush(_fill)) g.FillEllipse(brush, circle);
        Theme.DrawGlyph(g, _glyph, circle, _fore, size * 0.46f);
    }
}

/// <summary>Köşedeki küçük imza: D9 logosu ve "Dipsi9 Studio" yazısı. Tıklanınca Hakkında açılır.</summary>
public sealed class BrandMark : Control
{
    private readonly Font _font = Theme.Semibold(8.25f);
    private bool _hot;

    public BrandMark()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Cursor = Cursors.Hand;
        Size = GetPreferredSize(Size.Empty);
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        float s = Theme.Scale(this);
        int text = TextRenderer.MeasureText(AppInfo.Studio, _font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
        return new Size((int)(20 * s) + (int)(6 * s) + text + 2, (int)(22 * s));
    }

    protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float s = Theme.Scale(this);
        g.Clear(Theme.BackOf(Parent));
        int box = (int)(20 * s);
        AppInfo.DrawLogo(g, new Rectangle(0, (Height - box) / 2, box, box), 5f * s, small: true);
        TextRenderer.DrawText(g, AppInfo.Studio, _font, new Rectangle(box + (int)(6 * s), 0, Width - box - (int)(6 * s), Height),
            _hot ? Theme.Text : Theme.Muted,
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _font.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>Pencerenin üst şeridi: program simgesi, adı, alt yazısı; ortada bir denetim ve sağda düğmeler olabilir.</summary>
public sealed class AppHeader : Panel
{
    private const int BarHeight = 64;
    private readonly string _title;
    private readonly Font _titleFont = Theme.Semibold(12.5f);
    private readonly FlowLayoutPanel _actions = new()
    {
        Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
        BackColor = Theme.Surface, Padding = new Padding(0, 0, 16, 0), Margin = Padding.Empty,
    };
    private string _subtitle;
    private Image? _icon;

    /// <param name="blockWidth">Simge ve adın kapladığı sabit genişlik; ortadaki denetim bundan sonra başlar.</param>
    public AppHeader(string title, string subtitle, int blockWidth = 320)
    {
        _title = title;
        _subtitle = subtitle;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
        Dock = DockStyle.Top;
        Height = BarHeight;
        BackColor = Theme.Surface;
        Padding = new Padding(blockWidth, 0, 0, 1);
        Controls.Add(_actions);
    }

    public void SetSubtitle(string subtitle)
    {
        if (subtitle == _subtitle) return;
        _subtitle = subtitle;
        Invalidate();
    }

    /// <summary>Sağ tarafa bir düğme ekler (eklenme sırasıyla soldan sağa).</summary>
    public void AddAction(Control control)
    {
        control.Margin = new Padding(8, Math.Max(0, (BarHeight - 1 - control.Height) / 2), 0, 0);
        _actions.Controls.Add(control);
    }

    /// <summary>Ad ile düğmelerin arasına, dikeyde ortalanmış bir denetim koyar (arama kutusu gibi).</summary>
    public void SetCenter(Control control, int height, int maxWidth)
    {
        int top = (BarHeight - 1 - height) / 2;
        var host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface, Padding = new Padding(0, top, 20, BarHeight - 1 - height - top) };
        host.Controls.Add(control);
        host.Layout += (_, _) =>
        {
            var area = host.DisplayRectangle;
            int limit = (int)(maxWidth * Theme.Scale(host));
            control.SetBounds(area.Left, area.Top, Math.Max(40, Math.Min(limit, area.Width)), area.Height);
        };
        Controls.Add(host);
        host.BringToFront();   // sağdaki düğmeler önce yerleşsin, kalan yer buna kalsın
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (_icon != null) return;
        try
        {
            int size = (int)(32 * Theme.Scale(this));
            using var icon = Icon.ExtractIcon(Application.ExecutablePath, 0, size) ?? Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            _icon = icon?.ToBitmap();
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or Win32Exception)
        {
            // Simge alınamazsa yalnızca ad yazılır.
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        float s = Theme.Scale(this);
        int x = (int)(18 * s);
        int size = (int)(32 * s);
        if (_icon != null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(_icon, new Rectangle(x, (Height - 1 - size) / 2, size, size));
            x += size + (int)(12 * s);
        }
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.EndEllipsis;
        int width = Math.Max(10, Padding.Left - x - (int)(8 * s));
        int titleH = _titleFont.Height, subH = Font.Height;
        if (_subtitle.Length == 0)
            TextRenderer.DrawText(g, _title, _titleFont, new Rectangle(x, 0, width, Height - 1), Theme.Text, flags | TextFormatFlags.VerticalCenter);
        else
        {
            int top = (Height - 1 - titleH - subH) / 2;
            TextRenderer.DrawText(g, _title, _titleFont, new Rectangle(x, top, width, titleH), Theme.Text, flags);
            TextRenderer.DrawText(g, _subtitle, Font, new Rectangle(x + 1, top + titleH, width, subH), Theme.Muted, flags);
        }
        using var pen = new Pen(Theme.Border);
        g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _titleFont.Dispose();
            _icon?.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>Pencerenin alt şeridi: solda durum yazısı, ortada ilerleme çizgisi, sağ köşede imza.</summary>
public sealed class FooterBar : Panel
{
    public readonly Label Status = new()
    {
        Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Muted,
        UseMnemonic = false, Margin = Padding.Empty,
    };
    public readonly ThinProgress Progress = new() { Size = new Size(170, 4), Anchor = AnchorStyles.None, Margin = new Padding(14, 0, 14, 0), Visible = false };
    private readonly ToolTip _tip = new();

    /// <summary>Köşedeki imzaya tıklandı (Hakkında penceresini açmak için).</summary>
    public event Action? BrandClicked;

    public FooterBar()
    {
        SetStyle(ControlStyles.ResizeRedraw, true);
        Dock = DockStyle.Bottom;
        Height = 32;
        BackColor = Theme.Canvas;
        Padding = new Padding(16, 1, 16, 0);
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty, BackColor = Theme.Canvas };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var brand = new BrandMark { Anchor = AnchorStyles.Right, Margin = new Padding(8, 0, 0, 0) };
        _tip.SetToolTip(brand, $"{Application.ProductName} {AppInfo.Version}  ·  © 2026 {AppInfo.Studio}");
        brand.Click += (_, _) => BrandClicked?.Invoke();
        table.Controls.Add(Status, 0, 0);
        table.Controls.Add(Progress, 1, 0);
        table.Controls.Add(brand, 2, 0);
        Controls.Add(table);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Theme.Border);
        e.Graphics.DrawLine(pen, 0, 0, Width, 0);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tip.Dispose();
        base.Dispose(disposing);
    }
}
