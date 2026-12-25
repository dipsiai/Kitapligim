namespace Ortak;

/// <summary>Boyut, sayı, tarih ve süreleri ekranda gösterilecek biçime çevirir.</summary>
public static class Bicim
{
    private static readonly string[] Birimler = { "bayt", "KB", "MB", "GB", "TB" };

    public static string Boyut(long bayt)
    {
        if (bayt < 1024) return $"{bayt} bayt";
        double d = bayt;
        int i = 0;
        while (d >= 1024 && i < Birimler.Length - 1) { d /= 1024; i++; }
        string sayi = d >= 100 ? d.ToString("N0") : d >= 10 ? d.ToString("N1") : d.ToString("N2");
        return $"{sayi} {Birimler[i]}";
    }

    public static string Sayi(long n) => n.ToString("N0");

    public static string Tarih(DateTime utc) => utc.ToLocalTime().ToString("dd.MM.yyyy HH:mm");

    public static string Sure(TimeSpan t)
    {
        if (t.TotalSeconds < 1) return "1 sn'den kısa";
        if (t.TotalMinutes < 1) return $"{(int)t.TotalSeconds} sn";
        if (t.TotalHours < 1) return $"{(int)t.TotalMinutes} dk {t.Seconds} sn";
        return $"{(int)t.TotalHours} sa {t.Minutes} dk";
    }
}
