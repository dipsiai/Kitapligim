using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using Ortak.Arayuz;

namespace Testler;

/// <summary>Arayüzde kullanılan simgeleri (ve aday simgeleri) tek resimde gösterir: hangi kod noktası neye benziyor diye bakmak için.</summary>
internal static class GlyphSheet
{
    public static void Write(string file, string[] extraCodes)
    {
        var cells = new List<(string Label, string Glyph)>();
        foreach (var f in typeof(Theme.Glyph).GetFields(BindingFlags.Public | BindingFlags.Static))
            if (f.GetRawConstantValue() is string s) cells.Add(($"{f.Name} {(int)s[0]:X4}", s));
        foreach (string code in extraCodes)
        {
            // "E700-E73F" aralık ya da tek kod
            string[] parts = code.Split('-');
            int from = Convert.ToInt32(parts[0], 16), to = parts.Length > 1 ? Convert.ToInt32(parts[1], 16) : from;
            for (int c = from; c <= to; c++) cells.Add((c.ToString("X4"), ((char)c).ToString()));
        }

        const int columns = 12, cellW = 96, cellH = 64;
        int rows = (cells.Count + columns - 1) / columns;
        using var bmp = new Bitmap(columns * cellW, rows * cellH);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        using var font = new Font("Segoe UI", 7f);
        for (int i = 0; i < cells.Count; i++)
        {
            int x = i % columns * cellW, y = i / columns * cellH;
            Theme.DrawGlyph(g, cells[i].Glyph, new RectangleF(x, y + 4, cellW, 36), Color.FromArgb(30, 40, 60), 28);
            TextRenderer.DrawText(g, cells[i].Label, font, new Rectangle(x, y + 44, cellW, 16), Color.DimGray, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        bmp.Save(file, ImageFormat.Png);
        Console.WriteLine($"Simge yazı tipi: {Theme.IconFont}; {cells.Count} simge → {file}");
    }
}
