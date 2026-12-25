using System.Globalization;
using System.Text;
using System.Text.Json;

namespace PadHome;

/// <param name="Part">Перебіг встановлення чи оновлення, від 0 до 1.</param>
public sealed record BattleNetProduct(string Uid, string Code, string Path, string Subfolder, bool Ready, double Part = 0, long ToDownload = 0, long Remaining = 0);

/// <summary>Перелік встановленого, який веде агент Battle.net (product.db, формат protobuf).</summary>
public static class BattleNetDb
{
    public static List<BattleNetProduct> Parse(byte[] data)
    {
        var result = new List<BattleNetProduct>();
        foreach (var product in Fields(data).Where(f => f.Number == 1 && f.Bytes is not null))
        {
            var fields = Fields(product.Bytes!);
            var settings = Message(fields, 3);
            var cached = Message(fields, 4);
            var state = Message(cached, 1);
            var update = Message(cached, 4);
            result.Add(new(Text(fields, 1), Text(fields, 2), Text(settings, 1), Text(settings, 13),
                Flag(state, 1) && Flag(state, 2),   // встановлено; можна грати, навіть якщо решта ще завантажується
                BitConverter.UInt64BitsToDouble(Number(update, 2)) is >= 0 and <= 1 and var part ? part : 0, (long)Number(update, 4), (long)Number(update, 5)));
        }
        return result;
    }

    private static List<(int Number, ulong Value, byte[]? Bytes)> Message(List<(int Number, ulong Value, byte[]? Bytes)> fields, int number) =>
        fields.FirstOrDefault(f => f.Number == number && f.Bytes is not null).Bytes is { } bytes ? Fields(bytes) : [];
    private static string Text(List<(int Number, ulong Value, byte[]? Bytes)> fields, int number) =>
        fields.FirstOrDefault(f => f.Number == number && f.Bytes is not null).Bytes is { } bytes ? Encoding.UTF8.GetString(bytes) : "";
    private static ulong Number(List<(int Number, ulong Value, byte[]? Bytes)> fields, int number) => fields.FirstOrDefault(f => f.Number == number && f.Bytes is null).Value;
    private static bool Flag(List<(int Number, ulong Value, byte[]? Bytes)> fields, int number) => fields.Any(f => f.Number == number && f.Value != 0);

    /// <summary>Поля одного повідомлення. Пошкоджені дані дають те, що встигли прочитати.</summary>
    private static List<(int Number, ulong Value, byte[]? Bytes)> Fields(byte[] data)
    {
        var result = new List<(int, ulong, byte[]?)>();
        int at = 0;
        while (at < data.Length && Varint(data, ref at) is { } tag)
        {
            int number = (int)(tag >> 3);
            switch (tag & 7)
            {
                case 0 when Varint(data, ref at) is { } value: result.Add((number, value, null)); break;
                case 1 when at + 8 <= data.Length: result.Add((number, BitConverter.ToUInt64(data, at), null)); at += 8; break;
                case 5 when at + 4 <= data.Length: at += 4; break;
                case 2 when Varint(data, ref at) is { } length && length <= (ulong)(data.Length - at):
                    result.Add((number, 0, data[at..(at + (int)length)])); at += (int)length; break;
                default: return result;
            }
        }
        return result;
    }

    private static ulong? Varint(byte[] data, ref int at)
    {
        ulong value = 0;
        for (int shift = 0; shift < 64 && at < data.Length; shift += 7)
        {
            byte b = data[at++];
            value |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return value;
        }
        return null;
    }
}


/// <summary>Налаштування клієнта Battle.net, у кожного користувача Windows свої.</summary>
public static class BattleNetConfig
{
    /// <returns>Продукти, у які цей користувач грав.</returns>
    public static HashSet<string> Played(string json)
    {
        var played = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("Games", out var games) || games.ValueKind != JsonValueKind.Object) return played;
            foreach (var game in games.EnumerateObject())
                if (game.Value.ValueKind == JsonValueKind.Object && game.Value.TryGetProperty("LastPlayed", out var last) && last.ToString() is { Length: > 0 } and not "0") played.Add(game.Name);
        }
        catch (JsonException) { }
        return played;
    }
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

    /// <summary>
    /// Чи доступна акаунту встановлена гра. Classic і Forever це окремі продукти, але сайт показує їх усі як одну World of Warcraft.
    /// </summary>
    /// <param name="account">Коди ігор акаунта.</param>
    /// <param name="product">Ідентифікатор встановленого продукту, як-от «wowf».</param>
    public static bool Has(IReadOnlyCollection<string> account, string product, string? code) =>
        (code is not null && account.Contains(code)) || (product.StartsWith("wow", StringComparison.OrdinalIgnoreCase) && account.Contains("WoW"));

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

