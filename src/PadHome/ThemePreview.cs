using System.Windows;
using System.Windows.Media;
using static PadHome.Paint;

namespace PadHome;

/// <summary>Мініатюра теми: спрощений екран «Ігри» в її кольорах і з її розташуванням.</summary>
internal static class ThemePreview
{
    private const double W = 320, H = 180;
    private static readonly Dictionary<string, (ThemeSpec Theme, Drawing Drawing)> Known = [];

    public static void Draw(DrawingContext dc, ThemeSpec theme, Rect box)
    {
        if (!Known.TryGetValue(theme.Id, out var known) || !ReferenceEquals(known.Theme, theme)) Known[theme.Id] = known = (theme, Make(theme));
        dc.PushTransform(new MatrixTransform(box.Width / W, 0, 0, box.Height / H, box.X, box.Y));
        dc.DrawDrawing(known.Drawing);
        dc.Pop();
    }

    private static Drawing Make(ThemeSpec t)
    {
        static Brush B(int c, byte alpha = 255) => Frozen(new SolidColorBrush(Color.FromArgb(alpha, (byte)(c >> 16), (byte)(c >> 8), (byte)c)));
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            var all = new Rect(0, 0, W, H);
            dc.PushClip(new RectangleGeometry(all));
            dc.DrawRectangle(Paint.Backdrop(W, H, t.Background, 0.6), null, all);
            for (int i = 0; i < t.Lights.Length; i++)
            {
                int c = t.Lights[i];
                var halo = Frozen(new RadialGradientBrush(Color.FromArgb(0x70, (byte)(c >> 16), (byte)(c >> 8), (byte)c), Color.FromArgb(0, (byte)(c >> 16), (byte)(c >> 8), (byte)c)));
                dc.DrawEllipse(halo, null, new Point(W * (0.45 + 0.27 * i), H * (0.3 + 0.2 * (i % 2))), 95, 95);
            }
            if (Themes.PictureOf(t) is { } image)
            {
                double s = Math.Max(W / image.Width, H / image.Height);
                dc.DrawImage(image, new Rect((W - image.Width * s) / 2, (H - image.Height * s) / 2, image.Width * s, image.Height * s));
                dc.PushOpacity(t.ImageShade);
                dc.DrawRectangle(Paint.Backdrop(W, H, t.Background, 0.6), null, all);
                dc.Pop();
            }
            double left = 20, r = 5 * t.Corners;
            if (t.SideMenu)
            {
                dc.DrawRectangle(B(t.Panel), null, new Rect(0, 0, 20, H));
                for (int i = 0; i < 4; i++) dc.DrawEllipse(B(i == 0 ? t.Text : t.Dim), null, new Point(10, 28 + i * 18), 4, 4);
                left = 34;
            }
            else
            {
                dc.DrawRoundedRectangle(B(t.Text), null, new Rect(left, 11, 26, 6), 3, 3);
                dc.DrawRoundedRectangle(B(t.Dim), null, new Rect(left + 34, 11, 22, 6), 3, 3);
            }
            dc.DrawRoundedRectangle(B(t.Text), null, new Rect(W - 42, 11, 24, 7), 3, 3);
            double y = 28;
            foreach (var kind in t.Sections)
            {
                if (kind == "info")
                {
                    dc.DrawRoundedRectangle(B(t.Text), null, new Rect(left, y + 6, 92, 10), 4, 4);
                    dc.DrawRoundedRectangle(B(t.Dim), null, new Rect(left, y + 22, 60, 5), 2.5, 2.5);
                    dc.DrawRoundedRectangle(B(t.Button), null, new Rect(left, y + 34, 38, 13), Math.Min(6.5, r * 1.5), Math.Min(6.5, r * 1.5));
                    dc.DrawEllipse(B(t.Focus), null, new Point(left + 52, y + 40.5), 6.5, 6.5);
                    y += 58;
                    continue;
                }
                bool library = kind == "library";
                double w = library ? (W - left - 14) / t.Columns - 5 : 24, h = library ? w * 4 / 3 : 24, x = left;
                for (int i = 0; i < (library ? t.Columns : 5); i++, x += w + 5)
                {
                    var tile = new Rect(x, y, w, h);
                    dc.DrawRoundedRectangle(B(t.Tiles[i % t.Tiles.Length]), null, tile, r, r);
                    if (library && i == 0) { tile.Inflate(2, 2); dc.DrawRoundedRectangle(null, new Pen(B(t.Outline), 1.6), tile, r + 1, r + 1); }
                }
                y += h + 8;
            }
            dc.Pop();
        }
        group.Freeze();
        return group;
    }
}
