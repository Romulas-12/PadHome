using System.Windows;
using System.Windows.Media;
using static PadHome.Lang;
using static PadHome.Paint;

namespace PadHome;

/// <summary>Куди веде натискання, якого екран не обробив сам.</summary>
internal enum Leave { Stay, Menu, Back }

/// <summary>Кнопка під мишею.</summary>
/// <param name="Id">Чим вона відрізняється від сусідніх.</param>
internal sealed record Hover(object Id, Rect Box, double Radius);

/// <summary>Екран під рядком вкладок. Координати в одиницях макета 1600x900, помножених на K.</summary>
internal abstract class Page(double width, double height, double k)
{
    protected double W { get; private set; } = width;
    protected double H { get; private set; } = height;
    protected double K { get; private set; } = k;
    /// <summary>Екран став іншого розміру. Усе, що не рахується щокадру, треба порахувати тут знову.</summary>
    public virtual void Resize(double width, double height, double k) { (W, H, K) = (width, height, k); Unwheel(); }
    protected static bool SideMenu => Themes.Current.SideMenu;
    protected static double Left => SideMenu ? 150 : 100;   // звідки починається вміст
    /// <summary>Рух за край екрана веде в меню, якщо воно саме з того боку.</summary>
    protected static Leave Edge(Move side) => side == (SideMenu ? Move.Left : Move.Up) ? Leave.Menu : Leave.Stay;
    /// <summary>Округлість кутів з урахуванням теми.</summary>
    protected double Round(double r) => r * Themes.Current.Corners * K;

    /// <summary>Чи вибір зараз на цьому екрані, а не в меню.</summary>
    public bool Focused { get; set; }
    /// <summary>Id кнопки під мишею.</summary>
    public object? Hovered { get; set; }
    public abstract (string Button, string Text)[] Hints { get; }
    public virtual Game? Backdrop => null;
    /// <summary>Наскільки чітка картина гри в тлі: 1 чітка, 0 лише кольорова тінь.</summary>
    public virtual double Clarity => 0;
    /// <summary>Поверх екрана відкрито список: кнопки, миша й вкладки належать лише йому.</summary>
    public virtual bool Modal => false;
    public virtual void Enter() { }
    public virtual void Exit() { }
    /// <summary>Що зараз вибрано: коли значення змінюється від стрілок, лунає клік.</summary>
    public abstract object Selection { get; }
    public abstract Leave Do(PadEvent e);
    // Список їде за вибраним, доки його не прогорнули коліщатком; тоді стоїть там, де лишили, аж до першої стрілки.
    private double? _wheeled;
    /// <summary>Де список зараз і де кінець.</summary>
    protected abstract (double At, double End) Scrolled { get; }
    protected double ScrollTo(double chosen) => _wheeled is { } y ? Math.Clamp(y, 0, Scrolled.End) : chosen;
    public virtual void Wheel(Point p, double by) => _wheeled = Math.Clamp((_wheeled ?? Scrolled.At) + by, 0, Scrolled.End);
    /// <summary>Чи є ще щось нижче краю.</summary>
    public bool More => Scrolled is var s && s.End - s.At > 1;
    public void Unwheel() => _wheeled = null;

    private double _speed;
    /// <summary>Їде до цілі як річ із вагою: м'яко розганяється й м'яко стає. Нові клацання коліщатка додаються до руху, а не починають його спочатку.</summary>
    protected bool Slide(ref double scroll, double target, double dt)
    {
        if (dt <= 0) return true;
        const double settle = 0.16;   // приблизний час гальмування, с
        double w = 2 / settle, x = w * dt, fade = 1 / (1 + x + 0.48 * x * x + 0.235 * x * x * x), away = scroll - target, step = (_speed + w * away) * dt;
        _speed = (_speed - w * step) * fade;
        scroll = target + (away + step) * fade;
        if (Math.Abs(scroll - target) > 0.3 || Math.Abs(_speed) > 4) return true;
        (scroll, _speed) = (target, 0);
        return false;
    }


    /// <summary>Набране з клавіатури, крім клавіш керування.</summary>
    public virtual void Text(string text) { }
    public virtual void Backspace() { }

    public abstract Leave Click(Point p);
    /// <summary>На що натиснула б миша в цій точці.</summary>
    public abstract Hover? Under(Point p);
    /// <summary>Рухає анімації; true, поки є що рухати.</summary>
    public abstract bool Step(double dt);
    public abstract void Draw(DrawingContext dc);
    /// <summary>Те, що має бути поверх затемнення внизу.</summary>
    public virtual void DrawOver(DrawingContext dc) { }

    protected Rect Place(double x, double y, double w, double h) => new(x * K, y * K, w * K, h * K);

    protected void Title(DrawingContext dc, string text) => Write(dc, text, Left * K, (SideMenu ? 66 : 104) * K, 44 * K, Fore, Light);

    /// <summary>Рамка вибраного: одна на екран і плавно переїжджає, а не стрибає.</summary>
    protected void Outline(DrawingContext dc, Glide at, double radius)
    {
        if (at.Shown < 0.01) return;
        var box = at.Box;
        box.Inflate(6 * K, 6 * K);
        dc.PushOpacity(at.Shown);
        double r = radius < 1 ? 0 : radius + 5 * K, width = Themes.Current.OutlineWidth * K, glow = Themes.Current.Glow;
        for (int i = 4; i > 0 && glow > 0; i--) { dc.PushOpacity(0.16 * glow); dc.DrawRoundedRectangle(null, new Pen(Line, width + i * 7 * K), box, r, r); dc.Pop(); }
        dc.DrawRoundedRectangle(null, new Pen(Line, width), box, r, r);
        dc.Pop();
    }

    protected static void Picture(DrawingContext dc, Game game, ImageSource? image, Rect box, double focusX = 0.5, double focusY = 0.5)
    {
        if (image is null) { dc.DrawRectangle(Tiles[Math.Abs(StableHash(game.Id)) % Tiles.Length], null, box); return; }
        double s = Math.Max(box.Width / image.Width, box.Height / image.Height), w = image.Width * s, h = image.Height * s;
        dc.DrawImage(image, new Rect(box.X + Math.Clamp(box.Width / 2 - w * focusX, Math.Min(box.Width - w, 0), 0), box.Y + Math.Clamp(box.Height / 2 - h * focusY, Math.Min(box.Height - h, 0), 0), w, h));
    }

    /// <summary>Вертикальна обкладинка гри.</summary>
    /// <param name="plain">Без позначки «не встановлено».</param>
    protected void Cover(DrawingContext dc, Game game, Rect box, double radius, bool plain = false)
    {
        var cover = Covers.Get(game);
        dc.PushClip(new RectangleGeometry(box, radius, radius));
        Picture(dc, game, cover, box, game.CoverFocus);
        if (cover is not null && !game.CoverHasName) dc.DrawRectangle(CoverShade, null, box);
        if (cover is null || (!game.CoverHasName && game.Logo is null))
        {
            double s = box.Width * 0.5;
            if (cover is null && game.Icon is { } icon) dc.DrawImage(icon, new Rect(box.X + (box.Width - s) / 2, box.Y + box.Height * 0.2, s, s));
            var name = Layout(game.Name, box.Width * 0.1, White, Font, box.Width * 0.84, 3);
            dc.DrawText(name, new Point(box.X + box.Width * 0.08, box.Bottom - box.Width * 0.08 - name.Height - (plain || game.State is null ? 0 : 38 * K)));
        }
        else if (!game.CoverHasName && game.Logo is { } logo)
        {
            double s = Math.Min(box.Width * 0.8 / logo.Width, box.Height * 0.42 / logo.Height), w = logo.Width * s, h = logo.Height * s;
            dc.DrawImage(logo, new Rect(box.X + (box.Width - w) / 2, box.Bottom - box.Width * 0.08 - h, w, h));
        }
        if (!plain && game.Price is { } price && game.State is null) Tag(dc, box, price); else if (!plain) Uninstalled(dc, box, game);
        bool running = !plain && game.Running is not null;
        if (running) RunTag(dc, box);
        if (game.Shared is { } lender) Family(dc, running ? new Rect(box.X, box.Y + 36 * K, box.Width, box.Height) : box, lender);
        dc.Pop();
    }

    /// <summary>Тьмяніша, зі значком завантаження в кутку.</summary>
    protected void Uninstalled(DrawingContext dc, Rect box, Game game)
    {
        if (game.State is { } state) { Installing(dc, box, state); return; }
        if (game.Installed) return;
        dc.DrawRectangle(Faded, null, box);
        double r = Math.Min(17 * K, box.Width * 0.14);
        var center = new Point(box.Right - r - 10 * K, box.Y + r + 10 * K);
        dc.DrawEllipse(CoverShadeSolid, null, center, r, r);
        Write(dc, "\uE896", center.X, center.Y - r * 0.5, r, White, Glyphs, center: true);
    }

    // ---------- вхід у магазини, однаковий на головному екрані й в усіх іграх ----------

    protected static IAccountStore[] SignedOut => [.. Accounts.Available.Where(s => !Accounts.Of(s).SignedIn)];
    private readonly Dictionary<string, ImageSource?> _icons = [];
    private ImageSource? IconOf(IStore store) => _icons.TryGetValue(store.Id, out var icon) ? icon : _icons[store.Id] = store.Client is { } exe ? Apps.FileIcon(exe) : null;
    protected Rect StoreBox(int i) => Place(Left + i * 330, 340, 300, 170);

    protected void DrawSignIn(DrawingContext dc, string title, string text)
    {
        Write(dc, title, Left * K, 220 * K, 34 * K, Fore, Light);
        Write(dc, text, Left * K, 276 * K, 19 * K, Dim, Font);
        var stores = SignedOut;
        for (int i = 0; i < stores.Length; i++)
        {
            var b = StoreBox(i); var store = stores[i]; var state = Accounts.Of(store);
            dc.DrawRoundedRectangle(Tiles[Math.Abs(StableHash(store.Id)) % Tiles.Length], null, b, Round(12), Round(12));
            if (IconOf(store) is { } icon) dc.DrawImage(icon, new Rect(b.X + b.Width / 2 - 36 * K, b.Y + b.Height / 2 - 36 * K, 72 * K, 72 * K));
            Write(dc, $"{T("Увійти в", "Sign in to")} {store.Name}", b.X + 2 * K, b.Bottom + 12 * K, 20 * K, Fore, Font);
            if (state.Error.Length > 0) Write(dc, state.Error, b.X + 2 * K, b.Bottom + 42 * K, 15 * K, Dim, Font, max: 320 * K);
        }
    }

    // ---------- кнопки гри, однакові на головному екрані й у картці ----------

    protected enum Act { Play, Close, Favorite, Store, Sleep, Remove, Awards }

    /// <summary>Закрити запущену гру; питає головне вікно.</summary>
    public Action<Game> Quit { get; set; } = _ => { };
    /// <summary>Увімкнути або вимкнути сон після завантаження.</summary>
    public Action ToggleSleep { get; set; } = () => { };
    public static bool SleepOn { get; set; }

    /// <summary>Видалення останнє, щоб не натиснути його замість «Грати».</summary>
    protected static Act[] Acts(Game g) => g.Price is not null ? [Act.Play, Act.Store] : [Act.Play, .. g.Running is not null && g.Waiting is null ? [Act.Close] : Array.Empty<Act>(), Act.Favorite, .. g.Page is null ? Array.Empty<Act>() : [Act.Store],
        // У режимі Xbox меню живлення своє, від Windows, тому пункт про сон стоїть біля гри.
        .. g.State is not null && Native.XboxModeActive == true ? [Act.Sleep] : Array.Empty<Act>(),
        .. g.Remove is null || !g.Installed || g.Waiting is not null || g.Running is not null || g.Addable ? Array.Empty<Act>() : [Act.Remove]];

    /// <summary>Порожньо, поки гра встановлюється: тоді головна кнопка лише показує перебіг.</summary>
    protected static string Verb(Game g) => g.State is not null || g.Waiting is not null ? "" : g.Running is not null ? T("Продовжити", "Resume") : g.Price is { Ready: false } ? g.Price.Soon ? T("Переглянути", "View") : T("Придбати", "Buy") : g.Addable ? T("Додати", "Add") : g.Installed ? T("Грати", "Play") : T("Встановити", "Install");

    protected static string Caption(Game g, Act act) => act switch
    {
        Act.Favorite => g.Favorite ? T("Прибрати з улюблених", "Remove from favourites") : T("В улюблені", "Add to favourites"),
        Act.Store => g.State is null ? T("Відкрити в магазині", "Open in the store") : T("Завантаження в магазині", "Downloads in the store"),
        Act.Remove => T("Видалити гру", "Uninstall the game"),
        Act.Close => T("Закрити гру", "Close the game"),
        Act.Awards => T("Досягнення", "Achievements"),
        Act.Sleep => SleepOn ? T("Не засинати після завантаження", "Do not sleep after downloads") : T("Сон після завантаження", "Sleep after downloads"),
        _ => g.Addable && g.Running is null ? T("Додати до бібліотеки", "Add to the library") : Verb(g)
    };

    /// <summary>Що відбувається з грою; порожньо, якщо нічого особливого.</summary>
    protected static string Going(Game g) => g.Waiting ?? g.State?.Line ?? "";

    protected void MainButton(DrawingContext dc, Game game, Rect b, double size)
    {
        double round = Math.Min(Round(39), 39 * K);
        bool busy = Verb(game).Length == 0;
        dc.DrawRoundedRectangle(busy ? PanelGlass : ButtonFill, busy ? new Pen(Focus, 1.5 * K) : null, b, round, round);
        var text = busy ? Layout(game.Waiting is not null ? T("Чекаю…", "Waiting…") : game.State!.Short, 26 * K, Fore, Font, 0, 1) : Layout(Verb(game), size * K, ButtonInk, Font, 0, 1);
        double up = busy && game.Waiting is null && game.State!.Part is not null ? 5 * K : 0;
        dc.DrawText(text, new Point(b.X + (b.Width - text.Width) / 2, b.Y + (b.Height - text.Height) / 2 - up));
        if (up > 0) Bar(dc, new Rect(b.X + 34 * K, b.Bottom - 17 * K, b.Width - 68 * K, 5 * K), game.State!.Part!.Value);
    }

    protected static void Bar(DrawingContext dc, Rect b, double part)
    {
        dc.DrawRoundedRectangle(BarBack, null, b, b.Height / 2, b.Height / 2);
        if (part > 0) dc.DrawRoundedRectangle(ButtonFill, null, new Rect(b.X, b.Y, Math.Max(b.Width * part, b.Height), b.Height), b.Height / 2, b.Height / 2);
    }

    private static readonly Brush BarBack = Frozen(new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)));

    protected static string ActGlyph(Game g, Act act) => act switch { Act.Store => "\uE719", Act.Remove => "\uE74D", Act.Close => "\uE711", Act.Sleep => "\uE708", _ => g.Favorite ? "\uEB52" : "\uEB51" };

    protected static Brush ActBrush(Game g, Act act) => act == Act.Favorite && g.Favorite ? Heart : act == Act.Sleep && SleepOn ? Accent : Fore;

    /// <summary>«Запущено» на плитці.</summary>
    private void RunTag(DrawingContext dc, Rect box)
    {
        var text = Layout(T("Запущено", "Running"), 15 * K, ButtonInk, Font, box.Width - 46 * K, 1);
        var pill = new Rect(box.X + 8 * K, box.Y + 8 * K, text.Width + 38 * K, 30 * K);
        dc.DrawRoundedRectangle(ButtonFill, null, pill, 15 * K, 15 * K);
        dc.DrawEllipse(ButtonInk, null, new Point(pill.X + 16 * K, pill.Y + 15 * K), 4.5 * K, 4.5 * K);
        dc.DrawText(text, new Point(pill.X + 27 * K, pill.Y + (pill.Height - text.Height) / 2));
    }

    /// <summary>Ціна на плитці гри з магазину.</summary>
    private void Tag(DrawingContext dc, Rect box, Price price)
    {
        if (price.Text.Length == 0) return;
        var off = price is { Discount: > 0, Soon: false, Free: false } ? Layout($"−{price.Discount} %", 15 * K, Cheaper, Font, 0, 1) : null;
        var text = Layout(price.Text, 15 * K, White, Font, box.Width - 40 * K, 1);
        double gap = off is null ? 0 : off.Width + 8 * K;
        var pill = new Rect(box.X + 8 * K, box.Y + 8 * K, text.Width + gap + 24 * K, 30 * K);
        dc.DrawRoundedRectangle(CoverShadeSolid, null, pill, 15 * K, 15 * K);
        if (off is not null) dc.DrawText(off, new Point(pill.X + 12 * K, pill.Y + (pill.Height - off.Height) / 2));
        dc.DrawText(text, new Point(pill.X + 12 * K + gap, pill.Y + (pill.Height - text.Height) / 2));
    }

    protected static readonly Brush Cheaper = Frozen(new SolidColorBrush(Color.FromRgb(0x7B, 0xD8, 0x8F)));

    /// <summary>Позначка сімейного доступу: ліворуч, бо праворуч стоять сердечко й значок завантаження.</summary>
    protected void Family(DrawingContext dc, Rect box, Lender lender)
    {
        double r = Math.Min(20 * K, box.Width * 0.14);
        var center = new Point(box.X + r + 10 * K, box.Y + r + 10 * K);
        if (lender.Face is { } face && Covers.Get(face) is { } picture)
        {
            var at = new Rect(center.X - r, center.Y - r, 2 * r, 2 * r);
            dc.PushClip(new EllipseGeometry(center, r, r));
            Picture(dc, face, picture, at);
            dc.Pop();
            dc.DrawEllipse(null, new Pen(White, 2 * K), center, r, r);
            return;
        }
        dc.DrawEllipse(CoverShadeSolid, null, center, r, r);
        Write(dc, "\uE77B", center.X, center.Y - r * 0.5, r, White, Glyphs, center: true);
    }

    /// <summary>«Steam · Ділиться Олена».</summary>
    protected static string From(Game g) => g.Shared is not { } lender ? g.Store : $"{g.Store}   ·   {(lender.Name.Length > 0 ? $"{T("Ділиться", "Shared by")} {lender.Name}" : T("Сімейний доступ", "Family sharing"))}";

    /// <summary>Перебіг унизу обкладинки.</summary>
    private void Installing(DrawingContext dc, Rect box, InstallState state)
    {
        dc.DrawRectangle(Faded, null, box);
        dc.DrawRectangle(CoverShade, null, box);
        double pad = box.Width * 0.08;
        Write(dc, state.Short, box.X + pad, box.Bottom - pad - 32 * K, 16 * K, White, Font, max: box.Width - 2 * pad);
        Bar(dc, new Rect(box.X + pad, box.Bottom - pad - 6 * K, box.Width - 2 * pad, 6 * K), state.Part ?? 0);
    }

    protected void RoundButton(DrawingContext dc, Rect b, string glyph, Brush brush)
    {
        dc.DrawEllipse(PanelGlass, new Pen(Focus, 1.5 * K), new Point(b.X + b.Width / 2, b.Y + b.Height / 2), b.Width / 2, b.Height / 2);
        Write(dc, glyph, b.X + b.Width / 2, b.Y + 21 * K, 36 * K, brush, Glyphs, center: true);
    }

    private static readonly Brush Faded = Frozen(new SolidColorBrush(Color.FromArgb(0x78, 0x0C, 0x0D, 0x0F))), CoverShadeSolid = Frozen(new SolidColorBrush(Color.FromArgb(0xD0, 0x0C, 0x0D, 0x0F)));
    private static readonly Brush CoverShade = Shade(0x0C0D0F, 0.4, 1, 0xD0);
}

/// <summary>Наближається до цілі з однаковою плавністю за будь-якої частоти кадрів.</summary>
internal static class Ease
{
    public static bool To(ref double value, double target, double dt, double speed, double close = 0.002)
    {
        value += (target - value) * (1 - Math.Exp(-dt * speed));
        if (Math.Abs(target - value) > close) return true;
        value = target;
        return false;
    }
}

/// <summary>Риска під вкладкою, що перетікає, як крапля: передній край біжить швидше, задній наздоганяє.</summary>
internal sealed class Drop
{
    private double _start, _end, _shown;
    public double Start => _start;
    public double End => _end;
    public double Shown => _shown;
    /// <summary>Розтягнута крапля тонша: рідини в ній стільки ж.</summary>
    public double Thickness { get; private set; } = 1;

    /// <param name="target">Куди перетекти; null: риска тут не потрібна.</param>
    public bool Step((double Start, double End)? target, double dt)
    {
        if (target is not { } to) return Ease.To(ref _shown, 0, dt, 16);
        if (_shown == 0) (_start, _end) = to;   // з'являється одразу на місці
        bool forward = to.Start + to.End > _start + _end;
        bool moving = Ease.To(ref _end, to.End, dt, forward ? 20 : 9, 0.3) | Ease.To(ref _start, to.Start, dt, forward ? 9 : 20, 0.3);
        Thickness = Math.Sqrt(Math.Min((to.End - to.Start) / Math.Max(_end - _start, 1), 1));
        return moving | Ease.To(ref _shown, 1, dt, 16);
    }
}

/// <summary>Рамка, що переїжджає від одного вибраного до іншого.</summary>
internal sealed class Glide
{
    private Rect _box;
    private double _shown;
    public Rect Box => _box;
    public double Shown => _shown;

    public void Jump(Rect box) => _box = box;

    public bool Step(Rect target, bool visible, double dt)
    {
        if (_shown == 0 && visible) _box = target;   // з'являється одразу на місці
        double x = _box.X, y = _box.Y, w = _box.Width, h = _box.Height;
        bool moving = Ease.To(ref x, target.X, dt, 22, 0.3) | Ease.To(ref y, target.Y, dt, 22, 0.3) | Ease.To(ref w, target.Width, dt, 22, 0.3) | Ease.To(ref h, target.Height, dt, 22, 0.3);
        _box = new Rect(x, y, Math.Max(w, 0), Math.Max(h, 0));
        return moving | Ease.To(ref _shown, visible ? 1 : 0, dt, 16);
    }
}
