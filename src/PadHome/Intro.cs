using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static PadHome.Lang;
using static PadHome.Paint;

namespace PadHome;

/// <summary>Малює заставку запуску. Значок складається лише з іскор: та, що сіла, додає до малюнка тільки свою крапку.</summary>
internal sealed class Intro
{
    private const int Shades = 24;
    private const double Box = 300;   // сторона значка на екрані 1600×900

    public IntroClock Clock { get; } = new();

    private int _side;                 // сторона значка в пікселях
    private int[] _logo = [], _now = [], _owner = [];
    private bool[] _sits = [];
    private List<Spark> _sparks = [];
    private WriteableBitmap _built = null!;
    private BitmapSource[,] _dots = new BitmapSource[0, 0];
    private readonly Brush _glow = Frozen(new RadialGradientBrush(Color.FromArgb(0x80, 0x2F, 0xA8, 0xFF), Color.FromArgb(0, 0x2F, 0xA8, 0xFF)));

    private readonly Stopwatch _shown = new();
    private int _frames;

    public string Report => $"{_shown.Elapsed.TotalSeconds:F1} с, {_frames / Math.Max(_shown.Elapsed.TotalSeconds, 0.001):F0} кадрів/с{(Clock.Cut is null ? "" : ", пропущено")}";

    public void Draw(DrawingContext dc, double w, double h, double k)
    {
        int side = Math.Max((int)Math.Round(Box * k * Scale), 32);
        if (side != _side) Build(side);
        _shown.Start();
        _frames++;
        double time = Clock.Time, after = Clock.After;
        // На цілих пікселях, інакше значок нечіткий.
        double left = Math.Round((w * Scale - side) / 2) / Scale, top = Math.Round((h / 2 - 180 * k) * Scale) / Scale, unit = side / 256.0 / Scale;
        dc.PushOpacity(Clock.Opacity);

        double whole = IntroClock.Part(time, 1.6, 0.5) * (1 - IntroClock.Part(after, 0, 0.25));
        if (whole > 0)
        {
            dc.PushOpacity(whole * (0.6 - 0.35 * Math.Cos(Math.Max(time - after - IntroClock.Least, 0) * 2.4)));
            dc.DrawEllipse(_glow, null, new Point(w / 2, h / 2 - 16 * k), 215 * k, 215 * k);
            dc.Pop();
        }

        Settle(time, after);
        dc.DrawImage(_built, new Rect(left, top, side / Scale, side / Scale));
        foreach (var s in _sparks)
        {
            if (s.Fly(time, after) is not { } fly) continue;
            int shade = (int)Math.Round(fly.Opacity * Shades);
            if (shade == 0) continue;
            double angle = s.Angle + (1 - fly.Near) * (0.35 + time * 0.12), r = (0.55 + 0.45 * fly.Near) * Spark.Radius * unit;
            double farX = w / 2 + Math.Cos(angle) * s.Far * 1.2 * k, farY = h / 2 - 20 * k + Math.Sin(angle) * s.Far * 0.72 * k;
            double x = farX + (left + s.X * unit - farX) * fly.Near, y = farY + (top + s.Y * unit - farY) * fly.Near;
            dc.DrawImage(_dots[s.Ink, shade - 1], new Rect(x - r, y - r, 2 * r, 2 * r));
        }

        if (Clock.Message > 0)
        {
            dc.PushOpacity(Clock.Message);
            Write(dc, T("Готую бібліотеку", "Getting your library ready"), w / 2, h / 2 + 190 * k, 26 * k, Fore, Font, center: true);
            dc.Pop();
        }
        dc.Pop();
    }

    /// <summary>Додає до малюнка крапки, що сіли після попереднього кадру, і прибирає ті, що відірвалися.</summary>
    private void Settle(double time, double after)
    {
        bool changed = false;
        for (int i = 0; i < _sparks.Count; i++)
        {
            bool sits = _sparks[i].Sits(time, after);
            if (sits == _sits[i]) continue;
            _sits[i] = sits;
            changed = true;
            // Крапки трохи перекриваються; разом із собою кожна забирає лише те, до чого вона найближча.
            foreach (int p in Around(_sparks[i])) if (sits) _now[p] = _logo[p]; else if (_owner[p] == i) _now[p] = 0;
        }
        if (changed) _built.WritePixels(new Int32Rect(0, 0, _side, _side), _now, _side * 4, 0);
    }

    /// <summary>Пікселі під крапкою.</summary>
    private IEnumerable<int> Around(Spark s)
    {
        double unit = _side / 256.0, cx = s.X * unit, cy = s.Y * unit, r = Spark.Radius * unit;
        for (int y = Math.Max((int)(cy - r), 0); y <= Math.Min((int)(cy + r), _side - 1); y++)
            for (int x = Math.Max((int)(cx - r), 0); x <= Math.Min((int)(cx + r), _side - 1); x++)
                if (Away(x, y, cx, cy) <= r * r) yield return y * _side + x;
    }

    private static double Away(int x, int y, double cx, double cy) => (x + 0.5 - cx) * (x + 0.5 - cx) + (y + 0.5 - cy) * (y + 0.5 - cy);

    private void Build(int side)
    {
        _side = side;
        int dark = Themes.Current.Background[2];
        // На світлому тлі білого значка не видно.
        bool light = (dark >> 16 & 255) + (dark >> 8 & 255) + (dark & 255) > 384;
        int[] inks = light ? [0x0B4F9E, 0x8CC4E6, 0xFFFFFF] : [0xFFFFFF, 0xBFE3F5, 0x0B4F9E];

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(side / 256.0, side / 256.0));
            DrawLogo(dc, [.. inks.Select(c => (Brush)Solid((byte)(c >> 16), (byte)(c >> 8), (byte)c))]);
        }
        var picture = new RenderTargetBitmap(side, side, 96, 96, PixelFormats.Pbgra32);
        picture.Render(visual);
        _logo = new int[side * side];
        picture.CopyPixels(_logo, side * 4, 0);

        // Крайові крапки центром можуть бути й поза малюнком: беремо найщільніший піксель під ними.
        _sparks = Spark.Lay((x, y) =>
        {
            int best = 0;
            foreach (int p in Around(new Spark(x, y, 0, 0, 0, 0, 0))) if ((uint)_logo[p] >> 24 > (uint)best >> 24) best = _logo[p];
            return best == 0 ? null : Enumerable.Range(0, 3).MinBy(i => Differ(best, inks[i]));
        });
        _owner = new int[side * side];
        var near = new double[side * side];
        Array.Fill(near, double.MaxValue);
        for (int i = 0; i < _sparks.Count; i++)
            foreach (int p in Around(_sparks[i]))
                if (Away(p % side, p / side, _sparks[i].X * side / 256, _sparks[i].Y * side / 256) is var d && d < near[p]) (near[p], _owner[p]) = (d, i);

        _now = new int[side * side];
        _sits = new bool[_sparks.Count];
        _built = new WriteableBitmap(side, side, 96, 96, PixelFormats.Pbgra32, null);
        // Готові крапки кожного кольору й прозорості: малювати їх картинками значно дешевше, ніж фігурами.
        _dots = new BitmapSource[inks.Length, Shades];
        for (int i = 0; i < inks.Length; i++) for (int s = 0; s < Shades; s++) _dots[i, s] = Dot(inks[i], (s + 1.0) / Shades, Spark.Radius * side / 256);
    }

    private static int Differ(int a, int b) => Math.Abs((a >> 16 & 255) - (b >> 16 & 255)) + Math.Abs((a >> 8 & 255) - (b >> 8 & 255)) + Math.Abs((a & 255) - (b & 255));

    private static BitmapSource Dot(int color, double opacity, double radius)
    {
        int side = Math.Max((int)Math.Ceiling(radius * 2), 3);
        var pixels = new int[side * side];
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                double a = Math.Clamp(side / 2.0 - Math.Sqrt(Away(x, y, side / 2.0, side / 2.0)) + 0.5, 0, 1) * opacity;
                pixels[y * side + x] = (int)(255 * a) << 24 | (int)((color >> 16 & 255) * a) << 16 | (int)((color >> 8 & 255) * a) << 8 | (int)((color & 255) * a);
            }
        var dot = BitmapSource.Create(side, side, 96, 96, PixelFormats.Pbgra32, null, pixels, side * 4);
        dot.Freeze();
        return dot;
    }

    /// <summary>Той самий малюнок, що й на іконці (tools/IconMaker), без її тла.</summary>
    private static void DrawLogo(DrawingContext dc, Brush[] inks)
    {
        static Pen Round(Brush brush, double width) => new(brush, width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        const double gap = 22;
        var roof = Geometry.Parse("M 36,118 L 128,44 L 220,118");
        var place = new MatrixTransform(0.88, 0, 0, 0.88, 25, 38);
        var pad = Geometry.Combine(Geometry.Parse("M 84,128 L 172,128 C 198,128 208,144 214,170 L 220,196 C 225,220 200,230 186,212 L 174,196 L 82,196 L 70,212 C 56,230 31,220 36,196 L 42,170 C 48,144 58,128 84,128 Z"), Geometry.Empty, GeometryCombineMode.Union, place);
        Geometry walls = Geometry.Combine(new RectangleGeometry(new Rect(62, 40, 132, 172)), Geometry.Parse("M 128,44 L 236,131 L 236,260 L 20,260 L 20,131 Z"), GeometryCombineMode.Intersect, null);
        walls = Geometry.Combine(walls, roof.GetWidenedPathGeometry(Round(White, 24 + gap)), GeometryCombineMode.Exclude, null);
        walls = Geometry.Combine(walls, Geometry.Combine(pad, pad.GetWidenedPathGeometry(Round(White, gap)), GeometryCombineMode.Union, null), GeometryCombineMode.Exclude, null);
        dc.DrawGeometry(inks[1], null, walls);
        dc.DrawGeometry(null, Round(inks[0], 24), roof);
        dc.DrawGeometry(inks[0], null, pad);
        dc.PushTransform(place);
        dc.DrawRoundedRectangle(inks[2], null, new Rect(63, 154.5, 42, 15), 4, 4);
        dc.DrawRoundedRectangle(inks[2], null, new Rect(76.5, 141, 15, 42), 4, 4);
        dc.DrawEllipse(inks[2], null, new Point(158, 173), 10, 10);
        dc.DrawEllipse(inks[2], null, new Point(185, 152), 10, 10);
        dc.Pop();
    }
}
