using System.Runtime.InteropServices;

namespace PadHome;

/// <summary>HDR головного екрана. Те саме, що вимикач у «Параметрах» Windows; прав адміністратора не потребує.</summary>
internal static class Hdr
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct Request { public int Type, Size; public uint AdapterLow; public int AdapterHigh; public uint Id, Flags; public int Encoding, Bits, Mode; }
    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out int paths, out int modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref int paths, byte[] path, ref int modes, byte[] mode, IntPtr topology);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref Request request);
    [DllImport("user32.dll")] private static extern int DisplayConfigSetDeviceInfo(ref Request request);

    private const int PathSize = 72, ModeSize = 64;
    // Від Windows 11 24H2 HDR має власні запити; у старіших він частина «розширених кольорів».
    private const int GetColor2 = 15, SetHdr = 16, GetColor = 9, SetColor = 10;

    private static Request? Ask(int type, int size)
    {
        if (GetDisplayConfigBufferSizes(2, out int paths, out int modes) != 0) return null;   // 2: лише ввімкнені екрани
        var path = new byte[paths * PathSize]; var mode = new byte[modes * ModeSize];
        if (QueryDisplayConfig(2, ref paths, path, ref modes, mode, IntPtr.Zero) != 0) return null;
        for (int i = 0; i < paths; i++)
        {
            int p = i * PathSize, source = BitConverter.ToInt32(path, p + 12) * ModeSize;
            // Головний екран завжди в точці 0,0.
            if (source < 0 || source + ModeSize > mode.Length || BitConverter.ToInt32(mode, source + 28) != 0 || BitConverter.ToInt32(mode, source + 32) != 0) continue;
            return new Request { Type = type, Size = size, AdapterLow = BitConverter.ToUInt32(path, p + 20), AdapterHigh = BitConverter.ToInt32(path, p + 24), Id = BitConverter.ToUInt32(path, p + 28) };
        }
        return null;
    }

    /// <returns>null, якщо екран HDR не підтримує або Windows не відповідає.</returns>
    public static bool? State()
    {
        if (Ask(GetColor2, 36) is { } newer && DisplayConfigGetDeviceInfo(ref newer) == 0) return (newer.Flags & 0x10) != 0 ? (newer.Flags & 0x20) != 0 : null;
        if (Ask(GetColor, 32) is { } older && DisplayConfigGetDeviceInfo(ref older) == 0) return (older.Flags & 1) != 0 ? (older.Flags & 2) != 0 : null;
        return null;
    }

    public static bool Set(bool on)
    {
        foreach (int type in new[] { SetHdr, SetColor })
            if (Ask(type, 24) is { } request) { request.Flags = on ? 1u : 0; if (DisplayConfigSetDeviceInfo(ref request) == 0) return true; }
        return false;
    }
}
