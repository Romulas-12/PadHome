using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PadHome;

internal sealed record Game(string Id, string Name, string Store, Action Launch)
{
    /// <summary>Назва іншою мовою, за якою гру теж можна знайти.</summary>
    public string Alias { get; init; } = "";
    public DateTime? LastPlayed { get; set; }
    public TimeSpan Total { get; init; }
    public ImageSource? Cover { get; set; }   // вертикальна
    public double CoverFocus { get; set; } = 0.5;
    public bool CoverHasName { get; set; } = true;   // на обкладинці магазину назва вже є
    public ImageSource? Hero { get; set; }    // широка
    /// <summary>Та сама картина, але розмита: тло всіх екранів, крім головної.</summary>
    public ImageSource? Soft { get; set; }
    public bool Favorite { get; set; }
    /// <summary>Із файлів магазину видно, що користувач цього Windows у гру грав або вона його. Встановити її міг і хтось інший.</summary>
    public bool Own { get; init; }
    /// <summary>Гра вже є на ПК, але не в бібліотеці цього користувача: її досить додати.</summary>
    public bool Addable { get; set; }
    /// <summary>Ні: гра є на акаунті, а Launch відкриває її встановлення.</summary>
    public bool Installed { get; init; } = true;
    /// <summary>Звідки взяти обкладинку, коли вона знадобиться: файл на цьому ПК, далі адреси.</summary>
    public Func<string?>? FindCover { get; init; }
    /// <summary>Після # може стояти SHA-256 файлу; для адреси без https вона обов'язкова.</summary>
    public string[] CoverAddresses { get; init; } = [];
    public ImageSource? Logo { get; set; }
    public ImageSource? Icon { get; init; }    // коли обкладинки нема
    /// <summary>Відкриває сторінку гри в її магазині; null, якщо модуль цього не вміє.</summary>
    public Action? Page { get; init; }
    /// <summary>Просить магазин видалити гру; null, якщо модуль цього не вміє.</summary>
    public Action? Remove { get; init; }
    /// <summary>Магазин сам перепитує перед видаленням. Інакше питає PadHome.</summary>
    public bool RemoveAsks { get; init; }
    /// <summary>Не null, якщо гри нема на акаунті: її знайдено в магазині.</summary>
    public Price? Price { get; init; }
    /// <summary>Не null, якщо гра належить не користувачеві: нею ділиться хтось із сім'ї.</summary>
    public Lender? Shared { get; set; }
    /// <summary>Байтів на диску; нуль, якщо невідомо.</summary>
    public long Size { get; init; }
    /// <summary>Не null, поки магазин встановлює гру.</summary>
    public InstallState? State { get; set; }
    /// <summary>Чого саме чекаємо від магазину чи користувача; null, якщо нічого.</summary>
    public string? Waiting { get; set; }
    /// <summary>Де лежить гра: за текою впізнаємо, що вона працює. Порожньо, якщо модуль не знає.</summary>
    public string Folder { get; init; } = "";
    /// <summary>Не null, поки гра працює.</summary>
    public RunInfo? Running { get; set; }
    /// <summary>Вікно магазину, яке з'являється під час запуску й яке варто сховати.</summary>
    public ClientWindow? Client { get; init; }
}

/// <param name="Since">null, якщо Windows не каже.</param>
internal sealed record RunInfo(IntPtr Window, int Process, DateTime? Since);

/// <param name="Name">Порожньо, якщо магазин не сказав, чия гра.</param>
/// <param name="Face">Аватар завантажується так само, як обкладинки.</param>
internal sealed record Lender(string Name, Game? Face);

/// <param name="Now">Готовий напис; порожньо, якщо магазин ціни не назвав.</param>
/// <param name="Was">Ціна без знижки.</param>
/// <param name="Soon">Ще не вийшла.</param>
internal sealed record Price(string Now, string Was, int Discount, bool Free, bool Soon)
{
    public string Text => Soon ? T("Скоро вийде", "Coming soon") : Free ? T("Безкоштовно", "Free") : Now;
    /// <summary>Можна одразу встановити.</summary>
    public bool Ready => Free && !Soon;
    private static string T(string uk, string en) => Lang.T(uk, en);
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
        try { SafeFile.Write(PlayedFile, played); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"Час гри не збережено: {ex.Message}"); }
    }

    private static Dictionary<string, DateTime> Played() => SafeFile.Read<Dictionary<string, DateTime>>(PlayedFile, Log.Write) ?? [];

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
            var image = Decode(path, width);
            Images[path] = (written, image);
            return image;
        }
    }

    public static ImageSource? Decode(string path, int width)
    {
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
            return b;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or FileFormatException or UnauthorizedAccessException) { Log.Write($"Картинка {Path.GetFileName(path)}: {ex.Message}"); return null; }
    }

    public static void Open(string address) { using (Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })) { } }
    public static void Run(string exe, string arguments) { using (Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! })) { } }
}
