using System.Text.Json;

namespace PadHome;

/// <summary>Гра з акаунта магазину, встановлена чи ні.</summary>
/// <param name="Kind">Порожньо: куплена. Інакше ключ налаштування, яке таку гру показує: «family», «free».</param>
public sealed record OwnedGame(string Id, string Name, DateTime? LastPlayed = null, int Minutes = 0, string Kind = "", string Alias = "")
{
    /// <summary>Додає назви іншою мовою: шукають і «Відьмак», і «Witcher».</summary>
    public static List<OwnedGame> WithAliases(List<OwnedGame> games, IEnumerable<OwnedGame>? other)
    {
        var names = (other ?? []).DistinctBy(g => g.Id).ToDictionary(g => g.Id, g => g.Name);
        return [.. games.Select(g => names.TryGetValue(g.Id, out var name) && name != g.Name ? g with { Alias = name } : g)];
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
            foreach (var g in items.EnumerateArray().Where(g => g.ValueKind == JsonValueKind.Object))
            {
                long id = Number(g, "appid"), played = Number(g, last);
                var name = g.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? GameText.CleanName(n.GetString()!) : "";
                if (id <= 0 || id is 228980 or 480 || name.Length == 0 || fits?.Invoke(g) == false) continue;   // 228980: спільні компоненти Steam, 480: його приклад для розробників
                result.Add(new(id.ToString(), name, played > 86400 ? DateTimeOffset.FromUnixTimeSeconds(played).LocalDateTime : null, (int)Math.Clamp(Number(g, minutes), 0, int.MaxValue), kind));
            }
            return result;
        }
        catch (JsonException) { return null; }
    }

    private static JsonElement? Response(JsonDocument d) =>
        d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("response", out var r) && r.ValueKind == JsonValueKind.Object ? r : null;
    private static long Number(JsonElement e, string key, long missing = 0) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) ? n : missing;
}

/// <summary>Відповіді account.battle.net. Перелік запитів узято з модуля Playnite (Josef Nemec, MIT).</summary>
public static class BattleNetAccount
{
    public static bool SignedIn(string json) => Parse(json, r => r.TryGetProperty("authenticated", out var a) && a.ValueKind == JsonValueKind.True);

    /// <returns>Код гри та її назва, без повторів: кілька акаунтів WoW дають одну гру. null, якщо це не список.</returns>
    public static List<(string Code, string Name)>? Games(string json) => Parse<List<(string, string)>?>(json, r =>
    {
        if (!r.TryGetProperty("gameAccounts", out var list) || list.ValueKind != JsonValueKind.Array) return null;
        var games = new List<(string Code, string Name)>();
        foreach (var g in list.EnumerateArray().Where(g => g.ValueKind == JsonValueKind.Object))
        {
            if (!g.TryGetProperty("titleId", out var id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out long title) || Code(title) is not { } code || games.Any(o => o.Code == code)) continue;
            var name = g.TryGetProperty("localizedGameName", out var n) && n.ValueKind == JsonValueKind.String ? GameText.CleanName(n.GetString()!) : "";
            if (name.Length > 0) games.Add((code, name));
        }
        return games;
    });

    /// <summary>Номер гри це її код літерами: 5730135 = 0x576F57 = «WoW».</summary>
    public static string? Code(long title)
    {
        if (title is <= 0 or > uint.MaxValue) return null;
        var letters = new[] { title >> 24, title >> 16, title >> 8, title }.Select(b => (char)(b & 255)).SkipWhile(c => c == 0).ToArray();
        return letters.All(char.IsAsciiLetterOrDigit) ? new string(letters) : null;
    }

    private static T? Parse<T>(string json, Func<JsonElement, T> read)
    {
        try { using var d = JsonDocument.Parse(json); return d.RootElement.ValueKind == JsonValueKind.Object ? read(d.RootElement) : default; }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return default; }
    }
}

public static class GameSearch
{
    /// <summary>Кожне слово запиту має бути десь у назві; регістр, наголоси й розділові знаки не важать.</summary>
    public static bool Matches(string name, string query)
    {
        string plain = Plain(name), solid = plain.Replace(" ", "");
        var words = Plain(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.All(w => plain.Contains(w, StringComparison.Ordinal)) || (words.Length > 0 && solid.Contains(string.Concat(words), StringComparison.Ordinal));
    }

    /// <summary>
    /// Як ще можна прочитати набране: тими самими клавішами в іншій розкладці («штішву» замість «inside») або англійську назву українськими літерами («діабло»).
    /// </summary>
    /// <returns>Перше прочитання, яке щось знаходить; якщо такого нема, лишається без змін.</returns>
    public static Func<string, bool> Best(IReadOnlyCollection<string> names, string query)
    {
        string other = string.Concat(query.ToLowerInvariant().Select(Swap)), sound = Sound(query);
        Func<string, bool>[] ways = [n => Matches(n, query), n => Matches(n, other), n => sound.Length > 2 && Sound(n).Contains(sound, StringComparison.Ordinal)];
        return ways.FirstOrDefault(names.Any) ?? ways[0];
    }

    private const string Latin = "qwertyuiop[]asdfghjkl;'zxcvbnm,.", Ukrainian = "йцукенгшщзхїфівапролджєячсмитьбю";
    private static char Swap(char c) => Latin.IndexOf(c) is >= 0 and var i ? Ukrainian[i] : Ukrainian.IndexOf(c) is >= 0 and var j ? Latin[j] : c;

    /// <summary>Приблизне звучання: схожі літери зведено до однієї, подвоєння прибрано.</summary>
    private static string Sound(string text)
    {
        var result = new System.Text.StringBuilder();
        foreach (char c in Plain(text))
            foreach (char s in c switch
            {
                'а' => "a", 'б' => "b", 'в' or 'w' => "v", 'г' or 'ґ' => "g", 'д' => "d", 'е' or 'є' => "e", 'ж' => "zh", 'з' => "z", 'и' or 'і' or 'ї' or 'й' or 'y' => "i",
                'к' or 'ц' or 'c' or 'q' => "k", 'л' => "l", 'м' => "m", 'н' => "n", 'о' => "o", 'п' => "p", 'р' => "r", 'с' => "s", 'т' => "t", 'у' or 'ю' => "u", 'ф' => "f",
                'х' => "h", 'ч' => "kh", 'ш' or 'щ' => "sh", 'я' => "ia", 'x' => "ks", 'ь' or ' ' => "", _ => c.ToString()
            })
                if (result.Length == 0 || result[^1] != s) result.Append(s);
        return result.ToString();
    }

    private static string Plain(string text)
    {
        var result = new System.Text.StringBuilder(text.Length);
        foreach (char c in text.Normalize(System.Text.NormalizationForm.FormC).ToLowerInvariant())
        {
            // «й» та «ї» самостійні літери, а «é» шукають і як «e».
            char letter = c < 0x250 ? c.ToString().Normalize(System.Text.NormalizationForm.FormD)[0] : c;
            if (char.IsLetterOrDigit(letter)) result.Append(letter);
            else if (letter is not ('\'' or '’' or '.')) result.Append(' ');
        }
        return result.ToString();
    }
}
