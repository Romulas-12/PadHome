using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Малює іконку PadHome й записує всі її розміри: dotnet run --project tools/IconMaker
// Дах, будинок позаду й геймпад спереду.
var root = args.FirstOrDefault() ?? Directory.GetCurrentDirectory();
var assets = Path.Combine(root, "packaging", "Assets");
Directory.CreateDirectory(assets);

SaveIcon(Path.Combine(root, "src", "PadHome", "PadHome.ico"), 16, 20, 24, 32, 40, 48, 64, 128, 256);
SavePng(Path.Combine(assets, "Square44x44Logo.png"), 256, 256, 256);
// Без варіантів unplated Windows підкладає під значок квадрат кольору акценту, і він видно в кутах.
foreach (int size in new[] { 16, 20, 24, 32, 40, 48, 64, 256 })
    foreach (var kind in new[] { "", "_altform-unplated", "_altform-lightunplated" })
        SavePng(Path.Combine(assets, $"Square44x44Logo.targetsize-{size}{kind}.png"), size, size, size);
SavePng(Path.Combine(assets, "StoreLogo.png"), 200, 200, 200);
SavePng(Path.Combine(assets, "Square150x150Logo.png"), 600, 600, 320);
SavePng(Path.Combine(assets, "Wide310x150Logo.png"), 1240, 600, 320);

static void Draw(DrawingContext dc, double size)
{
    bool small = size <= 40;   // деталі більші, інакше зливаються
    dc.PushTransform(new ScaleTransform(size / 256, size / 256));
    var back = new LinearGradientBrush(Color.FromRgb(0x0E, 0xA5, 0xC6), Color.FromRgb(0x0B, 0x3B, 0x8C), new Point(0, 0), new Point(1, 1));
    dc.DrawRoundedRectangle(back, null, new Rect(0, 0, 256, 256), 58, 58);

    var roof = new StreamGeometry();
    using (var c = roof.Open())
    {
        c.BeginFigure(new Point(36, 118), false, false);
        c.PolyLineTo([new Point(128, 44), new Point(220, 118)], true, true);
    }
    var place = new MatrixTransform(0.88, 0, 0, 0.88, 25, 38);
    var pad = Geometry.Combine(Geometry.Parse("M 84,128 L 172,128 C 198,128 208,144 214,170 L 220,196 C 225,220 200,230 186,212 L 174,196 L 82,196 L 70,212 C 56,230 31,220 36,196 L 42,170 C 48,144 58,128 84,128 Z"),
        Geometry.Empty, GeometryCombineMode.Union, place);

    // Проміжки між фігурами вирізаємо зі стін, щоб на градієнті не було ореола.
    double gap = small ? 30 : 22;
    var underRoof = new StreamGeometry();
    using (var c = underRoof.Open())
    {
        c.BeginFigure(new Point(128, 44), true, true);
        c.PolyLineTo([new Point(236, 131), new Point(236, 260), new Point(20, 260), new Point(20, 131)], true, true);
    }
    Geometry walls = Geometry.Combine(new RectangleGeometry(new Rect(62, 40, 132, 172)), underRoof, GeometryCombineMode.Intersect, null);
    walls = Geometry.Combine(walls, roof.GetWidenedPathGeometry(Round(24 + gap)), GeometryCombineMode.Exclude, null);
    walls = Geometry.Combine(walls, Geometry.Combine(pad, pad.GetWidenedPathGeometry(Round(gap)), GeometryCombineMode.Union, null), GeometryCombineMode.Exclude, null);

    dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0xBF, 0xE3, 0xF5)), null, walls);
    dc.DrawGeometry(null, Round(24), roof);
    dc.DrawGeometry(Brushes.White, null, pad);

    var ink = new SolidColorBrush(Color.FromRgb(0x0B, 0x4F, 0x9E));
    dc.PushTransform(place);
    if (small)
    {
        Cross(dc, ink, new Point(84, 164), 46, 18);
        dc.DrawEllipse(ink, null, new Point(172, 164), 18, 18);
    }
    else
    {
        Cross(dc, ink, new Point(84, 162), 42, 15);
        dc.DrawEllipse(ink, null, new Point(158, 173), 10, 10);
        dc.DrawEllipse(ink, null, new Point(185, 152), 10, 10);
    }
    dc.Pop();
    dc.Pop();
}

static Pen Round(double width) => new(Brushes.White, width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

static void Cross(DrawingContext dc, Brush brush, Point at, double length, double width)
{
    dc.DrawRoundedRectangle(brush, null, new Rect(at.X - length / 2, at.Y - width / 2, length, width), 4, 4);
    dc.DrawRoundedRectangle(brush, null, new Rect(at.X - width / 2, at.Y - length / 2, width, length), 4, 4);
}

static byte[] Bmp(int size)
{
    var pixels = new byte[size * size * 4];
    new FormatConvertedBitmap(Render(size, size, size), PixelFormats.Bgra32, null, 0).CopyPixels(pixels, size * 4, 0);
    using var stream = new MemoryStream();
    using var w = new BinaryWriter(stream);
    int mask = (size + 31) / 32 * 4 * size;
    w.Write(40); w.Write(size); w.Write(size * 2); w.Write((ushort)1); w.Write((ushort)32); w.Write(0); w.Write(pixels.Length + mask); w.Write(0L); w.Write(0L);
    for (int y = size - 1; y >= 0; y--) w.Write(pixels, y * size * 4, size * 4);
    w.Write(new byte[mask]);
    return stream.ToArray();
}

static RenderTargetBitmap Render(int width, int height, double icon)
{
    var visual = new DrawingVisual();
    using (var dc = visual.RenderOpen())
    {
        dc.PushTransform(new TranslateTransform((width - icon) / 2, (height - icon) / 2));
        Draw(dc, icon);
        dc.Pop();
    }
    var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
    bitmap.Render(visual);
    return bitmap;
}

static byte[] Png(int width, int height, double icon)
{
    var encoder = new PngBitmapEncoder();
    encoder.Frames.Add(BitmapFrame.Create(Render(width, height, icon)));
    using var stream = new MemoryStream();
    encoder.Save(stream);
    return stream.ToArray();
}

static void SavePng(string path, int width, int height, double icon) => File.WriteAllBytes(path, Png(width, height, icon));

static void SaveIcon(string path, params int[] sizes)
{
    // Лише 256 у PNG: менші розміри в цьому форматі старі програми показують як шум.
    var images = sizes.Select(s => s == 256 ? Png(s, s, s) : Bmp(s)).ToArray();
    using var w = new BinaryWriter(File.Create(path));
    w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
    int offset = 6 + 16 * sizes.Length;
    for (int i = 0; i < sizes.Length; i++)
    {
        w.Write((byte)(sizes[i] % 256)); w.Write((byte)(sizes[i] % 256)); w.Write((byte)0); w.Write((byte)0);
        w.Write((ushort)1); w.Write((ushort)32); w.Write(images[i].Length); w.Write(offset);
        offset += images[i].Length;
    }
    foreach (var image in images) w.Write(image);
}
