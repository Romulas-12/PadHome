using System.IO;
using System.Text.Json;

[assembly: PadHome.StoreModule(PadHome.StoreContract.Version, 2)]

namespace PadHome;

internal sealed class BattleNetStore : IAccountStore
{
    public string Id => "battlenet";
    public string Name => "Battle.net";
    public string MenuName => Name;
    public bool NeedsCursor(string? path) => Owns(path);
    public bool Owns(string? path) => Stores.SameFile(path, "Battle.net.exe") || Stores.SameFile(path, Uninstaller);
    public bool Asks(IntPtr window, string title) => true;
    public bool AsksApart => false;
    private const string Uninstaller = "Blizzard Uninstaller.exe";
    public void Open() { if (Client is { } client) Stores.OpenMaximized(client, NeedsCursor); }

    // ---------- акаунт ----------

    private const string Account = "https://account.battle.net";

    // Вертикальні обкладинки: лише посилання, картинок PadHome не містить. Named: назва на картинці вже є.
    // Частину картинок сервер віддає тільки через http, тому після # стоїть їхня SHA-256: підмінений дорогою файл не приймемо.
    private const string Shop = "https://bnetproduct-a.akamaihd.net//", OpenShop = "http://bnetproduct-a.akamaihd.net//",
        Site = "https://blz-contentstack-images.akamaized.net/v3/assets/blt9c12f249ac15c7ec/", Steam = "https://shared.steamstatic.com/store_item_assets/steam/apps/";
    private static readonly Dictionary<string, (string Address, bool Named)> Art = new()
    {
        ["WoW"] = (OpenShop + "fab/a25ed0ddd3225929bc3ad5139ebc7483-prod-card-tall.jpg#adaef9410e7da04d17aedfcf7e84f780a4cf319ef493b3637eb9c270cd1b33be", false),
        ["S2"] = (OpenShop + "fd8/18fb5862b6d5aea418ad4102ed48aa63-prod-card-tall.jpg#966ac8fc63a382b2fcd77d69a90d9673c7cc620bd0d12a0ef2a65a6d5c3a102f", false),
        ["S1"] = (OpenShop + "f95/6d9453be1750dbf035f0ee574cff2c25-prod-card-tall.jpg#db8456ce54f72d1fdada5b1e5dbf1920d623ac528f912dcdae94c6ca58b94974", false),
        ["WTCG"] = (OpenShop + "f89/c074270c5024a5bb627d46cddf024dad-prod-card-tall.jpg#1436d1d9a240a955e24d853cebd94beb587cb2c945836b572b53885e050bed0f", false),
        ["Hero"] = (OpenShop + "f8c/0f2efeb8d64127edb647a95c236c92ba-prod-card-tall.jpg#e725fcea1ae87b6c0f9d511031db8717fe2c1ddb333dd51a3494b84e8fa5d36a", false),
        ["W3"] = (Shop + "5f/3d885e4077747a04a646186a17607769-WC3R_2020_Orc_Art_Shop_Product_Page_Assets_prod-card-vert_TS03.jpg", false),
        ["ODIN"] = (Shop + "5e/294eb830c6db1959b3db3b4cbbcfe7fc-_Kronos-Bnet_Game-Card_Product_Vert-700x850.jpg", false),
        ["LAZR"] = (Shop + "f/7e875975619de0671dc538c8d85ba550-Lazarus-Bnet_Placeholder-Card_Product_Vert-700x850-For_2020406-Corrected.jpg", false),
        ["FORE"] = (Shop + "6a/238445d222b2b650eec86a37e4c2ba67-CODVG_Reveal_Ultimate_Keyart_Textless-Bnet-Shop_Card_Product_Vert-700x850_02a.jpg", false),
        ["Fen"] = (Steam + "2344520/94a971a57dbfc1a8d9ddcb3ec39cfd93e2418d23/library_capsule_2x.jpg", true),
        ["OSI"] = (Steam + "2536520/e36657ec80e83a1265b0cb3073e3cb6246443314/library_capsule_2x.jpg", true),
        ["Pro"] = (Steam + "2357570/be120b0cdc7ac98003c0848f443d3abef76337bd/library_capsule_2x.jpg", true),
        // Широкі картинки із сайтів ігор; потрібну частину вирізає сам сервер.
        ["D3"] = (Site + "blte3178c04d93773f1/67ce27f440e6651e27e17582/og_image.webp?crop=420,630,x330,y0&format=jpg", false),
        ["ANBS"] = (Site + "blt99d398f5d19bd01b/6b10ad2d183c784b9374e47f/DI_RIF_OG-Image@2x_enUS.jpg?crop=690,1254,x0,y0&format=jpg", false)
    };
    private static string[] CoverOf(string? code) => code is not null && Art.TryGetValue(code, out var art) ? [art.Address] : [];
    private static bool Named(string? code) => code is not null && Art.TryGetValue(code, out var art) && art.Named;

    public string SignInPage => $"{Account}/oauth2/authorization/account-settings";
    public IReadOnlyList<StoreOption> Options => [];

    public async Task<bool> SignedIn(Browser browser) => browser.Address is { Host: "account.battle.net" } && BattleNetAccount.SignedIn(await browser.Ask("/api/"));

    public async Task<List<OwnedGame>?> Fetch(Browser browser)
    {
        await browser.Go(SignInPage);   // якщо вхід ще діє, сайт поновлює його й повертає сюди
        // Сайт переходить кілька сторінок поспіль, і перша з них ще не означає, що входу нема.
        for (int i = 0; !await SignedIn(browser); i++) { if (i == 16) return null; await Task.Delay(500); }
        // Старі ігри з ключами (/api/classic-games) не беремо: відповідь містить самі ключі, а встановити їх через Battle.net не можна.
        var games = BattleNetAccount.Games(await browser.Ask("/api/games-and-subs")) ?? throw new IOException("неочікувана відповідь");
        return [.. games.Select(g => new OwnedGame(g.Code, Blizzard.Values.FirstOrDefault(b => b.Code == g.Code).Name ?? g.Name))];
    }

    public Game Available(OwnedGame game)
    {
        // Той самий ідентифікатор, що й у встановленої: тоді гра не з'явиться двічі.
        string product = Blizzard.FirstOrDefault(b => b.Value.Code == game.Id).Key ?? game.Id.ToLowerInvariant();
        void Install() { if (Client is { } client) ShowPage(client, product); }
        return new Game($"{Id}:{product}", game.Name, Name, Install)
        {
            Installed = false, CoverHasName = Named(game.Id), Page = Install, FindCover = () => null, CoverAddresses = CoverOf(game.Id)
        };
    }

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

    public StoreState Watch()
    {
        var products = Products().Where(p => !Service.Contains(p.Code) && p.Path.Length > 0 && Directory.Exists(p.Path)).ToList();
        return new([.. products.Where(p => !p.Ready).Select(p => new Installation(Available(new OwnedGame(Known(p).Code ?? p.Uid, Title(p))),
            new(p.Part >= 1 ? InstallPhase.Finishing : InstallPhase.Downloading, p.ToDownload > 0 ? p.ToDownload - p.Remaining : (long)(p.Part * 1000), p.ToDownload > 0 ? p.ToDownload : p.Part > 0 ? 1000 : 0)))],
            [.. products.Where(p => p.Ready).Select(p => $"{Id}:{p.Uid}")]);
    }

    private static (string? Code, string Name) Known(BattleNetProduct p) => Blizzard.TryGetValue(p.Uid, out var known) ? known : Blizzard.GetValueOrDefault(p.Code);
    private static string Title(BattleNetProduct p) => Known(p).Name ?? Path.GetFileName(p.Path.TrimEnd('/', '\\'));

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
        var remover = Path.Combine(Agent, Uninstaller);
        var played = Played();
        // Перелік на диску, а не Accounts.Of: ігри читає фоновий потік. Після завершення входу він лишається.
        var account = SafeFile.Peek<Accounts.State>(Path.Combine(Accounts.Folder(this), "games.json"), Log.Write)?.Games.Select(g => g.Id).ToList() ?? [];
        var result = new List<Game>();
        foreach (var p in products.Where(p => p.Ready && !Service.Contains(p.Code) && Directory.Exists(p.Path)))
        {
            var known = Known(p);
            var exe = GameExe(Agent, p);
            Action? launch = known.Code is { } code && client is not null ? () => PadHome.Games.Run(client, $"--exec=\"launch {code}\"")
                : exe is not null && (client is null || Configured(p)) ? () => PadHome.Games.Run(exe, "")
                : client is not null ? () => PadHome.Games.Run(client, $"--game={p.Uid} --productcode={p.Uid}") : null;   // лише сторінка гри, «Грати» натискає користувач
            if (launch is null) continue;
            result.Add(new Game($"{Id}:{p.Uid}", Title(p), Name, launch)
            {
                Own = played.Contains(p.Uid) || BattleNetAccount.Has(account, p.Uid, known.Code),
                Icon = exe is null ? null : Apps.FileIcon(exe), Folder = Path.GetFullPath(Path.Combine(p.Path, p.Subfolder)).TrimEnd('\\'),
                CoverHasName = Named(known.Code), FindCover = () => null, CoverAddresses = CoverOf(known.Code),
                Page = client is null ? null : () => ShowPage(client, p.Uid),
                // Так само видаляють самі Windows і Battle.net. Чи завжди ця програма перепитує, не знаємо, тому RemoveAsks тут нема.
                Remove = File.Exists(remover) ? () => PadHome.Games.Run(remover, $"--lang=enUS --uid={p.Uid} --displayname=\"{Title(p)}\"") : null,
                Client = known.Code is not null && client is not null ? new ClientWindow(Path.GetFullPath(p.Path), exe, NeedsCursor, "Battle.net", launch) : null
            });
        }
        return result;
    }

    private static HashSet<string> Played()
    {
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Battle.net", "Battle.net.config");
        return File.Exists(file) ? BattleNetConfig.Played(File.ReadAllText(file)) : [];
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
