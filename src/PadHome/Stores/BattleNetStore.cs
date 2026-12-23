using System.IO;
using System.Text.Json;

namespace PadHome;

internal sealed class BattleNetStore : IStore
{
    public string Id => "battlenet";
    public string Name => "Battle.net";
    public string MenuName => Name;
    public bool NeedsCursor(string? path) => Stores.SameFile(path, "Battle.net.exe");
    public void Open() { if (Client is { } client) Stores.OpenMaximized(client, NeedsCursor); }

    /// <summary>Сторінка гри в клієнті. Щойно запущений клієнт перше прохання губить, тому повторюємо його, коли з'явиться головне вікно.</summary>
    private async void ShowPage(string client, string product)
    {
        IntPtr Main() => Native.AppWindows().FirstOrDefault(w => w.Title == Name && NeedsCursor(Native.ProcessPath(w.Process))).Handle;
        try
        {
            string page = $"--game={product} --productcode={product}";
            bool cold = Main() == IntPtr.Zero;
            PadHome.Games.Run(client, page);
            for (int i = 0; i < 480; i++)   // вхід в акаунт може тривати довго
            {
                await Task.Delay(250);
                var window = Main();
                if (window == IntPtr.Zero) continue;
                Native.Maximize(window);
                Native.BringToFront(window);
                if (!cold) return;
                await Task.Delay(5000);
                PadHome.Games.Run(client, page);
                return;
            }
        }
        catch (System.ComponentModel.Win32Exception ex) { Log.Write($"Сторінка Battle.net: {ex.Message}"); }
    }

    // Ідентифікатор продукту, код для --exec="launch …" і назва. Коди Blizzard не описує, вони відомі зі спільноти.
    private static readonly Dictionary<string, (string? Code, string Name)> Blizzard = new(StringComparer.OrdinalIgnoreCase)
    {
        ["wow"] = ("WoW", "World of Warcraft"), ["wow_classic"] = ("WoWC", "World of Warcraft Classic"), ["wow_classic_era"] = (null, "World of Warcraft Classic Era"),
        ["wowf"] = ("WoWF", "World of Warcraft Forever"), ["diablo3"] = ("D3", "Diablo III"), ["fenris"] = ("Fen", "Diablo IV"), ["osi"] = ("OSI", "Diablo II: Resurrected"),
        ["anbs"] = ("ANBS", "Diablo Immortal"), ["s1"] = ("S1", "StarCraft"), ["s2"] = ("S2", "StarCraft II"), ["w3"] = ("W3", "Warcraft III: Reforged"),
        ["w1r"] = ("W1R", "Warcraft: Remastered"), ["w2r"] = ("W2R", "Warcraft II: Remastered"), ["hs_beta"] = ("WTCG", "Hearthstone"), ["heroes"] = ("Hero", "Heroes of the Storm"),
        ["prometheus"] = ("Pro", "Overwatch"), ["gryphon"] = ("GRY", "Warcraft Rumble"), ["rtro"] = ("RTRO", "Blizzard Arcade Collection"), ["auks"] = ("AUKS", "Call of Duty"),
        ["odin"] = ("ODIN", "Call of Duty: Modern Warfare"), ["zeus"] = ("ZEUS", "Call of Duty: Black Ops Cold War"), ["fore"] = ("FORE", "Call of Duty: Vanguard"),
        ["viper"] = ("VIPR", "Call of Duty: Black Ops 4"), ["lazarus"] = ("LAZR", "Call of Duty: Modern Warfare 2 Campaign Remastered"), ["wlby"] = ("WLBY", "Crash Bandicoot 4")
    };
    private static readonly HashSet<string> Service = new(StringComparer.OrdinalIgnoreCase) { "agent", "bna", "bdko", "bts" };

    private static readonly string Agent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Battle.net", "Agent");

    private static List<BattleNetProduct> Products()
    {
        var file = Path.Combine(Agent, "product.db");
        return File.Exists(file) ? BattleNetDb.Parse(File.ReadAllBytes(file)) : [];
    }

    private static string? Find(List<BattleNetProduct> products) =>
        products.FirstOrDefault(p => p.Code.Equals("bna", StringComparison.OrdinalIgnoreCase)) is { } bna
        && Path.GetFullPath(Path.Combine(bna.Path, "Battle.net.exe")) is var exe && File.Exists(exe) ? exe : null;

    /// <summary>Файл клієнта Battle.net, якщо його встановлено.</summary>
    public string? Client
    {
        get
        {
            try { return Find(Products()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    public List<Game> Games()
    {
        var products = Products();
        var client = Find(products);
        var result = new List<Game>();
        foreach (var p in products.Where(p => p.Ready && !Service.Contains(p.Code) && Directory.Exists(p.Path)))
        {
            var known = Blizzard.GetValueOrDefault(p.Uid);
            if (known.Name is null) known = Blizzard.GetValueOrDefault(p.Code);
            var exe = GameExe(Agent, p);
            Action? launch = known.Code is { } code && client is not null ? () => PadHome.Games.Run(client, $"--exec=\"launch {code}\"")
                : exe is not null && (client is null || Configured(p)) ? () => PadHome.Games.Run(exe, "")
                : client is not null ? () => PadHome.Games.Run(client, $"--game={p.Uid} --productcode={p.Uid}") : null;   // лише сторінка гри, «Грати» натискає користувач
            if (launch is null) continue;
            result.Add(new Game($"{Id}:{p.Uid}", known.Name ?? Path.GetFileName(p.Path.TrimEnd('/', '\\')), Name, launch)
            {
                Icon = exe is null ? null : Apps.FileIcon(exe), 
                Page = client is null ? null : () => ShowPage(client, p.Uid),
                Client = known.Code is not null && client is not null ? new ClientWindow(Path.GetFullPath(p.Path), exe, NeedsCursor, "Battle.net", launch) : null
            });
        }
        return result;
    }

    /// <summary>WoW можна запускати напряму, лише коли в ньому вже грали: регіон для першого запуску передає Battle.net, а сама гра питає й пропонує хибний.</summary>
    private static bool Configured(BattleNetProduct product) =>
        product.Code.StartsWith("wow", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(product.Path, product.Subfolder, "WTF", "Config.wtf"));

    /// <summary>Файл гри за описом продукту, який агент Battle.net тримає у своєму кеші.</summary>
    private static string? GameExe(string agent, BattleNetProduct product)
    {
        var cache = Path.Combine(agent, "data", "cache");
        if (!Directory.Exists(cache)) return null;
        foreach (var file in new DirectoryInfo(cache).EnumerateFiles("*", SearchOption.AllDirectories).Where(f => f.Length < 200_000))
        {
            var text = File.ReadAllText(file.FullName);
            if (!text.StartsWith('{') || !text.Contains($"\"product\":\"{product.Code}\"", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                using var json = JsonDocument.Parse(text);
                var name = json.RootElement.GetProperty("platform").GetProperty("win").GetProperty("config").GetProperty("binaries").GetProperty("game").GetProperty("relative_path").GetString();
                var exe = Path.GetFullPath(Path.Combine(product.Path, product.Subfolder, name ?? ""));
                if (File.Exists(exe)) return exe;
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { }   // інша версія опису
        }
        return null;
    }

}
