using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Windows.Media;

namespace PadHome;

/// <summary>Обкладинки невстановлених ігор. Їх можуть бути сотні, тому читаємо лише ті, що на екрані, і тримаємо в пам'яті обмежену кількість.</summary>
internal static class Covers
{
    private const int Keep = 120, MaxBytes = 6_000_000;
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly SemaphoreSlim Lanes = new(4);
    private static readonly ConcurrentDictionary<string, (ImageSource? Image, long Used)> Ready = new();
    private static readonly ConcurrentDictionary<string, bool> Asked = new();

    /// <summary>Не з потоку інтерфейсу.</summary>
    public static event Action? Changed;

    public static string Folder(string store) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadHome", "covers", store);

    /// <returns>null, доки обкладинка завантажується або якщо її нема.</returns>
    public static ImageSource? Get(Game game)
    {
        if (game.Cover is not null || game.FindCover is null) return game.Cover;
        if (Ready.TryGetValue(game.Id, out var known)) { Ready[game.Id] = (known.Image, Environment.TickCount64); return known.Image; }
        if (Asked.TryAdd(game.Id, true)) _ = Task.Run(() => Load(game));
        return null;
    }

    private static async Task Load(Game game)
    {
        await Lanes.WaitAsync();
        try
        {
            var file = game.FindCover!() ?? await Download(game);
            Ready[game.Id] = (file is null ? null : Games.Decode(file, 320), Environment.TickCount64);
            if (Ready.Count > Keep) foreach (var old in Ready.OrderBy(r => r.Value.Used).Take(Ready.Count - Keep * 3 / 4)) { Ready.TryRemove(old.Key, out _); Asked.TryRemove(old.Key, out _); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException) { Ready[game.Id] = (null, Environment.TickCount64); }
        finally { Lanes.Release(); }
        Changed?.Invoke();
    }

    private static async Task<string?> Download(Game game)
    {
        if (!Artwork.Allowed) return null;
        var parts = game.Id.Split(':', 2);
        var file = Path.Combine(Folder(parts[0]), string.Concat(parts[1].Where(char.IsLetterOrDigit)) + ".jpg");
        if (File.Exists(file)) return file;
        foreach (var address in game.CoverAddresses)
        {
            string hash = new Uri(address).Fragment.TrimStart('#');
            if (hash == "" && !address.StartsWith("https://", StringComparison.Ordinal)) continue;
            using var response = await Client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength is null or > MaxBytes || response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.Ordinal) != true) continue;
            var bytes = await response.Content.ReadAsByteArrayAsync();
            if (hash != "" && !hash.Equals(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), StringComparison.OrdinalIgnoreCase)) { Log.Write($"Обкладинка {game.Id}: контрольна сума не збігається"); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllBytesAsync(file, bytes);
            return file;
        }
        return null;
    }
}
