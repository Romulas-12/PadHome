using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace PadHome;

/// <summary>Текстовий формат налаштувань Steam: "ключ" "значення" або "ключ" { … }.</summary>
public sealed class Vdf
{
    private readonly Dictionary<string, Vdf> _children = new(StringComparer.OrdinalIgnoreCase);
    public string? Value { get; private init; }
    public IEnumerable<KeyValuePair<string, Vdf>> Children => _children;

    /// <summary>Шлях ключами; відсутній ключ дає порожній вузол.</summary>
    public Vdf this[params string[] path] => path.Aggregate(this, (node, key) => node._children.GetValueOrDefault(key) ?? new Vdf());
    public long Number => long.TryParse(Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) ? n : 0;

    public static Vdf Parse(string text) { int at = 0; return Block(text, ref at); }

    private static Vdf Block(string text, ref int at)
    {
        var node = new Vdf();
        while (Token(text, ref at) is { } key && key != "}")
        {
            var next = Token(text, ref at);
            if (next is null) break;
            node._children[key.TrimStart('"')] = next == "{" ? Block(text, ref at) : new Vdf { Value = next[1..] };
        }
        return node;
    }

    /// <summary>Дужка, або рядок із «"» попереду, щоб не сплутати з дужкою; ключам позначку знімаємо.</summary>
    private static string? Token(string text, ref int at)
    {
        while (at < text.Length)
        {
            char c = text[at++];
            if (c is '{' or '}') return c.ToString();
            if (c == '/' && at < text.Length && text[at] == '/') { while (at < text.Length && text[at] != '\n') at++; continue; }
            if (c != '"') continue;
            var s = new StringBuilder("\"");
            while (at < text.Length && text[at] != '"')
            {
                if (text[at] == '\\' && at + 1 < text.Length) { at++; s.Append(text[at] switch { 'n' => '\n', 't' => '\t', var e => e }); }
                else s.Append(text[at]);
                at++;
            }
            at++;
            return s.ToString();
        }
        return null;
    }
}

/// <param name="Size">Скільки займає на диску.</param>
/// <param name="Leaving">Steam саме видаляє гру.</param>
/// <param name="Folder">Назва теки в steamapps\common.</param>
/// <param name="Owner">Чия це копія гри: 64-бітовий номер акаунта. У сімейної гри це той, хто ділиться.</param>
public sealed record SteamApp(string Id, string Name, bool Ready, long LastPlayed, long Size = 0, long Downloaded = 0, long ToDownload = 0, bool Leaving = false, string Folder = "", string Owner = "")
{
    // Спільні компоненти Steam, а не гра.
    private const string Redistributables = "228980";

    /// <param name="account">Короткий номер акаунта, як у назві теки userdata.</param>
    public bool Of(string? account) => Owner.Length > 0 && uint.TryParse(account, out uint id) && Owner == (76561197960265728UL + id).ToString(CultureInfo.InvariantCulture);

    public static SteamApp? Parse(string manifest)
    {
        var app = Vdf.Parse(manifest)["AppState"];
        string id = app["appid"].Value ?? "", name = app["name"].Value ?? "";
        return id.Length == 0 || !id.All(char.IsAsciiDigit) || name.Length == 0 || id == Redistributables
            ? null : new SteamApp(id, GameText.CleanName(name), (app["StateFlags"].Number & 4) != 0, app["LastPlayed"].Number,
                app["SizeOnDisk"].Number, app["BytesDownloaded"].Number, app["BytesToDownload"].Number, (app["StateFlags"].Number & 2048) != 0, app["installdir"].Value ?? "", app["LastOwner"].Value ?? "");
    }
}

/// <summary>
/// Досягнення гри. Що й коли отримано, Steam тримає у файлі UserGameStats_акаунт_гра.bin (двійковий KeyValues); назви, іконки й рідкісність
/// віддає відкрито, без входу. Зв'язує їх internal_key: номер лічильника на 256 плюс номер біта в ньому.
/// </summary>
public static class SteamAchievements
{
    private const string Icons = "https://shared.steamstatic.com/community_assets/images/apps/";

    /// <returns>Ключ і час отримання; null, якщо файл не такий, як очікували.</returns>
    public static Dictionary<int, long>? Got(byte[] file)
    {
        var got = new Dictionary<int, long>();
        try
        {
            using var reader = new BinaryReader(new MemoryStream(file));
            Read(reader, [], (path, value) =>
            {
                // cache / номер лічильника / AchievementTimes / номер біта
                if (path.Count == 4 && path[2] == "AchievementTimes" && int.TryParse(path[1], out int stat) && int.TryParse(path[3], out int bit) && value > 0) got[stat * 256 + bit] = value;
            });
            return got;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { return null; }
    }

    private static void Read(BinaryReader reader, List<string> path, Action<IReadOnlyList<string>, long> found)
    {
        if (path.Count > 16) throw new InvalidDataException("надто глибоко");
        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            byte type = reader.ReadByte();
            if (type == 8) return;   // кінець розділу
            path.Add(Text(reader));
            switch (type)
            {
                case 0: Read(reader, path, found); break;
                case 1: Text(reader); break;
                case 2: found(path, reader.ReadInt32()); break;
                case 3 or 4 or 6: reader.ReadInt32(); break;
                case 7 or 10: reader.ReadInt64(); break;
                default: throw new InvalidDataException($"тип {type}");
            }
            path.RemoveAt(path.Count - 1);
        }
        if (path.Count > 0) throw new InvalidDataException("файл обірвано");
    }

    private static string Text(BinaryReader reader)
    {
        var bytes = new List<byte>();
        for (byte b; (b = reader.ReadByte()) != 0;) bytes.Add(b);
        return Encoding.UTF8.GetString([.. bytes]);
    }

    /// <returns>null, якщо відповідь не така, як очікували; порожньо, якщо досягнень у грі нема.</returns>
    public static List<Achievement>? Parse(string json, string app, Dictionary<int, long> got)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("response", out var response) || response.ValueKind != JsonValueKind.Object) return null;
            var result = new List<Achievement>();
            if (!response.TryGetProperty("achievements", out var list) || list.ValueKind != JsonValueKind.Array) return result;
            foreach (var a in list.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.Object))
            {
                string Str(string key) => a.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
                if (Str("localized_name") is not { Length: > 0 } name || (a.TryGetProperty("archived", out var archived) && archived.ValueKind == JsonValueKind.True)) continue;
                int key = a.TryGetProperty("internal_key", out var k) && k.TryGetInt32(out int n) ? n : -1;
                DateTime? at = got.TryGetValue(key, out long time) ? DateTimeOffset.FromUnixTimeSeconds(time).LocalDateTime : null;
                string icon = Str(at is null ? "icon_gray" : "icon");
                bool safe = icon.Length > 0 && icon.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_');
                result.Add(new(Str("internal_name"), name.Trim(), Str("localized_desc").Trim(), safe ? $"{Icons}{app}/{icon}" : "",
                    double.TryParse(Str("player_percent_unlocked"), CultureInfo.InvariantCulture, out double percent) ? percent : 0, a.TryGetProperty("hidden", out var hidden) && hidden.ValueKind == JsonValueKind.True, at));
            }
            return result;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }
}

/// <summary>Відповіді Steam. Перелік запитів узято з модуля Playnite (Josef Nemec, MIT).</summary>
public static class SteamAccount
{
    /// <summary>Кукі входу має вигляд «ідентифікатор||токен».</summary>
    public static (string User, string Token)? Token(string? cookie)
    {
        if (cookie is null) return null;
        var parts = Uri.UnescapeDataString(cookie).Split("||");
        return parts.Length == 2 && parts[0].Length is > 0 and < 21 && parts[0].All(char.IsAsciiDigit) && parts[1].Length > 0 ? (parts[0], parts[1]) : null;
    }

    /// <returns>null, якщо Steam відповів не списком: тоді попередній лишається в силі.</returns>
    public static List<OwnedGame>? Owned(string json, string kind = "") => Read(json, "games", "playtime_forever", "rtime_last_played", kind);

    /// <summary>Ігри сім'ї; ті, якими ділитися не можна, Steam позначає причиною.</summary>
    public static List<OwnedGame>? Family(string json) => Read(json, "apps", "rt_playtime", "rt_last_played", "family",
        app => Number(app, "exclude_reason") == 0 && Number(app, "app_type", 1) == 1);

    /// <summary>
    /// Безкоштовні ігри, які користувач сам додав до бібліотеки: у звичайному списку Steam є лише ті, у які вже грали.
    /// Приходять у тій самій відповіді, що й сімейні, з причиною 3: безкоштовною ділитися нема потреби.
    /// </summary>
    public static List<OwnedGame>? Free(string json, string user) => Read(json, "apps", "rt_playtime", "rt_last_played", "free",
        app => Number(app, "exclude_reason") == 3 && Number(app, "app_type", 1) == 1 && app.TryGetProperty("owner_steamids", out var owners) && owners.ValueKind == JsonValueKind.Array
            && owners.EnumerateArray().Any(o => o.ToString() == user));

    /// <summary>Замінює номери власників іменами й додає аватар першого з них.</summary>
    /// <param name="people">Відповідь GetUserSummaries; порожня, якщо Steam не відповів.</param>
    public static List<OwnedGame> WithOwners(List<OwnedGame> games, string people)
    {
        var known = new Dictionary<string, (string Name, string Face)>();
        try
        {
            using var document = JsonDocument.Parse(people);
            // Буває і в обгортці response, і без неї.
            var root = Response(document) ?? document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("players", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var one in list.EnumerateArray().Where(o => o.ValueKind == JsonValueKind.Object))
                {
                    string Part(string key) => one.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
                    if (Part("personaname").Trim() is { Length: > 0 } name) known[Part("steamid")] = (name, Part("avatarfull") is var face && face.StartsWith("https://avatars.", StringComparison.Ordinal) ? face : "");
                }
        }
        catch (JsonException) { }
        return [.. games.Select(g =>
        {
            if (g.Owner.Length == 0) return g;
            var owners = g.Owner.Split(',').Where(known.ContainsKey).Select(id => known[id]).ToList();
            return g with { Owner = string.Join(", ", owners.Select(o => o.Name)), Face = owners.FirstOrDefault().Face ?? "" };
        })];
    }

    /// <returns>null, якщо сім'ї нема.</returns>
    public static string? FamilyGroup(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return Response(document) is { } r && !(r.TryGetProperty("is_not_member_of_any_group", out var none) && none.ValueKind == JsonValueKind.True)
                && r.TryGetProperty("family_groupid", out var id) && id.ToString() is { Length: > 0 } text && text != "0" && text.All(char.IsAsciiDigit) ? text : null;
        }
        catch (JsonException) { return null; }
    }

    private static List<OwnedGame>? Read(string json, string list, string minutes, string last, string kind, Func<JsonElement, bool>? fits = null)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (Response(document) is not { } response || !response.TryGetProperty(list, out var items) || items.ValueKind != JsonValueKind.Array) return null;
            var result = new List<OwnedGame>();
            static string Owners(JsonElement g) => g.TryGetProperty("owner_steamids", out var ids) && ids.ValueKind == JsonValueKind.Array ? string.Join(',', ids.EnumerateArray().Select(i => i.ToString()).Where(i => i.Length > 0 && i.All(char.IsAsciiDigit))) : "";
            foreach (var g in items.EnumerateArray().Where(g => g.ValueKind == JsonValueKind.Object))
            {
                long id = Number(g, "appid"), played = Number(g, last);
                var name = g.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? GameText.CleanName(n.GetString()!) : "";
                if (id <= 0 || id is 228980 or 480 || name.Length == 0 || fits?.Invoke(g) == false) continue;   // 228980: спільні компоненти Steam, 480: його приклад для розробників
                result.Add(new(id.ToString(), name, played > 86400 ? DateTimeOffset.FromUnixTimeSeconds(played).LocalDateTime : null, (int)Math.Clamp(Number(g, minutes), 0, int.MaxValue), kind, Owner: kind == "family" ? Owners(g) : ""));
            }
            return result;
        }
        catch (JsonException) { return null; }
    }

    private static JsonElement? Response(JsonDocument d) =>
        d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("response", out var r) && r.ValueKind == JsonValueKind.Object ? r : null;
    private static long Number(JsonElement e, string key, long missing = 0) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) ? n : missing;
}

/// <summary>
/// Перебіг завантаження з журналу Steam (logs\content_log.txt). Швидкість Steam пише туди приблизно раз на хвилину,
/// тому між записами завантажене рахуємо за нею; це оцінка.
/// </summary>
public static class SteamDownloads
{
    /// <returns>Стан на вказаний час і коли завантаження почалося або продовжилося; null, якщо журнал про гру мовчить.</returns>
    public static (InstallState State, DateTime Started)? Read(string log, string app, DateTime now)
    {
        string mine = $"AppID {app} ";
        double done = 0, rate = 0;
        long total = 0;
        bool known = false, loading = false;
        var phase = InstallPhase.Queued;
        DateTime last = default, started = default;
        void Advance(DateTime to, double speed) { if (loading && to > last) done += speed * (to - last).TotalSeconds; last = to; }

        foreach (var line in log.AsSpan().EnumerateLines())
        {
            if (line.Length < 23 || line[0] != '[' || line[20] != ']'
                || !DateTime.TryParseExact(line[1..20], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) continue;
            var text = line[22..].Trim();
            if (Rate(text) is { } speed) { Advance(time, speed); rate = speed; continue; }
            if (!text.StartsWith(mine, StringComparison.Ordinal)) continue;
            text = text[mine.Length..];
            if (text.StartsWith("update started : download ", StringComparison.Ordinal))
            {
                var numbers = text["update started : download ".Length..];
                int slash = numbers.IndexOf('/'), end = numbers.IndexOf(',');
                if (slash < 1 || end < slash || !long.TryParse(numbers[..slash], out long from) || !long.TryParse(numbers[(slash + 1)..end], out long to)) continue;
                (done, total, last, started, rate, known) = (from, to, time, time, 0, true);
            }
            else if (text.StartsWith("state changed : ", StringComparison.Ordinal))
            {
                known = true;
                if (text.Contains(" Uninstalled", StringComparison.Ordinal))
                {
                    // Далі вже інше встановлення.
                    (done, total, rate, loading, known, phase) = (0, 0, 0, false, false, InstallPhase.Queued);
                    continue;
                }
                if (text.Contains("Update Running", StringComparison.Ordinal)) { if (phase == InstallPhase.Paused) phase = InstallPhase.Queued; continue; }
                Advance(time, rate);
                loading = false;
                phase = text.Contains("Paused", StringComparison.Ordinal) || text.Contains("Suspended", StringComparison.Ordinal) || total > 0 ? InstallPhase.Paused : InstallPhase.Queued;
            }
            else if (text.StartsWith("App update changed : ", StringComparison.Ordinal))
            {
                Advance(time, rate);
                loading = text.Contains("Downloading", StringComparison.Ordinal);
                if (loading) phase = InstallPhase.Downloading;
                else if (text.Contains("Committing", StringComparison.Ordinal)) phase = InstallPhase.Finishing;
            }
        }
        if (!known) return null;
        Advance(now, rate);
        return (new(phase, total > 0 ? (long)Math.Min(done, total) : 0, total, loading ? rate : 0), started);
    }

    /// <summary>Байтів за секунду.</summary>
    private static double? Rate(ReadOnlySpan<char> text)
    {
        const string current = "Current download rate: ", now = ", now ";
        if (text.StartsWith(current, StringComparison.Ordinal)) text = text[current.Length..];
        else if (text.Contains("(rate was", StringComparison.Ordinal) && text.IndexOf(now, StringComparison.Ordinal) is > 0 and var at) text = text[(at + now.Length)..];
        else return null;
        int end = text.IndexOfAnyExcept("0123456789.");
        return double.TryParse(end < 0 ? text : text[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out double megabits) ? megabits * 125_000 : null;
    }
}

/// <summary>Відповіді сервера Steam про Steam на цьому ПК.</summary>
public static class SteamClient
{
    /// <returns>Скільки входів має ПК із такою назвою; Client є лише тоді, коли вхід один.</returns>
    public static (int Count, string? Client) Here(string json, string machine)
    {
        var mine = List(json, "sessions").Where(s => Text(s, "machine_name").Equals(machine, StringComparison.OrdinalIgnoreCase) && Text(s, "client_instanceid").Length > 0).ToList();
        return (mine.Count, mine.Count == 1 ? Text(mine[0], "client_instanceid") : null);
    }

    /// <returns>Скільки місця треба й скільки вільно; null, якщо Steam про гру чи її розмір не знає.</returns>
    public static (long Needed, long Free)? Room(string json, string app)
    {
        long needed = List(json, "apps").Where(a => Text(a, "appid") == app).Select(a => Number(a, "bytes_required")).FirstOrDefault();
        return needed > 0 && Response(json) is { } r && Number(r, "bytes_available") is > 0 and var free ? (needed, free) : null;
    }

    /// <returns>null, якщо гра зараз не встановлюється.</returns>
    public static InstallState? State(string json, string app)
    {
        var game = List(json, "apps").FirstOrDefault(a => Text(a, "appid") == app);
        if (game.ValueKind != JsonValueKind.Object || !game.TryGetProperty("installed", out var here) || here.ValueKind != JsonValueKind.True) return null;
        long done = Number(game, "bytes_downloaded"), total = Number(game, "bytes_to_download"), place = game.TryGetProperty("queue_position", out _) ? Number(game, "queue_position") : -1;
        var phase = total > 0 && done >= total ? InstallPhase.Finishing : place == 0 ? InstallPhase.Downloading : place > 0 ? InstallPhase.Queued : InstallPhase.Paused;
        return new(phase, done, total, 0, Number(game, "estimated_seconds_remaining") is > 0 and < int.MaxValue and var left ? (int)left : null);
    }

    private static JsonElement? Response(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("response", out var r) && r.ValueKind == JsonValueKind.Object ? r.Clone() : null;
        }
        catch (JsonException) { return null; }
    }
    private static List<JsonElement> List(string json, string name) =>
        Response(json) is { } r && r.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? [.. list.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object)] : [];
    private static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.ToString() : "";
    /// <summary>Великі числа Steam пише рядками.</summary>
    private static long Number(JsonElement e, string name) => long.TryParse(Text(e, name), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long n) ? n : 0;
}

/// <summary>Знайдене в магазині Steam.</summary>
/// <param name="Cover">Адреса вертикальної обкладинки; порожньо, якщо нема.</param>
public sealed record SteamFound(string Id, string Name, bool Free, bool Soon, string Price, string Was, int Discount, string Cover)
{
    public const string Images = "https://shared.steamstatic.com/store_item_assets/";

    /// <param name="country">Дві літери: від країни залежать ціни.</param>
    public static string Request(string query, string language, string country) => JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["search_term"] = query, ["max_results"] = 24, ["use_spellcheck"] = true,
        ["context"] = new Dictionary<string, object> { ["language"] = language, ["country_code"] = country },
        ["filters"] = new Dictionary<string, object> { ["type_filters"] = new Dictionary<string, object> { ["include_games"] = true } },
        ["data_request"] = new Dictionary<string, object> { ["include_assets"] = true, ["include_release"] = true }
    });

    public static List<SteamFound> Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("response", out var r) || r.ValueKind != JsonValueKind.Object
                || !r.TryGetProperty("store_items", out var items) || items.ValueKind != JsonValueKind.Array) return [];
            return [.. items.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object).Select(One).OfType<SteamFound>()];
        }
        catch (JsonException) { return []; }
    }

    private static SteamFound? One(JsonElement item)
    {
        string id = Text(item, "appid"), name = GameText.CleanName(Text(item, "name"));
        if (id.Length == 0 || !id.All(char.IsAsciiDigit) || name.Length == 0 || Text(item, "type") != "0" || Text(item, "visible") == "False") return null;
        // 3 і 4: сторінки, які Steam позначає як лише для дорослих.
        if (Part(item, "content_descriptorids") is { ValueKind: JsonValueKind.Array } marks && marks.EnumerateArray().Any(m => m.ToString() is "3" or "4")) return null;
        var buy = Part(item, "best_purchase_option");
        var assets = Part(item, "assets");
        string file = Text(assets, "library_capsule"), format = Text(assets, "asset_url_format");
        bool soon = Text(Part(item, "release"), "is_coming_soon") == "True", free = Text(item, "is_free") == "True";
        return new(id, name, free, soon, Short(Text(buy, "formatted_final_price")), Short(Text(buy, "formatted_original_price")), int.TryParse(Text(buy, "discount_pct"), out int d) ? d : 0,
            file.Length > 0 && format.Contains("${FILENAME}", StringComparison.Ordinal) ? Images + format.Replace("${FILENAME}", file) : "");
    }

    /// <summary>«276,00₴» → «276 ₴».</summary>
    private static string Short(string price) => System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(price, @"[.,]00(?=\D*$)", ""), @"(?<=\d)(?=[₴€₽₸])", " ");
    private static JsonElement Part(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;
    private static string Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ToString() : "";
}
