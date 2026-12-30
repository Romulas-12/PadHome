using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace PadHome;

internal sealed class Surface(Action<DrawingContext> draw) : FrameworkElement
{
    protected override void OnRender(DrawingContext dc) => draw(dc);
    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);
}

/// <summary>Яку частину підказки натиснуто: одну з двох її кнопок чи решту.</summary>
internal enum HintPart { Whole, First, Second }

/// <summary>Підказка внизу як місце для миші.</summary>
/// <param name="Button">Кнопка геймпада, навіть коли підписано клавішу.</param>
internal sealed record HintBox(Rect Box, string Button, HintPart Part);

/// <summary>Спільні кольори, шрифти й малювання всіх екранів.</summary>
internal static class Paint
{
    /// <summary>Пікселів екрана в одиниці WPF.</summary>
    public static double Scale { get; set; } = 1;

    public static readonly Typeface Font = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    public static readonly Typeface Light = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Light, FontStretches.Normal);
    public static readonly Typeface Glyphs = new(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    /// <summary>Білий лишається білим у будь-якій темі: ним пишемо поверх картинок і кольорових плиток.</summary>
    public static readonly Brush White = Solid(0xFF, 0xFF, 0xFF);

    // Кольори теми.
    public static Brush Fore { get; private set; } = White;
    public static Brush Dim { get; private set; } = White;
    public static Brush Focus { get; private set; } = White;
    public static Brush PanelFill { get; private set; } = White;
    public static Brush PanelGlass { get; private set; } = White;   // напівпрозора, крізь неї видно тло
    public static Brush Line { get; private set; } = White;
    public static Brush Accent { get; private set; } = White;
    public static Brush ButtonFill { get; private set; } = White;
    public static Brush ButtonInk { get; private set; } = White;
    public static Brush[] Tiles { get; private set; } = [White];

    public static void Use(ThemeSpec t)
    {
        static Brush B(int c, byte alpha = 255) => Frozen(new SolidColorBrush(Color.FromArgb(alpha, (byte)(c >> 16), (byte)(c >> 8), (byte)c)));
        Fore = B(t.Text); Dim = B(t.Dim); Focus = B(t.Focus); PanelFill = B(t.Panel); PanelGlass = B(t.Panel, 0xB4);
        Line = B(t.Outline); Accent = B(t.Accent); ButtonFill = B(t.Button); ButtonInk = B(t.ButtonText);
        Tiles = [.. t.Tiles.Select(c => B(c))];
    }

    public static void Write(DrawingContext dc, string text, double x, double y, double size, Brush brush, Typeface font, double max = 0, bool center = false, bool right = false)
    {
        if (size < 1) return;
        var t = Layout(text, size, brush, font, max, 1);
        dc.DrawText(t, new Point(center ? x - t.Width / 2 : right ? x - t.Width : x, y));
    }

    public static FormattedText Layout(string text, double size, Brush brush, Typeface font, double max, int lines)
    {
        var t = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, font, size, brush, Scale) { MaxLineCount = lines, Trimming = TextTrimming.CharacterEllipsis };
        if (max > 0) t.MaxTextWidth = max;
        return t;
    }

    public static double HintsWidth(params (string Button, string Text)[] items) => 28 * (items.Length - 1)
        + items.Sum(i => (Input.Label(i.Button).Length > 1 ? Layout(Input.Label(i.Button), 15, White, Font, 0, 1).Width : 12) + 8 + Layout(i.Text, 15, Dim, Font, 0, 1).Width);

    /// <summary>Підказки кнопок. Знаки малюємо самі: у шрифтах вони різного розміру.</summary>
    /// <returns>Де їх можна натиснути мишею.</returns>
    public static List<HintBox> Hints(DrawingContext dc, double x, double y, bool center, params (string Button, string Text)[] items)
    {
        const double size = 15, sign = 12, gap = 8, space = 28;
        var boxes = new List<HintBox>();
        var buttons = items.Select(i => i.Button).ToArray();
        items = [.. items.Select(i => (Input.Label(i.Button), i.Text))];
        var texts = items.Select(i => Layout(i.Text, size, Dim, Font, 0, 1)).ToArray();
        var signs = items.Select(i => i.Button.Length > 1 ? Layout(i.Button, size, Fore, Font, 0, 1) : null).ToArray();
        double Head(int i) => (signs[i]?.Width ?? sign) + gap;
        if (center) x -= (Enumerable.Range(0, items.Length).Sum(i => Head(i) + texts[i].Width) + space * (items.Length - 1)) / 2;
        var pen = new Pen(Fore, 1.6);
        for (int i = 0; i < items.Length; i++)
        {
            double top = y + (texts[i].Height - sign) / 2;
            if (signs[i] is { } label) dc.DrawText(label, new Point(x, y));
            else if (items[i].Button == "□") dc.DrawRectangle(null, pen, new Rect(x + 0.5, top + 0.5, sign - 1, sign - 1));
            else if (items[i].Button == "○") dc.DrawEllipse(null, pen, new Point(x + sign / 2, top + sign / 2), sign / 2, sign / 2);
            else if (items[i].Button == "△")
            {
                var g = new StreamGeometry();
                using (var c = g.Open()) { c.BeginFigure(new Point(x + sign / 2, top), false, true); c.LineTo(new Point(x + sign, top + sign), true, true); c.LineTo(new Point(x, top + sign), true, true); }
                dc.DrawGeometry(null, pen, g);
            }
            else { dc.DrawLine(pen, new Point(x, top), new Point(x + sign, top + sign)); dc.DrawLine(pen, new Point(x + sign, top), new Point(x, top + sign)); }
            dc.DrawText(texts[i], new Point(x + Head(i), y));
            double left = x - 10, text = x + Head(i) - gap / 2, right = x + Head(i) + texts[i].Width + 10;
            void Box(double from, double to, HintPart part) => boxes.Add(new(new Rect(from, y - 7, to - from, texts[i].Height + 14), buttons[i], part));
            if (buttons[i] is "L1 R1" or "◂ ▸" && signs[i] is { } pair)
            {
                // Дві кнопки в одній підказці: кожну натискають окремо.
                double middle = x + (pair.Width + Layout(items[i].Button.Split(' ')[0], size, Fore, Font, 0, 1).Width - Layout(items[i].Button.Split(' ')[1], size, Fore, Font, 0, 1).Width) / 2;
                Box(left, middle, HintPart.First);
                Box(middle, text, HintPart.Second);
                Box(text, right, HintPart.Whole);
            }
            else Box(left, right, HintPart.Whole);
            x += Head(i) + texts[i].Width + space;
        }
        return boxes;
    }

    /// <summary>Власні значки, контуром, як решта значків Windows: геймпад з іконки PadHome і чотири віконця.</summary>
    public const string PadIcon = "pad", StartIcon = "start", CupIcon = "cup";
    private static readonly Geometry CupShape = Shape("M 7,4 L 17,4 L 17,10 A 5,5 0 0 1 7,10 Z M 7,6 L 4,6 L 4,7 A 4,4 0 0 0 8,11 M 17,6 L 20,6 L 20,7 A 4,4 0 0 1 16,11 M 12,15 L 12,18 M 8.5,20 L 15.5,20 M 10,18 L 14,18");
    private static readonly Geometry PadShape = Shape("M 84,128 L 172,128 C 198,128 208,144 214,170 L 220,196 C 225,220 200,230 186,212 L 174,196 L 82,196 L 70,212 C 56,230 31,220 36,196 L 42,170 C 48,144 58,128 84,128 Z M 90,146 L 90,178 M 74,162 L 106,162");
    private static Geometry Shape(string path) { var g = Geometry.Parse(path); g.Freeze(); return g; }

    /// <param name="x">Середина значка.</param>
    /// <param name="y">Верх рядка, як у Write.</param>
    public static void Icon(DrawingContext dc, string icon, double x, double y, double size, Brush brush)
    {
        if (icon == CupIcon)
        {
            double unit = size / 20;
            dc.PushTransform(new MatrixTransform(unit, 0, 0, unit, x - 12 * unit, y - 2 * unit));
            dc.DrawGeometry(null, new Pen(brush, 1.5) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, CupShape);
            dc.Pop();
            return;
        }
        if (icon is not (PadIcon or StartIcon)) { Write(dc, icon, x, y, size, brush, Glyphs, center: true); return; }
        double line = size / 15, middle = y + size / 2;
        if (icon == StartIcon)
        {
            double side = size * 0.38, gap = size * 0.1;
            for (int i = 0; i < 4; i++)
                dc.DrawRoundedRectangle(null, new Pen(brush, line), new Rect(i % 2 == 0 ? x - gap / 2 - side : x + gap / 2, i < 2 ? middle - gap / 2 - side : middle + gap / 2, side, side), line, line);
            return;
        }
        double k = size / 184;   // ширина геймпада в координатах іконки
        dc.PushTransform(new MatrixTransform(k, 0, 0, k, x - 128 * k, middle - 174 * k));
        dc.DrawGeometry(null, new Pen(brush, line / k) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, PadShape);
        dc.DrawEllipse(brush, null, new Point(176, 152), 8.5, 8.5);
        dc.DrawEllipse(brush, null, new Point(158, 171), 8.5, 8.5);
        dc.Pop();
    }

    /// <summary>Тло в координатах екрана, щоб закриті кути карток збігалися з ним.</summary>
    public static Brush Backdrop(double width, double height, int[] colors, double at)
    {
        static Color Rgb(int c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
        var center = new Point(width / 2, height * 0.1);
        var b = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, Center = center, GradientOrigin = center, RadiusX = width * 0.8, RadiusY = height };
        b.GradientStops.Add(new GradientStop(Rgb(colors[0]), 0));
        b.GradientStops.Add(new GradientStop(Rgb(colors[1]), at));
        b.GradientStops.Add(new GradientStop(Rgb(colors[2]), 1));
        b.Freeze();
        return b;
    }

    public static readonly Brush Heart = Solid(0xFF, 0x5C, 0x7A);

    public enum ShadeFrom { Bottom, Left, Top }

    /// <summary>Затемнення: прозоре до from, повне від to. Найтемніше з боку side.</summary>
    public static Brush Shade(int color, double from, double to, byte alpha, ShadeFrom side = ShadeFrom.Bottom)
    {
        Color C(byte a) => Color.FromArgb(a, (byte)(color >> 16), (byte)(color >> 8), (byte)color);
        var (start, end) = side switch { ShadeFrom.Left => (new Point(1, 0), new Point(0, 0)), ShadeFrom.Top => (new Point(0, 1), new Point(0, 0)), _ => (new Point(0, 0), new Point(0, 1)) };
        var b = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        b.GradientStops.Add(new GradientStop(C(0), from));
        b.GradientStops.Add(new GradientStop(C(alpha), to));
        return Frozen(b);
    }

    public static Brush Frozen(Brush b) { b.Freeze(); return b; }

    private static readonly Brush Low = Solid(0xFF, 0x5A, 0x5A);

    /// <summary>Заряд пристроїв рядком справа наліво від x; size — розмір цифр.</summary>
    /// <returns>Лівий край намальованого.</returns>
    public static double DrawBatteries(DrawingContext dc, double x, double y, double size)
    {
        double left = x;
        foreach (var b in Batteries.All.Reverse())
        {
            var brush = b.Percent <= 20 && !b.Charging ? Low : Dim;
            var text = Layout($"{b.Percent}%", size, brush, Font, 0, 1);
            bool pad = b.Kind == Gadget.Pad;
            var icon = Layout(b.Kind switch { Gadget.Mouse => "\uE962", _ => "\uE702" }, size * 1.25, brush, Glyphs, 0, 1);
            var bolt = b.Charging ? Layout("\uE945", size * 0.8, Fore, Glyphs, 0, 1) : null;
            if (bolt is not null) { x -= bolt.Width; dc.DrawText(bolt, new Point(x, y + (text.Height - bolt.Height) / 2)); x -= size * 0.2; }
            x -= text.Width;
            dc.DrawText(text, new Point(x, y));
            x -= icon.Width + size * 0.4;
            if (pad) Icon(dc, PadIcon, x + icon.Width / 2, y + (text.Height - icon.Width) / 2, icon.Width, brush);
            else dc.DrawText(icon, new Point(x, y + (text.Height - icon.Height) / 2));
            left = x;
            x -= size * 0.9;
        }
        return left;
    }

    /// <summary>Колір плитки має бути той самий після перезапуску, а string.GetHashCode щоразу інший.</summary>
    public static int StableHash(string text) { int h = 17; foreach (char c in text) h = unchecked(h * 31 + c); return h == int.MinValue ? 0 : h; }

    public static SolidColorBrush Solid(byte r, byte g, byte b) { var brush = new SolidColorBrush(Color.FromRgb(r, g, b)); brush.Freeze(); return brush; }
}
