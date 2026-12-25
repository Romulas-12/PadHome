using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PadHome;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)] private struct InterfaceData { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] private struct HidAttributes { public int Size; public ushort Vid, Pid, Version; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { public int X, Y; public uint Data, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct Input { public uint Type; public MouseInput Mouse; }

    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] private static extern bool HidD_GetAttributes(SafeFileHandle handle, ref HidAttributes attributes);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SetupDiGetClassDevsW(ref Guid guid, IntPtr enumerator, IntPtr window, int flags);
    [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr device, ref Guid guid, int index, ref InterfaceData data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref InterfaceData data, IntPtr detail, int size, out int needed, IntPtr info);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("wtsapi32.dll", SetLastError = true)] private static extern bool WTSDisconnectSession(IntPtr server, int session, bool wait);
    /// <summary>Показує екран входу, програми цього користувача працюють далі.</summary>
    public static bool SwitchUser() => WTSDisconnectSession(IntPtr.Zero, -1, false);
    [DllImport("powrprof.dll", SetLastError = true)] public static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);

    /// <summary>INPUT з клавішею; розташування для 64-бітної Windows.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct KeyInput { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public ushort Key; [FieldOffset(12)] public uint Flags; }

    [DllImport("user32.dll", EntryPoint = "SendInput")] private static extern uint SendKeys(uint count, KeyInput[] inputs, int size);
    [DllImport("api-ms-win-gaming-experience-l1-1-0.dll")] private static extern bool IsGamingFullScreenExperienceActive();

    /// <summary>Чи активний режим Xbox; null, якщо ця Windows його не знає.</summary>
    public static bool? XboxModeActive
    {
        get
        {
            try { return IsGamingFullScreenExperienceActive(); }
            catch (DllNotFoundException) { return null; }
            catch (EntryPointNotFoundException) { return null; }
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetCurrentPackageFullName(ref int length, [Out] char[]? name);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int process);

    /// <summary>Чи запущено нас із пакета Windows: лише тоді PadHome може бути домашнім застосунком.</summary>
    public static bool Packaged { get; } = IsPackaged();
    private static bool IsPackaged() { int length = 0; return GetCurrentPackageFullName(ref length, null) != 15700; }   // APPMODEL_ERROR_NO_PACKAGE

    private const ushort WinKey = 0x5B;

    /// <summary>У режимі Xbox клавіша Win відкриває й закриває системний перемикач вікон.</summary>
    public static bool TapWin() => Press((WinKey, false), (WinKey, true));

    /// <summary>Чи спереду системний перемикач вікон режиму Xbox.</summary>
    public static bool SystemSwitcherInFront() => XboxModeActive == true && ForegroundProcess() == "ShellHost";

    /// <summary>
    /// Чи спереду вікно самої Windows або застосунку Xbox, яке розуміє лише геймпад Xbox: перемикач, запит про вихід із режиму.
    /// Провідник сюди входить лише в режимі Xbox, де робочого стола нема. Гра наших клавіш не отримає.
    /// </summary>
    public static bool SystemUiInFront()
    {
        if (XboxModeActive != true) return false;
        var process = ForegroundProcess();
        if (process is "ShellHost" or "explorer" or "XboxPcApp" or "XboxPcAppCE") return true;
        if (process != "ApplicationFrameHost") return false;
        var text = new char[16];
        int length = GetWindowTextW(GetForegroundWindow(), text, text.Length);
        return new string(text, 0, length).Equals("XBOX", StringComparison.OrdinalIgnoreCase);
    }

    [DllImport("kernel32.dll")] private static extern uint WTSGetActiveConsoleSessionId();
    private static readonly uint OwnSession = (uint)System.Diagnostics.Process.GetCurrentProcess().SessionId;
    /// <summary>Чи бачить екран саме цей користувач. Геймпад чують усі сеанси, навіть ті, що лишилися у фоні.</summary>
    public static bool SessionOnScreen => WTSGetActiveConsoleSessionId() == OwnSession;

    public static bool Press(params (ushort Key, bool Up)[] keys)
    {
        var inputs = keys.Select(k => new KeyInput { Type = 1, Key = k.Key, Flags = (k.Key == WinKey ? 1u : 0u) | (k.Up ? 2u : 0u) }).ToArray();
        return SendKeys((uint)inputs.Length, inputs, Marshal.SizeOf<KeyInput>()) == inputs.Length;
    }

    [StructLayout(LayoutKind.Sequential)] private struct ClientRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out ClientRect rect);

    /// <summary>Розмір вікна без рамки й заголовка.</summary>
    public static (double Width, double Height) ClientSize(IntPtr window) => GetClientRect(window, out var r) ? (r.Right, r.Bottom) : (0, 0);

    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    private const uint OnlyOrder = 0x1 | 0x2 | 0x10;   // не рухати, не міняти розміру, не активувати
    public static void SetTopmost(IntPtr window, bool on) => SetWindowPos(window, on ? -1 : -2, 0, 0, 0, 0, OnlyOrder);
    /// <summary>Ставить вікно одразу під інше; якщо було поверх усіх, перестає.</summary>
    public static void PlaceBelow(IntPtr window, IntPtr other) => SetWindowPos(window, other, 0, 0, 0, 0, OnlyOrder);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLong(IntPtr window, int index, IntPtr value);
    /// <summary>Вікно не отримує ні миші, ні фокуса.</summary>
    public static void PassThrough(IntPtr window) => SetWindowLong(window, -20, new IntPtr(GetWindowLong(window, -20).ToInt64() | 0x20 | 0x80 | 0x08000000));
    /// <summary>Чи займає вікно весь головний екран.</summary>
    public static bool FillsScreen(IntPtr window) => ClientSize(window) is var (w, h) && w >= GetSystemMetrics(0) && h >= GetSystemMetrics(1);
    /// <summary>Частка ширини екрана, яку займає вікно.</summary>
    public static double WidthOnScreen(IntPtr window) => ClientSize(window).Width / Math.Max(GetSystemMetrics(0), 1);
    [StructLayout(LayoutKind.Sequential)] private struct LastInputInfo { public int Size; public uint Time; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo info);
    /// <summary>Мітка останнього руху миші чи натискання клавіші. Лише порівнювати з іншою: від часу запуску Windows вона може відставати.</summary>
    public static uint LastInput { get { var info = new LastInputInfo { Size = 8 }; return GetLastInputInfo(ref info) ? info.Time : 0; } }
    /// <summary>Розмір головного екрана просто зараз; WPF запам'ятовує його й може відставати.</summary>
    public static (int Width, int Height) ScreenPixels => (GetSystemMetrics(0), GetSystemMetrics(1));
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out ClientRect rect);
    /// <summary>Чи лежить вікно точно на головному екрані такого розміру.</summary>
    public static bool Covers(IntPtr window, int width, int height) => GetWindowRect(window, out var r) && Math.Abs(r.Left) < 3 && Math.Abs(r.Top) < 3 && Math.Abs(r.Right - width) < 3 && Math.Abs(r.Bottom - height) < 3;
    /// <summary>Кладе вікно на головний екран, не міняючи порядку вікон і фокуса.</summary>
    public static void Stretch(IntPtr window, int width, int height) => SetWindowPos(window, IntPtr.Zero, 0, 0, width, height, 0x4 | 0x10);
    public static bool IsShown(IntPtr window) => IsWindow(window) && IsWindowVisible(window) && !IsIconic(window);
    public static void Maximize(IntPtr window) => ShowWindow(window, 3);

    [StructLayout(LayoutKind.Sequential)] private struct Position { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Position position);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    /// <summary>Рух у пікселях від поточного місця. Задаємо точне місце, бо відносний рух Windows прискорює на свій розсуд.</summary>
    public static void MoveCursor(int dx, int dy)
    {
        int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
        if (w < 2 || h < 2 || !GetCursorPos(out var p)) return;
        // Округлюємо вгору: Windows відкидає дробову частину, і крок в один піксель губився б.
        int x = Math.Clamp(p.X + dx, 0, w - 1), y = Math.Clamp(p.Y + dy, 0, h - 1);
        Mouse(0x8001, (int)((x * 65536L + w - 1) / w), (int)((y * 65536L + h - 1) / h));
    }
    public static void MouseLeft(bool down) => Mouse(down ? 0x2u : 0x4u);
    public static void MouseWheel(int delta) => Mouse(0x800, data: unchecked((uint)delta));
    private static void Mouse(uint flags, int x = 0, int y = 0, uint data = 0) =>
        SendInput(1, [new Input { Type = 0, Mouse = new MouseInput { X = x, Y = y, Data = data, Flags = flags } }], Marshal.SizeOf<Input>());

    [ComImport, Guid("4ce576fa-83dc-4F88-951c-9d0782b4e376")] private class TipInvocation;
    [ComImport, Guid("37c994e7-432b-4834-a2f7-dce1f13b834b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface ITipInvocation { void Toggle(IntPtr window); }
    [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();
    /// <summary>Показує або ховає сенсорну клавіатуру Windows.</summary>
    public static void ToggleTouchKeyboard()
    {
        try { ((ITipInvocation)new TipInvocation()).Toggle(GetDesktopWindow()); }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { Log.Write($"Екранна клавіатура: {ex.Message}"); }
    }
    /// <summary>Екранна клавіатура для нашого власного вікна.</summary>
    /// <remarks>У Windows 11 Toggle її відкриває, але не ховає, а InputPane ховає, але без звичайного поля вводу не відкриває.</remarks>
    public static void TouchKeyboard(IntPtr window, bool show)
    {
        if (show) { ToggleTouchKeyboard(); return; }
        try { if (!Windows.UI.ViewManagement.InputPaneInterop.GetForWindow(window).TryHide()) Log.Write("Екранна клавіатура не сховалася"); }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException) { Log.Write($"Екранна клавіатура: {ex.Message}"); }
    }
    public static bool TapEscape() => Press((0x1B, false), (0x1B, true));

    public static bool IsMinimized(IntPtr window) => IsIconic(window);

    [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, char[] name, ref int size);

    /// <summary>Шлях до програми; працює і для тих, що запущені від імені адміністратора.</summary>
    public static string? ProcessPath(int id)
    {
        using var process = OpenProcess(0x1000, false, id);   // QUERY_LIMITED_INFORMATION
        var name = new char[1024];
        int size = name.Length;
        return !process.IsInvalid && QueryFullProcessImageNameW(process, 0, name, ref size) ? new string(name, 0, size) : null;
    }

    /// <summary>Чи процес іще працює. Самого шляху мало: завершений процес лишається в системі, доки його хтось тримає, наприклад Steam.</summary>
    public static bool Alive(int id)
    {
        using var process = OpenProcess(0x1000, false, id);
        return !process.IsInvalid && GetExitCodeProcess(process, out uint code) && code == 259;   // STILL_ACTIVE
    }

    public static string? WindowPath(IntPtr window) { GetWindowThreadProcessId(window, out int id); return ProcessPath(id); }

    /// <summary>Чи активне вікно наше, або активного нема зовсім.</summary>
    public static bool OwnsForeground()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero) return true;
        GetWindowThreadProcessId(window, out int id);
        return id == Environment.ProcessId;
    }

    /// <summary>Назва процесу активного вікна, для журналу.</summary>
    public static string ForegroundProcess()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out int id);
        try { using var p = System.Diagnostics.Process.GetProcessById(id); return p.ProcessName; }
        catch (ArgumentException) { return "?"; }
    }

    private delegate bool EnumProc(IntPtr window, IntPtr state);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr state);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint relation);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr window, char[] text, int size);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool PostMessageW(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    /// <summary>Наше єдине вікно, яке показуємо серед інших.</summary>
    public static IntPtr HomeWindow { get; set; }

    /// <summary>Вікна, які показав би Alt+Tab, від верхнього до нижнього: перше після поточного і є попереднім.</summary>
    public static List<(IntPtr Handle, string Title, int Process)> AppWindows()
    {
        var found = new List<(IntPtr, string, int)>();
        var shell = GetShellWindow();
        var text = new char[256];
        EnumWindows((w, _) =>
        {
            if (w == shell || !IsWindowVisible(w)) return true;
            long style = GetWindowLong(w, -20).ToInt64();   // GWL_EXSTYLE
            bool tool = (style & 0x80) != 0, app = (style & 0x40000) != 0, noActivate = (style & 0x08000000) != 0;
            if (tool || (noActivate && !app) || (GetWindow(w, 4) != IntPtr.Zero && !app)) return true;   // GW_OWNER
            if (DwmGetWindowAttribute(w, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;   // приховане системою
            int length = GetWindowTextW(w, text, text.Length);
            GetWindowThreadProcessId(w, out int process);
            if (length > 0 && (process != Environment.ProcessId || w == HomeWindow)) found.Add((w, new string(text, 0, length), process));
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>Просить вікно закритися, як хрестик: програма може спитати про збереження.</summary>
    public static bool Close(IntPtr window) => PostMessageW(window, 0x10, IntPtr.Zero, IntPtr.Zero);

    /// <summary>Шляхи всіх DualSense (0CE6) і DualSense Edge (0DF2).</summary>
    public static List<string> FindDualSense() => FindHid(a => a.Vid == 0x054C && (a.Pid is 0x0CE6 or 0x0DF2), 0);

    /// <summary>Шляхи каналів пристрою з указаною сторінкою HID.</summary>
    public static List<string> FindHid(ushort vid, ushort pid, ushort page) => FindHid(a => a.Vid == vid && a.Pid == pid, page);

    [StructLayout(LayoutKind.Sequential)] private struct HidCaps { public ushort Usage, Page, Input, Output, Feature; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)] public ushort[] Rest; }
    [DllImport("hid.dll")] private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);
    [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, out HidCaps caps);

    [DllImport("hid.dll")] private static extern bool HidD_GetFeature(SafeFileHandle handle, byte[] report, int length);
    [StructLayout(LayoutKind.Sequential)] private struct RadioQuery { public int Size; }
    [DllImport("bthprops.cpl")] private static extern IntPtr BluetoothFindFirstRadio(ref RadioQuery query, out IntPtr radio);
    [DllImport("bthprops.cpl")] private static extern bool BluetoothFindRadioClose(IntPtr find);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool DeviceIoControl(IntPtr device, uint code, ref ulong input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);

    /// <summary>Довжина команди, яку приймає пристрій; 0, якщо не відповідає.</summary>
    public static int HidOutputLength(string path)
    {
        using var handle = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (handle.IsInvalid || !HidD_GetPreparsedData(handle, out var data)) return 0;
        try { return HidP_GetCaps(data, out var caps) == 0x110000 ? caps.Output : 0; }
        finally { HidD_FreePreparsedData(data); }
    }

    public static byte[]? HidFeature(string path, byte id, int length)
    {
        using var handle = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        var report = new byte[length];
        report[0] = id;
        return !handle.IsInvalid && HidD_GetFeature(handle, report, length) ? report : null;
    }

    /// <summary>Розриває з'єднання, а пара лишається. Помилка, якщо пристрій і так не під'єднано.</summary>
    public static bool BluetoothDisconnect(ulong address)
    {
        var query = new RadioQuery { Size = Marshal.SizeOf<RadioQuery>() };
        var find = BluetoothFindFirstRadio(ref query, out var radio);
        if (find == IntPtr.Zero) return false;
        BluetoothFindRadioClose(find);
        try { return DeviceIoControl(radio, 0x41000C, ref address, 8, IntPtr.Zero, 0, out _, IntPtr.Zero); }
        finally { CloseHandle(radio); }
    }

    private static bool HasPage(SafeFileHandle handle, ushort page)
    {
        if (page == 0) return true;
        if (!HidD_GetPreparsedData(handle, out var data)) return false;
        try { return HidP_GetCaps(data, out var caps) == 0x110000 && caps.Page == page; }
        finally { HidD_FreePreparsedData(data); }
    }

    private static List<string> FindHid(Func<HidAttributes, bool> match, ushort page)
    {
        var found = new List<string>();
        HidD_GetHidGuid(out var guid);
        var set = SetupDiGetClassDevsW(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12);   // PRESENT | DEVICEINTERFACE
        if (set == new IntPtr(-1)) return found;
        try
        {
            for (int i = 0; ; i++)
            {
                var data = new InterfaceData { Size = Marshal.SizeOf<InterfaceData>() };
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data)) break;
                SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out int needed, IntPtr.Zero);
                if (needed <= 4) continue;
                var detail = Marshal.AllocHGlobal(needed);
                try
                {
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, needed, out _, IntPtr.Zero)) continue;
                    var path = Marshal.PtrToStringUni(detail + 4)!;
                    using var handle = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                    var attributes = new HidAttributes { Size = Marshal.SizeOf<HidAttributes>() };
                    if (!handle.IsInvalid && HidD_GetAttributes(handle, ref attributes) && match(attributes) && HasPage(handle, page)) found.Add(path);
                }
                finally { Marshal.FreeHGlobal(detail); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return found;
    }

    /// <summary>Відкриває лише для читання у спільному режимі: Steam і гра бачать геймпад далі.</summary>
    public static FileStream? OpenShared(string path, bool write = false)
    {
        var handle = CreateFileW(path, write ? 0xC0000000 : 0x80000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        if (handle.IsInvalid) { handle.Dispose(); return null; }
        return new FileStream(handle, write ? FileAccess.ReadWrite : FileAccess.Read, 1, true);
    }

    public static bool BringToFront(IntPtr window)
    {
        if (window == IntPtr.Zero || !IsWindow(window)) return false;
        if (IsIconic(window)) ShowWindow(window, 9);   // SW_RESTORE
        // Windows дозволяє змінити активне вікно тому, хто останнім надіслав ввід. Порожній рух миші нічого не зсуває.
        SendInput(1, [new Input { Type = 0 }], Marshal.SizeOf<Input>());
        SetForegroundWindow(window);
        return GetForegroundWindow() == window;
    }
}
