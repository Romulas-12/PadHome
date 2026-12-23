using System.IO;
using System.Net.Http;

namespace PadHome;

/// <summary>
/// Картинки для ігор. Своя картинка користувача має перевагу, далі те, що дав магазин, далі завантажене із сервера видавця.
/// Самих картинок PadHome не містить, лише посилання.
/// </summary>
internal static class Artwork
{
    /// <param name="CoverFocus">Яку частину широкої картинки по горизонталі лишити на вертикальній обкладинці, від 0 до 1.</param>
    private sealed record Source(string Hero, string Logo, string Cover, double CoverFocus);

    private const string Host = "blz-contentstack-images.akamaized.net", Blizzard = $"https://{Host}/v3/assets/blt286175c11a6b3f4c/";
    private const int MaxBytes = 15_000_000;
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadHome", "art");
    private static readonly Dictionary<string, Source> Known = new()
    {
        ["battlenet:wowf"] = new(
            "blt34f60af1cec75147/6ae3b9a168c747075f4f55a0/WoW_Forever_DeepDive_Concept4_Launcher_Carousel_1600x500.png",
            "bltd862dba06ddf271b/6aa43c2e6cec0d651fb14513/WoW_Forever_Logo.png?width=800",
            "blt11ce1435fc1a7b3d/6ad12611afba58b9cd41cb8e/WoW_Forever_Announce_Key_Art_-_Alliance.png", 0.72)
    };
    private static readonly HashSet<string> Tried = [];   // невдале завантаження повторюємо лише після перезапуску

    /// <summary>Параметр запуску; крім нього, завантаження вимикають у налаштуваннях.</summary>
    public static bool Allowed { get; set; } = true;

    /// <summary>Теки з картинками гри: своя, потім завантажена.</summary>
    public static string Own(string game) => Path.Combine(Root, game.Replace(':', '-'));
    public static string Downloaded(string game) => Path.Combine(Root, "downloaded", game.Replace(':', '-'));
    public static double CoverFocus(string game) => Known.GetValueOrDefault(game)?.CoverFocus ?? 0.5;

    /// <summary>Завантажує те, чого ще нема; true, якщо з'явилося щось нове.</summary>
    public static bool Fetch(IEnumerable<string> games)
    {
        if (!Allowed) return false;
        List<(string File, string Address)> missing;
        lock (Tried) missing = [.. games.Where(Known.ContainsKey).SelectMany(g => new[] { ("hero", Known[g].Hero), ("logo", Known[g].Logo), ("cover", Known[g].Cover) }
            .Select(p => (File: Path.Combine(Downloaded(g), p.Item1 + ".png"), Address: Blizzard + p.Item2)))
            .Where(p => !File.Exists(p.File) && Tried.Add(p.File))];
        if (missing.Count == 0) return false;
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = MaxBytes };
        bool any = false;
        foreach (var (file, address) in missing)
        {
            try
            {
                using var response = client.GetAsync(address).GetAwaiter().GetResult();
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.Ordinal) != true) throw new HttpRequestException("це не картинка");
                var bytes = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file + ".tmp", bytes);   // недозавантажений файл не має здаватися готовим
                File.Move(file + ".tmp", file, true);
                any = true;
                Log.Write($"Картинку завантажено: {Path.GetRelativePath(Root, file)}, {bytes.Length / 1024} КБ");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
            {
                Log.Write($"Картинку не завантажено, {Path.GetRelativePath(Root, file)}: {ex.Message}");
            }
        }
        return any;
    }
}
