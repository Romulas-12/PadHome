using System.IO;
using System.Net.Http;
using Microsoft.Win32;
using static PadHome.Lang;

[assembly: PadHome.StoreModule(PadHome.StoreContract.Version, 1)]

namespace PadHome;

internal sealed class SteamStore : IQuietStore, ISearchStore, IAchievementStore
{
    public string Id => "steam";
    public string Name => "Steam";
    public string MenuName => T("Магазин Steam", "Steam store");
    public bool Owns(string? path) => Stores.SameFile(path, "steamwebhelper.exe") || Stores.SameFile(path, "steam.exe");
    // Бібліотека, Big Picture, сповіщення й вузький список друзів ні про що не питають.
    public bool Asks(IntPtr window, string title) => title != "Steam" && !IsBigPicture(title) && !title.StartsWith("notificationtoasts", StringComparison.Ordinal) && Native.WidthOnScreen(window) > 0.2;
    public bool AsksApart => true;
    private static bool IsBigPicture(string title) => title.Contains("Big Picture", StringComparison.OrdinalIgnoreCase);
    public bool NeedsCursor(string? path) => false;
    /// <summary>Big Picture керується геймпадом, а звичайні вікна Steam, як-от підтвердження встановлення, ні.</summary>
    public bool NeedsCursor(IntPtr window, string? path) => Owns(path) && !Native.FillsScreen(window);

    private static string? Root => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
        ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;

    /// <summary>Файл Steam, якщо його встановлено.</summary>
    public string? Client => Root is { } root && Path.GetFullPath(Path.Combine(root, "steam.exe")) is var exe && File.Exists(exe) ? exe : null;

    public List<Game> Games()
    {
        var root = Root;
        if (root is null || !File.Exists(Path.Combine(root, "steamapps", "libraryfolders.vdf"))) return [];

        var stats = Stats(root);
        string? account = Account(root);
        bool alone = Libraries.Alone;
        var result = new List<Game>();
        foreach (var file in Manifests(root))
        {
            if (SteamApp.Parse(File.ReadAllText(file)) is not { Ready: true } app) continue;
            var cache = Path.Combine(root, "appcache", "librarycache", app.Id);
            long mine = stats[app.Id, "LastPlayed"].Number;
            // Час у файлі гри спільний: його міг лишити й інший користувач.
            long last = alone ? Math.Max(app.LastPlayed, mine) : mine;
            var cover = PadHome.Games.Art(cache, 450, "library_600x900.jpg", "library_capsule.jpg");
            result.Add(new Game($"{Id}:{app.Id}", app.Name, Name, () => Play(app.Id))
            {
                LastPlayed = last > 0 ? DateTimeOffset.FromUnixTimeSeconds(last).LocalDateTime : null,
                Own = mine > 0 || app.Of(account),
                Total = TimeSpan.FromMinutes(stats[app.Id, "Playtime"].Number),
                Cover = cover, Hero = PadHome.Games.Art(cache, 1920, "library_hero.jpg", "library_header.jpg", "header.jpg"), Logo = PadHome.Games.Art(cache, 640, "logo.png"),
                Page = () => Show($"steam://store/{app.Id}"), Size = app.Size, Folder = app.Folder.Length > 0 ? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "common", app.Folder)) : "", Remove = () => Ask($"steam://uninstall/{app.Id}"), RemoveAsks = true
            });
        }
        return result;
    }

    private static IEnumerable<string> Manifests(string root) => Folders(root).SelectMany(f => Directory.EnumerateFiles(f, "appmanifest_*.acf"));
    private static IEnumerable<string> Folders(string root) => Vdf.Parse(File.ReadAllText(Path.Combine(root, "steamapps", "libraryfolders.vdf")))["libraryfolders"].Children
        .Select(f => f.Value["path"].Value).OfType<string>().Append(root)
        .Select(p => Path.GetFullPath(Path.Combine(p, "steamapps"))).Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists);

    // ---------- встановлення ----------

    public StoreState Watch()
    {
        var result = new StoreState([], []);
        if (Root is not { } root || !File.Exists(Path.Combine(root, "steamapps", "libraryfolders.vdf"))) return result;
        string? log = null;
        foreach (var file in Manifests(root))
        {
            if (SteamApp.Parse(File.ReadAllText(file)) is not { Leaving: false } app) continue;
            if (app.Ready) { result.Installed.Add($"{Id}:{app.Id}"); continue; }
            log ??= Tail(Path.Combine(root, "logs", "content_log.txt"), 400_000);
            // Точний перебіг каже сервер Steam; без входу або зв'язку лишається оцінка за журналом.
            var state = Quiet ? _remote.Progress(Accounts.Profile(this), app.Id, System.Windows.Application.Current.Dispatcher) : null;
            result.Installing.Add(new(Available(new OwnedGame(app.Id, app.Name)) with { Page = () => Show("steam://open/downloads") }, state ?? State(app, File.GetLastWriteTime(file), log)));
        }
        return result;
    }

    private static InstallState State(SteamApp app, DateTime written, string log)
    {
        if (SteamDownloads.Read(log, app.Id, DateTime.Now) is not { } read) return new(InstallPhase.Queued, app.Downloaded, app.ToDownload);
        var state = read.State;
        // Числа з файлу гри точні, але Steam записує їх лише час від часу; далі рахуємо від них.
        if (app.Downloaded > 0 && app.ToDownload > 0 && written > read.Started)
            state = state with { Total = app.ToDownload, Done = app.Downloaded + (long)(state.Speed * (DateTime.Now - written).TotalSeconds) };
        return state;
    }

    // ---------- пошук у магазині ----------

    public bool CanSearch => Accounts.Of(this).SignedIn && Accounts.IsOn(this, Options.First(o => o.Key == "search"));

    public async Task<List<Game>> Search(string query, CancellationToken stop)
    {
        // Ціни залежать від країни; беремо ту, що вказана у Windows.
        string country = Windows.System.UserProfile.GlobalizationPreferences.HomeGeographicRegion is { Length: 2 } home ? home : "US";
        foreach (var term in GameSearch.Readings(query))
        {
            var found = SteamFound.Parse(await Http.GetStringAsync($"{Api}/IStoreQueryService/SearchSuggestions/v1/?input_json={Uri.EscapeDataString(SteamFound.Request(term, T("ukrainian", "english"), country))}", stop));
            // На незрозуміле слово Steam відповідає будь-чим; латиницю він розуміє краще за нас, зокрема скорочення.
            if (term != query || GameSearch.Readings(query).Length > 1) found = [.. found.Where(f => GameSearch.Matches(f.Name, term))];
            if (found.Count == 0) continue;
            var mine = Accounts.Of(this).Games.Select(g => g.Id).ToHashSet();   // разом зі схованими
            return [.. found.Where(f => !mine.Contains(f.Id)).Select(Found)];
        }
        return [];
    }

    private Game Found(SteamFound f)
    {
        var price = new Price(f.Price, f.Was, f.Discount, f.Free, f.Soon);
        void Page() => Show($"steam://store/{f.Id}");
        return new($"{Id}:{f.Id}", f.Name, Name, price.Ready ? () => Ask($"steam://install/{f.Id}") : Page)
        {
            Installed = false, Price = price, Page = Page, FindCover = () => null,
            CoverAddresses = [.. f.Cover.Length > 0 ? new[] { f.Cover } : [], $"{SteamFound.Images}steam/apps/{f.Id}/library_600x900.jpg", $"{SteamFound.Images}steam/apps/{f.Id}/header.jpg"]
        };
    }

    // ---------- досягнення ----------

    /// <summary>Відкритий перелік досягнень гри, збережений на диску.</summary>
    public sealed class Listed { public DateTime At { get; set; } public string Body { get; set; } = ""; }

    public async Task<List<Achievement>?> Achievements(string game)
    {
        if (Root is not { } root || Account(root) is not { } account) return null;
        var file = Path.Combine(root, "appcache", "stats", $"UserGameStats_{account}_{game}.bin");
        // Без файлу не знаємо, що отримано: краще нічого, ніж хибний нуль.
        if (!File.Exists(file) || SteamAchievements.Got(await File.ReadAllBytesAsync(file)) is not { } got) return null;
        string language = T("ukrainian", "english");
        var kept = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadHome", "achievements", $"steam-{game}-{language}.json");
        var known = SafeFile.Read<Listed>(kept, Log.Write);
        if (Artwork.Allowed && (known is null || DateTime.Now - known.At > TimeSpan.FromDays(7)))
        {
            try
            {
                var body = await Http.GetStringAsync($"{Api}/IPlayerService/GetGameAchievements/v1/?appid={game}&language={language}");
                if (SteamAchievements.Parse(body, game, got) is not null) SafeFile.Write(kept, known = new Listed { At = DateTime.Now, Body = body });
            }
            catch (Exception ex) when (known is not null && ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException) { Log.Write($"Steam, досягнення {game}: {ex.GetType().Name}"); }
        }
        return known is null ? null : SteamAchievements.Parse(known.Body, game, got);
    }

    // ---------- без вікон Steam ----------

    private readonly SteamRemote _remote;
    public SteamStore() => _remote = new(async browser =>
    {
        await browser.Go($"{Community}/my/");
        return await SignedIn(browser) ? await Session(browser) : null;
    }, () => { if (Client is { } client) PadHome.Games.Run(client, "-silent"); });

    private static string App(Game game) => game.Id[(game.Id.IndexOf(':') + 1)..];
    public bool Quiet => Accounts.Of(this) is { SignedIn: true, Expired: false };

    public async Task<Offer?> Offer(Game game) =>
        await _remote.Apps(Accounts.Profile(this)) is { } apps && SteamClient.Room(apps, App(game)) is { } room ? new(room.Needed, room.Free, Place()) : null;
    public Task<bool> Install(Game game) => _remote.Do(Accounts.Profile(this), "InstallClientApp", App(game));
    public Task<bool> Uninstall(Game game) => _remote.Do(Accounts.Profile(this), "UninstallClientApp", App(game));

    /// <summary>Коли тек бібліотеки кілька, Steam бере головну, а яка вона, звідси не видно.</summary>
    private static string Place()
    {
        var drives = Root is { } root ? Folders(root).Select(f => Path.GetPathRoot(f)!.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : [];
        return drives.Count == 1 ? $"{T("Диск", "Drive")} {drives[0]}" : T("Головний диск Steam", "Steam's main drive");
    }

    private static string Tail(string file, int bytes)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > bytes) stream.Seek(-bytes, SeekOrigin.End);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>Запуск гри. Якщо Steam ще не працює, він стартує в треї: інакше його вікно відкрилося б поверх гри.</summary>
    private void Play(string id)
    {
        string address = $"steam://rungameid/{id}";
        if (Client is { } client) PadHome.Games.Run(client, $"-silent \"{address}\""); else PadHome.Games.Open(address);
    }

    /// <summary>
    /// Питання окремим вікном. Якщо в Steam відкрито Big Picture або бібліотеку, воно з'явилося б усередині них,
    /// тому спершу ховаємо їх у трей; сам Steam працює далі.
    /// </summary>
    private async void Ask(string address)
    {
        if (Client is not { } client) return;
        try
        {
            List<(IntPtr Handle, string Title)> Main() => [.. Native.AppWindows().Where(w => Owns(Native.ProcessPath(w.Process)) && (w.Title == "Steam" || IsBigPicture(w.Title))).Select(w => (w.Handle, w.Title))];
            if (Main().Any(w => IsBigPicture(w.Title)))
            {
                PadHome.Games.Run(client, "-silent \"steam://close/bigpicture\"");
                // Замість Big Picture Steam відкриває звичайне вікно.
                for (int i = 0; i < 40 && !Main().Any(w => w.Title == "Steam"); i++) await Task.Delay(100);
            }
            foreach (var (handle, title) in Main()) if (title == "Steam") Native.Close(handle);
            for (int i = 0; i < 20 && Main().Count > 0; i++) await Task.Delay(100);
            PadHome.Games.Run(client, $"-silent \"{address}\"");
        }
        catch (System.ComponentModel.Win32Exception ex) { Log.Write($"Steam: {ex.Message}"); }
    }

    // ---------- акаунт ----------

    private const string Community = "https://steamcommunity.com", Api = "https://api.steampowered.com";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public string SignInPage => $"{Community}/login/home/?goto=";
    public IReadOnlyList<StoreOption> Options =>
    [
        new("family", T("Ігри сімейного доступу", "Family games"), T("Ігри, якими ділиться ваша сім'я Steam", "Games your Steam family shares"), true),
        new("free", T("Безкоштовні ігри", "Free games"), T("Ті, які ви додали до акаунта", "The ones added to your account"), true),
        new("search", T("Шукати в магазині", "Search the store"), T("Набране в пошуку надсилається до Steam", "What you type is sent to Steam"), true)
    ];

    private static async Task<(string User, string Token)?> Session(Browser browser) => SteamAccount.Token(await browser.Cookie(Community, "steamLoginSecure"));

    public async Task<bool> SignedIn(Browser browser) =>
        browser.Address is { Host: "steamcommunity.com" } page && !page.AbsolutePath.StartsWith("/login", StringComparison.OrdinalIgnoreCase) && await Session(browser) is not null;

    public async Task<List<OwnedGame>?> Fetch(Browser browser)
    {
        _remote.Forget();
        await browser.Go($"{Community}/my/");   // заразом Steam оновлює токен
        if (!await SignedIn(browser) || await Session(browser) is not { } session) return null;
        string who = $"access_token={Uri.EscapeDataString(session.Token)}&steamid={session.User}";
        Task<string> Ask(string method, string more, int version = 1) => Http.GetStringAsync($"{Api}/{method}/v{version}/?{who}&{more}");

        const string list = "include_appinfo=true&skip_unvetted_apps=false&language=";
        string language = T("ukrainian", "english");
        if (SteamAccount.Owned(await Ask("IPlayerService/GetOwnedGames", list + language)) is not { } games) return null;
        void Add(IEnumerable<OwnedGame>? more) { var known = games.Select(g => g.Id).ToHashSet(); games.AddRange((more ?? []).Where(g => known.Add(g.Id))); }
        Add(SteamAccount.Owned(await Ask("IPlayerService/GetOwnedGames", list + language + "&include_played_free_games=true&include_free_sub=true"), "free"));
        try { Add(SteamAccount.Free(await Ask("IFamilyGroupsService/GetSharedLibraryApps", $"family_groupid=0&include_own=true&include_free=true&include_non_games=false&language={language}"), session.User)); }
        catch (HttpRequestException ex) { Log.Write($"Steam, безкоштовні ігри: {ex.StatusCode}"); }
        // Без сім'ї чи під час збою лишаються власні ігри.
        try { if (SteamAccount.FamilyGroup(await Ask("IFamilyGroupsService/GetFamilyGroupForUser", "")) is { } family) Add(SteamAccount.Family(await Ask("IFamilyGroupsService/GetSharedLibraryApps", $"family_groupid={family}&include_own=false&language={language}"))); }
        catch (HttpRequestException ex) { Log.Write($"Steam, сімейні ігри: {ex.StatusCode}"); }
        if (games.SelectMany(g => g.Owner.Split(',', StringSplitOptions.RemoveEmptyEntries)).Distinct().Take(20).ToList() is { Count: > 0 } owners)
        {
            string people = "{}";
            try { people = await Ask("ISteamUserOAuth/GetUserSummaries", $"steamids={string.Join(',', owners)}", 2); }
            catch (HttpRequestException ex) { Log.Write($"Steam, хто ділиться іграми: {ex.StatusCode}"); }
            games = SteamAccount.WithOwners(games, people);
        }
        if (Lang.English) return games;
        try { return OwnedGame.WithAliases(games, [.. SteamAccount.Owned(await Ask("IPlayerService/GetOwnedGames", list + "english&include_played_free_games=true&include_free_sub=true")) ?? []]); }
        catch (HttpRequestException ex) { Log.Write($"Steam, англійські назви: {ex.StatusCode}"); return games; }
    }

    public Game Available(OwnedGame game) => new($"{Id}:{game.Id}", game.Name, Name, () => Ask($"steam://install/{game.Id}"))
    {
        Installed = false, Shared = game.Kind == "family" ? new(game.Owner, game.Face.Length > 0 ? new Game($"{Id}:face{Path.GetFileNameWithoutExtension(game.Face)}", game.Owner, Name, () => { }) { FindCover = () => null, CoverAddresses = [game.Face] } : null) : null, Alias = game.Alias, LastPlayed = game.LastPlayed, Total = TimeSpan.FromMinutes(game.Minutes), Page = () => Show($"steam://store/{game.Id}"),
        FindCover = () => Root is { } root && Path.Combine(root, "appcache", "librarycache", game.Id) is var cache && Directory.Exists(cache)
            ? new[] { "library_600x900.jpg", "library_capsule.jpg" }.SelectMany(n => Directory.EnumerateFiles(cache, n, SearchOption.AllDirectories)).FirstOrDefault() : null,
        CoverAddresses = [$"https://shared.steamstatic.com/store_item_assets/steam/apps/{game.Id}/library_600x900.jpg", $"https://shared.steamstatic.com/store_item_assets/steam/apps/{game.Id}/header.jpg"]
    };

    /// <summary>Акаунт Steam, яким користується цей користувач Windows; null, якщо не ясно, чий він.</summary>
    private static string? Account(string root)
    {
        var users = Path.Combine(root, "userdata");
        if (!Directory.Exists(users)) return null;
        string? account = null;
        if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess", "ActiveUser", 0) is int active and not 0) account = ((uint)active).ToString();
        else if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "AutoLoginUser", null) is string { Length: > 0 } login)
        {
            var file = Path.Combine(root, "config", "loginusers.vdf");
            if (File.Exists(file))
                account = Vdf.Parse(File.ReadAllText(file))["users"].Children.Where(u => string.Equals(u.Value["AccountName"].Value, login, StringComparison.OrdinalIgnoreCase))
                    .Select(u => ulong.TryParse(u.Key, out ulong id) ? ((uint)id).ToString() : null).FirstOrDefault();
        }
        // Єдина тека акаунта може належати іншому користувачеві ПК.
        if (account is null && Libraries.Alone)
        {
            var all = Directory.GetDirectories(users);
            if (all.Length == 1) account = Path.GetFileName(all[0]);
        }
        return account;
    }

    /// <summary>Час гри з акаунта Steam.</summary>
    private static Vdf Stats(string root)
    {
        if (Account(root) is not { } account) return new Vdf();
        var config = Path.Combine(root, "userdata", account, "config", "localconfig.vdf");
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
