using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using static PadHome.Lang;
using static PadHome.Paint;

namespace PadHome;

internal sealed class WindowCard(IntPtr handle, string title)
{
    public IntPtr Handle { get; } = handle;
    public string Title { get; } = title;
    public ImageSource? Icon { get; set; }
    public IntPtr Thumb { get; set; }
    public (double Width, double Height) Source { get; set; }
}

/// <summary>
/// Перемикач вікон і «Пуск». Складається з двох вікон: нижнє непрозоре, на ньому Windows малює живі картки;
/// верхнє прозоре, з рамками, підписами й кнопками, бо живі картки завжди лягають поверх вмісту свого вікна.
/// </summary>
internal sealed class Overlay
{
    private enum Mode { Cards, Power }
    private enum Row { Volume, Cards, Bar }

    private static readonly Brush CardFill = Solid(0x1A, 0x1C, 0x20);
    private static (string Glyph, string Name)[] Bar => [(StartIcon, T("Пуск", "Start")), ("\uE7F4", T("Робочий стіл", "Desktop")), ("\uE7E8", T("Живлення", "Power"))];

    private readonly Window _back, _front;
    private readonly Surface _backSurface, _frontSurface;
    private readonly Func<(string Glyph, Func<string> Name, Action Run)[]> _powerItems;
    private (string Glyph, Func<string> Name, Action Run)[] _power = [];
    private readonly Action _desktop, _start;
    private readonly Glide _barGlide = new();
    private static Rect Rect(Box b) => new(b.X, b.Y, b.Width, b.Height);
    private readonly Func<List<(IntPtr Handle, string Title, string? Exe)>> _windows;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly double _w, _h, _scale;
    private Brush _cardsBackdrop = null!;

    private List<WindowCard> _cards = [];
    private Mode _mode;
    private Row _row;
    private int _card, _bar, _powerItem;
    private double _position, _intro, _menu;
    private TimeSpan _last;
    private bool _animating;
    private IntPtr _before;
    private IntPtr _closing;
    private int? _volume;   // читаємо не щокадру: це виклик до служби звуку

    /// <summary>Перед показом, коли активне ще попереднє вікно.</summary>
    public event Action? Opening;
    public bool IsOpen => _back.IsVisible;

    public Overlay(Func<List<(IntPtr, string, string?)>> windows, Action start, Action desktop, Func<(string Glyph, Func<string> Name, Action Run)[]> power)
    {
        _windows = windows; _start = start; _desktop = desktop; _powerItems = power;
        _w = SystemParameters.PrimaryScreenWidth; _h = SystemParameters.PrimaryScreenHeight;
        Restyle();
        _backSurface = new Surface(DrawBack); _frontSurface = new Surface(DrawFront);
        _back = Make(_backSurface, false); _front = Make(_frontSurface, true);
        var handle = new WindowInteropHelper(_back).EnsureHandle();
        _scale = HwndSource.FromHwnd(handle)!.CompositionTarget!.TransformToDevice.M11;
        Paint.Scale = _scale;
        _front.Owner = _back;
        _front.ShowActivated = false;
        foreach (var w in new[] { _back, _front })
        {
            w.KeyDown += OnKey;
            w.Closing += (_, e) => { if (!w.Dispatcher.HasShutdownStarted) { e.Cancel = true; Dismiss(); } };
        }
        _front.MouseLeftButtonUp += (_, e) => Click(e.GetPosition(_frontSurface));
        _front.MouseWheel += (_, e) => Handle(e.Delta > 0 ? PadEvent.Left : PadEvent.Right);
        CompositionTarget.Rendering += OnFrame;
        var tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };   // годинник і гучність
        tick.Tick += (_, _) => { if (IsOpen) { _volume = Volume.Percent; Redraw(); } };
        tick.Start();
        Batteries.Changed += () => _back.Dispatcher.BeginInvoke(() => { if (IsOpen) Redraw(); });
    }

    /// <summary>Після зміни мови чи кольору тла.</summary>
    public void Restyle()
    {
        _cardsBackdrop = Backdrop(_w, _h, Themes.Current.Switcher, 0.5);
    }

    private Window Make(UIElement content, bool transparent) => new()
    {
        Title = "PadHome", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = transparent,
        Background = transparent ? Brushes.Transparent : Brushes.Black, Topmost = true, ShowInTaskbar = false,
        WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Width = _w, Height = _h, Content = content
    };

    // ---------- відкриття й закриття ----------

    public void Toggle() { if (IsOpen) Dismiss(); else Open(); }

    public void Open()
    {
        if (!IsOpen) Opening?.Invoke();
        if (!IsOpen) _before = Native.GetForegroundWindow();
        _mode = Mode.Cards;
        _row = Row.Cards; _bar = 0; _powerItem = 0; _closing = IntPtr.Zero;
        Fill();
        _card = Math.Max(_cards.FindIndex(c => c.Handle == _before), 0);
        if (_cards.Count == 0) _row = Row.Bar;
        _position = _card;
        _intro = 0;
        _volume = Volume.Percent;
        Batteries.Refresh();
        _back.Show();
        _front.Show();
        if (!Native.BringToFront(new WindowInteropHelper(_back).Handle)) Log.Write("Перемикач показано, але активним не став");
        Animate();
    }

    private void Fill()
    {
        Release();
        var target = new WindowInteropHelper(_back).Handle;
        _cards = [.. _windows().Select(w =>
        {
            var thumb = Native.IsMinimized(w.Handle) ? IntPtr.Zero : Thumbnail.Register(target, w.Handle);
            return new WindowCard(w.Handle, w.Title) { Icon = Apps.WindowIcon(w.Handle, w.Exe), Thumb = thumb, Source = Native.ClientSize(w.Handle) };
        })];
        _card = Math.Clamp(_card, 0, Math.Max(_cards.Count - 1, 0));
    }

    private void Release() { foreach (var c in _cards) { Thumbnail.Unregister(c.Thumb); c.Thumb = IntPtr.Zero; } }

    public void Dismiss()
    {
        // Вікно могло закритися, або нас відкрили, коли активного вікна не було: тоді верхнє з карток.
        bool known = _cards.Any(c => c.Handle == _before);
        LeaveTo(known || _cards.Count == 0 ? _before : _cards[0].Handle);
    }

    /// <summary>Перемикає на вікно й переконується, що клавіатура теж перейшла: Windows робить це не одразу й не завжди.</summary>
    public async void LeaveTo(IntPtr window)
    {
        Leave(() => Native.BringToFront(window));
        for (int i = 0; i < 5; i++)
        {
            await Task.Delay(60);
            if (IsOpen || Native.GetForegroundWindow() == window || !Native.IsWindow(window)) return;
            if (!Native.OwnsForeground() || Native.GetForegroundWindow() == Native.HomeWindow) return;   // користувач уже перейшов деінде
            Native.BringToFront(window);
        }
        Log.Write($"Фокус не перейшов до вікна, спереду {Native.ForegroundProcess()}");
    }

    /// <summary>Поки ми активні, Windows дозволяє передати фокус далі, тому спершу дія, потім ховаємось.</summary>
    private void Leave(Action action)
    {
        action();
        _front.Hide();
        _back.Hide();
        _animating = false;
        Release();
        _cards = [];
    }

    // ---------- керування ----------

    public void Handle(PadEvent e)
    {
        if (e is not PadEvent.Close) _closing = IntPtr.Zero;
        switch (_mode)
        {
            case Mode.Power: HandlePower(e); break;
            default: HandleCards(e); break;
        }
        if (IsOpen) Animate();
    }

    private void HandleCards(PadEvent e)
    {
        int side = e == PadEvent.Left ? -1 : e == PadEvent.Right ? 1 : 0;
        switch (e)
        {
            case PadEvent.Up: _row = _row == Row.Bar && _cards.Count > 0 ? Row.Cards : Row.Volume; break;
            case PadEvent.Down: _row = _row == Row.Volume && _cards.Count > 0 ? Row.Cards : Row.Bar; break;
            case PadEvent.Left or PadEvent.Right when _row == Row.Cards: _card = Math.Clamp(_card + side, 0, _cards.Count - 1); break;
            case PadEvent.Left or PadEvent.Right when _row == Row.Bar: _bar = Math.Clamp(_bar + side, 0, Bar.Length - 1); break;
            case PadEvent.Left or PadEvent.Right: Volume.Change(side * 5); _volume = Volume.Percent; break;
            case PadEvent.Accept when _row == Row.Cards && _cards.Count > 0: LeaveTo(_cards[_card].Handle); break;
            case PadEvent.Accept when _row == Row.Bar: Press(); break;
            case PadEvent.Close when _row == Row.Cards && _cards.Count > 0: CloseCard(_cards[_card]); break;
            case PadEvent.Back: Dismiss(); break;
        }
    }

    private void Press()
    {
        if (_bar == 0) _start();
        else if (_bar == 1) Leave(_desktop);
        else { _power = _powerItems(); _mode = Mode.Power; _powerItem = 0; _menu = 0; }
    }

    private void HandlePower(PadEvent e)
    {
        switch (e)
        {
            case PadEvent.Up: _powerItem = Math.Max(_powerItem - 1, 0); break;
            case PadEvent.Down: _powerItem = Math.Min(_powerItem + 1, _power.Length - 1); break;
            case PadEvent.Accept: Leave(_power[_powerItem].Run); break;
            case PadEvent.Back: _mode = Mode.Cards; break;
        }
    }

    /// <summary>Закриває вікно після другого натискання; програма ще може спитати про збереження.</summary>
    private async void CloseCard(WindowCard card)
    {
        if (_closing != card.Handle) { _closing = card.Handle; return; }
        _closing = IntPtr.Zero;
        Native.Close(card.Handle);
        for (int i = 0; i < 20 && Native.IsWindow(card.Handle); i++) await Task.Delay(100);
        if (!IsOpen) return;
        if (Native.IsWindow(card.Handle)) { LeaveTo(card.Handle); return; }   // питає про збереження
        Fill();
        if (_cards.Count == 0) _row = Row.Bar;
        Animate();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (Keys.Map(e.Key) is { } value) { e.Handled = true; Input.Use(false); Handle(value); }
    }

    private void Click(Point p)
    {
        Input.Use(false);
        if (_mode == Mode.Power)
        {
            for (int i = 0; i < _power.Length; i++) if (In(PowerBox(i), p)) { _powerItem = i; Handle(PadEvent.Accept); return; }
            Handle(PadEvent.Back);
            return;
        }
        for (int i = 0; i < Bar.Length; i++) if (In(BarBox(i), p)) { _row = Row.Bar; _bar = i; Handle(PadEvent.Accept); return; }
        for (int i = 0; i < _cards.Count; i++)
            if (In(CardLayout.Card(i, _position, _w, _h), p)) { _row = Row.Cards; bool open = i == _card; _card = i; if (open) Handle(PadEvent.Accept); else Animate(); return; }
        Dismiss();
    }

    private static bool In(Box b, Point p) => p.X >= b.X && p.X <= b.X + b.Width && p.Y >= b.Y && p.Y <= b.Y + b.Height;

    // ---------- рух ----------

    private void Animate() { if (!_animating) { _last = _clock.Elapsed; _animating = true; } Redraw(); }

    private void OnFrame(object? sender, EventArgs e)
    {
        if (!_animating || !IsOpen) return;
        PlaceThumbs();   // місця попереднього кадру: WPF показує рамки на кадр пізніше, ніж Windows картки
        double dt = Math.Min((_clock.Elapsed - _last).TotalSeconds, 0.05) * Themes.Current.Speed;
        _last = _clock.Elapsed;
        _intro = Math.Min(_intro + dt / 0.2, 1);
        double ease = 1 - Math.Exp(-dt * 16);
        _position += (_card - _position) * ease;
        bool menu = Ease.To(ref _menu, _mode == Mode.Power ? 1 : 0, dt, 16) | _barGlide.Step(Rect(BarBox(_bar)), _row == Row.Bar || _mode == Mode.Power, dt);
        if (Math.Abs(_card - _position) < 0.002 && _intro >= 1 && !menu) { _position = _card; _animating = false; }
        Redraw();
    }

    private void Redraw()
    {
        if (!_animating) PlaceThumbs();
        _backSurface.InvalidateVisual();
        _frontSurface.InvalidateVisual();
    }

    /// <summary>Під час відкриття вибране вікно зменшується з повного екрана до картки.</summary>
    private Box CardBox(int i)
    {
        var box = CardLayout.Card(i, _position, _w, _h);
        return i == _card && _intro < 1 ? Box.Lerp(new Box(0, 0, _w, _h), box, 1 - Math.Pow(1 - _intro, 3)) : box;
    }

    private void PlaceThumbs()
    {
        for (int i = 0; i < _cards.Count; i++)
        {
            var box = CardBox(i);
            bool visible = box.X < _w && box.X + box.Width > 0;
            Thumbnail.Place(_cards[i].Thumb, CardLayout.Fit(box, _cards[i].Source.Width, _cards[i].Source.Height), _scale, visible);
        }
    }

    // ---------- малювання ----------

    private void DrawBack(DrawingContext dc)
    {
        dc.DrawRectangle(_cardsBackdrop, null, new Rect(0, 0, _w, _h));
        for (int i = 0; i < _cards.Count; i++)
        {
            var b = CardBox(i);
            dc.DrawRectangle(CardFill, null, new Rect(b.X, b.Y, b.Width, b.Height));
            double s = b.Height * 0.3;
            if (_cards[i].Thumb == IntPtr.Zero && _cards[i].Icon is { } icon) dc.DrawImage(icon, new Rect(b.X + (b.Width - s) / 2, b.Y + (b.Height - s) / 2, s, s));
        }
    }

    private void DrawFront(DrawingContext dc)
    {
        // Прозоре вікно пропускає мишу крізь порожні місця, майже невидима заливка її ловить.
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), null, new Rect(0, 0, _w, _h));
        DrawCards(dc);
        Write(dc, DateTime.Now.ToString("HH:mm"), _w - 34, 22, 30, Fore, Font, right: true);
        DrawBatteries(dc, _w - 36, 66, 13);
    }

    private void DrawCards(DrawingContext dc)
    {
        for (int i = 0; i < _cards.Count; i++)
        {
            var b = CardBox(i);
            if (b.X > _w || b.X + b.Width < 0) continue;
            var rect = new Rect(b.X, b.Y, b.Width, b.Height);
            bool on = i == _card;
            double k = b.Width / (_w * 0.506), head = 56 * k;
            dc.DrawRectangle(HeadShade, null, new Rect(b.X, b.Y, b.Width, head * 1.7));
            // Живу картку заокруглити не можна, тому кути закриваємо кольором тла.
            var corners = Geometry.Combine(new RectangleGeometry(rect), new RectangleGeometry(rect, 14, 14), GeometryCombineMode.Exclude, null);
            dc.DrawGeometry(_cardsBackdrop, null, corners);
            if (_cards[i].Icon is { } icon) dc.DrawImage(icon, new Rect(b.X + 22 * k, b.Y + 14 * k, 34 * k, 34 * k));
            string title = _closing == _cards[i].Handle ? T("Закрити? Натисніть ще раз", "Close? Press again") : _cards[i].Title;
            Write(dc, title, b.X + 68 * k, b.Y + 17 * k, 19 * k, White, Font, max: b.Width - 90 * k);
            if (on) dc.DrawRoundedRectangle(null, new Pen(_row == Row.Cards && _mode == Mode.Cards ? Line : Focus, 2.5), rect, 14, 14);
        }

        double size = 46, gap = 18, x = (_w - _cards.Count * size - (_cards.Count - 1) * gap) / 2;
        for (int i = 0; i < _cards.Count; i++, x += size + gap)
        {
            if (_cards[i].Icon is { } icon) dc.DrawImage(icon, new Rect(x, 28, size, size));
            if (i == _card) dc.DrawRoundedRectangle(Accent, null, new Rect(x, 80, size, 6), 3, 3);
        }
        if (_cards.Count == 0) Write(dc, T("Нічого не запущено", "Nothing is running"), _w / 2, _h * 0.45, 26, Dim, Light, center: true);

        bool volume = _row == Row.Volume && _mode == Mode.Cards;
        if (volume) dc.DrawRoundedRectangle(Focus, null, new Rect(20, 24, 142, 50), 10, 10);
        Write(dc, "\uE767", 32, 34, 28, Fore, Glyphs);
        if (_volume is { } percent) Write(dc, volume ? $"◂ {percent}% ▸" : $"{percent}%", 72, 37, 18, volume ? Fore : Dim, Font);

        var first = BarBox(0); var last = BarBox(Bar.Length - 1);
        dc.DrawRoundedRectangle(PanelFill, null, new Rect(first.X - 14, first.Y - 14, last.X + last.Width - first.X + 28, first.Height + 28), 16, 16);
        if (_barGlide.Shown > 0.01) { dc.PushOpacity(_barGlide.Shown); dc.DrawRoundedRectangle(Focus, new Pen(Line, 2), _barGlide.Box, 10, 10); dc.Pop(); }
        for (int i = 0; i < Bar.Length; i++)
        {
            var b = BarBox(i);
            bool on = _bar == i && (_row == Row.Bar || _mode == Mode.Power);
            Icon(dc, Bar[i].Glyph, b.X + b.Width / 2, b.Y + 14, 28, Fore);
            if (on && _mode == Mode.Cards) Write(dc, Bar[i].Name, _w / 2, b.Y + b.Height + 20, 15, Dim, Font, center: true);
        }
        if (_mode == Mode.Cards && _row == Row.Cards && _cards.Count > 0) Hints(dc, _w / 2, first.Y + first.Height + 20, true, ("✕", T("Відкрити", "Open")), ("□", T("Закрити", "Close")), ("○", T("Назад", "Back")));

        if (_mode != Mode.Power) return;
        dc.PushOpacity(_menu);
        dc.PushTransform(new TranslateTransform(0, (1 - _menu) * 24));
        var top = PowerBox(0); var bottom = PowerBox(_power.Length - 1);
        dc.DrawRoundedRectangle(PanelFill, new Pen(Focus, 1), new Rect(top.X - 10, top.Y - 10, top.Width + 20, bottom.Y + bottom.Height - top.Y + 20), 16, 16);
        for (int i = 0; i < _power.Length; i++)
        {
            var b = PowerBox(i);
            if (i == _powerItem) dc.DrawRoundedRectangle(Focus, new Pen(Line, 2), new Rect(b.X, b.Y, b.Width, b.Height), 10, 10);
            Write(dc, _power[i].Glyph, b.X + 18, b.Y + 13, 20, Fore, Glyphs);
            Write(dc, _power[i].Name(), b.X + 56, b.Y + 11, 18, Fore, Font);
        }
        dc.Pop();
        dc.Pop();
    }

    private Box BarBox(int i) { const double size = 60, gap = 10; return new(_w / 2 - (Bar.Length * size + (Bar.Length - 1) * gap) / 2 + i * (size + gap), _h * 0.84, size, size); }
    private Box PowerBox(int i) { const double row = 48; return new(_w / 2 - 150, _h * 0.84 - 36 - (_power.Length - i) * (row + 4), 300, row); }

    /// <summary>Під підписом картки майже суцільне тло, бо там-таки буває власний заголовок програми.</summary>
    private static readonly Brush HeadShade = MakeHeadShade();

    private static Brush MakeHeadShade()
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (alpha, at) in new[] { (0xF8, 0.0), (0xEC, 0.55), (0x00, 1.0) }) b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)alpha, 0x10, 0x12, 0x15), at));
        b.Freeze();
        return b;
    }
}
