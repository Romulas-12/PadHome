using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using static PadHome.Lang;
using static PadHome.Paint;

namespace PadHome;

internal enum PageId { Home, Apps, Settings, All }

/// <summary>
/// Головне вікно: угорі вкладки, магазини й налаштування, під ними один з екранів. На відміну від перемикача це звичайне вікно, тому гра відкривається над ним.
/// </summary>
internal sealed class Home
{
    /// <param name="Page">Екран, який відкриває пункт; null, якщо пункт запускає щось іззовні.</param>
    /// <param name="Tab">Вкладка ліворуч; решта пунктів значками праворуч.</param>
    private sealed record MenuItem(string Glyph, Func<string> Name, PageId? Page, bool Tab = false, Action? Run = null, ImageSource? Icon = null);

    private readonly Window _window;
    private readonly Surface _surface;
    private double _w, _h, _k;   // _k: одиниць екрана в одиниці макета 1600x900
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<PageId, Page> _pages;
    private readonly HomePage _home;
    private readonly AppsPage _apps;
    private readonly AllGamesPage _all;
    private readonly SettingsPage _settings;
    private readonly ConfirmPage _confirm;
    private MenuItem[] _menu = [];
    private readonly Func<(string Glyph, Func<string> Name, Action Run)[]> _powerItems;
    private (string Glyph, Func<string> Name, Action Run)[]? _power;   // відкрите меню живлення
    private int _powerItem;
    private bool _xbox;                  // для якого режиму побудовано меню
    private double _powerShown;
    private Brush _backdrop = null!, _sideShade = null!, _floorShade = null!, _topShade = null!, _hintShade = null!;
    private Brush[] _lights = [];

    private PageId _page = PageId.Home, _from = PageId.Home;
    private double _turn = 1;                 // перехід між екранами, від 0 до 1
    private bool _inMenu;
    private Hover? _over;                // кнопка екрана під мишею
    private Point? _mouse;
    private int _item, _hover = -1;   // _hover: пункт під мишею
    private double _drift;               // час рухомого тла: стоїть, поки вікно не активне
    private TimeSpan _drawn;
    private readonly Glide _menuGlide = new();
    private Drop _here = new();          // риска біля відкритого екрана
    private bool _hereSide;
    private Game? _art, _oldArt;
    private double _artShown = 1;

    private bool _loading, _animating;
    private TimeSpan _last;
    private string? _message;
    private double _messageShown;
    private string _messageText = "";
    private TimeSpan _messageUntil;
    private string? _starting;

    public IntPtr Handle { get; }
    public bool InFront => _window.IsVisible && Native.GetForegroundWindow() == Handle;
    private Page Current => _pages[_page];
    /// <summary>Те, чим зараз керують: питання поверх екрана або сам екран.</summary>
    private Page Top => _confirm.IsOpen ? _confirm : Current;

    public Home(Func<(string Glyph, Func<string> Name, Action Run)[]> power)
    {
        _w = SystemParameters.PrimaryScreenWidth; _h = SystemParameters.PrimaryScreenHeight;
        _k = Math.Min(_w / 1600, _h / 900);
        _powerItems = power;
        _home = new HomePage(_w, _h, _k, Play, ToggleFavorite, ShowPageOf, Remove, () => Go(PageId.All));
        _all = new AllGamesPage(_w, _h, _k, Play, ToggleFavorite, ShowPageOf, Remove, Animate);
        _apps = new AppsPage(_w, _h, _k, Launch, Animate);
        _settings = new SettingsPage(_w, _h, _k, Restyle, Animate, _home.Count);
        _confirm = new ConfirmPage(_w, _h, _k, Agreed);
        _pages = new() { [PageId.Home] = _home, [PageId.Apps] = _apps, [PageId.Settings] = _settings, [PageId.All] = _all };

        BuildMenu();

        _surface = new Surface(Draw);
        _window = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Background = Brushes.Black,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Width = _w, Height = _h, Content = _surface
        };
        Handle = new WindowInteropHelper(_window).EnsureHandle();
        Paint.Scale = HwndSource.FromHwnd(Handle).CompositionTarget.TransformToDevice.M11;   // чіткий текст і розмір чужих вікон
        ApplyStyle();
        _window.KeyDown += (_, e) => { if (Keys.Map(e.Key) is { } value) { e.Handled = true; Input.Use(Device.Keys); Do(value); } };
        _window.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Back && _power is null && !_inMenu && !_confirm.IsOpen) { e.Handled = true; Current.Backspace(); Animate(); } };
        _window.TextInput += (_, e) => { if (_power is null && !_inMenu && !_confirm.IsOpen && e.Text.Length > 0) { Current.Text(e.Text); Animate(); } };
        Accounts.Changed += () => { Ready(_games); _all.Changed(); _settings.Reread("stores"); };
        Covers.Changed += () => _window.Dispatcher.BeginInvoke(() => _surface.InvalidateVisual());
        Input.Changed += () => _window.Dispatcher.BeginInvoke(Animate);
        _window.MouseMove += (_, e) => Point(e.GetPosition(_surface));
        _window.MouseLeave += (_, _) => { _hover = -1; _over = null; Current.Hovered = null; _surface.InvalidateVisual(); };
        _window.MouseLeftButtonUp += (_, e) => Click(e.GetPosition(_surface));
        // Права й бокова кнопки миші: на крок назад.
        _window.MouseDown += (_, e) => { if (e.ChangedButton is System.Windows.Input.MouseButton.Right or System.Windows.Input.MouseButton.XButton1) { e.Handled = true; Input.Use(Device.Mouse); Do(PadEvent.Back); } };
        _window.MouseWheel += (_, e) =>
        {
            Input.Use(Device.Mouse);
            if (_power is null && !_confirm.IsOpen) Current.Wheel(e.GetPosition(_surface), -e.Delta / 120.0 * 170 * _k);
            Animate();
        };
        _window.Closing += (_, e) => { if (!_window.Dispatcher.HasShutdownStarted) { e.Cancel = true; if (Native.XboxModeActive == true) Log.Write("Головний екран просять закрити: у режимі Xbox лишаємо"); else Hide(); } };   // домашній застосунок, що сховався, зникає зі списку вікон Windows
        _window.Activated += (_, _) => { Fit(); if (!_covering && !_told) _message = null; if (_page == PageId.Settings) Restyle(); else Load(); if (_shopping && _ask is null) { _shopping = false; Accounts.RefreshOld(TimeSpan.Zero); } _settings.Refresh(); Animate(); };   // за час гри могли з'явитися нові
        CompositionTarget.Rendering += OnFrame;
        var tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        tick.Tick += (_, _) =>
        {
            if (!_window.IsVisible) return;
            if (InFront || _covering) Fit();   // гра може тимчасово змінити роздільність: за нею не женемося
            if (_xbox != (Native.XboxModeActive == true))
            {
                // Під час входу Windows вмикає режим уже після нашого старту.
                (_power, _powerShown) = (null, 0);
                BuildMenu();
                Animate();
            }
            if (_message is not null && _clock.Elapsed > _messageUntil) { _message = null; Animate(); }
            if (InFront) Batteries.Refresh();
            _surface.InvalidateVisual();
        };
        tick.Start();
        var watch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        watch.Tick += (_, _) => Watch();
        watch.Start();
        Updates.Changed += () => _window.Dispatcher.BeginInvoke(() => _surface.InvalidateVisual());
        WindowsColors.Changed += () => _window.Dispatcher.BeginInvoke(() => { Restyle(); Animate(); });
        Batteries.Changed += () => _window.Dispatcher.BeginInvoke(() => { _surface.InvalidateVisual(); Animate(); });
        Load();
    }

    private void BuildMenu()
    {
        var menu = new List<MenuItem>
        {
            new(PadIcon, () => T("Ігри", "Games"), PageId.Home, true),
            new(StartIcon, () => T("Пуск", "Start"), PageId.Apps, true)
        };
        // Значки беремо із самих програм; магазину, якого не встановлено або вимкнено, тут нема.
        foreach (var store in Stores.Active)
            menu.Add(new("\uE719", () => store.MenuName, null, false, () => { Say($"{T("Відкриваю", "Opening")}: {store.Name}", 30); store.Open(); }, Apps.FileIcon(store.Client!)));
        menu.Add(new("\uE713", () => T("Налаштування", "Settings"), PageId.Settings));
        // У режимі Xbox живлення є в меню самої Windows.
        _xbox = Native.XboxModeActive == true;
        if (!_xbox) menu.Add(new(PowerGlyph, () => T("Живлення", "Power"), null, false, () => { _power = _powerItems(); _powerItem = 0; }));
        _menu = [.. menu];
        _item = Math.Clamp(_item, 0, _menu.Length - 1);
    }

    private void ApplyStyle()
    {
        _home.Arrange();
        _backdrop = Backdrop(_w, _h, Themes.Current.Background, 0.6);
        int dark = Themes.Current.Background[2];
        // На світлому тлі темний текст потребує щільнішої підкладки, ніж білий на темному.
        bool light = (dark >> 16 & 255) + (dark >> 8 & 255) + (dark & 255) > 384;
        _sideShade = light ? Shade(dark, 0.05, 0.75, 0xF4, ShadeFrom.Left) : Shade(dark, 0.3, 1, 0xD0, ShadeFrom.Left);
        _floorShade = Shade(dark, 0, 0.72, 0xF6);
        _hintShade = Shade(dark, 0, 0.55, 0xF4);
        _topShade = Shade(dark, 0, 1, 0xB8, ShadeFrom.Top);
        _lights = [.. Themes.Current.Lights.Select(Halo)];
        _window.Title = T("Головний екран", "Home screen");   // цю назву видно в перемикачі
    }

    private void Restyle() { _installed = null; _epoch++; Lang.Use(Settings.Current.Language); Themes.Refresh(); Extensions.Refresh(); Paint.Use(Themes.Current); BuildMenu(); Load(); ApplyStyle(); _apps.Group(); _settings.Rebuild(); }

    /// <summary>Екран став іншого розміру; висота в одиницях WPF.</summary>
    public event Action<double>? Resized;
    private bool _stubborn;   // Windows не дає вікну стати на весь екран: не змагаємося з нею щосекунди

    /// <summary>Підлаштовується, коли змінили роздільність або ввімкнули інший екран.</summary>
    private void Fit()
    {
        if (!Native.SessionOnScreen) return;   // у фонового користувача розмір буває випадковий
        var (width, height) = Native.ScreenPixels;
        Fit(width, height);
    }

    private void Fit(int width, int height)
    {
        if (width < 640 || height < 480) return;   // екрана зараз нема
        double w = width / Paint.Scale, h = height / Paint.Scale;
        bool same = Math.Abs(w - _w) < 1 && Math.Abs(h - _h) < 1;
        if (same && (_stubborn || Native.Covers(Handle, width, height))) return;
        if (!same)
        {
            Log.Write($"Екран: {_w:F0}x{_h:F0} -> {w:F0}x{h:F0}");
            (_w, _h, _k, _clockWidth, _stubborn) = (w, h, Math.Min(w / 1600, h / 900), 0, false);
            foreach (var page in _pages.Values) page.Resize(_w, _h, _k);
            _confirm.Resize(_w, _h, _k);
            ApplyStyle();
            Resized?.Invoke(_h);
        }
        (_window.Left, _window.Top, _window.Width, _window.Height) = (0, 0, _w, _h);
        Native.Stretch(Handle, width, height);
        if (same) _stubborn = !Native.Covers(Handle, width, height);
        Animate();
    }

    public void Show()
    {
        Fit();
        _window.Show();
        if (Native.GetForegroundWindow() != Handle) Native.BringToFront(Handle);
        Animate();
    }

    public void ShowPage(PageId page) { Go(page); Show(); }

    public void Hide() { Uncover(IntPtr.Zero); _window.Hide(); }

    private void Go(PageId page)
    {
        _inMenu = false;
        if (page != _page)
        {
            Current.Exit();
            _from = _page;
            _page = page;
            _turn = 0;
            Current.Unwheel();
            Current.Enter();
        }
        Animate();
    }

    // ---------- ігри ----------

    /// <summary>Читає бібліотеки у фоні: на це йде читання файлів і картинок.</summary>
    private void Load()
    {
        if (_loading) return;
        _loading = true;
        var thread = new Thread(() =>
        {
            List<Game>? games = null;
            try { games = Games.Installed(); }
            catch (Exception ex) { Log.Write($"Бібліотеки ігор: {ex}"); }
            var first = games;
            _window.Dispatcher.BeginInvoke(() => Ready(first));
            // Екран уже показано; картинки, яких бракує, з'являться згодом.
            if (games is null || !Artwork.Fetch(games.Select(g => g.Id))) return;
            try { games = Games.Installed(); }
            catch (Exception ex) { Log.Write($"Бібліотеки ігор: {ex}"); return; }
            _window.Dispatcher.BeginInvoke(() => Ready(games));
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private List<Game> _games = [];

    private void Ready(List<Game>? games)
    {
        _loading = false;
        if (games is null) return;
        _games = games;
        // Встановлена гра важливіша за ту саму з акаунта.
        var known = games.Select(g => g.Id).ToHashSet();
        var account = Accounts.Games();
        var shared = account.Where(g => g.Shared is not null).ToDictionary(g => g.Id, g => g.Shared);
        foreach (var g in games) g.Shared = shared.GetValueOrDefault(g.Id);   // файли магазину про це не кажуть
        var owned = account.Where(g => !known.Contains(g.Id)).ToList();
        List<Game> installing = [.. _installing.Values.Where(i => !known.Contains(i.Game.Id)).Select(i =>
            (owned.Find(g => g.Id == i.Game.Id) is { } own ? i.Game with { Name = own.Name, LastPlayed = own.LastPlayed, Total = own.Total, Shared = own.Shared } : i.Game) with { State = i.State })];
        known.UnionWith(installing.Select(g => g.Id));
        List<Game> all = [.. installing, .. games, .. owned.Where(g => !known.Contains(g.Id))];
        foreach (var g in all) (g.Favorite, g.Waiting) = (Settings.Current.Favorites.Contains(g.Id),
            _ask?.Game.Id == g.Id ? $"{T("Підтвердьте у вікні", "Confirm in the window of")} {g.Store}"
            : _quiet?.Game.Id == g.Id ? _quiet.Remove ? T("Видаляється", "Uninstalling") : T("Починаю встановлення", "Starting the installation") : null);
        _shown = all;
        _home.Fill([.. installing, .. games], all);
        _all.Fill(all);
        Animate();
    }

    private void ShowPageOf(Game game)
    {
        if ((_message is not null && !_told) || game.Page is not { } open) return;
        Log.Write($"Сторінка в магазині: {game.Id}");
        Say($"{T("Відкриваю", "Opening")}: {game.Store}", 30);
        open();
    }

    private void ToggleFavorite(Game game)
    {
        var favorites = Settings.Current.Favorites;
        if (!favorites.Remove(game.Id)) favorites.Add(game.Id);
        Settings.Current.Save();
        Ready(_games);
    }

    private void Play(Game game)
    {
        if (game.Price is { Ready: false })
        {
            _shopping = true;
            ShowPageOf(game);
            return;
        }
        if (!game.Installed)
        {
            if (game.State is not null) return;
            // Безкоштовну гру спершу треба додати до акаунта, а це вміє лише сам магазин.
            if (game.Price is not null) { _shopping = true; Ask(game, false); } else Want(game);
            return;
        }
        if (_message is not null && !_told && _starting == game.Id) return;   // друге натискання, поки гра ще відкривається
        _starting = game.Id;
        try
        {
            Games.Start(game);
            if (game.Client is { } window) Cover(game.Name, window);
            Say($"{T("Запускаю", "Starting")}: {game.Name}", 90);
            Ready([.. _games.OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)]);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or System.IO.FileNotFoundException)
        {
            _starting = null;
            Log.Write($"{game.Name} не запустилась: {ex.Message}");
            Say($"{game.Name}: {T("не вдалося запустити", "could not start")}", 5);
        }
    }

    // ---------- встановлення й видалення ----------

    /// <summary>Питання, на яке користувач зараз відповідає у вікні магазину.</summary>
    /// <param name="Before">Вікна магазину, що вже були: питання з'явиться в новому.</param>
    private sealed class Question(Game game, bool remove, IStore store, HashSet<IntPtr> before, TimeSpan since)
    {
        public Game Game => game;
        public bool Remove => remove;
        public IStore Store => store;
        public HashSet<IntPtr> Before => before;
        public TimeSpan Since => since;
        public IntPtr Window;    // вікно з питанням, коли вже з'явилося
        public TimeSpan? Back;   // відколи PadHome знову спереду
        public TimeSpan? Gone;   // відколи вікна з питанням нема
    }

    private Question? _ask;
    private bool _shopping;   // користувач пішов у магазин: на акаунті може з'явитися нова гра
    private Dictionary<string, Installation> _installing = [];
    private HashSet<string>? _installed;
    private List<Game> _shown = [];
    private bool _reading;
    private int _epoch;   // модуль щойно вимкнули чи ввімкнули: його ігри не видалено й не встановлено
    private TimeSpan _read, _lively;   // _lively: доки перевіряти часто

    // ---------- без вікон магазину ----------

    private sealed class Quiet(Game game, bool remove)
    {
        public Game Game => game;
        public bool Remove => remove;
        public TimeSpan? Until;   // магазин погодився, але досі нічого не сталося
    }
    private Quiet? _quiet;

    /// <summary>Модуль, який зробить це без свого вікна; null, якщо не вміє або нема входу.</summary>
    private static IQuietStore? QuietStore(Game game) => Stores.Active.OfType<IQuietStore>().FirstOrDefault(s => s.Name == game.Store && s.Quiet);

    private async void Want(Game game)
    {
        if (_ask is not null || _quiet is not null) return;
        if (QuietStore(game) is not { } store) { Ask(game, false); return; }
        _confirm.Open(game, false);
        Animate();
        Offer? offer = null;
        try { offer = await store.Offer(game); }
        catch (Exception ex) { Log.Write($"{store.Name}, розмір гри: {ex.GetType().Name}"); }   // без подробиць: в адресі токен
        if (!_confirm.Waits(game)) return;   // тим часом закрили
        if (offer is null) { _confirm.Close(); Ask(game, false); }
        else _confirm.Set(offer);
        Animate();
    }

    private async void Agreed(Game game, bool remove)
    {
        if (_ask is not null || _quiet is not null) return;
        if (QuietStore(game) is not { } store) { Ask(game, remove); return; }
        Log.Write($"{(remove ? "Видалення" : "Встановлення")} без вікна: {game.Id}");
        var quiet = _quiet = new(game, remove);
        Ready(_games);
        bool taken = false;
        try { taken = await (remove ? store.Uninstall(game) : store.Install(game)); }
        catch (Exception ex) { Log.Write($"{store.Name}: {ex.GetType().Name}"); }
        if (_quiet != quiet) return;
        if (taken) quiet.Until = _clock.Elapsed + TimeSpan.FromSeconds(20);
        else { _quiet = null; Ask(game, remove); }
    }

    private void Remove(Game game)
    {
        if (game.Remove is null || _ask is not null || _quiet is not null) return;
        if (game.RemoveAsks && QuietStore(game) is null) Ask(game, true); else _confirm.Open(game, true);
        Animate();
    }

    private void Ask(Game game, bool remove)
    {
        if (_ask is not null || (_message is not null && !_told) || Stores.Active.FirstOrDefault(s => s.Name == game.Store) is not { } store) return;
        Log.Write($"{(remove ? "Видалення" : "Встановлення")}: {game.Id}");
        _message = null;
        _ask = new(game, remove, store, store.AsksApart ? [.. WindowsOf(store)] : [], _clock.Elapsed);
        Native.SetTopmost(Handle, true);   // поки магазин готує питання, його вікна не миготять
        try { if (remove) game.Remove!(); else game.Launch(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _ask = null;   // зокрема відмова у вікні Windows «Дозволити зміни?»
            Native.SetTopmost(Handle, false);
            Log.Write($"{game.Store}: {ex.Message}");
            Tell($"{game.Store}: {T("не вдалося відкрити", "could not open")}", 5);
        }
        if (_ask is not null) game.Waiting = $"{T("Підтвердьте у вікні", "Confirm in the window of")} {game.Store}";   // гри з магазину в бібліотеці ще нема
        Ready(_games);
    }

    private static IEnumerable<IntPtr> WindowsOf(IStore store) => Native.AppWindows().Where(w => store.Owns(Native.ProcessPath(w.Process)) && store.Asks(w.Handle, w.Title)).Select(w => w.Handle);

    private void Answered(string why, bool front)
    {
        Log.Write($"Магазин, {why}: {_ask!.Game.Id}");
        _ask.Game.Waiting = null;
        _ask = null;
        Native.SetTopmost(Handle, false);
        _lively = _clock.Elapsed + TimeSpan.FromMinutes(3);   // файли гри можуть зникати не одразу
        Ready(_games);
        if (front) Native.BringToFront(Handle);
    }

    /// <summary>Двічі на секунду: чи відповів користувач магазину і як посувається встановлення.</summary>
    private void Watch()
    {
        if (!_window.IsVisible) return;
        var now = _clock.Elapsed;
        if (_ask is { } ask)
        {
            if (ask.Window == IntPtr.Zero || !Native.IsShown(ask.Window))
            {
                // Після одного питання може бути друге, наприклад угода.
                var window = WindowsOf(ask.Store).FirstOrDefault(w => !ask.Before.Contains(w));
                if (window != IntPtr.Zero)
                {
                    (ask.Window, ask.Gone) = (window, null);
                    // PadHome стає одразу під питанням, тож решти вікон магазину не видно.
                    Native.PlaceBelow(Handle, window);
                    Native.BringToFront(window);
                }
                else if (ask.Window != IntPtr.Zero) ask.Gone ??= now;
            }
            ask.Back = ask.Window != IntPtr.Zero && InFront ? ask.Back ?? now : null;
            if (now - ask.Gone > TimeSpan.FromSeconds(1.5)) Answered("вікно закрито", true);
            else if (now - ask.Back > TimeSpan.FromSeconds(2) || (ask.Window == IntPtr.Zero && now - ask.Since > TimeSpan.FromSeconds(120))) Answered("без відповіді", false);
        }
        if (_quiet is { } quiet && now > quiet.Until)
        {
            Log.Write($"Магазин нічого не зробив: {quiet.Game.Id}");
            _quiet = null;
            Ask(quiet.Game, quiet.Remove);
        }
        // Коли спереду гра, не читаємо нічого.
        if (_reading || (!InFront && _ask is null)) return;
        if (now - _read < TimeSpan.FromSeconds(_ask is not null || _quiet is not null ? 0.4 : _installing.Count > 0 || now < _lively ? 1 : 15)) return;
        (_reading, _read) = (true, now);
        int epoch = _epoch;
        Task.Run(() =>
        {
            StoreState? state = null;
            try { state = Installs.Read(); }
            catch (Exception ex) { Log.Write($"Стан магазинів: {ex}"); }
            _window.Dispatcher.BeginInvoke(() => { _reading = false; if (state is not null && epoch == _epoch) Apply(state); });
        });
    }

    private void Apply(StoreState state)
    {
        var (before, old) = (_installed, _installing);
        _installed = state.Installed;
        _installing = state.Installing.Where(i => !state.Installed.Contains(i.Game.Id)).DistinctBy(i => i.Game.Id).ToDictionary(i => i.Game.Id);
        if (_ask is { } ask)
        {
            string id = ask.Game.Id;
            if (ask.Remove ? !_installed.Contains(id) : _installing.ContainsKey(id) || _installed.Contains(id)) Answered(ask.Remove ? "видалено" : "підтверджено", true);
        }
        if (_quiet is { } quiet && (quiet.Remove ? !_installed.Contains(quiet.Game.Id) : _installing.ContainsKey(quiet.Game.Id) || _installed.Contains(quiet.Game.Id)))
        {
            _quiet = null;
            Ready(_games);
        }
        if (before is not null && !before.SetEquals(_installed))
        {
            string Name(string id) => old.GetValueOrDefault(id)?.Game.Name ?? _shown.Find(g => g.Id == id)?.Name ?? "";
            foreach (var id in _installed.Except(before)) { Log.Write($"Встановлено: {id}"); if (old.ContainsKey(id)) Tell($"{T("Встановлено", "Installed")}: {Name(id)}", 5); }
            foreach (var id in before.Except(_installed)) { Log.Write($"Видалено: {id}"); Tell($"{T("Видалено", "Uninstalled")}: {Name(id)}", 5); }
            Load();
        }
        if (!old.Keys.ToHashSet().SetEquals(_installing.Keys)) Ready(_games);
        else if (_installing.Count > 0)
        {
            foreach (var g in _shown) if (_installing.TryGetValue(g.Id, out var i)) g.State = i.State;
            _surface.InvalidateVisual();
        }
    }

    private void Launch(AppInfo app)
    {
        Log.Write($"Пуск: {app.Name}");
        try { Apps.Launch(app); Say($"{T("Відкриваю", "Opening")}: {app.Name}", 8); }
        catch (Exception ex) { Log.Write($"{app.Name} не запустився: {ex.Message}"); Say($"{app.Name}: {T("не вдалося запустити", "could not start")}", 5); }
    }

    // ---------- запуск через клієнт магазину ----------

    /// <summary>Головний екран зараз поверх усіх вікон, хоча активним може бути інше.</summary>
    public bool Covering => _covering;
    private volatile bool _covering;

    /// <summary>
    /// Клієнт магазину, запускаючи гру, показує своє вікно. Доки не з'явиться вікно гри, лишаємось поверх нього.
    /// Якщо клієнт просить увійти або гра так і не стартувала, показуємо клієнт.
    /// </summary>
    private async void Cover(string name, ClientWindow store)
    {
        _covering = true;
        Native.SetTopmost(Handle, true);
        var began = _clock.Elapsed;
        TimeSpan? clientSeen = null, askedAt = null;
        bool repeated = false;
        while (_covering && _clock.Elapsed - began < TimeSpan.FromSeconds(150))
        {
            await Task.Delay(100);
            if (!_covering) return;
            var windows = Native.AppWindows().Where(w => w.Handle != Handle).Select(w => (w.Handle, w.Title, Path: Native.ProcessPath(w.Process))).ToList();
            var play = windows.FirstOrDefault(w => w.Path?.StartsWith(store.Folder, StringComparison.OrdinalIgnoreCase) == true);
            if (play.Handle != IntPtr.Zero) { Uncover(play.Handle); return; }
            var client = windows.Where(w => store.Owns(w.Path)).ToList();
            var asks = client.FirstOrDefault(w => w.Title != store.Title);   // вікно входу має іншу назву
            if (asks.Handle != IntPtr.Zero)
            {
                // Запам'ятаний вхід минає сам за кілька секунд; вікно, що лишилося, чекає на користувача.
                askedAt ??= _clock.Elapsed;
                if (_clock.Elapsed - askedAt > TimeSpan.FromSeconds(12)) { Uncover(asks.Handle); return; }
                continue;
            }
            askedAt = null;
            if (client.Count == 0) continue;
            clientSeen ??= _clock.Elapsed;
            if (!repeated && _clock.Elapsed - clientSeen > TimeSpan.FromSeconds(5) && !Running(store))
            {
                repeated = true;
                clientSeen = _clock.Elapsed;
                Log.Write($"{name}: повторюю запуск");
                try { store.Again(); } catch (System.ComponentModel.Win32Exception ex) { Log.Write(ex.Message); }
            }
            if (_clock.Elapsed - clientSeen > TimeSpan.FromSeconds(25) && !Running(store)) { Log.Write($"{name}: магазин не запустив гру"); Uncover(client[0].Handle); return; }
        }
        if (_covering) Uncover(IntPtr.Zero);
    }

    private static bool Running(ClientWindow store)
    {
        if (store.Exe is null) return false;
        var found = Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(store.Exe));
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    /// <param name="window">Кому поступитися місцем; нуль: лишитися спереду, але вже звичайним вікном.</param>
    public void Uncover(IntPtr window)
    {
        if (!_covering) return;
        _covering = false;
        _message = null;
        if (window == IntPtr.Zero) { Native.SetTopmost(Handle, false); Native.BringToFront(Handle); return; }
        Native.PlaceBelow(Handle, window);
        Native.BringToFront(window);
    }

    private bool _told;   // повідомлення лише розповідає: без кільця, і натискань не затримує
    private void Tell(string text, int seconds) { if (_message is not null && !_told) return; Say(text, seconds); _told = true; }
    private void Say(string text, int seconds) { _told = false; _message = _messageText = text; _messageUntil = _clock.Elapsed + TimeSpan.FromSeconds(seconds); Animate(); }

    // ---------- керування ----------

    public void Do(PadEvent e)
    {
        var before = Selected;
        (_hover, _over) = (-1, null);   // тепер керують не мишею
        _confirm.Hovered = null;
        Current.Hovered = null;
        foreach (var page in _pages.Values) page.Unwheel();
        Act(e);
        if (e is PadEvent.Up or PadEvent.Down or PadEvent.Left or PadEvent.Right or PadEvent.PageLeft or PadEvent.PageRight && !Selected.Equals(before)) Sounds.Move();
    }

    private void Point(Point p)
    {
        if (!Input.Moved(ref _mouse, p)) return;   // WPF повторює подію й тоді, коли змінився лише екран під нерухомою мишею
        Input.Use(Device.Mouse);
        if (_power is not null)
        {
            int at = Array.FindIndex([.. Enumerable.Range(0, _power.Length)], i => PowerBox(i).Contains(p));
            if (at >= 0 && at != _powerItem) { _powerItem = at; Sounds.Move(); _surface.InvalidateVisual(); }
            (_hover, _over) = (-1, null);
            return;
        }
        int menu = _confirm.IsOpen || Current.Modal ? -1 : Array.FindIndex(_menu, m => MenuBox(Array.IndexOf(_menu, m)).Contains(p));
        var over = menu >= 0 ? null : Top.Under(p);
        bool moved = menu != _hover || !Equals(over?.Id, _over?.Id);
        if (moved && (menu >= 0 || over is not null)) Sounds.Move();
        (_hover, _over) = (menu, over);
        Current.Hovered = _confirm.IsOpen ? null : over?.Id;
        _confirm.Hovered = _confirm.IsOpen ? over?.Id : null;
        if (moved) _surface.InvalidateVisual();
    }

    private (PageId, bool, int, object, int?) Selected => (_page, _inMenu, _item, Top.Selection, _power is null ? null : _powerItem);

    // ---------- живлення ----------

    private const string PowerGlyph = "\uE7E8";

    private void DoPower(PadEvent e)
    {
        switch (e)
        {
            case PadEvent.Up: _powerItem = Math.Max(_powerItem - 1, 0); break;
            case PadEvent.Down: _powerItem = Math.Min(_powerItem + 1, _power!.Length - 1); break;
            case PadEvent.Accept: var run = _power![_powerItem].Run; _power = null; run(); break;
            case PadEvent.Back: _power = null; break;
        }
    }

    private Rect PowerBox(int i)
    {
        var at = MenuBox(Array.FindIndex(_menu, m => m.Glyph == PowerGlyph));
        double y = Side ? Math.Min(at.Y, _h - (_shownPower.Length * 56 + 40) * _k) : 116 * _k;
        return new(Side ? at.Right + 30 * _k : _w - 370 * _k, y + 10 * _k + i * 56 * _k, 316 * _k, 52 * _k);
    }

    private (string Glyph, Func<string> Name, Action Run)[] _shownPower = [];   // останнє відкрите: ще малюється, поки гасне

    private void DrawPower(DrawingContext dc)
    {
        Rect first = PowerBox(0), last = PowerBox(_shownPower.Length - 1);
        dc.PushOpacity(_powerShown);
        dc.PushTransform(new TranslateTransform(0, (_powerShown - 1) * 16 * _k));
        dc.DrawRoundedRectangle(PanelFill, new Pen(Focus, 1.5 * _k), new Rect(first.X - 12 * _k, first.Y - 12 * _k, first.Width + 24 * _k, last.Bottom - first.Y + 24 * _k), 18 * _k, 18 * _k);
        for (int i = 0; i < _shownPower.Length; i++)
        {
            var b = PowerBox(i);
            if (i == _powerItem) dc.DrawRoundedRectangle(Focus, Input.Mouse ? null : new Pen(Line, 2.5 * _k), b, 12 * _k, 12 * _k);
            Icon(dc, _shownPower[i].Glyph, b.X + 34 * _k, b.Y + 15 * _k, 22 * _k, Fore);
            var name = Layout(_shownPower[i].Name(), 19 * _k, Fore, Font, b.Width - 80 * _k, 1);
            dc.DrawText(name, new Point(b.X + 66 * _k, b.Y + (b.Height - name.Height) / 2));
        }
        dc.Pop(); dc.Pop();
    }

    private void Act(PadEvent e)
    {
        if (_power is not null) { DoPower(e); Animate(); return; }
        if (_confirm.IsOpen) { _confirm.Do(e); Animate(); return; }
        if (e is PadEvent.PageLeft or PadEvent.PageRight && !Current.Modal) Go(e == PadEvent.PageLeft ? PageId.Home : PageId.Apps);
        else if (_inMenu) DoMenu(e);
        else
        {
            switch (Current.Do(e))
            {
                case Leave.Menu: _inMenu = true; _item = Math.Max(Array.FindIndex(_menu, m => m.Page == _page), 0); break;
                case Leave.Back when _page != PageId.Home: Go(PageId.Home); break;
            }
        }
        Animate();
    }

    private void DoMenu(PadEvent e)
    {
        switch (e)
        {
            case PadEvent.Left when !Side: case PadEvent.Up when Side: _item = Math.Max(_item - 1, 0); break;
            case PadEvent.Right when !Side: case PadEvent.Down when Side: _item = Math.Min(_item + 1, _menu.Length - 1); break;
            case PadEvent.Down or PadEvent.Right or PadEvent.Back: _inMenu = false; break;   // назад до екрана: жоден пункт не лишається вибраним
            case PadEvent.Accept: Open(_menu[_item]); break;
        }
    }

    private void Open(MenuItem item)
    {
        _inMenu = false;
        if (item.Page is { } page) Go(page);
        else if (_message is null || _told || item.Glyph == PowerGlyph) item.Run!();
    }

    private void Click(Point p)
    {
        Input.Use(Device.Mouse);
        if (_power is { } power)
        {
            // Повз меню: просто закрити, нічого під ним не натискаючи.
            _power = null;
            for (int i = 0; i < power.Length; i++) if (PowerBox(i).Contains(p)) { power[i].Run(); break; }
            Animate();
            return;
        }
        if (_confirm.IsOpen) { _confirm.Click(p); _confirm.Hovered = null; Animate(); return; }
        if (Current.Modal) { Current.Click(p); Current.Hovered = null; Animate(); return; }
        for (int i = 0; i < _menu.Length; i++) if (MenuBox(i).Contains(p)) { Open(_menu[i]); Animate(); return; }
        if (Side ? p.X < 86 * _k : p.Y < 96 * _k) return;
        _inMenu = false;
        if (Current.Click(p) == Leave.Back) Go(PageId.Home);
        Animate();
    }

    // ---------- рух ----------

    private void Animate() { if (!_animating) { _last = _clock.Elapsed; _animating = true; } _surface?.InvalidateVisual(); }

    private void OnFrame(object? sender, EventArgs e)
    {
        if (!_window.IsVisible) return;
        // Тло рухається, лише коли на нього дивляться, і не частіше ніж 30 разів на секунду: у грі воно не забирає нічого.
        bool drift = Themes.Current.Moves && _window.IsActive;
        if (!_animating && (!drift || _clock.Elapsed - _drawn < TimeSpan.FromMilliseconds(32))) return;
        if (!_animating) _last = _drawn;
        _drawn = _clock.Elapsed;
        double dt = Math.Min((_clock.Elapsed - _last).TotalSeconds, 0.05) * Themes.Current.Speed;
        _last = _clock.Elapsed;
        if (drift) _drift += dt;
        foreach (var (id, page) in _pages) page.Focused = id == _page && !_inMenu && !Input.Mouse && _power is null && !_confirm.IsOpen;
        _confirm.Focused = !Input.Mouse && _power is null;
        bool moving = Current.Step(dt) | _confirm.Step(dt);
        if (_turn < 1) { _pages[_from].Step(dt); _turn = Math.Min(_turn + dt / 0.32, 1); moving = true; }

        if (_hereSide != Side) (_here, _hereSide) = (new(), Side);   // інша тема: риска тепер в іншому напрямку
        moving |= _here.Step(HereSpan(), dt);
        moving |= _menuGlide.Step(MenuBox(_item), _inMenu && !Input.Mouse, dt);

        var art = Current.Backdrop ?? _art;   // «Пуск» лишає тінь останньої гри
        if (art?.Id != _art?.Id) { _oldArt = _art; _art = art; _artShown = 0; }
        else _art = art;   // та сама гра, але картинки могли довантажитися
        moving |= Ease.To(ref _artShown, 1, dt, 6);

        if (_power is not null) _shownPower = _power;
        moving |= Ease.To(ref _powerShown, _power is null ? 0 : 1, dt, 18);
        moving |= Ease.To(ref _messageShown, _message is null ? 0 : 1, dt, 14);
        _animating = moving || _message is not null;   // поки щось запускається, крутиться кільце
        _surface.InvalidateVisual();
    }

    // ---------- малювання ----------

    private Rect Place(double x, double y, double w, double h) => new(x * _k, y * _k, w * _k, h * _k);
    private static bool Side => Themes.Current.SideMenu;

    private const double TabIcon = 40;
    /// <summary>За найширшими цифрами, щоб значки не рухалися щохвилини.</summary>
    private double ClockWidth => _clockWidth > 0 ? _clockWidth : _clockWidth = Layout("00:00", 38 * _k, Fore, Font, 0, 1).Width / _k;
    private double _clockWidth, _batteriesLeft;

    /// <summary>Де має бути риска: під вкладкою або збоку від пункту.</summary>
    private (double, double)? HereSpan()
    {
        int i = Array.FindIndex(_menu, m => m.Page == _page && (Side || m.Tab));
        if (i < 0) return null;
        var b = MenuBox(i);
        return Side ? (b.Y + 15 * _k, b.Bottom - 15 * _k) : (b.X + 18 * _k, b.Right - 18 * _k);
    }

    private Rect MenuBox(int i)
    {
        if (Side) return Place(12, 100 + i * 72, 62, 58);
        if (_menu[i].Tab)
        {
            double x = 82 * _k;
            for (int j = 0; j < i; j++) x += Layout(_menu[j].Name(), 29 * _k, Fore, Font, 0, 1).Width + (52 + TabIcon) * _k;
            return new Rect(x, 26 * _k, Layout(_menu[i].Name(), 29 * _k, Fore, Font, 0, 1).Width + (36 + TabIcon) * _k, 54 * _k);
        }
        double end = _w / _k - 42 - ClockWidth - 14;   // одразу ліворуч від годинника
        return Place(end - 54 - (_menu.Length - 1 - i) * 66, 26, 54, 54);
    }

    private void Draw(DrawingContext dc)
    {
        dc.DrawRectangle(_backdrop, null, new Rect(0, 0, _w, _h));
        DrawArt(dc);

        if (_turn < 1 && Themes.Current.Transition != "none")
        {
            bool slide = Themes.Current.Transition == "slide";
            // Старий екран гасне швидше, ніж з'являється новий, щоб вони не змішувалися.
            double gone = Math.Clamp(_turn * 2.2, 0, 1), t = 1 - Math.Pow(1 - _turn, 3);
            int way = _page > _from ? 1 : -1;
            DrawPage(dc, _pages[_from], 1 - gone, slide ? -way * gone * 30 * _k : 0);
            DrawPage(dc, Current, t, slide ? way * (1 - t) * 70 * _k : 0);
        }
        else Current.Draw(dc);

        // Після прокрутки чи переходу під мишею може бути вже інше.
        if (_turn >= 1 && !_confirm.IsOpen && _over is not null && _mouse is { } at && Current.Under(at) is { } over) { dc.PushOpacity(0.12); dc.DrawRoundedRectangle(Fore, null, over.Box, over.Radius, over.Radius); dc.Pop(); }
        _batteriesLeft = DrawBatteries(dc, _w - 44 * _k, 80 * _k, 14 * _k);
        DrawMenu(dc);
        Write(dc, DateTime.Now.ToString("HH:mm"), _w - 42 * _k, 26 * _k, 38 * _k, Fore, Font, right: true);
        // Під підказками вміст, що йде нижче, гасне: інакше їх не прочитати.
        if (Current.More && _page != PageId.Settings) dc.DrawRectangle(_hintShade, null, new Rect(Side ? 86 * _k : 0, _h - 110 * _k, _w, 110 * _k));
        Current.DrawOver(dc);
        _confirm.Draw(dc);
        Hints(dc, (Side ? 150 : 100) * _k, _h - 36 * _k, false, _inMenu || _power is not null ? [("✕", T("Відкрити", "Open")), ("○", T("Назад", "Back"))] : Top.Hints);
        if (_powerShown > 0.01) DrawPower(dc);
        if (_messageShown > 0.01) DrawMessage(dc);
    }

    private static void DrawPage(DrawingContext dc, Page page, double opacity, double shift)
    {
        if (opacity <= 0) return;
        dc.PushOpacity(opacity);
        dc.PushTransform(new TranslateTransform(0, shift));
        page.Draw(dc);
        dc.Pop(); dc.Pop();
    }

    /// <summary>Картина вибраної гри, що повільно пливе; коли вона нечітка або її нема, видно рухомі кольорові плями.</summary>
    private void DrawArt(DrawingContext dc)
    {
        double clarity = _turn < 1 ? _pages[_from].Clarity * (1 - _turn) + Current.Clarity * _turn : Current.Clarity;
        void One(Game? game, double opacity)
        {
            if (game?.Hero is null || opacity <= 0.01 || !Themes.Current.GameArt) return;
            dc.PushOpacity(opacity);
            if (clarity < 0.99 && game.Soft is { } soft) { dc.PushOpacity(0.5 * (1 - clarity)); Fit(dc, soft, new Rect(0, 0, _w, _h)); dc.Pop(); }
            if (clarity > 0.01)
            {
                // Різні періоди наближення й зсуву, щоб рух не здавався повторюваним.
                double zoom = 1.07 + 0.05 * Math.Sin(_drift / 11), dx = Math.Sin(_drift / 17) * 0.025 * _w, dy = Math.Cos(_drift / 13) * 0.02 * _h;
                dc.PushOpacity(clarity);
                dc.PushTransform(new MatrixTransform(zoom, 0, 0, zoom, _w / 2 * (1 - zoom) + dx, _h * 0.4 * (1 - zoom) + dy));
                Fit(dc, game.Hero, new Rect(0, 0, _w, _h * 0.92));
                dc.Pop(); dc.Pop();
            }
            dc.Pop();
        }
        for (int i = 0; i < _lights.Length; i++)
        {
            double r = _h * (0.75 + 0.1 * i), x = _w * (0.5 + 0.42 * Math.Sin(_drift / (9 + i * 4) + i * 2.1)), y = _h * (0.45 + 0.4 * Math.Cos(_drift / (12 + i * 3) + i * 1.3));
            dc.DrawEllipse(_lights[i], null, new Point(x, y), r, r);
        }
        if (Themes.Image is { } own)
        {
            Fit(dc, own, new Rect(0, 0, _w, _h));
            dc.PushOpacity(Themes.Current.ImageShade);
            dc.DrawRectangle(_backdrop, null, new Rect(0, 0, _w, _h));
            dc.Pop();
        }
        if (_artShown < 1) One(_oldArt, 1 - _artShown);
        One(_art, _artShown);
        if (clarity > 0.01)
        {
            dc.PushOpacity(clarity);
            dc.DrawRectangle(_sideShade, null, new Rect(0, 0, _w * 0.62, _h));
            dc.DrawRectangle(_floorShade, null, new Rect(0, _h * 0.42, _w, _h * 0.58));
            dc.Pop();
        }
        dc.DrawRectangle(_topShade, null, new Rect(0, 0, _w, _h * 0.2));
    }

    private static Brush Halo(int color)
    {
        var c = Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color);
        return Frozen(new RadialGradientBrush(Color.FromArgb(0x34, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B)));
    }

    private static void Fit(DrawingContext dc, ImageSource image, Rect box)
    {
        double s = Math.Max(box.Width / image.Width, box.Height / image.Height), w = image.Width * s, h = image.Height * s;
        dc.DrawImage(image, new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h));
    }

    private void DrawMenu(DrawingContext dc)
    {
        if (Side) { DrawSideMenu(dc); return; }
        if (_here.Shown > 0.01)
        {
            double thick = 4 * _k * _here.Thickness, middle = 80 * _k;
            dc.PushOpacity(_here.Shown);
            dc.DrawRoundedRectangle(Accent, null, new Rect(_here.Start, middle - thick / 2, Math.Max(_here.End - _here.Start, 0), thick), thick / 2, thick / 2);
            dc.Pop();
        }
        // Рамка є, лише коли вибір справді тут; поточну вкладку видно з самого напису.
        if (_menuGlide.Shown > 0.01)
        {
            dc.PushOpacity(_menuGlide.Shown);
            dc.DrawRoundedRectangle(Focus, new Pen(Line, 2 * _k), _menuGlide.Box, 27 * _k, 27 * _k);
            dc.Pop();
        }
        for (int i = 0; i < _menu.Length; i++)
        {
            var b = MenuBox(i);
            var item = _menu[i];
            bool here = item.Page == _page, on = _inMenu && i == _item;
            if (item.Tab)
            {
                Icon(dc, item.Glyph, b.X + 31 * _k, b.Y + 14 * _k, 27 * _k, Fore);
                Write(dc, item.Name(), b.X + (18 + TabIcon) * _k, b.Y + 7 * _k, 29 * _k, Fore, Font);   // однаковий напис: інакше вкладки змінювали б ширину
            }
            else if (item.Icon is { } icon) dc.DrawImage(icon, new Rect(b.X + 12 * _k, b.Y + 12 * _k, 30 * _k, 30 * _k));
            else Icon(dc, item.Glyph, b.X + b.Width / 2, b.Y + 13 * _k, 27 * _k, here || on ? Fore : Dim);
            if (item.Page == PageId.Settings && Updates.Available is not null) dc.DrawEllipse(Accent, null, new Point(b.Right - 13 * _k, b.Y + 14 * _k), 5 * _k, 5 * _k);   // є нова версія
            if ((on || i == _hover) && !item.Tab)
            {
                // Під годинником стоїть заряд: підпис відступає від нього ліворуч.
                var name = Layout(item.Name(), 15 * _k, Fore, Font, 0, 1);
                dc.DrawText(name, new Point(Math.Min(b.X + (b.Width - name.Width) / 2, _batteriesLeft - 16 * _k - name.Width), b.Bottom + 6 * _k));
            }
        }
    }

    private void DrawSideMenu(DrawingContext dc)
    {
        dc.DrawRectangle(PanelGlass, null, new Rect(0, 0, 86 * _k, _h));
        if (_here.Shown > 0.01)
        {
            double thick = 4 * _k * _here.Thickness;
            dc.PushOpacity(_here.Shown);
            dc.DrawRoundedRectangle(Accent, null, new Rect(6 * _k - thick / 2, _here.Start, thick, Math.Max(_here.End - _here.Start, 0)), thick / 2, thick / 2);
            dc.Pop();
        }
        if (_menuGlide.Shown > 0.01)
        {
            dc.PushOpacity(_menuGlide.Shown);
            dc.DrawRoundedRectangle(Focus, new Pen(Line, 2 * _k), _menuGlide.Box, 12 * _k, 12 * _k);
            dc.Pop();
        }
        for (int i = 0; i < _menu.Length; i++)
        {
            var b = MenuBox(i);
            var item = _menu[i];
            bool here = item.Page == _page, on = _inMenu && i == _item;
            if (item.Icon is { } icon) dc.DrawImage(icon, new Rect(b.X + 15 * _k, b.Y + 13 * _k, 32 * _k, 32 * _k));
            else Icon(dc, item.Glyph, b.X + b.Width / 2, b.Y + 14 * _k, 28 * _k, here || on ? Fore : Dim);
            if (item.Page == PageId.Settings && Updates.Available is not null) dc.DrawEllipse(Accent, null, new Point(b.Right - 16 * _k, b.Y + 14 * _k), 5 * _k, 5 * _k);
            if (!on && i != _hover) continue;
            var name = Layout(item.Name(), 18 * _k, Fore, Font, 0, 1);
            var pill = new Rect(b.Right + 20 * _k, b.Y + 9 * _k, name.Width + 32 * _k, 40 * _k);
            dc.DrawRoundedRectangle(Focus, null, pill, 10 * _k, 10 * _k);
            dc.DrawText(name, new Point(pill.X + 16 * _k, pill.Y + (pill.Height - name.Height) / 2));
        }
    }

    private void DrawMessage(DrawingContext dc)
    {
        var text = Layout(_messageText, 22 * _k, Fore, Font, _w * 0.6, 1);
        double ring = _told ? 0 : 26 * _k;
        var pill = new Rect((_w - text.Width - ring) / 2 - 40 * _k, _h - 150 * _k + (1 - _messageShown) * 40 * _k, text.Width + ring + 82 * _k, 62 * _k);
        dc.PushOpacity(_messageShown);
        dc.DrawRoundedRectangle(PanelFill, new Pen(Focus, 1.5 * _k), pill, 31 * _k, 31 * _k);
        var center = new Point(pill.X + 32 * _k + ring / 2, pill.Y + pill.Height / 2);
        if (_told) { dc.DrawText(text, new Point(pill.X + (pill.Width - text.Width) / 2, pill.Y + (pill.Height - text.Height) / 2)); dc.Pop(); return; }
        double angle = _clock.Elapsed.TotalSeconds * 5;
        var arc = new StreamGeometry();
        using (var c = arc.Open())
        {
            c.BeginFigure(new Point(center.X + Math.Cos(angle) * ring / 2, center.Y + Math.Sin(angle) * ring / 2), false, false);
            c.ArcTo(new Point(center.X + Math.Cos(angle + 4.4) * ring / 2, center.Y + Math.Sin(angle + 4.4) * ring / 2), new Size(ring / 2, ring / 2), 0, true, SweepDirection.Clockwise, true, false);
        }
        dc.DrawGeometry(null, new Pen(Fore, 3 * _k) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
        dc.DrawText(text, new Point(pill.X + 32 * _k + ring + 16 * _k, pill.Y + (pill.Height - text.Height) / 2));
        dc.Pop();
    }

}
