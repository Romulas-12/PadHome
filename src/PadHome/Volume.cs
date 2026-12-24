using System.Runtime.InteropServices;

namespace PadHome;

/// <summary>Гучність поточного пристрою виводу. Без звуку повертає null і нічого не змінює.</summary>
internal static class Volume
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class Enumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int state, out IDevices devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        [PreserveSig] int Activate(ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(int access, out IProperties properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices { [PreserveSig] int GetCount(out int count); [PreserveSig] int Item(int index, out IDevice device); }

    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Format; public int Id; }
    [StructLayout(LayoutKind.Sequential)] private struct PropVariant { public ushort Type, A, B, C; public IntPtr Value, Value2; }
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IProperties
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    // Офіційного способу змінити вихід звуку Windows не дає; цим інтерфейсом користуються її ж параметри звуку.
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] private class PolicyConfig;
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void Unused0(); void Unused1(); void Unused2(); void Unused3(); void Unused4(); void Unused5(); void Unused6(); void Unused7(); void Unused8(); void Unused9();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }

    /// <summary>Увімкнені пристрої виводу: ідентифікатор і назва, як у Windows.</summary>
    public static List<(string Id, string Name)> Outputs() => Devices(0);
    /// <summary>Увімкнені мікрофони.</summary>
    public static List<(string Id, string Name)> Inputs() => Devices(1);

    private static List<(string Id, string Name)> Devices(int flow)
    {
        var result = new List<(string, string)>();
        try
        {
            if (((IEnumerator)new Enumerator()).EnumAudioEndpoints(flow, 1, out var devices) != 0 || devices.GetCount(out int count) != 0) return result;
            for (int i = 0; i < count; i++)
                if (devices.Item(i, out var device) == 0 && device.GetId(out var id) == 0) result.Add((id, Name(device) ?? id));
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { Log.Write($"Пристрої звуку: {ex.Message}"); }
        return result;
    }

    private static string? Name(IDevice device)
    {
        if (device.OpenPropertyStore(0, out var properties) != 0) return null;
        var key = new PropertyKey { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
        if (properties.GetValue(ref key, out var value) != 0) return null;
        var text = value.Type == 31 ? Marshal.PtrToStringUni(value.Value) : null;
        _ = PropVariantClear(ref value);
        return text;
    }

    public static string? CurrentOutput
    {
        get
        {
            try { return ((IEnumerator)new Enumerator()).GetDefaultAudioEndpoint(0, 1, out var device) == 0 && device.GetId(out var id) == 0 ? id : null; }
            catch (Exception ex) when (ex is COMException or InvalidCastException) { return null; }
        }
    }

    /// <summary>Робить пристрій основним для звуку, медіа й розмов.</summary>
    public static bool Use(string id)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfig();
            int bad = 0;
            for (int role = 0; role < 3; role++) if (policy.SetDefaultEndpoint(id, role) is var code and not 0) bad = code;
            Log.Write(bad == 0 ? "Вихід звуку змінено" : $"Вихід звуку: помилка 0x{bad:X8}");
            return bad == 0;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { Log.Write($"Вихід звуку: {ex.Message}"); return false; }
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out int count);
        [PreserveSig] int SetMasterVolumeLevel(float level, IntPtr context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr context);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    }

    /// <summary>Інтерфейс указаного пристрою; null, якщо пристрою вже нема.</summary>
    public static T? Open<T>(string id) where T : class
    {
        if (((IEnumerator)new Enumerator()).GetDevice(id, out var device) != 0) return null;
        var type = typeof(T).GUID;
        return device.Activate(ref type, 23, IntPtr.Zero, out var instance) == 0 ? (T)instance : null;
    }

    public static int? PercentOf(string id)
    {
        try { return Open<IEndpointVolume>(id) is { } v && v.GetMasterVolumeLevelScalar(out float level) == 0 ? (int)Math.Round(level * 100) : null; }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { return null; }
    }

    public static void Set(string id, int percent)
    {
        try { Open<IEndpointVolume>(id)?.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, IntPtr.Zero); }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { Log.Write($"Гучність: {ex.Message}"); }
    }

    private static T? With<T>(Func<IEndpointVolume, T?> action) where T : struct
    {
        try
        {
            var enumerator = (IEnumerator)new Enumerator();
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out var device) != 0) return null;
            var id = typeof(IEndpointVolume).GUID;
            return device.Activate(ref id, 23, IntPtr.Zero, out var instance) == 0 ? action((IEndpointVolume)instance) : null;
        }
        catch (COMException) { return null; }
        catch (InvalidCastException) { return null; }
    }

    public static int? Percent => With<int>(v => v.GetMasterVolumeLevelScalar(out float level) == 0 ? (int)Math.Round(level * 100) : null);

    public static void Change(int by) => With<int>(v =>
    {
        if (v.GetMasterVolumeLevelScalar(out float level) == 0) v.SetMasterVolumeLevelScalar(Math.Clamp(level + by / 100f, 0f, 1f), IntPtr.Zero);
        return null;
    });
}
