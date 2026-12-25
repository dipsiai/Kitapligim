using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Ortak;

/// <summary>Windows kabuğuyla ilgili işler: dosya açma, klasörde gösterme, Geri Dönüşüm Kutusu.</summary>
public static class Shell
{
    public static void Open(string path)
    {
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
    }

    public static void RevealInExplorer(string path)
    {
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();
    }

    /// <summary>Hatayı kullanıcıya gösterilecek kısa bir cümleye çevirir.</summary>
    public static string Describe(Exception e) => e switch
    {
        Win32Exception w when w.NativeErrorCode == 1155 => "Bu dosya türünü açacak bir program yok.",
        FileNotFoundException or DirectoryNotFoundException => "Dosya bulunamadı (taşınmış ya da silinmiş olabilir).",
        UnauthorizedAccessException => "Erişim izni yok.",
        _ => e.Message,
    };

    /// <summary>
    /// Dosyaları Geri Dönüşüm Kutusu'na taşır; kalıcı silme yapmaz. Kutuya sığmayan bir dosya olursa
    /// Windows kendi uyarısını gösterir. Taşınamayan dosyaların yolunu döndürür.
    /// </summary>
    /// <param name="silent">Hiç pencere açma (denemeler için).</param>
    public static List<string> MoveToRecycleBin(IReadOnlyList<string> paths, IntPtr owner, bool silent = false)
    {
        var failed = new List<string>();
        var usable = new List<string>();
        foreach (var p in paths)
        {
            // SHFileOperation 260 karakterden uzun yolları desteklemez; sessizce yanlış bir şey yapmasın.
            if (p.Length >= 260 || !Path.IsPathFullyQualified(p)) failed.Add(p);
            else usable.Add(p);
        }
        if (usable.Count == 0) return failed;

        ushort flags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING;
        if (silent) flags |= FOF_SILENT | FOF_NOERRORUI;

        // pFrom: her yol \0 ile biter, liste bir \0 daha ile kapanır.
        IntPtr from = Marshal.StringToHGlobalUni(string.Join('\0', usable) + "\0");
        try
        {
            var op = new SHFILEOPSTRUCT { hwnd = owner, wFunc = FO_DELETE, pFrom = from, fFlags = flags };
            SHFileOperationW(ref op);
        }
        finally
        {
            Marshal.FreeHGlobal(from);
        }

        // Dönüş koduna güvenmek yerine sonuca bakılır: dosya hâlâ yerindeyse taşınamamıştır.
        foreach (var p in usable)
            if (File.Exists(p)) failed.Add(p);
        return failed;
    }

    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public IntPtr pFrom;
        public IntPtr pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public IntPtr lpszProgressTitle;
    }

    /// <summary>
    /// Dosyanın diskteki kimliği (birim seri numarası + dosya numarası). İki ayrı yol aynı kimliği veriyorsa
    /// ikisi de aynı dosyadır (subst sürücüsü, sabit bağlantı…): biri silinirse "öbürü" de gitmiş olur.
    /// Dosya açılamazsa null döner.
    /// </summary>
    public static (uint Volume, ulong Index)? FileIdentity(string path)
    {
        try
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (!GetFileInformationByHandle(handle, out var info)) return null;
            return (info.VolumeSerialNumber, ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public long CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, out ByHandleFileInformation info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref SHFILEOPSTRUCT lpFileOp);
}
