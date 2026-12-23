using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using static PadHome.Lang;

namespace PadHome;

/// <summary>
/// Головний екран, перемикач вікон і «Пуск». Перемикач: кнопка PS або Ctrl+Alt+Home / Ctrl+Alt+M.
/// Без параметрів показує головний екран; --background: лише чекає на кнопку; --open, --open-start: одразу перемикач чи «Пуск»;
/// --no-downloads: не завантажувати картинок до ігор.
/// PS коротко: перемикач, двічі: попереднє вікно, довго: головний екран.
/// </summary>
internal static class Program
{
    private static Application _app = null!;
    private static Overlay _overlay = null!;
    private static Home _home = null!;
    private static HwndSource? _hotKeys;

    [STAThread]
    private static int Main(string[] args)
    {
        using var single = new Mutex(true, @"Local\PadHome", out bool first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PadHome.Show");
        if (!first)
        {
            // Windows запускає домашній застосунок ще раз, щоб повернутися на головний екран.
            if (!args.Contains("--background")) { Native.AllowSetForegroundWindow(-1); show.Set(); }
            return 0;
        }
        Log.Write($"Старт {string.Join(' ', args)}");
        var front = Native.GetForegroundWindow();

        Lang.Use(Settings.Current.Language);
        if (args.FirstOrDefault(a => a.StartsWith("--look=", StringComparison.Ordinal)) is { } look) WindowsColors.Force(look[7..]);
        Themes.Refresh();
        Extensions.Refresh();
        Paint.Use(Themes.Current);

        _app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        string? last = null;
        _app.DispatcherUnhandledException += (_, e) =>
        {
            // Помилка малювання повторюється щокадру, а в журналі досить одного запису.
            if (e.Exception.Message != last) Log.Write($"Помилка: {e.Exception}");
            last = e.Exception.Message;
            e.Handled = true;
        };
        _overlay = new Overlay(Windows, () => { _home.ShowPage(PageId.Apps); _overlay.LeaveTo(_home.Handle); }, ShowDesktop, () =>
        [
            ("\uE708", () => T("Сон", "Sleep"), Sleep),
            ("\uE777", () => T("Перезапустити", "Restart"), () => Power("/r /t 0")),
            ("\uE7E8", () => T("Вимкнути", "Shut down"), () => Power("/s /t 0")),
            ("\uE748", () => T("Змінити користувача", "Switch user"), () => { if (!Native.SwitchUser()) Log.Write("Не вдалося показати екран входу"); }),
            ("\uF3B1", () => T("Вийти з користувача", "Sign out"), () => Power("/l")),
            // Домашній застосунок закривати нема сенсу: у повноекранному режимі лишився б порожній екран.
            .. Native.XboxModeActive == true ? Array.Empty<(string, Func<string>, Action)>() : [("\uE8BB", () => T("Закрити PadHome", "Quit PadHome"), () => _app.Shutdown())]
        ]);
        Artwork.Allowed = !args.Contains("--no-downloads");
        _home = new Home(() => _overlay.Restyle());
        _mouseHint = new Hint(() => [(T("Правий стик", "Right stick"), T("Курсор", "Cursor")), ("R2", T("Натиснути", "Click")), (T("Лівий стик", "Left stick"), T("Гортати", "Scroll")), ("△", T("Клавіатура", "Keyboard")), ("○", "Esc"), ("PS", T("Перемикач", "Switcher"))]);
        Native.HomeWindow = _home.Handle;
        _overlay.Opening += () => _home.Uncover(IntPtr.Zero);
        Batteries.Changed += () => _app.Dispatcher.BeginInvoke(CheckBatteries);
        var watch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };   // у грі заряд питаємо рідко
        watch.Tick += (_, _) => { if (Native.SessionOnScreen) Batteries.Refresh(); };
        watch.Start();
        RegisterHotKeys();
        // Windows віддає фокус щойно запущеній програмі, навіть коли її вікна сховані.
        _app.Dispatcher.BeginInvoke(() => { if (!_overlay.IsOpen && !_home.InFront && Native.OwnsForeground()) Native.BringToFront(front); }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        var waiting = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => _app.Dispatcher.BeginInvoke(GoHome), null, Timeout.Infinite, false);
        using var stop = new CancellationTokenSource();
        var pad = new PadReader(TimeSpan.FromMilliseconds(800), e => _app.Dispatcher.BeginInvoke(() => OnPad(e)), OnPadState);
        var work = Task.Run(() => pad.RunAsync(stop.Token));
        if (args.Contains("--open")) _app.Dispatcher.BeginInvoke(_overlay.Open);
        else if (args.Contains("--open-start")) _home.ShowPage(PageId.Apps);
        else if (!args.Contains("--background")) _home.Show();

        _app.Run();
        waiting.Unregister(null);
        stop.Cancel();
        work.Wait(2000);
        return 0;
    }

    private static readonly BatteryAlert LowBattery = new();
    private static Toast? _toast;

    private static void CheckBatteries()
    {
        foreach (var b in Batteries.All)
        {
            if (!LowBattery.Update($"{b.Kind} {b.Name}", b.Percent, b.Charging) || !Native.SessionOnScreen) continue;
            Log.Write($"Малий заряд: {b.Name}, {b.Percent}%");
            var what = b.Kind switch { Gadget.Pad => T("Геймпад розряджається", "Controller battery is low"), Gadget.Mouse => T("Миша розряджається", "Mouse battery is low"), _ => $"{b.Name}: {T("малий заряд", "low battery")}" };
            (_toast ??= new Toast()).Show(b.Kind switch { Gadget.Pad => Paint.PadIcon, Gadget.Mouse => "\uE962", _ => "\uE702" }, $"{what}: {b.Percent}%");
        }
    }

    private static readonly HashSet<string> Explained = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Магазини без підтримки геймпада й програми, які вибрав користувач.</summary>
    private static bool NeedsCursor(IntPtr window)
    {
        var path = Native.WindowPath(window);
        return Stores.NeedsCursor(path) || Extensions.HasCursor(path, Apps.WindowAppId(window));
    }

    private static readonly StickCursor Cursor = new(SystemParameters.PrimaryScreenHeight * 1.4);
    private static (IntPtr Window, bool Mouse) _front;
    private static bool _mouse;
    private static Hint _mouseHint = null!;

    private static readonly GamepadKeys SystemKeys = new();

    /// <summary>З потоку геймпада, на кожен звіт.</summary>
    private static void OnPadState(PadButtons buttons, PadSticks sticks, TimeSpan time)
    {
        bool here = Native.SessionOnScreen;
        var send = SystemKeys.Update(buttons, time, () => here && Native.SystemUiInFront());
        if (send.Count > 0) Native.Press([.. send]);
        if (here) MoveCursor(buttons, sticks, time); else MoveCursor(PadButtons.None, default, time);
    }

    /// <summary>З потоку геймпада. Мишею керуємо лише в програмах, які не розуміють геймпада.</summary>
    private static void MoveCursor(PadButtons buttons, PadSticks sticks, TimeSpan time)
    {
        var window = Native.GetForegroundWindow();
        if (window != _front.Window) _front = (window, NeedsCursor(window));
        bool mouse = _front.Mouse && !_home.Covering;
        if (mouse != _mouse) { _mouse = mouse; // Підказку досить побачити раз для кожної програми.
            bool explain = mouse && Input.Pad && Explained.Add(Native.WindowPath(window) ?? "");
            _app.Dispatcher.BeginInvoke(() => { if (explain) _mouseHint.Show(); else _mouseHint.Hide(); }); }
        var step = Cursor.Update(buttons, sticks, time, mouse);
        if (step.X != 0 || step.Y != 0) Native.MoveCursor(step.X, step.Y);
        if (step.Wheel != 0) Native.MouseWheel(step.Wheel);
        if (step.Left is { } down) Native.MouseLeft(down);
        if (step.Escape) Native.TapEscape();
        if (step.Keyboard) _app.Dispatcher.BeginInvoke(Native.ToggleTouchKeyboard);
    }

    private static void RegisterHotKeys()
    {
        _hotKeys = new HwndSource(new HwndSourceParameters("PadHome hotkeys") { ParentWindow = new IntPtr(-3) });   // вікно лише для повідомлень
        _hotKeys.AddHook((IntPtr _, int message, IntPtr _, IntPtr _, ref bool handled) =>
        {
            if (message == 0x312) { handled = true; _overlay.Toggle(); }
            return IntPtr.Zero;
        });
        const uint controlAltNoRepeat = 0x4003;
        foreach (var (id, key, name) in new[] { (1, 0x24u, "Ctrl+Alt+Home"), (2, 0x4Du, "Ctrl+Alt+M") })
            if (!Native.RegisterHotKey(_hotKeys.Handle, id, controlAltNoRepeat, key)) Log.Write($"{name}: зайнято іншою програмою");
    }

    /// <summary>У режимі Xbox кнопка PS відкриває перемикач самої Windows, а не наш.</summary>
    private static bool SystemSwitcher => Native.XboxModeActive == true && !_overlay.IsOpen;

    private static void OnPad(PadEvent e)
    {
        if (!Native.SessionOnScreen) return;
        Input.Use(true);
        switch (e)
        {
            case PadEvent.PsShort when SystemSwitcher: if (Native.SystemSwitcherInFront()) Native.TapEscape(); else Native.TapWin(); break;
            case PadEvent.PsShort: _overlay.Toggle(); break;
            case PadEvent.PsDouble: if (_overlay.IsOpen) _overlay.Dismiss(); else SwitchToPrevious(); break;
            case PadEvent.PsLong: if (Native.SystemSwitcherInFront()) Native.TapEscape(); GoHome(); break;
            default: if (_overlay.IsOpen) _overlay.Handle(e); else if (_home.InFront) _home.Do(e); return;
        }
        Log.Write($"Кнопка: {e}{(Native.XboxModeActive == true ? $", режим Xbox, спереду {Native.ForegroundProcess()}" : "")}");
    }

    private static List<(IntPtr, string, string?)> Windows() => [.. Native.AppWindows().Select(w => (w.Handle, w.Title, Native.ProcessPath(w.Process)))];

    private static void GoHome()
    {
        _home.ShowPage(PageId.Home);
        if (_overlay.IsOpen) _overlay.LeaveTo(_home.Handle);
    }

    private static void SwitchToPrevious()
    {
        if (WindowOrder.Previous(Native.AppWindows().Select(w => w.Handle).ToList(), Native.GetForegroundWindow()) is { } window) Native.BringToFront(window);
    }

    private static void ShowDesktop()
    {
        if (Native.XboxModeActive == true) { LeaveMode(); return; }
        _home.Hide();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        shell.MinimizeAll();
    }

    /// <summary>Головний екран ховаємо лише після виходу з режиму: Windows може перепитати, і користувач може передумати.</summary>
    private static async void LeaveMode()
    {
        if (!Native.LeaveXboxMode()) { Log.Write("Вийти з повноекранного режиму не вдалося"); return; }
        for (int i = 0; i < 120; i++)
        {
            await Task.Delay(250);
            if (Native.XboxModeActive == true) continue;
            _home.Hide();
            return;
        }
    }

    private static void Sleep()
    {
        Log.Write("Сон");
        // Виклик повертається аж після прокидання, тому не з потоку інтерфейсу.
        Task.Run(() => { if (!Native.SetSuspendState(false, false, false)) Log.Write("Заснути не вдалося"); });
    }

    private static void Power(string flag)
    {
        Log.Write($"shutdown {flag}");
        using var p = Process.Start(new ProcessStartInfo("shutdown.exe", flag) { UseShellExecute = false, CreateNoWindow = true });
    }
}
