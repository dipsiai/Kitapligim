using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Ortak;

/// <summary>
/// Diskin türünü öğrenir. Dönen diskte (HDD) aynı anda çok dosya okumak okuma kafasını savurup yavaşlatır;
/// SSD'de ise hızlandırır. Okuyucu sayısı buna göre seçilir.
/// </summary>
public static class DriveKind
{
    private static readonly ConcurrentDictionary<string, bool> Known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Kök "C:\" biçimindedir. Tür öğrenilemezse (ağ yolu, bazı USB kutuları) temkinli davranılır ve dönen disk sayılır.
    /// </summary>
    public static bool IsSolidState(string root) => Known.GetOrAdd(root, Query);

    /// <summary>
    /// Bu diskten aynı anda kaç dosya okunacağı. Küçük, dağınık okumalarda (her dosyanın başı ve sonu) dönen disk
    /// de sıraya alınmış birkaç isteği toplu karşılayabildiği için dört okuyucu kazandırır; büyük dosyalar baştan
    /// sona okunurken ise dönen diskte iki okuyucudan fazlası kafayı savurup yavaşlatır.
    /// </summary>
    public static int Readers(string root, bool smallReads)
    {
        int half = Environment.ProcessorCount / 2;
        if (IsSolidState(root)) return Math.Clamp(half, 2, smallReads ? 8 : 4);
        return smallReads ? 4 : 2;
    }

    private static bool Query(string root)
    {
        if (root.Length < 2 || root[1] != ':' || !char.IsAsciiLetter(root[0])) return false;
        try
        {
            // Erişim hakkı istemeden (0) açmak yönetici yetkisi gerektirmez; yalnızca aygıt bilgisi sorulur.
            using var volume = CreateFileW(@"\\.\" + root[..2], 0, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero);
            if (volume.IsInvalid) return false;
            var query = new PropertyQuery { PropertyId = StorageDeviceSeekPenaltyProperty, QueryType = 0 };
            bool ok = DeviceIoControl(volume, IoctlStorageQueryProperty, ref query, Marshal.SizeOf<PropertyQuery>(),
                out SeekPenalty answer, Marshal.SizeOf<SeekPenalty>(), out int returned, IntPtr.Zero);
            return ok && returned >= Marshal.SizeOf<SeekPenalty>() && answer.IncursSeekPenalty == 0;
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private const int StorageDeviceSeekPenaltyProperty = 7;
    private const uint IoctlStorageQueryProperty = 0x002D1400;

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyQuery
    {
        public int PropertyId;
        public int QueryType;
        public byte AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SeekPenalty
    {
        public uint Version;
        public uint Size;
        public byte IncursSeekPenalty;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint access, FileShare share, IntPtr security,
        FileMode creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, ref PropertyQuery input, int inputSize,
        out SeekPenalty output, int outputSize, out int returned, IntPtr overlapped);
}
