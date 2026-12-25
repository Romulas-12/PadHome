using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using static PadHome.Lang;

namespace PadHome;

/// <summary>
/// Головний екран і «Пуск». Кнопка PS або Ctrl+Alt+Home / Ctrl+Alt+M: сюди й назад; у режимі Xbox PS відкриває перемикач самої Windows.
/// Без параметрів показує головний екран; --background: лише чекає на кнопку; --open, --open-start: одразу перемикач чи «Пуск»;
/// --no-downloads: не завантажувати картинок до ігор.
/// PS коротко: перемикач, двічі: попереднє вікно, довго: головний екран.
/// </summary>
internal static class Program
{
    private static Application _app = null!;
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
        Artwork.Allowed = !args.Contains("--no-downloads");

        _home = new Home(() =>
        [
            new("\uE708", () => T("Сон", "Sleep"), Sleep, Sleeps: true),
            new("\uE777", () => T("Перезапустити", "Restart"), () => Power("/r /t 0"), () => T("Перезапустити ПК?", "Restart the PC?")),
            new("\uE7E8", () => T("Вимкнути", "Shut down"), () => Power("/s /t 0"), () => T("Вимкнути ПК?", "Shut down the PC?")),
            new("\uE748", () => T("Змінити користувача", "Switch user"), () => { if (!Native.SwitchUser()) Log.Write("Не вдалося показати екран входу"); }),
            new("\uF3B1", () => T("Вийти з користувача", "Sign out"), () => Power("/l"), () => T("Вийти з користувача?", "Sign out?")),
            new("\uE8BB", () => T("Закрити PadHome", "Quit PadHome"), () => _app.Shutdown())
        ]);
        _mouseHint = new Hint(() => [(T("Правий стик", "Right stick"), T("Курсор", "Cursor")), ("R2", T("Натиснути", "Click")), (T("Лівий стик", "Left stick"), T("Гортати", "Scroll")), ("△", T("Клавіатура", "Keyboard")), ("○", "Esc"), ("PS", Native.XboxModeActive == true ? T("Перемикач", "Switcher") : "PadHome")]);
        Native.HomeWindow = _home.Handle;
        _home.Resized += height => Cursor.Speed = height * CursorSpeed;
        Batteries.Changed += () => _app.Dispatcher.BeginInvoke(CheckBatteries);
        var watch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };   // у грі заряд питаємо рідко
        watch.Tick += (_, _) => { if (Native.SessionOnScreen) Batteries.Refresh(); };
        watch.Start();
        Updates.Clean();
        if (!args.Contains("--no-updates"))
        {
            // Перший раз не одразу: під час входу в Windows мережі ще може не бути.
            var check = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            check.Tick += (_, _) => { check.Interval = TimeSpan.FromHours(12); Updates.Check(); };
            check.Start();
        }
        var accounts = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        accounts.Tick += (_, _) => { if (!Stores.Ready) return; accounts.Interval = TimeSpan.FromHours(1); Accounts.RefreshOld(); };
        accounts.Start();
        var modules = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        modules.Tick += (_, _) => { if (!Stores.Ready) return; modules.Stop(); Modules.Confirm(); };
        modules.Start();
        RegisterHotKeys();
        // Windows віддає фокус щойно запущеній програмі, навіть коли її вікна сховані.
        _app.Dispatcher.BeginInvoke(() => { if (!_home.InFront && Native.OwnsForeground()) Native.BringToFront(front); }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

        var waiting = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => _app.Dispatcher.BeginInvoke(GoHome), null, Timeout.Infinite, false);
        using var stop = new CancellationTokenSource();
        var pad = new PadReader(TimeSpan.FromMilliseconds(800), e => _app.Dispatcher.BeginInvoke(() => OnPad(e)), OnPadState, muted => { if (Native.SessionOnScreen) foreach (var e in Extras.Active) e.MicButton(muted); });
        var work = Task.Run(() => pad.RunAsync(stop.Token));
        PadSound.Keep += id => _app.Dispatcher.BeginInvoke(() => { Settings.Current.PadSoundOutput = id; Settings.Current.Save(); });
        PadSound.Ready += () => _app.Dispatcher.BeginInvoke(() =>
        {
            if (Native.SessionOnScreen && !_home.InFront)
                (_toast ??= new Toast()).Show(Paint.PadIcon, PadSound.Headphones ? T("Навушники й мікрофон геймпада працюють", "Controller headphones and microphone are on") : T("Динамік і мікрофон геймпада працюють", "Controller speaker and microphone are on"));
        });
        var sound = Task.Run(() => PadSound.RunAsync(stop.Token));
        if (args.Contains("--open-start")) _home.ShowPage(PageId.Apps);
        else if (!args.Contains("--background")) _home.ShowIntro();

        // Лише коли екран уже намальовано: поки Windows перевіряє незнайому бібліотеку, інші бібліотеки цього процесу теж чекають, і вікно не з'явилося б.
        _app.Dispatcher.BeginInvoke(() => Task.Run(LoadStores), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        _app.Run();
        Extras.StopAll();
        waiting.Unregister(null);
        stop.Cancel();
        Task.WaitAll([work, sound], 2000);
        return 0;
    }

    private static void LoadStores()
    {
        Thread.Sleep(150);   // перші кадри: WPF саме довантажує своє
        var time = Stopwatch.StartNew();
        try { Stores.Load(); }
        catch (Exception ex) { Log.Write($"Модулі: {ex}"); }
        Extras.Found += e => e.News += Tell;
        try { Extras.Load(); }
        catch (Exception ex) { Log.Write($"Розширення: {ex}"); }
        if (time.ElapsedMilliseconds > 3000) Log.Write($"Модулі завантажувалися {time.Elapsed.TotalSeconds:F1} с");
        _app.Dispatcher.BeginInvoke(() => _home.StoresReady());
    }

    private static void Tell(ExtraNews news) => _app.Dispatcher.BeginInvoke(() =>
    {
        if (!Native.SessionOnScreen) return;
        _toast ??= new Toast();
        if (news.Quick) _toast.ShowNow(news.Glyph, news.Text); else _toast.Show(news.Glyph, news.Text);
    });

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
        if (window == SignInWindow.Handle && window != IntPtr.Zero) return true;
        var path = Native.WindowPath(window);
        return Stores.NeedsCursor(window, path) || Extensions.HasCursor(path, Apps.WindowAppId(window));
    }

    private const double CursorSpeed = 1.4;   // висот екрана за секунду
    private static readonly StickCursor Cursor = new(SystemParameters.PrimaryScreenHeight * CursorSpeed);
    private static (IntPtr Window, bool Mouse) _front;
    private static bool _mouse;
    private static Hint _mouseHint = null!;

    private static readonly GamepadKeys SystemKeys = new();

    /// <summary>З потоку геймпада, на кожен звіт.</summary>
    private static void OnPadState(PadButtons buttons, PadSticks sticks, TimeSpan time)
    {
        bool here = Native.SessionOnScreen;
        bool used = buttons != PadButtons.None || Math.Abs(sticks.RightX) > 0.4 || Math.Abs(sticks.RightY) > 0.4;
        if (used) PadSound.Used(here);
        if (here && used) _home.Touch();
        var send = SystemKeys.Update(buttons, time, () => here && Native.SystemUiInFront());
        if (send.Count > 0) Native.Press([.. send]);
        if (here) MoveCursor(buttons, sticks, time); else MoveCursor(PadButtons.None, default, time);
    }

    /// <summary>З потоку геймпада. Мишею керуємо лише в програмах, які не розуміють геймпада.</summary>
    private static void MoveCursor(PadButtons buttons, PadSticks sticks, TimeSpan time)
    {
        var window = Native.GetForegroundWindow();
        if (window != _front.Window) _front = (window, NeedsCursor(window));
        bool typing = AllGamesPage.Typing && window == _home.Handle;   // набирають на екранній клавіатурі
        bool mouse = (_front.Mouse || typing) && !_home.Covering;
        if (mouse != _mouse) { _mouse = mouse; // Підказку досить побачити раз для кожної програми.
            bool explain = mouse && !typing && window != SignInWindow.Handle && Input.Pad && Explained.Add(Native.WindowPath(window) ?? "");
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
            if (message == 0x312) { handled = true; Toggle(); }
            return IntPtr.Zero;
        });
        const uint controlAltNoRepeat = 0x4003;
        foreach (var (id, key, name) in new[] { (1, 0x24u, "Ctrl+Alt+Home"), (2, 0x4Du, "Ctrl+Alt+M") })
            if (!Native.RegisterHotKey(_hotKeys.Handle, id, controlAltNoRepeat, key)) Log.Write($"{name}: зайнято іншою програмою");
    }

    private static void OnPad(PadEvent e)
    {
        if (!Native.SessionOnScreen) return;
        Input.Use(Device.Pad);
        if (_home.InFront && _home.Wake()) return;
        switch (e)
        {
            case PadEvent.PsShort when Native.XboxModeActive == true: if (Native.SystemSwitcherInFront()) Native.TapEscape(); else Native.TapWin(); break;
            case PadEvent.PsShort: Toggle(); break;
            case PadEvent.PsDouble: SwitchToPrevious(); break;
            case PadEvent.PsLong: if (Native.SystemSwitcherInFront()) Native.TapEscape(); GoHome(); break;
            default: if (_home.InFront && !AllGamesPage.Typing) _home.Do(e); return;
        }
        Log.Write($"Кнопка: {e}{(Native.XboxModeActive == true ? $", режим Xbox, спереду {Native.ForegroundProcess()}" : "")}");
    }

    private static void GoHome() => _home.ShowPage(PageId.Home);

    /// <summary>Поза режимом Xbox перемикача нема: кнопка веде на головний екран, а з нього назад до програми.</summary>
    private static void Toggle() { if (_home.InFront) SwitchToPrevious(); else GoHome(); }

    private static void SwitchToPrevious()
    {
        if (WindowOrder.Previous(Native.AppWindows().Select(w => w.Handle).ToList(), Native.GetForegroundWindow()) is { } window) Native.BringToFront(window);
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
