using System.Windows;
using System.Windows.Media;
using static PadHome.Lang;
using static PadHome.Paint;

namespace PadHome;

/// <summary>Ігри. Що саме є на екрані й у якому порядку, каже тема: ряд улюблених, ряд останніх, вибрана гра, бібліотека.</summary>
internal sealed class HomePage(double width, double height, double k, Action<Game> play, Action<Game> favorite, Action<Game> page, Action<Game> remove, Action openAll) : Page(width, height, k)
{
    private const double Small = 100, Big = 164, RowHeight = 174, InfoHeight = 294, Visible = 846;
    private const int RowMax = 11;

    /// <param name="Titled">Ряд не перший, тому має заголовок.</param>
    private sealed record Section(string Kind, double Y, double Height, bool Titled);

    private List<Game> _games = [], _all = [], _favorites = [], _recent = [];
    private List<Section> _sections = [];
    private readonly Dictionary<string, int> _at = new() { ["favorites"] = 0, ["recent"] = 0, ["library"] = 0 };
    private readonly Dictionary<string, double[]> _grow = new() { ["favorites"] = new double[RowMax], ["recent"] = new double[RowMax] };
    private string _focus = "library";
    private string _from = "library";   // ряд, з якого перейшли до кнопок вибраної гри
    private int _button;                // місце в Acts
    private bool _loaded, _started;
    private double _info = 1, _scroll;
    private readonly Glide _outline = new();
    private SortMenu? _menu;
    private SortMenu Sorting => _menu ??= new(W, H, K, () => SortBox, () => Order, Use);

    private List<Game> Items(string kind) => kind switch { "favorites" => _favorites, "recent" => _recent, _ => _games };
    private string Source => _focus == "info" ? _from : _focus;
    private string First => Stops.FirstOrDefault(s => s != "info") ?? "library";
    /// <summary>Плашка «+» стоїть останньою в бібліотеці. Поки вибрано її, на екрані лишається попередня гра.</summary>
    private bool OnPlus => _loaded && _focus == "library" && _at["library"] == _games.Count;
    private int Size(string kind) => kind == "library" ? _games.Count + 1 : Items(kind).Count;
    private Game? _seen;
    private Game? Chosen => Items(Source).ElementAtOrDefault(_at[Source]) is { } game ? _seen = game : _seen;
    /// <summary>Де в ряду стоїть вибрана гра, навіть якщо вибрали її в іншому розділі; -1, якщо її там нема.</summary>
    private int Marked(string kind) => kind == Source ? _at[kind] : Chosen is { } game ? Items(kind).FindIndex(g => g.Id == game.Id) : -1;
    private int Columns => Themes.Current.Columns;
    private List<string> Stops => [.. _sections.Where(s => s.Kind == "info" ? Chosen is not null : s.Kind == "library" ? _loaded : Items(s.Kind).Count > 0).Select(s => s.Kind)];

    // ---------- порядок бібліотеки ----------

    private static GameOrder Order => GameSort.Parse(Settings.Current.LibraryOrder, GameOrder.Recent);
    private bool Sortable => _games.Count > 1;
    /// <summary>Запущена гра завжди перша, далі ті, що встановлюються.</summary>
    private static List<Game> Sorted(List<Game> games) => [.. games.Where(g => g.Running is not null), .. games.Where(g => g.Running is null && g.State is not null), .. SortMenu.Sort(games.Where(g => g.Running is null && g.State is null), Order)];

    /// <summary>Вибирає гру в бібліотеці, одразу її головну кнопку.</summary>
    public void Choose(string id)
    {
        int at = _games.FindIndex(g => g.Id == id);
        if (at < 0 || Modal) return;
        (_focus, _at["library"]) = ("library", at);
        if (Stops.Contains("info")) (_from, _focus, _button) = ("library", "info", 0);
        Unwheel();
    }

    private void Use(GameOrder order)
    {
        Settings.Current.LibraryOrder = order.ToString();
        Settings.Current.Save();
        _games = Sorted(_games);
        // Новий порядок цікавий із початку.
        (_focus, _at["library"]) = ("library", 0);
        Unwheel();
    }

    // ---------- вхід, поки бібліотека порожня ----------

    private int _store;   // вибраний магазин
    /// <summary>Ігор ще нема, і ні в один магазин не ввійшли: пропонуємо вхід.</summary>
    private bool Welcome => _loaded && _games.Count == 0 && Accounts.Available.Any() && Accounts.Available.All(s => !Accounts.Of(s).SignedIn);

    private Leave DoWelcome(PadEvent e)
    {
        var stores = SignedOut;
        _store = Math.Clamp(_store, 0, stores.Length - 1);
        switch (e)
        {
            case PadEvent.Left when _store == 0: return Edge(Move.Left);
            case PadEvent.Left: _store--; break;
            case PadEvent.Right: _store = Math.Min(_store + 1, stores.Length - 1); break;
            case PadEvent.Up: return Edge(Move.Up);
            case PadEvent.Accept: Accounts.SignIn(stores[_store]); break;
        }
        return Leave.Stay;
    }

    public override bool Modal => Sorting.IsOpen;
    public override void Exit() => Sorting.Close();
    public override void Resize(double width, double height, double k) { base.Resize(width, height, k); _menu = null; }
    public override void Wheel(Point p, double by) { if (!Modal) base.Wheel(p, by); }
    public override void DrawOver(DrawingContext dc) => Sorting.Draw(dc, Hovered);

    public override Game? Backdrop => Chosen;
    public override double Clarity => _sections.Any(s => s.Kind == "info") ? 1 - Math.Clamp(_scroll / (300 * K), 0, 1) : 0;
    /// <summary>Перемикач вікон є лише в режимі Xbox, від самої Windows.</summary>
    private static (string, string)[] Ps => Native.XboxModeActive == true ? [("PS", T("Перемикач", "Switcher"))] : [];
    private (string, string)[] SortHint => _focus == "library" && Sortable ? [("△", T("Сортування", "Sorting"))] : [];
    public override (string, string)[] Hints => Modal ? SortMenu.Hints : Welcome ? [("✕", T("Увійти", "Sign in")), ("L1 R1", T("Вкладки", "Tabs")), .. Ps] : OnPlus ? [("✕", T("Усі ігри", "All games")), .. SortHint, ("L1 R1", T("Вкладки", "Tabs")), .. Ps] : Chosen is { } g
        ? [.. (_focus == "info" ? Caption(g, Acts(g).ElementAtOrDefault(_button)) : Verb(g)) is { Length: > 0 } does ? [("✕", does)] : g.State is not null ? [("△", $"{T("Відкрити в", "Open in")} {g.Store}")] : Array.Empty<(string, string)>(), ("□", g.Favorite ? T("Прибрати з улюблених", "Remove from favourites") : T("В улюблені", "Add to favourites")), .. g.State is null ? SortHint : [], ("L1 R1", T("Вкладки", "Tabs")), .. Ps]
        : [("L1 R1", T("Вкладки", "Tabs")), .. Ps];

    public int Count(IStore store) => _games.Count(g => g.Installed && g.Store == store.Name);

    /// <param name="games">Бібліотека: ті, що встановлюються, і встановлені.</param>
    /// <param name="all">Разом із невстановленими іграми акаунтів: улюбленою може бути й така.</param>
    public void Fill(List<Game> games, List<Game> all)
    {
        var chosen = Chosen?.Id;
        _loaded = true;
        _games = Sorted(games);
        _all = all;
        if (_seen is { } seen) _seen = all.FirstOrDefault(g => g.Id == seen.Id);
        _recent = [.. games.Where(g => g.Installed).Take(RowMax)];
        _favorites = [.. all.Where(g => g.Favorite).OrderBy(g => Settings.Current.Favorites.IndexOf(g.Id)).Take(RowMax)];
        Arrange();
        foreach (var kind in _at.Keys.ToList())
        {
            int same = kind == Source ? Items(kind).FindIndex(g => g.Id == chosen) : -1;
            _at[kind] = same >= 0 ? same : Math.Clamp(_at[kind], 0, Math.Max(Size(kind) - 1, 0));
        }
        if (_focus == "info" && Chosen?.Id != chosen && _games.FindIndex(g => g.Id == chosen) is >= 0 and var at) { _from = "library"; _at["library"] = at; }   // прибрали з улюблених: гра лишається вибраною
        if (!_started && games.Count > 0) { _started = true; _focus = First; }
    }

    /// <summary>Розставляє розділи за темою.</summary>
    public void Arrange()
    {
        _sections = [];
        double y = SideMenu ? 84 : 118;
        foreach (var kind in Themes.Current.Sections)
        {
            bool first = _sections.Count == 0, row = kind is "favorites" or "recent";
            // Порожнє місце для улюблених лишаємо лише вгорі: посеред сторінки це була б дірка.
            if (row && !first && Items(kind).Count == 0) continue;
            double height = kind switch { "info" => InfoHeight, "library" => 46 + (_games.Count / Columns + 1) * PitchY, _ => first ? RowHeight : RowHeight + 40 };
            _sections.Add(new(kind, y, height, row && !first));
            y += height + (kind == "info" ? 0 : 6);
        }
        if (!Stops.Contains(_from)) _from = First;
        if (!Stops.Contains(_focus)) _focus = First;
    }

    public override object Selection => (_focus, _at.GetValueOrDefault(Source), _button, Sorting.Selection, _store);

    public override Leave Do(PadEvent e)
    {
        if (Modal) { Sorting.Do(e); return Leave.Stay; }
        if (Welcome) return DoWelcome(e);
        var before = Chosen;
        var result = Leave.Stay;
        switch (e)
        {
            case PadEvent.Up or PadEvent.Down or PadEvent.Left or PadEvent.Right:
                result = Go(e switch { PadEvent.Up => Move.Up, PadEvent.Down => Move.Down, PadEvent.Left => Move.Left, _ => Move.Right });
                break;
            case PadEvent.Accept when OnPlus: openAll(); break;
            case PadEvent.Close when OnPlus: break;
            case PadEvent.Accept when Chosen is { } game: if (_focus == "info") Press(game, _button); else play(game); break;
            case PadEvent.More when _focus == "library" && Sortable && (OnPlus || Chosen is { State: null }): Sorting.Open(); break;
            case PadEvent.More when Chosen is { State: not null } game: page(game); break;
            case PadEvent.Close when Chosen is { } game: favorite(game); break;
            case PadEvent.Back: _focus = First; _at[_focus] = 0; break;   // на початок
        }
        if (Chosen != before) _info = 0;   // підпис з'являється наново
        return result;
    }

    private Leave Go(Move move)
    {
        if (_focus == "info" && move is Move.Left or Move.Right)
        {
            if (move == Move.Left && _button == 0) return Edge(Move.Left);
            _button = Math.Clamp(_button + (move == Move.Left ? -1 : 1), 0, Buttons - 1);
            return Leave.Stay;
        }
        if (_focus == "info") return GoTo(move);
        int count = Size(_focus), at = _at[_focus];
        int? next = _focus == "library" ? GridMove.Go(at, move, count, Columns)
            : move switch { Move.Left => at > 0 ? at - 1 : null, Move.Right => Math.Min(at + 1, Math.Max(count - 1, 0)), _ => at };
        if (next is null) return Edge(Move.Left);
        if (next != at) { _at[_focus] = next.Value; return Leave.Stay; }
        return move is Move.Left or Move.Right ? Leave.Stay : GoTo(move);
    }

    /// <summary>До сусіднього розділу.</summary>
    private Leave GoTo(Move move)
    {
        int stop = Stops.IndexOf(_focus) + (move == Move.Up ? -1 : 1);
        if (stop < 0) return Edge(Move.Up);
        if (stop >= Stops.Count) return Leave.Stay;
        if (Stops[stop] == "info") (_from, _button) = (_focus, 0);
        else if (Stops[stop] != "library" && Marked(Stops[stop]) is >= 0 and var at) _at[Stops[stop]] = at;   // та сама гра лишається вибраною
        _focus = Stops[stop];
        return Leave.Stay;
    }

    public override Hover? Under(Point p)
    {
        if (Modal) return Sorting.Under(p);
        if (Welcome)
        {
            for (int i = 0; i < SignedOut.Length; i++) if (StoreBox(i).Contains(p)) return new(("store", i), StoreBox(i), Round(12));
            return null;
        }
        if (Sortable && SortBox.Contains(p)) return new("sort", SortBox, SortBox.Height / 2);
        foreach (var s in _sections)
        {
            if (s.Kind == "info")
            {
                if (Chosen is null) continue;
                for (int i = 0; i < Buttons; i++) if (ButtonBox(s, i) is var button && button.Contains(p)) return new(("button", i), button, ButtonRound(i));
                continue;
            }
            for (int i = 0; i < Size(s.Kind); i++) if (Box(s, i) is var box && box.Contains(p)) return new((s.Kind, i), box, s.Kind == "library" ? Round(10) : Round(18));
        }
        return null;
    }

    public override Leave Click(Point p)
    {
        if (Modal) { Sorting.Click(p); return Leave.Stay; }
        if (Welcome)
        {
            for (int i = 0; i < SignedOut.Length; i++) if (StoreBox(i).Contains(p)) { _store = i; DoWelcome(PadEvent.Accept); break; }
            return Leave.Stay;
        }
        if (Sortable && SortBox.Contains(p)) { Sorting.Open(); return Leave.Stay; }
        foreach (var s in _sections)
        {
            if (s.Kind == "info")
            {
                if (Chosen is not { } game) continue;
                for (int i = 0; i < Buttons; i++) if (ButtonBox(s, i).Contains(p)) { Press(game, i); return Leave.Stay; }
                continue;
            }
            for (int i = 0; i < Size(s.Kind); i++)
            {
                if (!Box(s, i).Contains(p)) continue;
                if (s.Kind == "library" && i == _games.Count) { (_focus, _at["library"]) = ("library", i); openAll(); return Leave.Stay; }
                bool same = _focus == s.Kind && _at[s.Kind] == i;
                var before = Chosen?.Id;
                _focus = s.Kind;
                _at[s.Kind] = i;
                if (same) play(Chosen!); else if (Chosen?.Id != before) _info = 0;   // ту саму гру вибрали в іншому ряду: нічого не змінилося
                return Leave.Stay;
            }
        }
        return Leave.Stay;
    }

    public override bool Step(double dt)
    {
        bool moving = Ease.To(ref _info, 1, dt, 9) | Slide(ref _scroll, TargetScroll(), dt) | Sorting.Step(dt);
        foreach (var (kind, grow) in _grow)
        {
            int marked = Marked(kind);
            for (int i = 0; i < RowMax; i++) moving |= Ease.To(ref grow[i], i == marked ? 1 : 0, dt, 15);
        }
        if (Welcome) return moving | _outline.Step(StoreBox(Math.Min(_store, SignedOut.Length - 1)), Focused, dt);
        var section = _sections.FirstOrDefault(s => s.Kind == _focus);
        return moving | _outline.Step(section is null ? default : _focus == "info" ? ButtonBox(section, Math.Min(_button, Buttons - 1)) : Box(section, _at[_focus]), Focused && (Chosen is not null || OnPlus), dt);
    }

    protected override (double At, double End) Scrolled => (_scroll, _sections.Count == 0 ? 0 : Math.Max(_sections[^1].Y + _sections[^1].Height - 21 - Visible, 0) * K);
    private double TargetScroll() => ScrollTo(ChosenScroll());

    private double ChosenScroll()
    {
        if (_sections.FirstOrDefault(s => s.Kind == _focus) is not { } s) return 0;
        double top = s.Kind == "library" ? s.Y + 46 + _at["library"] / Columns * PitchY : s.Y, bottom = s.Kind == "library" ? top + CoverH : s.Y + s.Height;
        if (bottom <= Visible) return 0;
        return Math.Clamp((top - 410) * K, 0, Scrolled.End);
    }

    // ---------- розташування ----------

    private double PitchX => (1622 - Left - 100) / Columns;
    private double CoverW => PitchX - 22;
    private double CoverH => CoverW * 4 / 3;
    private double PitchY => CoverH + 21;

    private static string Heading => T("Бібліотека", "Library");
    /// <summary>Одразу за назвою бібліотеки.</summary>
    private Rect SortBox => _sections.FirstOrDefault(s => s.Kind == "library") is not { } s ? default
        : new(Left * K + Layout(Heading, 30 * K, Fore, Font, 0, 1).Width + 18 * K, (s.Y - 4) * K - _scroll, 40 * K, 40 * K);

    private Rect Box(Section s, int i)
    {
        Rect r;
        if (s.Kind == "library") r = Place(Left + i % Columns * PitchX, s.Y + 46 + i / Columns * PitchY, CoverW, CoverH);
        else
        {
            var grow = _grow[s.Kind];
            double x = Left, side = Small + (Big - Small) * grow[i];
            for (int j = 0; j < i; j++) x += Small + (Big - Small) * grow[j] + 12;
            r = Place(x, s.Y + (s.Titled ? 40 : 0), side, side);
        }
        r.Y -= _scroll;
        return r;
    }

    /// <summary>Відкрити досягнення гри.</summary>
    public Action<Game> Awards { get; set; } = _ => { };
    /// <summary>Останнім, праворуч від видалення, стоїть лічильник досягнень.</summary>
    private static new Act[] Acts(Game game) => Achievements.Of(game) is null ? Page.Acts(game) : [.. Page.Acts(game), Act.Awards];
    private static string Count(Game game) => Achievements.Of(game) is { } all ? $"{all.Count(a => a.At is not null)} / {all.Count}" : "";

    private int Buttons => Chosen is { } game ? Acts(game).Length : 0;
    private double ButtonRound(int i) => i == 0 ? Math.Min(Round(39), 39 * K) : 39 * K;
    private Rect ButtonBox(Section s, int i) { var r = i == 0 ? Place(Left, s.Y + 182, 260, 78) : Place(Left + 280 + (i - 1) * 94, s.Y + 182, 78, 78); r.Y -= _scroll; if (Chosen is { } game && Acts(game).ElementAtOrDefault(i) == Act.Awards) r.Width = Layout(Count(game), 23 * K, Fore, Font, 0, 1).Width + 92 * K; return r; }

    private void Press(Game game, int button) 
    {
        switch (Acts(game).ElementAtOrDefault(button))
        {
            case Act.Favorite: favorite(game); break;
            case Act.Store: page(game); break;
            case Act.Remove: remove(game); break;
            case Act.Close: Quit(game); break;
            case Act.Sleep: ToggleSleep(); break;
            case Act.Awards: Awards(game); break;
            default: play(game); break;
        }
    }

    // ---------- малювання ----------

    public override void Draw(DrawingContext dc)
    {
        if (Welcome)
        {
            DrawSignIn(dc, T("Тут будуть ваші ігри", "Your games will be here"), T("Увійдіть у магазин, щоб їх побачити. Пароль вводите лише на його сторінці: PadHome його не читає й не зберігає.", "Sign in to a store to see them. You type the password only on its own page: PadHome neither reads nor stores it."));
            Outline(dc, _outline, Round(12));
            return;
        }
        if (!_loaded || _games.Count == 0)
        {
            Write(dc, _loaded ? T("Ігор ще нема", "No games yet") : T("Готую бібліотеку…", "Getting your library ready…"), Left * K, 330 * K, 40 * K, Fore, Light);
            if (_loaded) Write(dc, T("Відкрийте «+» і встановіть або додайте гру.", "Open the plus tile and install or add a game."), Left * K, 390 * K, 20 * K, Dim, Font);
            if (!_loaded) return;
        }
        // Угорі вміст гасне, щоб не заважати вкладкам і годиннику.
        dc.PushClip(new RectangleGeometry(new Rect(0, _scroll > 1 ? 90 * K : 0, W, H)));
        foreach (var s in _sections)
        {
            double shown = Math.Clamp(((s.Y + s.Height) * K - _scroll - 90 * K) / (120 * K), 0, 1);
            if (s.Kind == "library") DrawLibrary(dc, s);
            else if (shown > 0.01)
            {
                dc.PushOpacity(shown);
                if (s.Kind == "info") { if (Chosen is { } game) DrawInfo(dc, game, s); } else DrawRow(dc, s);
                dc.Pop();
            }
        }
        Outline(dc, _outline, _focus switch { "library" => Round(10), "info" => ButtonRound(_button), _ => Round(18) });
        dc.Pop();
    }

    private void DrawRow(DrawingContext dc, Section s)
    {
        var items = Items(s.Kind);
        if (s.Titled) Write(dc, s.Kind == "recent" ? T("Останні", "Recent") : T("Улюблені", "Favourites"), Left * K, (s.Y - 6) * K - _scroll, 30 * K, Fore, Font);
        for (int i = 0; i < items.Count; i++)
        {
            var box = Box(s, i);
            var game = items[i];
            double r = Round(18);
            dc.PushClip(new RectangleGeometry(box, r, r));
            var cover = Covers.Get(game) ?? game.Hero;
            Picture(dc, game, cover, box, game.CoverFocus, 0.3);
            Uninstalled(dc, box, game);
            if (game.Shared is { } lender) Family(dc, box, lender);
            if (cover is null && game.Icon is { } icon) { double side = box.Height * 0.5; dc.DrawImage(icon, new Rect(box.X + (box.Width - side) / 2, box.Y + (box.Height - side) / 2, side, side)); }
            dc.Pop();
        }
        int marked = Marked(s.Kind);
        if (marked < 0 || Chosen is not { } named) return;
        // Назва стоїть праворуч від збільшеної картинки, під меншими сусідами.
        var at = Box(s, marked);
        dc.PushOpacity(_grow[s.Kind][marked]);
        Write(dc, named.Name, at.Right + 16 * K, at.Y + (Small + 20) * K, 23 * K, Fore, Font, max: 900 * K);
        dc.Pop();
    }

    private void DrawLibrary(DrawingContext dc, Section s)
    {
        Write(dc, Heading, Left * K, (s.Y - 6) * K - _scroll, 30 * K, Fore, Font);
        if (Sortable)
        {
            Sorting.DrawButton(dc);
            if (Hovered is "sort") Write(dc, Sorting.Label, SortBox.Right + 14 * K, SortBox.Y + 9 * K, 17 * K, Dim, Font);
        }
        for (int i = 0; i < _games.Count; i++)
        {
            var box = Box(s, i);
            if (box.Bottom < 0 || box.Top > H) continue;
            Cover(dc, _games[i], box, Round(10));
            if (_games[i].Favorite) Write(dc, "\uEB52", box.Right - 28 * K, box.Y + 9 * K, 17 * K, Heart, Glyphs);
        }
        var plus = Box(s, _games.Count);
        dc.DrawRoundedRectangle(PanelGlass, new Pen(Dim, 1.5 * K) { DashStyle = DashStyles.Dash }, plus, Round(10), Round(10));
        Write(dc, "\uE710", plus.X + plus.Width / 2, plus.Y + plus.Height / 2 - 23 * K, 46 * K, Fore, Glyphs, center: true);
    }

    private static string About(Game g)
    {
        if (Going(g) is { Length: > 0 } going) return going;
        string played = GameText.Played(g.LastPlayed, g.Total, DateTime.Now);
        if (g.Running is { } run) return run.Since is { } since ? RunLogic.Worked(DateTime.Now - since) : T("Запущено", "Running");
        return !g.Installed ? $"{T("Не встановлено", "Not installed")}   ·   {played}" : g.Size > 0 ? $"{played}   ·   {InstallState.Size(g.Size)} {T("на диску", "on disk")}" : played;
    }

    private void DrawCount(DrawingContext dc, Game game, Rect b)
    {
        dc.DrawRoundedRectangle(PanelGlass, new Pen(Focus, 1.5 * K), b, b.Height / 2, b.Height / 2);
        Icon(dc, CupIcon, b.X + 40 * K, b.Y + 23 * K, 32 * K, Fore);
        var count = Layout(Count(game), 23 * K, Fore, Font, 0, 1);
        dc.DrawText(count, new Point(b.X + 66 * K, b.Y + (b.Height - count.Height) / 2));
    }

    private void DrawInfo(DrawingContext dc, Game game, Section s)
    {
        dc.PushOpacity(_info);
        dc.PushTransform(new TranslateTransform((1 - _info) * -24 * K, 0));
        double y = s.Y * K - _scroll, bottom = y + 130 * K;
        if (game.Logo is { } logo)
        {
            double size = Math.Min(400 * K / logo.Width, 122 * K / logo.Height), w = logo.Width * size, h = logo.Height * size;
            dc.DrawImage(logo, new Rect(Left * K, bottom - h, w, h));
        }
        else
        {
            var name = Layout(game.Name, 50 * K, Fore, Font, 1000 * K, 1);
            dc.DrawText(name, new Point(Left * K, bottom - name.Height));
        }
        var about = Layout($"{From(game)}   ·   {About(game)}", 19 * K, Fore, Font, 0, 1);
        dc.DrawText(about, new Point(Left * K, y + 142 * K));
        if (Settings.Current.HdrGames.Contains(game.Id))
        {
            var hdr = Layout("HDR", 14 * K, Fore, Font, 0, 1);
            var badge = new Rect(Left * K + about.Width + 20 * K, y + 142 * K + (about.Height - 24 * K) / 2, hdr.Width + 16 * K, 24 * K);
            dc.DrawRoundedRectangle(null, new Pen(Fore, 1.5 * K), badge, 6 * K, 6 * K);
            dc.DrawText(hdr, new Point(badge.X + 8 * K, badge.Y + (badge.Height - hdr.Height) / 2));
        }
        var button = ButtonBox(s, 0);
        MainButton(dc, game, button, 34);
        var acts = Acts(game);
        for (int i = 1; i < acts.Length; i++) if (acts[i] == Act.Awards) DrawCount(dc, game, ButtonBox(s, i)); else RoundButton(dc, ButtonBox(s, i), ActGlyph(game, acts[i]), ActBrush(game, acts[i]));
        // Значок без напису не пояснює себе, тому вибраний або той, що під мишею, має підпис.
        int named = Focused && _focus == "info" ? _button : Hovered is ("button", int over) ? over : 0;
        string label = named > 0 && named < acts.Length ? Caption(game, acts[named]) : "";
        if (label.Length > 0) Write(dc, label, ButtonBox(s, Buttons - 1).Right + 18 * K, button.Y + 25 * K, 21 * K, Fore, Font);
        dc.Pop();
        dc.Pop();
    }
}
