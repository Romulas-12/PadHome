using System.Windows;
using System.Windows.Media;
using static PadHome.Lang;
using static PadHome.Paint;

namespace PadHome;

/// <summary>«Пуск»: плитки встановлених програм, закріплені перші.</summary>
internal sealed class AppsPage : Page
{
    private const int Columns = 9;
    private const double GroupGap = 60, Visible = 846;   // Visible: нижче вже підказки
    private static double Pitch => (1510 - Left) / Columns;
    private static double Tile => Pitch - 10;
    private static double TilesTop => SideMenu ? 196 : 164;

    private readonly Action<AppInfo> _launch;
    private readonly Action _redraw;
    private List<AppInfo> _apps = [];
    private volatile Dictionary<string, ImageSource> _icons = [];   // перечитувати всі значки щоразу надто повільно
    private List<(string Name, List<AppInfo> Items)> _groups = [];
    private readonly HashSet<string> _pinned = Apps.Pinned();
    private TileGrid _grid = new([0], Columns);
    private int _tile;
    private double _scroll, _enter;
    private readonly Glide _outline = new();

    public AppsPage(double width, double height, double k, Action<AppInfo> launch, Action redraw) : base(width, height, k)
    {
        _launch = launch; _redraw = redraw;
        Load();
    }

    private AppInfo? Selected => _groups.SelectMany(g => g.Items).ElementAtOrDefault(_tile);
    public override (string, string)[] Hints =>
    [
        ("✕", T("Відкрити", "Open")), ("□", Selected is { } a && _pinned.Contains(a.Id) ? T("Відкріпити", "Unpin") : T("Закріпити", "Pin")),
        .. Input.Pad && Selected is { } c ? [("△", Cursor(c) ? T("Курсор: є", "Cursor: on") : T("Курсор: нема", "Cursor: off"))] : Array.Empty<(string, string)>(),
        ("L1 R1", T("Вкладки", "Tabs")), ("○", T("Назад", "Back"))
    ];

    private static bool Cursor(AppInfo app) => Extensions.HasCursor(app.Exe, app.Id);

    public override void Enter() { _tile = 0; _scroll = 0; _enter = 0; if (_apps.Count > 0) Load(); }

    /// <summary>
    /// Користувач повернувся на цей самий екран: поки його не було, могли щось встановити або видалити.
    /// Windows додає програму до свого переліку із запізненням, тому за кілька секунд дивимося ще раз.
    /// </summary>
    public async void Refresh()
    {
        if (_apps.Count == 0) return;   // перше читання ще триває
        Load();
        await Task.Delay(5000);
        Load();
    }

    /// <summary>Щойно встановлені програми з'являються без перезапуску.</summary>
    private void Load()
    {
        var dispatcher = Application.Current.Dispatcher;
        var thread = new Thread(() =>
        {
            try
            {
                var known = _icons;
                var apps = Apps.Installed();
                foreach (var a in apps) a.Icon = known.TryGetValue(a.Id, out var icon) ? icon : Apps.AppIcon(a.Id);
                _icons = apps.Where(a => a.Icon is not null).ToDictionary(a => a.Id, a => a.Icon!);
                dispatcher.BeginInvoke(() => Show(apps));
            }
            catch (Exception ex) { Log.Write($"Список програм: {ex.Message}"); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private void Show(List<AppInfo> apps)
    {
        if (_apps.Select(a => a.Id).SequenceEqual(apps.Select(a => a.Id))) { _apps = apps; Group(); return; }
        // Вибраною лишається та сама програма, навіть якщо нова стала перед нею.
        var chosen = Selected?.Id;
        _apps = apps;
        Group();
        int same = _groups.SelectMany(g => g.Items).ToList().FindIndex(a => a.Id == chosen);
        if (same >= 0) _tile = same;
        _redraw();
    }

    public void Group()
    {
        _groups = [];
        var pinned = _apps.Where(a => _pinned.Contains(a.Id)).ToList();
        if (pinned.Count > 0) _groups.Add((T("Закріплені", "Pinned"), pinned));
        _groups.Add((T("Усі програми", "All apps"), _apps.Where(a => !_pinned.Contains(a.Id)).ToList()));
        _grid = new TileGrid([.. _groups.Select(g => g.Items.Count)], Columns);
        _tile = Math.Clamp(_tile, 0, Math.Max(_grid.Count - 1, 0));
    }

    public override object Selection => _tile;

    public override Leave Do(PadEvent e)
    {
        var app = Selected;
        switch (e)
        {
            case PadEvent.Up:
                int above = _grid.Go(_tile, Move.Up);
                if (above == _tile) return Edge(Move.Up);
                _tile = above;
                break;
            case PadEvent.Down: _tile = _grid.Go(_tile, Move.Down); break;
            case PadEvent.Left:
                int next = _grid.Go(_tile, Move.Left);
                if (next == _tile) return Edge(Move.Left);
                _tile = next;
                break;
            case PadEvent.Right: _tile = _grid.Go(_tile, Move.Right); break;
            case PadEvent.Accept when app is not null: _launch(app); break;
            case PadEvent.Close when app is not null:
                if (!_pinned.Remove(app.Id)) _pinned.Add(app.Id);
                Apps.SavePinned(_pinned);
                Group();
                _tile = Math.Max(_groups.SelectMany(g => g.Items).ToList().FindIndex(a => a.Id == app.Id), 0);
                break;
            case PadEvent.More when app is not null:
                CursorApps.Toggle(Extensions.Cursor, Settings.Current.CursorOn, Settings.Current.CursorOff, app.Exe, app.Id);
                Settings.Current.Save();
                break;
            case PadEvent.Back: return Leave.Back;
        }
        return Leave.Stay;
    }

    public override Hover? Under(Point p)
    {
        for (int i = 0; i < _grid.Count; i++) if (Box(i) is var box && box.Contains(p)) return new(i, box, Round(12));
        return null;
    }

    public override Leave Click(Point p)
    {
        for (int i = 0; i < _grid.Count; i++) if (Box(i).Contains(p)) { _tile = i; Do(PadEvent.Accept); break; }
        return Leave.Stay;
    }

    public override bool Step(double dt)
    {
        bool moving = Slide(ref _scroll, TargetScroll(), dt);
        if (_grid.Count > 0) { _enter += dt; moving |= _enter < 0.9; }
        return moving | _outline.Step(_grid.Count > 0 ? Box(_tile) : default, Focused && _grid.Count > 0, dt);
    }

    private Rect Box(int i)
    {
        var (group, column, row) = _grid.Place(i);
        var r = Place(Left + column * Pitch, TilesTop + row * Pitch + group * GroupGap, Tile, Tile);
        r.Y -= _scroll;
        return r;
    }

    protected override (double At, double End) Scrolled => (_scroll, _grid.Count == 0 ? 0 : Math.Max(Box(_grid.Count - 1).Bottom + _scroll - Visible * K, 0));
    private double TargetScroll() => _grid.Count == 0 ? 0 : ScrollTo(Math.Clamp(Box(_tile).Y + _scroll - H * 0.42, 0, Scrolled.End));

    public override void Draw(DrawingContext dc)
    {
        if (SideMenu) Title(dc, T("Пуск", "Start"));
        if (_grid.Count == 0) { Write(dc, T("Збираю список програм…", "Listing your apps…"), Left * K, TilesTop * K, 22 * K, Dim, Light); return; }
        // Угорі плитки ховаються під вкладками, а не перекривають їх.
        dc.PushClip(new RectangleGeometry(new Rect(0, _scroll > 1 ? (SideMenu ? 130 : 92) * K : 0, W, H)));
        int index = 0;
        foreach (var (name, items) in _groups)
        {
            if (items.Count > 0) Write(dc, name, Left * K, Box(index).Y - 42 * K, 20 * K, Dim, Font);
            foreach (var app in items)
            {
                var box = Box(index);
                // Плитки з'являються хвилею згори вниз.
                double t = Math.Clamp((_enter - (box.Y / H) * 0.35 - index % Columns * 0.012) / 0.3, 0, 1), shown = 1 - Math.Pow(1 - t, 3);
                index++;
                if (box.Y > H || box.Bottom < 0 || shown <= 0) continue;
                dc.PushOpacity(shown);
                dc.PushTransform(new ScaleTransform(0.86 + 0.14 * shown, 0.86 + 0.14 * shown, box.X + box.Width / 2, box.Y + box.Height / 2));
                dc.DrawRoundedRectangle(Tiles[Math.Abs(StableHash(app.Id)) % Tiles.Length], null, box, Round(12), Round(12));
                double s = box.Width * 0.44;
                if (app.Icon is { } icon) dc.DrawImage(icon, new Rect(box.X + (box.Width - s) / 2, box.Y + box.Height * 0.14, s, s));
                var caption = Layout(app.Name, 14.5 * K, White, Font, box.Width - 22 * K, 2);
                dc.DrawText(caption, new Point(box.X + 12 * K, box.Bottom - 10 * K - caption.Height));
                if (Cursor(app)) Write(dc, "\uE8B0", box.Right - 30 * K, box.Y + 11 * K, 17 * K, White, Glyphs);
                dc.Pop(); dc.Pop();
            }
        }
        Outline(dc, _outline, Round(12));
        dc.Pop();
    }
}
