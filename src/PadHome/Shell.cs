using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PadHome;

/// <param name="Exe">Файл програми, якщо ярлик веде до нього.</param>
internal sealed record AppInfo(string Name, string Id, string? Exe)
{
    public ImageSource? Icon { get; set; }
}

/// <summary>Живі зображення вікон, які малює сама Windows (DWM).</summary>
internal static class Thumbnail
{
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Properties
    {
        public int Flags; public Rect Destination, Source; public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool ClientOnly;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref Properties properties);

    public static IntPtr Register(IntPtr destination, IntPtr source) => DwmRegisterThumbnail(destination, source, out var t) == 0 ? t : IntPtr.Zero;
    public static void Unregister(IntPtr thumbnail) { if (thumbnail != IntPtr.Zero) _ = DwmUnregisterThumbnail(thumbnail); }

    /// <param name="scale">Пікселів екрана в одиниці WPF.</param>
    public static void Place(IntPtr thumbnail, Box box, double scale, bool visible)
    {
        if (thumbnail == IntPtr.Zero) return;
        var p = new Properties
        {
            Flags = 0x1 | 0x4 | 0x8 | 0x10,   // місце, прозорість, видимість, без рамки вікна
            Destination = new Rect { Left = (int)Math.Round(box.X * scale), Top = (int)Math.Round(box.Y * scale), Right = (int)Math.Round((box.X + box.Width) * scale), Bottom = (int)Math.Round((box.Y + box.Height) * scale) },
            Opacity = 255, Visible = visible, ClientOnly = true
        };
        _ = DwmUpdateThumbnailProperties(thumbnail, ref p);
    }
}

/// <summary>Встановлені програми з тієї самої теки, що й «Пуск» Windows, та їхні значки.</summary>
internal static class Apps
{
    [StructLayout(LayoutKind.Sequential)] private struct Size { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Bitmap { public int Type, Width, Height, WidthBytes; public ushort Planes, BitsPixel; public IntPtr Bits; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapHeader { public int Size, Width, Height; public ushort Planes, BitCount; public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant; }
    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Format; public int Id; }
    [StructLayout(LayoutKind.Sequential)] private struct PropVariant { public ushort Type; public ushort A, B, C; public IntPtr Value; public IntPtr Value2; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IImageFactory { [PreserveSig] int GetImage(Size size, int flags, out IntPtr bitmap); }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)] private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IImageFactory? item);
    [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(IntPtr window, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] private static extern int GetObject(IntPtr handle, int size, out Bitmap bitmap);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BitmapHeader info, uint usage);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    private const string Folder = @"shell:AppsFolder\";
    private static readonly string PinnedFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadHome", "pinned.json");
    // Довідка, сайти, видалення програм та інструменти обслуговування на консолі не потрібні.
    private static readonly string[] SkipWords = ["uninstall", "видалити", "readme", "release notes", "faq", "support center", "documentation"];
    private static readonly string[] SkipIds = ["odbcad32", "iscsicpl", "comexp.msc", "MdSched", "RecoveryDrive", "dfrgui", "WebExperienceHost", "WindowsBackup", "ClickToDo", "Shell.RunDialog"];

    /// <summary>Викликати з потоку STA.</summary>
    public static List<AppInfo> Installed()
    {
        var result = new List<AppInfo>();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items())
        {
            string name = item.Name, id = item.Path;
            if (id.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                || SkipWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))
                || SkipIds.Any(w => id.Contains(w, StringComparison.OrdinalIgnoreCase))) continue;
            string? exe = null;
            try { exe = item.ExtendedProperty("System.Link.TargetParsingPath") as string; }
            catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }   // застосунки з магазину файлу не мають
            result.Add(new AppInfo(name, id, exe));
        }
        return [.. result.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static void Launch(AppInfo app)
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = false, ArgumentList = { Folder + app.Id } });
    }

    public static ImageSource? AppIcon(string id) => Load(Folder + id);
    public static ImageSource? FileIcon(string path) => Load(path);

    /// <summary>Значок вікна: спершу за його застосунком (так позначено й застосунки з магазину), потім за файлом програми.</summary>
    public static ImageSource? WindowIcon(IntPtr window, string? exe)
    {
        if (window == Native.HomeWindow) return Own.Value;
        var id = WindowAppId(window);
        return (id is null ? null : Load(Folder + id)) ?? (exe is null ? null : Load(exe));
    }

    /// <summary>Власна іконка береться з програми: після оновлення Windows ще довго показує стару зі свого кешу.</summary>
    private static readonly Lazy<ImageSource> Own = new(() =>
        BitmapDecoder.Create(new Uri("pack://application:,,,/PadHome.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.MaxBy(f => f.PixelWidth)!);

    public static string? WindowAppId(IntPtr window)
    {
        var id = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(window, ref id, out var store) != 0 || store is null) return null;
        var key = new PropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
        if (store.GetValue(ref key, out var value) != 0) return null;
        string? text = value.Type == 31 ? Marshal.PtrToStringUni(value.Value) : null;
        _ = PropVariantClear(ref value);
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static ImageSource? Load(string path)
    {
        const int size = 128;
        var id = typeof(IImageFactory).GUID;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out var factory) != 0 || factory is null) return null;
        if (factory.GetImage(new Size { X = size, Y = size }, 0x4, out var bitmap) != 0) return null;   // лише значок, не ескіз
        var dc = GetDC(IntPtr.Zero);
        try
        {
            if (GetObject(bitmap, Marshal.SizeOf<Bitmap>(), out var info) == 0 || info.Width <= 0 || info.Height <= 0) return null;
            var header = new BitmapHeader { Size = Marshal.SizeOf<BitmapHeader>(), Width = info.Width, Height = -info.Height, Planes = 1, BitCount = 32 };
            var bits = new byte[info.Width * info.Height * 4];
            if (GetDIBits(dc, bitmap, 0, (uint)info.Height, bits, ref header, 0) == 0) return null;
            // Значки програм приходять зі звичайною прозорістю, застосунків із магазину з помноженою. У помноженій колір не яскравіший за прозорість;
            // якщо сплутати, півпрозорий край світиться білими крапками.
            bool straight = false;
            for (int i = 0; i < bits.Length && !straight; i += 4) straight = Math.Max(bits[i], Math.Max(bits[i + 1], bits[i + 2])) > bits[i + 3];
            var image = BitmapSource.Create(info.Width, info.Height, 96, 96, straight ? PixelFormats.Bgra32 : PixelFormats.Pbgra32, null, bits, info.Width * 4);
            image.Freeze();
            return image;
        }
        finally { ReleaseDC(IntPtr.Zero, dc); DeleteObject(bitmap); }
    }

    public static HashSet<string> Pinned()
    {
        try { return JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(PinnedFile)) ?? []; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    public static void SavePinned(HashSet<string> ids)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(PinnedFile)!); File.WriteAllText(PinnedFile, JsonSerializer.Serialize(ids)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"Закріплені не збережено: {ex.Message}"); }
    }
}
