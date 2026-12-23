using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PadHome;

internal sealed record Game(string Id, string Name, string Store, Action Launch)
{
    public DateTime? LastPlayed { get; set; }
    public TimeSpan Total { get; init; }
    public ImageSource? Cover { get; set; }   // вертикальна
    public double CoverFocus { get; set; } = 0.5;
    public bool CoverHasName { get; set; } = true;   // на обкладинці магазину назва вже є
    public ImageSource? Hero { get; set; }    // широка
    /// <summary>Та сама картина, але розмита: тло всіх екранів, крім головної.</summary>
    public ImageSource? Soft { get; set; }
    public bool Favorite { get; set; }
    public ImageSource? Logo { get; set; }
    public ImageSource? Icon { get; init; }    // коли обкладинки нема
    /// <summary>Відкриває сторінку гри в її магазині; null, якщо модуль цього не вміє.</summary>
    public Action? Page { get; init; }
    /// <summary>Вікно магазину, яке з'являється під час запуску й яке варто сховати.</summary>
    public ClientWindow? Client { get; init; }
}

/// <summary>Ігри з усіх увімкнених магазинів, їхні картинки й час останнього запуску.</summary>
internal static class Games
{
    private static readonly string PlayedFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadHome", "played.json");
    private static readonly Dictionary<string, (DateTime Written, ImageSource? Image)> Images = [];

    /// <summary>Спершу ті, у які грали останніми, далі за назвою. Викликати з потоку STA.</summary>
    public static List<Game> Installed() { lock (Images) return Read(); }   // головний екран може читати двічі водночас

    private static List<Game> Read()
    {
        var games = new List<Game>();
        foreach (var store in Stores.Active)
        {
            try { games.AddRange(store.Games()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException) { Log.Write($"Бібліотека {store.Name}: {ex.Message}"); }
        }
        foreach (var g in games) Decorate(g);
        var played = Played();
        foreach (var g in games)
            if (played.TryGetValue(g.Id, out var own) && (g.LastPlayed is null || own > g.LastPlayed)) g.LastPlayed = own;
        return [.. games.OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static void Decorate(Game game)
    {
        string own = Artwork.Own(game.Id), downloaded = Artwork.Downloaded(game.Id);
        game.Hero = Art(own, 1920, "hero.png", "hero.jpg") ?? game.Hero ?? Art(downloaded, 1600, "hero.png");
        game.Logo = Art(own, 640, "logo.png") ?? game.Logo ?? Art(downloaded, 640, "logo.png");
        if (Art(own, 1200, "cover.png", "cover.jpg") is { } cover) game.Cover = cover;
        else if (game.Cover is null && Art(downloaded, 1920, "cover.png") is { } wide)
            (game.Cover, game.CoverFocus, game.CoverHasName) = (wide, Artwork.CoverFocus(game.Id), false);
        if (game.Hero is BitmapSource hero) game.Soft = Blurred(hero);
    }

    private static readonly Dictionary<BitmapSource, ImageSource> Soft = [];

    private static ImageSource Blurred(BitmapSource image)
    {
        if (Soft.TryGetValue(image, out var known)) return known;
        const int width = 320, height = 180;
        double k = Math.Max((double)width / image.PixelWidth, (double)height / image.PixelHeight), w = image.PixelWidth * k, h = image.PixelHeight * k;
        var visual = new DrawingVisual { Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 34, RenderingBias = System.Windows.Media.Effects.RenderingBias.Quality } };
        // Картинка виходить за край, щоб розмиття не лишило по краях темної облямівки.
        using (var dc = visual.RenderOpen()) dc.DrawImage(image, new System.Windows.Rect((width - w * 1.3) / 2, (height - h * 1.3) / 2, w * 1.3, h * 1.3));
        var result = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return Soft[image] = result;
    }

    public static void Start(Game game)
    {
        Log.Write($"Гра: {game.Id} {game.Name}");
        game.Launch();
        game.LastPlayed = DateTime.Now;
        var played = Played();
        played[game.Id] = DateTime.Now;
        try { Directory.CreateDirectory(Path.GetDirectoryName(PlayedFile)!); File.WriteAllText(PlayedFile, JsonSerializer.Serialize(played)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"Час гри не збережено: {ex.Message}"); }
    }

    private static Dictionary<string, DateTime> Played()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(PlayedFile)) ?? []; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    public static ImageSource? Art(string folder, int width, params string[] names)
    {
        if (!Directory.Exists(folder)) return null;
        foreach (var name in names)
            if (new DirectoryInfo(folder).EnumerateFiles(name, SearchOption.AllDirectories).MaxBy(f => f.LastWriteTimeUtc) is { } file
                && LoadImage(file.FullName, width) is { } image) return image;
        return null;
    }

    public static ImageSource? LoadImage(string path, int width)
    {
        lock (Images)
        {
            var written = File.GetLastWriteTimeUtc(path);
            if (Images.TryGetValue(path, out var known) && known.Written == written) return known.Image;
            ImageSource? image = null;
            try
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;   // користувач міг замінити файл
                b.DecodePixelWidth = width;
                b.UriSource = new Uri(path);
                b.EndInit();
                b.Freeze();
                image = b;
            }
            catch (Exception ex) when (ex is NotSupportedException or IOException or FileFormatException or UnauthorizedAccessException) { Log.Write($"Картинка {Path.GetFileName(path)}: {ex.Message}"); }
            Images[path] = (written, image);
            return image;
        }
    }

    public static void Open(string address) { using (Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })) { } }
    public static void Run(string exe, string arguments) { using (Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! })) { } }
}
