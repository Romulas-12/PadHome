using System.Globalization;
using System.Text;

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
public sealed record SteamApp(string Id, string Name, bool Ready, long LastPlayed, long Size = 0, long Downloaded = 0, long ToDownload = 0, bool Leaving = false)
{
    // Спільні компоненти Steam, а не гра.
    private const string Redistributables = "228980";

    public static SteamApp? Parse(string manifest)
    {
        var app = Vdf.Parse(manifest)["AppState"];
        string id = app["appid"].Value ?? "", name = app["name"].Value ?? "";
        return id.Length == 0 || !id.All(char.IsAsciiDigit) || name.Length == 0 || id == Redistributables
            ? null : new SteamApp(id, GameText.CleanName(name), (app["StateFlags"].Number & 4) != 0, app["LastPlayed"].Number,
                app["SizeOnDisk"].Number, app["BytesDownloaded"].Number, app["BytesToDownload"].Number, (app["StateFlags"].Number & 2048) != 0);
    }
}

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

public static class GameText
{
    public static string CleanName(string name) => string.Join(' ', name.Replace("™", "").Replace("®", "").Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>«Грали вчора, 42 год».</summary>
    public static string Played(DateTime? last, TimeSpan total, DateTime now)
    {
        if (last is not { } day) return Lang.T("Ще не грали", "Not played yet");
        string when = (now.Date - day.Date).Days switch
        {
            <= 0 => Lang.T("сьогодні", "today"),
            1 => Lang.T("вчора", "yesterday"),
            < 300 => day.ToString("d MMMM", Lang.Culture),
            _ => day.ToString("d MMMM yyyy", Lang.Culture)
        };
        string time = total.TotalMinutes < 1 ? "" : total.TotalHours < 1 ? $", {total.Minutes} {Lang.T("хв", "min")}" : $", {(int)total.TotalHours} {Lang.T("год", "h")}";
        return $"{Lang.T("Грали", "Played")} {when}{time}";
    }
}
