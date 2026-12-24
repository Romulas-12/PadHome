using System.Windows;
using System.Windows.Media;
using static PadHome.Lang;
using static PadHome.Paint;

namespace PadHome;

/// <summary>Кругла іконка сортування й випадний список під нею, однакові для бібліотеки й усіх ігор.</summary>
/// <param name="button">Де зараз іконка.</param>
/// <param name="pick">Викликається, лише коли вибрали інший порядок.</param>
internal sealed class SortMenu(double width, double height, double k, Func<Rect> button, Func<GameOrder> now, Action<GameOrder> pick)
{
    private const double Row = 50, Pad = 10;
    private static readonly GameOrder[] Orders = Enum.GetValues<GameOrder>();
    private int _index;
    private double _shown;

    public bool IsOpen { get; private set; }
    public object Selection => (IsOpen, _index);
    public static (string, string)[] Hints => [("✕", T("Вибрати", "Choose")), ("○", T("Закрити", "Close"))];
    public string Label => $"{T("Сортування", "Sorting")}: {GameSort.NameOf(now()).ToLower(Culture)}";

    public static List<Game> Sort(IEnumerable<Game> games, GameOrder order) => GameSort.By(games, order, g => (g.Name, g.LastPlayed, g.Total, g.Size));

    public void Open() => (IsOpen, _index) = (true, Array.IndexOf(Orders, now()));
    public void Close() => IsOpen = false;

    public void Do(PadEvent e)
    {
        switch (e)
        {
            case PadEvent.Up: _index = Math.Max(_index - 1, 0); break;
            case PadEvent.Down: _index = Math.Min(_index + 1, Orders.Length - 1); break;
            case PadEvent.Accept: Choose(_index); break;
            case PadEvent.Back or PadEvent.More: Close(); break;
        }
    }

    private void Choose(int i)
    {
        Close();
        if (Orders[i] != now()) pick(Orders[i]);
    }

    // Коли бібліотеку прогорнуто, іконки може не бути видно: тоді список стає вгорі екрана.
    private Rect Panel => new(button().X, Math.Max(button().Bottom + 8 * k, 104 * k), 316 * k, (Orders.Length * Row + 2 * Pad) * k);
    private Rect Box(int i) { var p = Panel; return new(p.X + Pad * k, p.Y + (Pad + i * Row) * k, p.Width - 2 * Pad * k, Row * k); }

    public Hover? Under(Point p)
    {
        for (int i = 0; i < Orders.Length; i++) if (Box(i).Contains(p)) return new(("order", i), Box(i), 12 * k);
        return null;
    }

    /// <summary>Клік повз список лише закриває його.</summary>
    public void Click(Point p)
    {
        for (int i = 0; i < Orders.Length; i++) if (Box(i).Contains(p)) { Choose(i); return; }
        if (!Panel.Contains(p)) Close();
    }

    public bool Step(double dt) => Ease.To(ref _shown, IsOpen ? 1 : 0, dt, 18);

    public void DrawButton(DrawingContext dc)
    {
        var b = button();
        dc.DrawEllipse(PanelGlass, new Pen(Dim, 1.2 * k), new Point(b.X + b.Width / 2, b.Y + b.Height / 2), b.Width / 2, b.Height / 2);
        double size = b.Height * 0.46;
        Write(dc, "\uE8CB", b.X + b.Width / 2, b.Y + (b.Height - size) / 2, size, Fore, Glyphs, center: true);
    }

    public void Draw(DrawingContext dc, object? hovered)
    {
        if (_shown < 0.01) return;
        var panel = Panel;
        dc.PushOpacity(_shown);
        dc.DrawRectangle(Veil, null, new Rect(0, 0, width, height));
        if (button().Y > 90 * k) DrawButton(dc);   // над затемненням, щоб було видно, звідки список
        dc.PushTransform(new TranslateTransform(0, (_shown - 1) * 16 * k));
        dc.DrawRoundedRectangle(PanelFill, new Pen(Focus, 1.5 * k), panel, 18 * k, 18 * k);
        int chosen = hovered is ("order", int over) ? over : Input.Mouse ? -1 : _index;
        for (int i = 0; i < Orders.Length; i++)
        {
            var b = Box(i);
            if (i == chosen) dc.DrawRoundedRectangle(Focus, Input.Mouse ? null : new Pen(Line, 2.5 * k), b, 12 * k, 12 * k);
            Write(dc, Orders[i] switch { GameOrder.Name => "\uE8D2", GameOrder.Time => "\uE916", GameOrder.Size => "\uEDA2", _ => "\uE81C" }, b.X + 30 * k, b.Y + 15 * k, 20 * k, Fore, Glyphs, center: true);
            var name = Layout(GameSort.NameOf(Orders[i]), 19 * k, Fore, Font, b.Width - 104 * k, 1);
            dc.DrawText(name, new Point(b.X + 56 * k, b.Y + (b.Height - name.Height) / 2));
            if (Orders[i] == now()) Write(dc, "\uE73E", b.Right - 26 * k, b.Y + 16 * k, 18 * k, Fore, Glyphs, center: true);
        }
        dc.Pop(); dc.Pop();
    }

    private static readonly Brush Veil = Frozen(new SolidColorBrush(Color.FromArgb(0x66, 5, 8, 11)));
}
