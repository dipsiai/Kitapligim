using System.Collections.Concurrent;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace Ortak.Arayuz;

/// <summary>İki programın ortak görünümü: renkler, yazı tipleri, simgeler ve küçük çizim yardımcıları.</summary>
public static class Theme
{
    // Zemin ve yüzeyler
    public static readonly Color Canvas = Color.FromArgb(243, 244, 247);
    public static readonly Color Surface = Color.White;
    public static readonly Color Border = Color.FromArgb(226, 229, 235);
    public static readonly Color BorderStrong = Color.FromArgb(201, 206, 216);
    public static readonly Color Hover = Color.FromArgb(240, 242, 246);
    public static readonly Color Pressed = Color.FromArgb(228, 231, 237);
    public static readonly Color GroupRow = Color.FromArgb(246, 247, 250);

    // Yazı
    public static readonly Color Text = Color.FromArgb(26, 30, 38);
    public static readonly Color Muted = Color.FromArgb(98, 108, 128);
    public static readonly Color Faint = Color.FromArgb(154, 162, 178);

    // Vurgu
    public static readonly Color Accent = Color.FromArgb(0, 103, 192);
    public static readonly Color AccentHover = Color.FromArgb(0, 92, 172);
    public static readonly Color AccentPressed = Color.FromArgb(0, 80, 150);
    public static readonly Color AccentSoft = Color.FromArgb(229, 240, 251);
    public static readonly Color AccentSoftBorder = Color.FromArgb(186, 214, 242);
    public static readonly Color AccentText = Color.FromArgb(0, 74, 138);

    // Durumlar
    public static readonly Color Danger = Color.FromArgb(196, 43, 28);
    public static readonly Color DangerHover = Color.FromArgb(176, 36, 23);
    public static readonly Color Warn = Color.FromArgb(193, 120, 0);
    public static readonly Color WarnSoft = Color.FromArgb(255, 246, 219);
    public static readonly Color WarnSoftBorder = Color.FromArgb(240, 220, 160);
    public static readonly Color WarnText = Color.FromArgb(112, 68, 0);
    public static readonly Color Good = Color.FromArgb(22, 128, 57);
    public static readonly Color GoodSoft = Color.FromArgb(230, 246, 233);
    public static readonly Color GoodSoftBorder = Color.FromArgb(186, 226, 195);
    public static readonly Color GoodText = Color.FromArgb(17, 92, 40);

    /// <summary>Sık kullanılan simgeler (Segoe MDL2 Assets / Segoe Fluent Icons kod noktaları).</summary>
    public static class Glyph
    {
        public const string Search = "\uE721";
        public const string Library = "\uE8F1";
        public const string Copy = "\uE8C8";
        public const string Tag = "\uE8EC";
        public const string Folder = "\uF12B";
        public const string FolderOpen = "\uED25";
        public const string NewFolder = "\uE8F4";
        public const string Drive = "\uEDA2";
        public const string Warning = "\uE7BA";
        public const string Document = "\uE8A5";
        public const string Page = "\uE7C3";
        public const string Settings = "\uE713";
        public const string Refresh = "\uE72C";
        public const string Delete = "\uE74D";
        public const string Move = "\uE8DE";
        public const string Undo = "\uE7A7";
        public const string Rename = "\uE8AC";
        public const string Open = "\uE8E5";
        public const string Cancel = "\uE711";
        public const string Stop = "\uE71A";
        public const string Check = "\uE73E";
        public const string Info = "\uE946";
        public const string ChevronDown = "\uE70D";
        public const string ChevronUp = "\uE70E";
        public const string ChevronRight = "\uE76C";
        public const string Add = "\uE710";
        public const string Remove = "\uE738";
        public const string Filter = "\uE71C";
        public const string Sort = "\uE8CB";
        public const string Wand = "\uE762";
        public const string Clear = "\uE894";
        public const string Sync = "\uE895";
        public const string List = "\uE8FD";
        public const string Help = "\uE897";
    }

    private static string? _iconFont;
    private static readonly ConcurrentDictionary<int, Font> IconFonts = new();

    /// <summary>Simge yazı tipi: Windows 11'de daha yumuşak hatlı olanı, yoksa Windows 10'daki.</summary>
    public static string IconFont => _iconFont ??= DetectIconFont();

    private static string DetectIconFont()
    {
        try
        {
            using var fonts = new InstalledFontCollection();
            foreach (var family in fonts.Families)
                if (string.Equals(family.Name, "Segoe Fluent Icons", StringComparison.OrdinalIgnoreCase)) return family.Name;
        }
        catch (Exception e) when (e is ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            // Yazı tipi listesi okunamazsa Windows 10'dakiyle devam edilir.
        }
        return "Segoe MDL2 Assets";
    }

    private static Font IconFontOf(float pixels) =>
        IconFonts.GetOrAdd((int)Math.Round(pixels * 4), key => new Font(IconFont, key / 4f, FontStyle.Regular, GraphicsUnit.Pixel));

    /// <summary>Denetimin ekran ölçeği (%100 = 1,0).</summary>
    public static float Scale(Control c) => c.DeviceDpi / 96f;

    public static Font Semibold(float points) => new("Segoe UI Semibold", points);

    /// <summary>Denetimin üstünde durduğu gerçek zemin rengi (saydam olmayan ilk üst denetiminki).</summary>
    public static Color BackOf(Control? c)
    {
        for (; c != null; c = c.Parent)
            if (c.BackColor.A == 255) return c.BackColor;
        return Canvas;
    }

    public static Color Blend(Color a, Color b, float t) => Color.FromArgb(
        (int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t));

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d < 1f)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>Yuvarlak köşeli kutu çizer: dolgu ve (istenirse) bir piksellik çerçeve.</summary>
    public static void FillRounded(Graphics g, Rectangle bounds, float radius, Color fill, Color? stroke = null, float strokeWidth = 1f)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var oldMode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float half = strokeWidth / 2f;
        var r = new RectangleF(bounds.X + half, bounds.Y + half, bounds.Width - strokeWidth, bounds.Height - strokeWidth);
        using var path = Rounded(r, radius);
        if (fill.A > 0)
        {
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);
        }
        if (stroke is { A: > 0 } line)
        {
            using var pen = new Pen(line, strokeWidth);
            g.DrawPath(pen, path);
        }
        g.SmoothingMode = oldMode;
    }

    /// <summary>Simgeyi verilen alanın ortasına çizer.</summary>
    public static void DrawGlyph(Graphics g, string glyph, RectangleF bounds, Color color, float pixels)
    {
        if (glyph.Length == 0) return;
        var oldHint = g.TextRenderingHint;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var brush = new SolidBrush(color);
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };
        // LineLimit kalırsa, alan simgenin satır yüksekliğinden bir kıl payı kısa olduğunda hiçbir şey çizilmez.
        format.FormatFlags = (format.FormatFlags | StringFormatFlags.NoClip) & ~StringFormatFlags.LineLimit;
        g.DrawString(glyph, IconFontOf(pixels), brush, bounds, format);
        g.TextRenderingHint = oldHint;
    }

    /// <summary>Simgeyi küçük bir resme çevirir (araç çubuğu ve menüler için).</summary>
    public static Bitmap GlyphBitmap(string glyph, int pixels, Color color)
    {
        var bmp = new Bitmap(pixels, pixels, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        DrawGlyph(g, glyph, new RectangleF(0, 0, pixels, pixels), color, pixels);
        return bmp;
    }

    /// <summary>Bölüm başlığı: küçük, koyu, büyük harfli.</summary>
    public static Label Caption(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = Semibold(8f),
        ForeColor = Muted,
        UseMnemonic = false,
    };
}
