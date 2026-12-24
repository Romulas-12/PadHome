using System.Windows;
using System.Windows.Media;
using static PadHome.Lang;
using static PadHome.Paint;

namespace PadHome;

/// <summary>Усі ігри з акаунтів, встановлені й ні, з пошуком. Поки не ввійшли, пропонує увійти.</summary>
internal sealed class AllGamesPage(double width, double height, double k, Action<Game> play, Action<Game> favorite, Action<Game> page, Action<Game> remove, Action redraw) : Page(width, height, k)
{
    private const int Columns = 8;
    private const double GridTop = 190, Visible = 830;

    private enum Zone { Top, Grid }

    private List<Game> _all = [], _shown = [];
    // Під своїми іграми стоять знайдені в магазині; _items: усе, що на екрані, підряд.
    private List<Game> _found = [], _items = [];
    private bool _looking, _missed;
    private string _asked = "";
    private CancellationTokenSource? _search;
    private string _query = "";
    private string? _store;            // назва магазину; null: усі
    private Zone _zone = Zone.Grid;
    private int _index, _top;          // _top: 0 пошук, 1 сортування, далі магазини
    private Game? _open;               // відкрита картка гри
    private int _button;
    private double _scroll, _card;
    private readonly Glide _outline = new();
    private SortMenu? _menu;
    private SortMenu Sorting => _menu ??= new(W, H, K, () => TopBox(1), () => Order, Use);
    private static GameOrder Order => GameSort.Parse(Settings.Current.AllOrder, GameOrder.Name);
    public override bool Modal => Sorting.IsOpen;
    /// <summary>Набирають на екранній клавіатурі: стик рухає курсор, а кнопки геймпада йдуть йому, не екрану. Читає й потік геймпада.</summary>
    public static bool Typing => _typing;
    private static volatile bool _typing;

    private static IAccountStore[] SignedOut => [.. Accounts.Available.Where(s => !Accounts.Of(s).SignedIn)];
    private static bool Empty => Accounts.Available.All(s => !Accounts.Of(s).SignedIn);
    // Рахуються раз на зміну списку чи пошуку, а не щокадру: під час гортання на кадр є лише кілька мілісекунд.
    private string[] _stores = [], _chips = [];
    private double[] _widths = [];
    private int Tops => Empty ? 0 : _stores.Length > 1 ? 3 + _stores.Length : 2;
    private int Count => Empty ? SignedOut.Length : _items.Count;
    private Game? Chosen => Empty ? null : _open ?? _items.ElementAtOrDefault(_index);

    public override Game? Backdrop => null;
    public override object Selection => (_zone, _index, _top, _open?.Id, _button, Sorting.Selection);
    public override (string, string)[] Hints =>
        Modal ? SortMenu.Hints
        : _typing ? [("○", T("Сховати клавіатуру", "Hide the keyboard"))]
        : _open is { } o ? [.. Caption(o, Acts(o).ElementAtOrDefault(_button)) is { Length: > 0 } does ? [("✕", does)] : Array.Empty<(string, string)>(), ("○", T("Назад", "Back"))]
        : Empty ? [("✕", T("Увійти", "Sign in")), ("○", T("Назад", "Back"))]
        : [("✕", _zone == Zone.Top && _top == 1 ? T("Сортування", "Sorting") : T("Відкрити", "Open")), .. Chosen is { Price: null } c && _zone == Zone.Grid ? [("□", c.Favorite ? T("Прибрати з улюблених", "Remove from favourites") : T("В улюблені", "Add to favourites"))] : Array.Empty<(string, string)>(),
            ("△", T("Пошук", "Search")), ("○", _query.Length > 0 ? T("Очистити пошук", "Clear the search") : T("Назад", "Back"))];

    public void Fill(List<Game> games)
    {
        var chosen = _items.ElementAtOrDefault(_index)?.Id;
        _all = SortMenu.Sort(games, Order);
        _stores = [.. games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).Select(g => g.Store).Distinct()];   // від порядку ігор не залежить
        if (_store is not null && !_stores.Contains(_store)) _store = null;
        if (_open is { } open) _open = _all.Concat(_found).FirstOrDefault(g => g.Id == open.Id);
        if (_open is { } still) _button = Math.Min(_button, Acts(still).Length - 1);
        Filter(chosen);
    }

    private void Use(GameOrder order)
    {
        Settings.Current.AllOrder = order.ToString();
        Settings.Current.Save();
        _all = SortMenu.Sort(_all, order);
        Unwheel();
        Filter();
    }

    public override void Resize(double width, double height, double k)
    {
        base.Resize(width, height, k);
        _menu = null;
        int top = _top;
        Filter(_items.ElementAtOrDefault(_index)?.Id);   // ширина кнопок магазинів залежить від розміру екрана
        _top = Math.Min(top, Math.Max(Tops - 1, 0));
    }

    private void Filter(string? keep = null)
    {
        var fits = GameSearch.Best([.. _all.Select(g => g.Name), .. _all.Select(g => g.Alias).Where(a => a.Length > 0)], _query);
        var found = _all.Where(g => fits(g.Name) || (g.Alias.Length > 0 && fits(g.Alias))).ToList();
        _shown = [.. found.Where(g => _store is null || g.Store == _store)];
        var known = _all.Select(g => g.Id).ToHashSet();
        _items = [.. _shown, .. _found.Where(g => !known.Contains(g.Id) && (_store is null || g.Store == _store))];
        _chips = ["", "", $"{T("Усі", "All")} {found.Count}", .. _stores.Select(s => $"{s} {found.Count(g => g.Store == s)}")];
        _widths = [.. _chips.Select(c => Layout(c, 17 * K, Fore, Font, 0, 1).Width + 44 * K)];
        _index = Math.Max(keep is null ? 0 : _items.FindIndex(g => g.Id == keep), 0);
        _top = Math.Clamp(_top, 0, Math.Max(Tops - 1, 0));
        if (_zone == Zone.Grid && Count == 0 && Tops > 0) (_zone, _top) = (Zone.Top, 0);
    }

    /// <summary>Поле пошуку вибрано: видно, що можна друкувати.</summary>
    private bool _writing;

    public override void Enter() { _writing = false; (_query, _store, _zone, _open, _scroll) = ("", null, Zone.Grid, null, 0); Filter(); Accounts.RefreshOld(TimeSpan.FromMinutes(10)); }
    public override void Exit() { StopTyping(); Forget(); Sorting.Close(); }

    // ---------- пошук ----------

    public override void Text(string text)
    {
        if (Empty || Modal || _open is not null) return;
        var clean = string.Concat(text.Where(c => !char.IsControl(c)));
        if (clean.Length == 0 || (_query.Length == 0 && clean == " ") || _query.Length + clean.Length > 60) return;
        Search(_query + clean);
    }

    public override void Backspace() { if (_query.Length > 0 && _open is null && !Modal) Search(_query[..^1]); }

    private void Search(string query)
    {
        _query = query;
        Unwheel();
        _zone = Zone.Grid;
        if (query.Trim().Length < 3) Forget();
        Filter();
        Look();
    }

    // ---------- пошук у магазині ----------

    private static ISearchStore[] Shops => [.. Accounts.Available.OfType<ISearchStore>().Where(s => s.CanSearch)];
    private bool Shopping => !Empty && (_looking || _missed || _items.Count > _shown.Count);

    private void Forget() { _search?.Cancel(); (_search, _looking, _missed, _asked) = (null, false, false, ""); _found = []; }

    /// <summary>Питає магазини, коли перестали друкувати: не кожна літера варта запиту.</summary>
    private async void Look()
    {
        string query = _query.Trim();
        if (query.Length < 3 || query == _asked) return;
        _search?.Cancel();
        var shops = Shops;
        if (shops.Length == 0) return;
        var search = _search = new CancellationTokenSource();
        _asked = query;
        try
        {
            await Task.Delay(500, search.Token);
            (_looking, _missed) = (true, false);
            redraw();
            var found = new List<Game>();
            foreach (var shop in shops)
            {
                try { found.AddRange(await shop.Search(query, search.Token)); }
                catch (Exception ex) when (ex is not OperationCanceledException || !search.IsCancellationRequested) { Log.Write($"Пошук у {shop.Name}: {ex.GetType().Name}"); }
            }
            if (search.IsCancellationRequested) return;
            var chosen = _items.ElementAtOrDefault(_index)?.Id;
            (_found, _looking, _missed) = (found, false, found.Count == 0);
            Filter(chosen);
            redraw();
        }
        catch (OperationCanceledException) { }
    }

    private void StartTyping()
    {
        if (Empty || _open is not null) return;
        (_zone, _top, _writing) = (Zone.Top, 0, true);
        if (!Input.Pad || _typing) return;   // з клавіатури можна просто друкувати
        _typing = true;
        Native.TouchKeyboard(Native.HomeWindow, true);
    }

    private static void StopTyping()
    {
        if (!_typing) return;
        _typing = false;
        Native.TouchKeyboard(Native.HomeWindow, false);
    }

    // ---------- керування ----------

    public override Leave Do(PadEvent e)
    {
        if (_typing) { if (e == PadEvent.Back) StopTyping(); return Leave.Stay; }
        if (Modal) { Sorting.Do(e); return Leave.Stay; }
        if (_open is { } open)
        {
            switch (e)
            {
                case PadEvent.Left: _button = Math.Max(_button - 1, 0); break;
                case PadEvent.Right: _button = Math.Min(_button + 1, Acts(open).Length - 1); break;
                case PadEvent.Accept: Press(open, _button); break;
                case PadEvent.More when open.State is not null: page(open); break;
                case PadEvent.Close when open.Price is null: favorite(open); break;
                case PadEvent.Back: _open = null; break;
            }
            return Leave.Stay;
        }
        switch (e)
        {
            case PadEvent.Back when _query.Length > 0: Search(""); break;
            case PadEvent.Back when _writing: _writing = false; break;
            case PadEvent.Back: return Leave.Back;
            case PadEvent.More: StartTyping(); break;
            case PadEvent.Accept when _zone == Zone.Top: PressTop(_top); break;
            case PadEvent.Accept when Count > 0: Choose(_index); break;
            case PadEvent.Close when _zone == Zone.Grid && Chosen is { Price: null } game: favorite(game); break;
            case PadEvent.Up when _zone == Zone.Top: return Edge(Move.Up);
            case PadEvent.Down when _zone == Zone.Top: if (Count > 0) _zone = Zone.Grid; break;
            case PadEvent.Left when _zone == Zone.Top: if (_top == 0) return Edge(Move.Left); _top--; break;
            case PadEvent.Right when _zone == Zone.Top: _top = Math.Min(_top + 1, Tops - 1); break;
            case PadEvent.Up when Row(_index) == 0: if (Tops == 0) return Edge(Move.Up); _zone = Zone.Top; break;
            case PadEvent.Up or PadEvent.Down or PadEvent.Left or PadEvent.Right:
                var move = e switch { PadEvent.Up => Move.Up, PadEvent.Down => Move.Down, PadEvent.Left => Move.Left, _ => Move.Right };
                int at = Grid.Go(_index, move);
                if (at == _index && move == Move.Left) return Edge(Move.Left);
                _index = at;
                break;
        }
        return Leave.Stay;
    }

    private void PressTop(int i)
    {
        if (i == 0) { StartTyping(); return; }
        _writing = false;
        if (i == 1) { Sorting.Open(); return; }
        _store = i == 2 ? null : _stores[i - 3];
        Unwheel();
        Filter();
    }

    private void Choose(int i)
    {
        (_index, _writing) = (i, false);
        if (Empty) Accounts.SignIn(SignedOut[i]); else (_open, _button) = (_items[i], 0);
    }

    private void Press(Game game, int button)
    {
        switch (Acts(game).ElementAtOrDefault(button))
        {
            case Act.Favorite: favorite(game); break;
            case Act.Store: page(game); break;
            case Act.Remove: remove(game); break;
            case Act.Close: Quit(game); break;
            case Act.Sleep: ToggleSleep(); break;
            default: play(game); break;
        }
    }

    public override Hover? Under(Point p)
    {
        if (Modal) return Sorting.Under(p);
        if (_open is { } open)
        {
            for (int i = 0; i < Acts(open).Length; i++) if (ButtonBox(i).Contains(p)) return new(("button", i), ButtonBox(i), 39 * K);
            return null;
        }
        if (BackBox.Contains(p)) return new("back", BackBox, 23 * K);
        for (int i = 0; i < Tops; i++) if (TopBox(i).Contains(p)) return new(("top", i), TopBox(i), TopBox(i).Height / 2);
        if (!GridArea.Contains(p)) return null;
        for (int i = 0; i < Count; i++) if (Box(i) is var box && box.Contains(p)) return new(("game", i), box, Round(10));
        return null;
    }

    public override Leave Click(Point p)
    {
        if (Modal) { Sorting.Click(p); return Leave.Stay; }
        if (_open is { } open)
        {
            for (int i = 0; i < Acts(open).Length; i++) if (ButtonBox(i).Contains(p)) { _button = i; Press(open, i); return Leave.Stay; }
            if (!CardBox.Contains(p)) _open = null;
            return Leave.Stay;
        }
        if (BackBox.Contains(p)) return Leave.Back;
        for (int i = 0; i < Tops; i++)
        {
            if (!TopBox(i).Contains(p)) continue;
            (_zone, _top) = (Zone.Top, i);
            if (i == 0 && _query.Length > 0 && p.X > TopBox(0).Right - 50 * K) Search(""); else PressTop(i);
            return Leave.Stay;
        }
        if (GridArea.Contains(p)) for (int i = 0; i < Count; i++) if (Box(i).Contains(p)) { _zone = Zone.Grid; Choose(i); break; }
        return Leave.Stay;
    }

    // ---------- розташування ----------

    private double PitchX => (1622 - Left - 100) / Columns;
    private double CoverW => PitchX - 22;
    private double CoverH => CoverW * 4 / 3;
    private double PitchY => CoverH + 21;

    private Rect BackBox => Place(Left, SideMenu ? 72 : 110, 46, 46);
    private Rect GridArea => new(0, 178 * K, W, H - 178 * K);
    private Rect TopBox(int i)
    {
        double y = SideMenu ? 70 : 108;
        if (i == 0) return Place(Left + 340, y, 480, 50);
        if (i == 1) return Place(Left + 834, y + 2, 46, 46);
        // Магазини стоять праворуч, один за одним.
        double right = 1500 * K;
        for (int j = Tops - 1; j > i; j--) right -= _widths[j] + 12 * K;
        return new(right - _widths[i], (y + 5) * K, _widths[i], 40 * K);
    }

    private Rect Box(int i)
    {
        if (Empty) return Place(Left + i * 330, 340, 300, 170);
        var r = Spot(i);
        r.Y -= _scroll;
        return r;
    }

    private TileGrid Grid => new(Empty ? [Count] : [_shown.Count, _items.Count - _shown.Count], Columns);
    private int Row(int i) => Count == 0 ? 0 : Grid.Place(i).Row;
    /// <summary>Де закінчуються свої ігри; якщо їх нема, лишається рядок для пояснення.</summary>
    private double OwnEnd => GridTop + (_shown.Count == 0 ? 84 : ((_shown.Count - 1) / Columns + 1) * PitchY);

    /// <summary>Місце плитки без прокрутки.</summary>
    private Rect Spot(int i)
    {
        bool mine = i < _shown.Count;
        int at = mine ? i : i - _shown.Count;
        return Place(Left + at % Columns * PitchX, (mine ? GridTop : OwnEnd + 54) + at / Columns * PitchY, CoverW, CoverH);
    }

    private Rect CardBox => Place((1600 - 940) / 2.0, 250, 940, 360);
    private Rect ButtonBox(int i) => i == 0 ? Place(620, 486, 270, 78) : Place(620 + 290 + (i - 1) * 94, 486, 78, 78);

    protected override (double At, double End) Scrolled => (_scroll, Empty || Count == 0 ? 0 : Math.Max(Spot(Count - 1).Bottom - Visible * K, 0));
    private double TargetScroll() => ScrollTo(_zone == Zone.Top ? 0 : Math.Clamp(Empty || Count == 0 ? 0 : Spot(_index).Y - (GridTop + 180) * K, 0, Scrolled.End));
    public override void Wheel(Point p, double by) { if (_open is null && !Modal) base.Wheel(p, by); }

    public override bool Step(double dt)
    {
        bool moving = Slide(ref _scroll, TargetScroll(), dt) | Ease.To(ref _card, _open is null ? 0 : 1, dt, 18) | Sorting.Step(dt);
        var target = _open is not null ? ButtonBox(_button) : _zone == Zone.Top && Tops > 0 ? TopBox(_top) : Count > 0 ? Box(_index) : default;
        return moving | _outline.Step(target, Focused && !_typing && target != default, dt);
    }

    // ---------- малювання ----------

    public override void Draw(DrawingContext dc)
    {
        if (Empty) DrawSignIn(dc); else DrawGames(dc);

        var back = BackBox;
        dc.DrawEllipse(PanelGlass, new Pen(Focus, 1.5 * K), new Point(back.X + back.Width / 2, back.Y + back.Height / 2), back.Width / 2, back.Height / 2);
        Write(dc, "\uE72B", back.X + back.Width / 2, back.Y + 13 * K, 20 * K, Fore, Glyphs, center: true);
        Write(dc, T("Усі ігри", "All games"), back.Right + 18 * K, back.Y - 6 * K, 44 * K, Fore, Light);
        if (_open is null) Outline(dc, _outline, _zone == Zone.Top && Tops > 0 ? TopBox(_top).Height / 2 : Round(Empty ? 12 : 10));
        if (_card > 0.01 && (_open ?? _last) is { } game) DrawCard(dc, game);
    }

    private void DrawSignIn(DrawingContext dc)
    {
        Write(dc, T("Увійдіть, щоб побачити всі свої ігри", "Sign in to see all your games"), Left * K, 220 * K, 34 * K, Fore, Light);
        Write(dc, T("Пароль вводите лише на сторінці самого магазину. PadHome його не читає й не зберігає.", "You type the password only on the store's own page. PadHome neither reads nor stores it."), Left * K, 276 * K, 19 * K, Dim, Font);
        for (int i = 0; i < SignedOut.Length; i++)
        {
            var b = Box(i); var store = SignedOut[i]; var state = Accounts.Of(store);
            dc.DrawRoundedRectangle(Tiles[Math.Abs(StableHash(store.Id)) % Tiles.Length], null, b, Round(12), Round(12));
            if (IconOf(store) is { } icon) dc.DrawImage(icon, new Rect(b.X + b.Width / 2 - 36 * K, b.Y + b.Height / 2 - 36 * K, 72 * K, 72 * K));
            Write(dc, $"{T("Увійти в", "Sign in to")} {store.Name}", b.X + 2 * K, b.Bottom + 12 * K, 20 * K, Fore, Font);
            if (state.Error.Length > 0) Write(dc, state.Error, b.X + 2 * K, b.Bottom + 42 * K, 15 * K, Dim, Font, max: 320 * K);
        }
    }

    private readonly Dictionary<string, ImageSource?> _icons = [];
    private ImageSource? IconOf(IStore store) => _icons.TryGetValue(store.Id, out var icon) ? icon : _icons[store.Id] = store.Client is { } exe ? Apps.FileIcon(exe) : null;

    private void DrawGames(DrawingContext dc)
    {
        dc.PushClip(new RectangleGeometry(new Rect(0, _scroll > 1 ? 176 * K : 0, W, H)));
        if (Shopping)
        {
            double y = (OwnEnd + 4) * K - _scroll;
            Write(dc, $"{T("У магазині", "In the store")} {string.Join(", ", Shops.Select(s => s.Name))}", Left * K, y, 26 * K, Fore, Font);
            Write(dc, _looking ? T("Шукаю…", "Searching…") : _missed ? T("Нічого не знайдено", "Nothing found") : T("Немає у вашій бібліотеці", "Not in your library"), 1500 * K, y + 10 * K, 16 * K, Dim, Font, right: true);
        }
        for (int i = 0; i < _items.Count; i++)
        {
            var b = Box(i);
            if (b.Bottom < 170 * K || b.Top > H) continue;
            Cover(dc, _items[i], b, Round(10));
        }
        dc.Pop();
        if (_shown.Count == 0)
        {
            bool busy = Accounts.Available.Any(s => Accounts.Of(s).Busy);
            Write(dc, busy && _query.Length == 0 ? T("Читаю ігри акаунта…", "Reading the games of your account…") : _query.Length > 0 ? Shopping ? T("У вашій бібліотеці такої нема", "Not in your library") : T("Нічого не знайдено", "Nothing found") : T("Ігор нема", "No games"), Left * K, 220 * K, 34 * K, Fore, Light);
        }

        for (int i = 0; i < Tops; i++)
        {
            var b = TopBox(i);
            if (i == 1) { Sorting.DrawButton(dc); continue; }
            bool used = i > 0 && _store == (i == 2 ? null : _stores[i - 3]);
            dc.DrawRoundedRectangle(used ? ButtonFill : PanelGlass, used ? null : new Pen(i == 0 && _writing ? Line : Dim, (i == 0 && _writing ? 3 : 1.2) * K), b, b.Height / 2, b.Height / 2);
            if (i > 0) { Write(dc, _chips[i], b.X + b.Width / 2, b.Y + 9 * K, 17 * K, used ? ButtonInk : Fore, Font, center: true); continue; }
            Write(dc, "\uE721", b.X + 22 * K, b.Y + 15 * K, 20 * K, Dim, Glyphs);
            Write(dc, _query.Length > 0 ? _query : _writing ? T("Друкуйте назву гри", "Type the name of a game") : T("Пошук за назвою", "Search by name"), b.X + 58 * K, b.Y + 11 * K, 20 * K, _query.Length > 0 ? Fore : Dim, Font, max: b.Width - 120 * K);
            if (_writing)
            {
                // Пробіл у кінці Width не рахує.
                double end = _query.Length == 0 ? 0 : Math.Min(Layout(_query, 20 * K, Fore, Font, 0, 1).WidthIncludingTrailingWhitespace + 2 * K, b.Width - 120 * K);
                dc.DrawRectangle(Line, null, new Rect(b.X + 56 * K + end, b.Y + 12 * K, 2.5 * K, 26 * K));
            }
            if (_query.Length > 0) Write(dc, "\uE711", b.Right - 32 * K, b.Y + 17 * K, 15 * K, Dim, Glyphs);
        }
    }

    /// <summary>Назва вибраної гри внизу праворуч: на обкладинці її не завжди видно. Малює головний екран поверх затемнення.</summary>
    public override void DrawOver(DrawingContext dc)
    {
        if (Modal || !Empty) DrawSorting(dc);
        if (Modal || _open is not null || _zone != Zone.Grid || Chosen is not { } g) return;
        var about = Layout($"{From(g)} · {Status(g)}", 17 * K, Dim, Font, 0, 1);
        var name = Layout(g.Name, 22 * K, Fore, Font, 520 * K, 1);
        dc.DrawText(about, new Point(1500 * K - about.Width, 857 * K));
        dc.DrawText(name, new Point(1500 * K - about.Width - 14 * K - name.Width, 852 * K));
    }

    private void DrawSorting(DrawingContext dc)
    {
        if (!Modal && _open is null && (Hovered is ("top", 1) || (Focused && _zone == Zone.Top && _top == 1)))
        {
            var at = TopBox(1);
            var label = Layout(Sorting.Label, 17 * K, White, Font, 0, 1);
            var pill = new Rect(at.X + (at.Width - label.Width) / 2 - 14 * K, at.Bottom + 9 * K, label.Width + 28 * K, 32 * K);
            dc.DrawRoundedRectangle(LabelBack, null, pill, 16 * K, 16 * K);
            dc.DrawText(label, new Point(pill.X + 14 * K, pill.Y + (pill.Height - label.Height) / 2));
        }
        Sorting.Draw(dc, Hovered);
    }
    private static readonly Brush LabelBack = Frozen(new SolidColorBrush(Color.FromArgb(0xE0, 0x0D, 0x11, 0x16)));

    private Game? _last;   // картка ще гасне, коли гру вже закрито

    private void DrawPrice(DrawingContext dc, Price price, double x, double y)
    {
        void Part(string text, double size, Brush brush, double down, bool crossed = false)
        {
            var t = Layout(text, size * K, brush, Font, 0, 1);
            if (crossed) t.SetTextDecorations(TextDecorations.Strikethrough);
            dc.DrawText(t, new Point(x, y + down * K));
            x += t.Width + 12 * K;
        }
        if (price is { Discount: > 0, Free: false, Soon: false }) { Part($"−{price.Discount} %", 24, Cheaper, 0); if (price.Was.Length > 0) Part(price.Was, 19, Dim, 5, true); }
        if (price.Text.Length > 0) Part(price.Text, 24, Fore, 0);
        Part(price.Ready ? T("Магазин одразу додасть гру до акаунта", "The store adds the game to your account at once") : price.Soon ? "" : T("Оплата на сторінці магазину", "You pay on the store's page"), 17, Dim, 7);
    }

    private static string Status(Game g) => g.Running is not null ? T("Запущено", "Running") : g.State is not null ? T("Встановлюється", "Installing") : g.Price is not null ? T("Немає в бібліотеці", "Not in the library") : g.Installed ? T("Встановлено", "Installed") : T("Не встановлено", "Not installed");

    private void DrawCard(DrawingContext dc, Game game)
    {
        _last = game;
        dc.PushOpacity(_card);
        dc.DrawRectangle(Veil, null, new Rect(0, 0, W, H));
        var card = CardBox;
        dc.DrawRoundedRectangle(PanelFill, new Pen(Focus, 1.5 * K), card, Round(20), Round(20));
        Cover(dc, game, new Rect(card.X + 34 * K, card.Y + 34 * K, 219 * K, 292 * K), Round(12), plain: true);
        var name = Layout(game.Name, 40 * K, Fore, Font, 590 * K, 2);
        dc.DrawText(name, new Point(card.X + 290 * K, card.Y + 36 * K));
        double y = card.Y + 44 * K + name.Height;
        Write(dc, $"{From(game)}   ·   {Status(game)}{(game.Installed && game.Size > 0 ? $", {InstallState.Size(game.Size)}" : "")}", card.X + 290 * K, y, 19 * K, Dim, Font);
        if (game.Price is { } price && Going(game).Length == 0) DrawPrice(dc, price, card.X + 290 * K, y + 32 * K);
        else Write(dc, Going(game) is { Length: > 0 } going ? going : GameText.Played(game.LastPlayed, game.Total, DateTime.Now), card.X + 290 * K, y + 30 * K, 19 * K, Dim, Font);
        var button = ButtonBox(0);
        MainButton(dc, game, button, 32);
        var acts = Acts(game);
        for (int i = 1; i < acts.Length; i++) RoundButton(dc, ButtonBox(i), ActGlyph(game, acts[i]), ActBrush(game, acts[i]));
        Outline(dc, _outline, _button == 0 ? Math.Min(Round(39), 39 * K) : 39 * K);
        dc.Pop();
    }

    private static readonly Brush Veil = Frozen(new SolidColorBrush(Color.FromArgb(0xB8, 5, 8, 11)));

    /// <summary>Список чи вхід змінилися.</summary>
    public void Changed() { if (Empty) (_zone, _index, _query) = (Zone.Grid, 0, ""); redraw(); }
}
