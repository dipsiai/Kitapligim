using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace Testler;

/// <summary>
/// İki programın simgelerini çizer ve .ico olarak yazar ("Testler simge KLASÖR").
/// Simgeler kaynak ağacında durur; bu araç yalnızca çizimi değiştirmek gerektiğinde çalıştırılır.
/// </summary>
internal static class IconMaker
{
    private static readonly int[] Sizes = { 16, 20, 24, 32, 48, 64, 256 };

    public static void Write(string dir)
    {
        Directory.CreateDirectory(dir);
        Save(Path.Combine(dir, "kopya.ico"), DrawDuplicates);
        Save(Path.Combine(dir, "kitaplik.ico"), DrawPdf);
        // Çizimi gözle denetlemek için büyük hâlleri PNG olarak da yaz.
        foreach (var (name, draw) in new (string, Action<Graphics, float>)[] { ("kopya.png", DrawDuplicates), ("kitaplik.png", DrawPdf) })
        {
            using var bmp = Render(256, draw);
            bmp.Save(Path.Combine(dir, name), ImageFormat.Png);
        }
    }

    private static Bitmap Render(int size, Action<Graphics, float> draw)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.Clear(Color.Transparent);
        draw(g, size);
        return bmp;
    }

    private static void Save(string path, Action<Graphics, float> draw)
    {
        var images = new List<byte[]>();
        foreach (int size in Sizes)
        {
            using var bmp = Render(size, draw);
            if (size >= 256)
            {
                using var ms = new MemoryStream();
                bmp.Save(ms, ImageFormat.Png);
                images.Add(ms.ToArray());
            }
            else images.Add(Dib(bmp));
        }

        using var w = new BinaryWriter(File.Create(path));
        w.Write((ushort)0);
        w.Write((ushort)1);
        w.Write((ushort)Sizes.Length);
        int offset = 6 + 16 * Sizes.Length;
        for (int i = 0; i < Sizes.Length; i++)
        {
            byte dim = (byte)(Sizes[i] >= 256 ? 0 : Sizes[i]);
            w.Write(dim);
            w.Write(dim);
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((ushort)1);
            w.Write((ushort)32);
            w.Write(images[i].Length);
            w.Write(offset);
            offset += images[i].Length;
        }
        foreach (var image in images) w.Write(image);
    }

    /// <summary>Küçük boyutlar için klasik simge biçimi: 32 bit renk + 1 bit maske, alttan üste.</summary>
    private static byte[] Dib(Bitmap bmp)
    {
        int s = bmp.Width;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(40);
        w.Write(s);
        w.Write(s * 2);
        w.Write((ushort)1);
        w.Write((ushort)32);
        for (int i = 0; i < 6; i++) w.Write(0);
        for (int y = s - 1; y >= 0; y--)
        {
            for (int x = 0; x < s; x++)
            {
                var c = bmp.GetPixel(x, y);
                w.Write(c.B);
                w.Write(c.G);
                w.Write(c.R);
                w.Write(c.A);
            }
        }
        int maskRow = (s + 31) / 32 * 4;
        for (int y = s - 1; y >= 0; y--)
        {
            var row = new byte[maskRow];
            for (int x = 0; x < s; x++)
                if (bmp.GetPixel(x, y).A == 0) row[x / 8] |= (byte)(0x80 >> (x % 8));
            w.Write(row);
        }
        w.Flush();
        return ms.ToArray();
    }

    private static GraphicsPath Rounded(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        float d = r * 2;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>Kopya Bulucu: üst üste iki aynı sayfa.</summary>
    private static void DrawDuplicates(Graphics g, float s)
    {
        float line = Math.Max(1f, s * 0.055f);
        var blue = Color.FromArgb(0, 103, 192);
        using var pen = new Pen(blue, line) { LineJoin = LineJoin.Round };

        using (var back = Rounded(s * 0.10f, s * 0.07f, s * 0.54f, s * 0.66f, s * 0.07f))
        using (var fill = new SolidBrush(Color.FromArgb(168, 205, 240)))
        {
            g.FillPath(fill, back);
            g.DrawPath(pen, back);
        }
        using (var front = Rounded(s * 0.34f, s * 0.27f, s * 0.54f, s * 0.66f, s * 0.07f))
        {
            g.FillPath(Brushes.White, front);
            g.DrawPath(pen, front);
        }
        if (s >= 24)
        {
            using var text = new Pen(Color.FromArgb(120, 160, 205), Math.Max(1f, s * 0.045f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            for (int i = 0; i < 3; i++)
            {
                float y = s * (0.45f + i * 0.13f);
                g.DrawLine(text, s * 0.45f, y, s * (i == 2 ? 0.66f : 0.77f), y);
            }
        }
    }

    /// <summary>Kitaplığım: mavi şeritli belge ve büyüteç.</summary>
    private static void DrawPdf(Graphics g, float s)
    {
        var red = Color.FromArgb(0, 103, 192);   // şerit ve çerçeve rengi
        float line = Math.Max(1f, s * 0.05f);
        using (var page = Rounded(s * 0.12f, s * 0.05f, s * 0.60f, s * 0.86f, s * 0.07f))
        using (var pen = new Pen(red, line) { LineJoin = LineJoin.Round })
        {
            g.FillPath(Brushes.White, page);
            var clip = g.Clip;
            g.SetClip(page);
            using (var band = new SolidBrush(red)) g.FillRectangle(band, s * 0.12f, s * 0.05f, s * 0.60f, s * 0.30f);
            g.Clip = clip;
            g.DrawPath(pen, page);
        }
        if (s >= 32)
        {
            // Şeritte başlık, gövdede yazı satırları
            using var title = new Pen(Color.White, s * 0.06f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(title, s * 0.22f, s * 0.20f, s * 0.56f, s * 0.20f);
            using var text = new Pen(Color.FromArgb(176, 190, 210), s * 0.045f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(text, s * 0.22f, s * 0.47f, s * 0.42f, s * 0.47f);
            g.DrawLine(text, s * 0.22f, s * 0.59f, s * 0.36f, s * 0.59f);
            g.DrawLine(text, s * 0.22f, s * 0.71f, s * 0.38f, s * 0.71f);
        }

        // Büyüteç
        var dark = Color.FromArgb(38, 50, 72);
        float r = s * 0.185f, cx = s * 0.64f, cy = s * 0.66f;
        using (var handle = new Pen(dark, Math.Max(1.5f, s * 0.10f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(handle, cx + r * 0.75f, cy + r * 0.75f, s * 0.93f, s * 0.95f);
        using (var glass = new SolidBrush(Color.FromArgb(225, 240, 255)))
            g.FillEllipse(glass, cx - r, cy - r, r * 2, r * 2);
        using (var ring = new Pen(dark, Math.Max(1f, s * 0.065f)))
            g.DrawEllipse(ring, cx - r, cy - r, r * 2, r * 2);
    }
}
