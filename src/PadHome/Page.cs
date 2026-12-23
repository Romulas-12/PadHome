using System.Windows;
using System.Windows.Media;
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
    protected double W { get; } = width;
    protected double H { get; } = height;
    protected double K { get; } = k;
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

    public abstract Leave Click(Point p);
    /// <summary>На що натиснула б миша в цій точці.</summary>
    public abstract Hover? Under(Point p);
    /// <summary>Рухає анімації; true, поки є що рухати.</summary>
    public abstract bool Step(double dt);
    public abstract void Draw(DrawingContext dc);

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
    protected void Cover(DrawingContext dc, Game game, Rect box, double radius)
    {
        dc.PushClip(new RectangleGeometry(box, radius, radius));
        Picture(dc, game, game.Cover, box, game.CoverFocus);
        if (!game.CoverHasName) dc.DrawRectangle(CoverShade, null, box);
        if (game.Cover is null)
        {
            double s = box.Width * 0.5;
            if (game.Icon is { } icon) dc.DrawImage(icon, new Rect(box.X + (box.Width - s) / 2, box.Y + box.Height * 0.2, s, s));
            var name = Layout(game.Name, box.Width * 0.1, White, Font, box.Width * 0.84, 3);
            dc.DrawText(name, new Point(box.X + box.Width * 0.08, box.Bottom - box.Width * 0.08 - name.Height));
        }
        else if (!game.CoverHasName && game.Logo is { } logo)
        {
            double s = Math.Min(box.Width * 0.8 / logo.Width, box.Height * 0.42 / logo.Height), w = logo.Width * s, h = logo.Height * s;
            dc.DrawImage(logo, new Rect(box.X + (box.Width - w) / 2, box.Bottom - box.Width * 0.08 - h, w, h));
        }
        dc.Pop();
    }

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
