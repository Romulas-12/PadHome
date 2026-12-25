using System.Windows;
using System.Windows.Media;
using static PadHome.Lang;
using static PadHome.Paint;

namespace PadHome;

/// <summary>Досягнення однієї гри: спершу отримані, далі решта.</summary>
internal sealed class AchievementsPage(double width, double height, double k) : Page(width, height, k)
{
    private const int Columns = 2;
    private const double GridTop = 250, PitchY = 108, Visible = 846;

    private Game? _game;
    private List<Achievement> _all = [], _shown = [];
    private int _filter, _top, _index;
    private bool _onTop;
    private double _scroll;
    private readonly Glide _outline = new();

    public void Open(Game game) { _game = game; (_filter, _top, _index, _onTop, _scroll) = (0, 0, 0, false, 0); Read(); Achievements.Read(game); }

    /// <summary>Список міг оновитися після гри.</summary>
    public void Read()
    {
        if (_game is null) return;
        _all = Achievements.Of(_game) ?? [];
        _shown = [.. _all.Where(a => _filter == 0 || (a.At is not null) == (_filter == 1))];
        _index = Math.Clamp(_index, 0, Math.Max(_shown.Count - 1, 0));
        if (_shown.Count == 0) _onTop = true;
    }

    private int Got => _all.Count(a => a.At is not null);
    private string[] Filters => [T("Усі", "All"), $"{T("Отримані", "Unlocked")} {Got}", $"{T("Лишилося", "Locked")} {_all.Count - Got}"];

    public override Game? Backdrop => _game;
    public override object Selection => (_onTop, _top, _index);
    public override (string, string)[] Hints => [.. _onTop ? [("✕", T("Показати", "Show"))] : Array.Empty<(string, string)>(), ("○", T("Назад", "Back"))];

    public override Leave Do(PadEvent e)
    {
        switch (e)
        {
            case PadEvent.Back: return Leave.Back;
            case PadEvent.Accept when _onTop: Filter(_top); break;
            case PadEvent.Up when _onTop: return Edge(Move.Up);
            case PadEvent.Left when _onTop: if (_top == 0) return Edge(Move.Left); _top--; break;
            case PadEvent.Right when _onTop: _top = Math.Min(_top + 1, 2); break;
            case PadEvent.Down when _onTop: if (_shown.Count > 0) _onTop = false; break;
            case PadEvent.Up when _index < Columns: (_onTop, _top) = (true, _filter); break;
            case PadEvent.Up or PadEvent.Down or PadEvent.Left or PadEvent.Right:
                if (GridMove.Go(_index, e switch { PadEvent.Up => Move.Up, PadEvent.Down => Move.Down, PadEvent.Left => Move.Left, _ => Move.Right }, _shown.Count, Columns) is not { } at) return Edge(Move.Left);
                _index = at;
                break;
        }
        return Leave.Stay;
    }

    private void Filter(int i) { (_filter, _index) = (i, 0); Unwheel(); Read(); }

    public override Hover? Under(Point p)
    {
        if (BackBox.Contains(p)) return new("back", BackBox, 23 * K);
        for (int i = 0; i < 3; i++) if (FilterBox(i) is var b && b.Contains(p)) return new(("filter", i), b, 20 * K);
        return null;
    }

    public override Leave Click(Point p)
    {
        if (BackBox.Contains(p)) return Leave.Back;
        for (int i = 0; i < 3; i++) if (FilterBox(i).Contains(p)) { (_onTop, _top) = (true, i); Filter(i); }
        return Leave.Stay;
    }

    private Rect BackBox => Place(Left, SideMenu ? 72 : 110, 46, 46);
    private Rect FilterBox(int i)
    {
        var filters = Filters;
        double right = 1500 * K, w = 0;
        for (int j = 2; j >= i; j--) { w = Layout(filters[j], 17 * K, Fore, Font, 0, 1).Width + 44 * K; right -= w + (j > i ? 12 * K : 0); }
        return new(right, 178 * K, w, 40 * K);
    }
    private double Wide => (1500 - Left - 22) / Columns;
    private Rect Box(int i) { var r = Place(Left + i % Columns * (Wide + 22), GridTop + i / Columns * PitchY, Wide, 90); r.Y -= _scroll; return r; }

    protected override (double At, double End) Scrolled => (_scroll, Math.Max((GridTop + ((_shown.Count + Columns - 1) / Columns) * PitchY - 18 - Visible) * K, 0));
    private double TargetScroll() => ScrollTo(_onTop ? 0 : Math.Clamp((_index / Columns * PitchY - 230) * K, 0, Scrolled.End));

    public override bool Step(double dt)
    {
        bool moving = Slide(ref _scroll, TargetScroll(), dt);
        var target = _onTop ? FilterBox(_top) : _shown.Count > 0 ? Box(_index) : default;
        return moving | _outline.Step(target, Focused && target != default, dt);
    }

    public override void Draw(DrawingContext dc)
    {
        if (_game is not { } game) return;
        var back = BackBox;
        dc.DrawEllipse(PanelGlass, new Pen(Focus, 1.5 * K), new Point(back.X + back.Width / 2, back.Y + back.Height / 2), back.Width / 2, back.Height / 2);
        Write(dc, "\uE72B", back.X + back.Width / 2, back.Y + 13 * K, 20 * K, Fore, Glyphs, center: true);
        var title = Layout(T("Досягнення", "Achievements"), 44 * K, Fore, Light, 0, 1);
        dc.DrawText(title, new Point(back.Right + 18 * K, back.Y - 6 * K));
        Write(dc, game.Name, back.Right + 18 * K + title.Width + 28 * K, back.Y + 13 * K, 21 * K, Dim, Font, max: 700 * K);

        double y = 184 * K, part = _all.Count == 0 ? 0 : (double)Got / _all.Count;
        var count = Layout($"{Got} {T("з", "of")} {_all.Count}", 24 * K, Fore, Font, 0, 1);
        dc.DrawText(count, new Point(Left * K, y - 2 * K));
        var bar = new Rect(Left * K + count.Width + 26 * K, y + 11 * K, 420 * K, 10 * K);
        Bar(dc, bar, part);
        Write(dc, $"{(int)(part * 100)} %", bar.Right + 20 * K, y + 3 * K, 19 * K, Dim, Font);
        var filters = Filters;
        for (int i = 0; i < 3; i++)
        {
            var b = FilterBox(i);
            bool used = i == _filter;
            dc.DrawRoundedRectangle(used ? ButtonFill : PanelGlass, used ? null : new Pen(Dim, 1.2 * K), b, 20 * K, 20 * K);
            Write(dc, filters[i], b.X + b.Width / 2, b.Y + 9 * K, 17 * K, used ? ButtonInk : Fore, Font, center: true);
        }

        dc.PushClip(new RectangleGeometry(new Rect(0, _scroll > 1 ? 234 * K : 0, W, H)));
        for (int i = 0; i < _shown.Count; i++) if (Box(i) is var b && b.Bottom > 220 * K && b.Top < H) DrawOne(dc, _shown[i], b, !_onTop && i == _index && Focused);
        if (_shown.Count == 0) Write(dc, _all.Count == 0 ? T("Не вдалося прочитати досягнення", "Could not read the achievements") : _filter == 1 ? T("Ще жодного", "None yet") : T("Отримано все", "All unlocked"), Left * K, 270 * K, 30 * K, Fore, Light);
        else if (!_onTop) Outline(dc, _outline, Round(14));
        dc.Pop();
        if (_onTop) Outline(dc, _outline, 20 * K);
    }

    /// <summary>Іконку завантажуємо й тримаємо так само, як обкладинки.</summary>
    public static Game IconOf(Game game, Achievement a) => new($"{game.Id.Split(':')[0]}:ach{System.IO.Path.GetFileNameWithoutExtension(a.Icon)}", a.Name, game.Store, () => { }) { FindCover = () => null, CoverAddresses = a.Icon.Length > 0 ? [a.Icon] : [] };

    private void DrawOne(DrawingContext dc, Achievement a, Rect b, bool on)
    {
        bool got = a.At is not null, secret = a.Hidden && !got;
        dc.DrawRoundedRectangle(on ? Focus : PanelGlass, null, b, Round(14), Round(14));
        var icon = new Rect(b.X + 11 * K, b.Y + 11 * K, 68 * K, 68 * K);
        dc.PushClip(new RectangleGeometry(icon, Round(10), Round(10)));
        dc.DrawRectangle(Focus, null, icon);
        if (!got) dc.PushOpacity(0.55);
        if (secret) Write(dc, "\uE72E", icon.X + icon.Width / 2, icon.Y + 20 * K, 28 * K, Dim, Glyphs, center: true);
        else if (_game is not null && Covers.Get(IconOf(_game, a)) is { } picture) dc.DrawImage(picture, icon);
        else Icon(dc, CupIcon, icon.X + icon.Width / 2, icon.Y + 17 * K, 34 * K, Dim);
        if (!got) dc.Pop();
        dc.Pop();

        var share = Layout(a.Share, 15 * K, Dim, Font, 0, 1);
        var when = got ? Layout(a.When(DateTime.Now), 15 * K, Dim, Font, 0, 1) : null;
        double side = Math.Max(share.Width, when?.Width ?? 0), right = b.Right - 20 * K, middle = b.Y + b.Height / 2;
        dc.DrawText(share, new Point(right - share.Width, when is null ? middle - share.Height / 2 : middle + 1 * K));
        if (when is not null) dc.DrawText(when, new Point(right - when.Width, middle - when.Height - 1 * K));

        double x = icon.Right + 18 * K, room = right - side - 20 * K - x;
        var name = Layout(secret ? T("Приховане досягнення", "Hidden achievement") : a.Name, 19 * K, got ? Fore : Dim, Font, room, 1);
        var about = Layout(secret ? T("Steam поки не каже, що це", "Steam does not say what it is yet") : a.Text, 15 * K, Dim, Font, room, 2);
        double h = name.Height + (about.Text.Length > 0 ? about.Height + 1 * K : 0), top = middle - h / 2;
        dc.DrawText(name, new Point(x, top));
        if (about.Text.Length > 0) dc.DrawText(about, new Point(x, top + name.Height + 1 * K));
    }
}
