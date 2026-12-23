using System.IO;
using Microsoft.Win32;
using static PadHome.Lang;

namespace PadHome;

internal sealed class SteamStore : IStore
{
    public string Id => "steam";
    public string Name => "Steam";
    public string MenuName => T("Магазин Steam", "Steam store");
    public bool NeedsCursor(string? path) => false;   // Big Picture керується геймпадом

    private static string? Root => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
        ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;

    /// <summary>Файл Steam, якщо його встановлено.</summary>
    public string? Client => Root is { } root && Path.GetFullPath(Path.Combine(root, "steam.exe")) is var exe && File.Exists(exe) ? exe : null;

    public List<Game> Games()
    {
        var root = Root;
        if (root is null || !File.Exists(Path.Combine(root, "steamapps", "libraryfolders.vdf"))) return [];

        var folders = Vdf.Parse(File.ReadAllText(Path.Combine(root, "steamapps", "libraryfolders.vdf")))["libraryfolders"].Children
            .Select(f => f.Value["path"].Value).OfType<string>().Append(root)
            .Select(p => Path.GetFullPath(Path.Combine(p, "steamapps"))).Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists);
        var stats = Stats(root);
        var result = new List<Game>();
        foreach (var file in folders.SelectMany(f => Directory.EnumerateFiles(f, "appmanifest_*.acf")))
        {
            if (SteamApp.Parse(File.ReadAllText(file)) is not { Ready: true } app) continue;
            var cache = Path.Combine(root, "appcache", "librarycache", app.Id);
            long last = Math.Max(app.LastPlayed, stats[app.Id, "LastPlayed"].Number);
            var cover = PadHome.Games.Art(cache, 450, "library_600x900.jpg", "library_capsule.jpg");
            result.Add(new Game($"{Id}:{app.Id}", app.Name, Name, () => PadHome.Games.Open($"steam://rungameid/{app.Id}"))
            {
                LastPlayed = last > 0 ? DateTimeOffset.FromUnixTimeSeconds(last).LocalDateTime : null,
                Total = TimeSpan.FromMinutes(stats[app.Id, "Playtime"].Number),
                Cover = cover, Hero = PadHome.Games.Art(cache, 1920, "library_hero.jpg", "library_header.jpg", "header.jpg"), Logo = PadHome.Games.Art(cache, 640, "logo.png"),
                Page = () => Show($"steam://store/{app.Id}")
            });
        }
        return result;
    }

    /// <summary>Час гри з акаунта Steam, яким користується цей користувач Windows. Не ясно, чий він, тоді без нього.</summary>
    private static Vdf Stats(string root)
    {
        var users = Path.Combine(root, "userdata");
        if (!Directory.Exists(users)) return new Vdf();
        string? account = null;
        if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess", "ActiveUser", 0) is int active and not 0) account = ((uint)active).ToString();
        else if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "AutoLoginUser", null) is string { Length: > 0 } login)
        {
            var file = Path.Combine(root, "config", "loginusers.vdf");
            if (File.Exists(file))
                account = Vdf.Parse(File.ReadAllText(file))["users"].Children.Where(u => string.Equals(u.Value["AccountName"].Value, login, StringComparison.OrdinalIgnoreCase))
                    .Select(u => ulong.TryParse(u.Key, out ulong id) ? ((uint)id).ToString() : null).FirstOrDefault();
        }
        if (account is null)
        {
            var all = Directory.GetDirectories(users);
            if (all.Length == 1) account = Path.GetFileName(all[0]);
        }
        if (account is null) return new Vdf();
        var config = Path.Combine(users, account, "config", "localconfig.vdf");
        return File.Exists(config) ? Vdf.Parse(File.ReadAllText(config))["UserLocalConfigStore", "Software", "Valve", "Steam", "apps"] : new Vdf();
    }

    /// <summary>Магазин Steam у Big Picture: ним керує сам Steam.</summary>
    public void Open() => Show("steam://store");

    private static async void Show(string address)
    {
        try
        {
            PadHome.Games.Open("steam://open/bigpicture");
            // До появи Big Picture посилання на магазин відкрило б звичайне вікно Steam. Перший запуск і вхід можуть тривати довго.
            for (int i = 0; i < 480; i++)
            {
                await Task.Delay(250);
                if (!Native.AppWindows().Any(w => w.Title.Contains("Big Picture", StringComparison.OrdinalIgnoreCase))) continue;
                await Task.Delay(1500);
                PadHome.Games.Open(address);
                return;
            }
        }
        catch (System.ComponentModel.Win32Exception ex) { Log.Write($"Магазин Steam: {ex.Message}"); }
    }
}
