using System.Windows;
using System.Windows.Media;
using static PadHome.Lang;
using static PadHome.Paint;

namespace PadHome;

/// <summary>«Пуск»: плитки встановлених програм, закріплені перші.</summary>
internal sealed class AppsPage : Page
{
    private const int Rows = 4;
    private const double GroupGap = 44;
    // З вкладками вгорі заголовок зайвий, тому плитки більші.
    private static double Tile => SideMenu ? 146 : 156;
    private static double Pitch => Tile + 10;
    private static double TilesTop => SideMenu ? 196 : 164;

    private readonly Action<AppInfo> _launch;
    private readonly Action _redraw;
    private List<AppInfo> _apps = [];
    private volatile Dictionary<string, ImageSource> _icons = [];   // перечитувати всі значки щоразу надто повільно
    private List<(string Name, List<AppInfo> Items)> _groups = [];
    private readonly HashSet<string> _pinned = Apps.Pinned();
    private TileGrid _grid = new([0], Rows);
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
                dispatcher.BeginInvoke(() => { _apps = apps; Group(); _redraw(); });
            }
            catch (Exception ex) { Log.Write($"Список програм: {ex.Message}"); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public void Group()
    {
        _groups = [];
        var pinned = _apps.Where(a => _pinned.Contains(a.Id)).ToList();
        if (pinned.Count > 0) _groups.Add((T("Закріплені", "Pinned"), pinned));
        _groups.Add((T("Усі програми", "All apps"), _apps.Where(a => !_pinned.Contains(a.Id)).ToList()));
        _grid = new TileGrid([.. _groups.Select(g => g.Items.Count)], Rows);
        _tile = Math.Clamp(_tile, 0, Math.Max(_grid.Count - 1, 0));
    }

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

    public override Leave Click(Point p)
    {
        for (int i = 0; i < _grid.Count; i++) if (Box(i).Contains(p)) { if (i == _tile) Do(PadEvent.Accept); else _tile = i; break; }
        return Leave.Stay;
    }

    public override bool Step(double dt)
    {
        bool moving = Ease.To(ref _scroll, TargetScroll(), dt, 14, 0.4);
        if (_grid.Count > 0) { _enter += dt; moving |= _enter < 0.9; }
        return moving | _outline.Step(_grid.Count > 0 ? Box(_tile) : default, Focused && _grid.Count > 0, dt);
    }

    private Rect Box(int i)
    {
        var (group, column, row) = _grid.Place(i);
        var r = Place(Left + column * Pitch + group * GroupGap, TilesTop + row * Pitch, Tile, Tile);
        r.X -= _scroll;
        return r;
    }

    private double TargetScroll()
    {
        if (_grid.Count == 0) return 0;
        double left = Box(_tile).X + _scroll, right = Box(_grid.Count - 1).Right + _scroll + 70 * K;
        return Math.Clamp(left - W * 0.42, 0, Math.Max(right - W, 0));
    }

    public override void Draw(DrawingContext dc)
    {
        if (SideMenu) Title(dc, T("Пуск", "Start"));
        if (_grid.Count == 0) { Write(dc, T("Збираю список програм…", "Listing your apps…"), Left * K, TilesTop * K, 22 * K, Dim, Light); return; }
        int index = 0;
        foreach (var (name, items) in _groups)
        {
            if (items.Count > 0) Write(dc, name, Box(index).X, (TilesTop - 42) * K, 20 * K, Dim, Font);
            foreach (var app in items)
            {
                var box = Box(index);
                // Плитки з'являються хвилею зліва направо.
                double t = Math.Clamp((_enter - (box.X / W) * 0.35 - index % Rows * 0.03) / 0.3, 0, 1), shown = 1 - Math.Pow(1 - t, 3);
                index++;
                if (box.X > W || box.Right < 0 || shown <= 0) continue;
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
    }
}
