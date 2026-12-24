using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static PadHome.Lang;

namespace PadHome;

public sealed record DiscordMessage(string Id, string AuthorId, string Author, string Text, DateTime At)
{
    /// <returns>null, якщо показувати нема чого: службове, порожнє або від заблокованої людини.</returns>
    public static DiscordMessage? Parse(JsonNode? m)
    {
        var author = m.At("author");
        if (Json.Text(m.At("id")) is not { } id || Json.Flag(m.At("blocked"))) return null;
        string name = new[] { m.At("nick"), author.At("global_name"), author.At("username") }.Select(Json.Text).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? "?";
        string text = DiscordText.Of(m);
        return text.Length == 0 ? null : new(id, Json.Text(author.At("id")) ?? "", name, text, DateTimeOffset.TryParse(Json.Text(m.At("timestamp")), System.Globalization.CultureInfo.InvariantCulture, out var at) ? at.LocalDateTime : default);
    }
}

/// <summary>Повідомлення Discord звичайним текстом.</summary>
public static partial class DiscordText
{
    private const int Longest = 1500;

    public static string Of(JsonNode? message)
    {
        var parts = new List<string>();
        var names = (message.At("mentions") as JsonArray ?? []).Where(u => Json.Text(u.At("id")) is not null).DistinctBy(u => Json.Text(u.At("id")))
            .ToDictionary(u => Json.Text(u.At("id"))!, u => Json.Text(u.At("global_name")) ?? Json.Text(u.At("username")) ?? "?");
        if (Clean(Json.Text(message.At("content")) ?? "", names) is { Length: > 0 } text) parts.Add(text);
        foreach (var a in message.At("attachments") as JsonArray ?? [])
            parts.Add(Json.Text(a.At("content_type"))?.Split('/')[0] switch { "image" => T("[зображення]", "[image]"), "video" => T("[відео]", "[video]"), "audio" => T("[звук]", "[audio]"), _ => $"[{Json.Text(a.At("filename")) ?? T("файл", "file")}]" });
        if (message.At("sticker_items") is JsonArray { Count: > 0 }) parts.Add(T("[стікер]", "[sticker]"));
        if (message.At("poll") is JsonObject) parts.Add(T("[опитування]", "[poll]"));
        if (parts.Count == 0 && message.At("embeds") is JsonArray { Count: > 0 } embeds) parts.Add(Json.Text(embeds[0].At("title")) is { Length: > 0 } title ? $"[{title}]" : T("[вкладення]", "[embed]"));
        string all = string.Join("\n", parts);
        return all.Length > Longest ? all[..Longest] + "…" : all;
    }

    /// <param name="names">Кого згадано, за номером.</param>
    public static string Clean(string text, IReadOnlyDictionary<string, string>? names = null)
    {
        text = Emoji().Replace(text, ":$1:");
        text = User().Replace(text, m => "@" + (names?.GetValueOrDefault(m.Groups[1].Value) ?? "…"));
        text = Role().Replace(text, T("@роль", "@role"));
        text = Channel().Replace(text, T("#канал", "#channel"));
        text = Time().Replace(text, m => long.TryParse(m.Groups[1].Value, out long s) && s is > 0 and < 32_503_680_000 ? DateTimeOffset.FromUnixTimeSeconds(s).LocalDateTime.ToString("d MMMM, HH:mm", Culture) : "");
        text = Spoiler().Replace(text, T("[спойлер]", "[spoiler]"));
        text = Marks().Replace(text, "");
        return Blank().Replace(text, "\n").Trim();
    }

    [GeneratedRegex(@"<a?:(\w+):\d+>")] private static partial Regex Emoji();
    [GeneratedRegex(@"<@!?(\d+)>")] private static partial Regex User();
    [GeneratedRegex(@"<@&\d+>")] private static partial Regex Role();
    [GeneratedRegex(@"<#\d+>")] private static partial Regex Channel();
    [GeneratedRegex(@"<t:(\d+)(?::\w)?>")] private static partial Regex Time();
    [GeneratedRegex(@"\|\|.+?\|\|", RegexOptions.Singleline)] private static partial Regex Spoiler();
    [GeneratedRegex(@"\*\*|__|~~|`+|^(?:>{1,3}|-?#{1,3}) ", RegexOptions.Multiline)] private static partial Regex Marks();
    [GeneratedRegex(@"\n\s*\n+")] private static partial Regex Blank();
}

/// <summary>Одна відкрита розмова: останні повідомлення, від найстарішого.</summary>
public sealed class DiscordChat(string channel, string name)
{
    private const int Most = 60;
    private readonly List<DiscordMessage> _messages = [];
    public string Channel => channel;
    public string Name { get; set; } = name;
    public bool Read { get; private set; }
    public IReadOnlyList<DiscordMessage> Messages => _messages;

    /// <param name="data">Відповідь GET_CHANNEL.</param>
    public void Fill(JsonNode? data)
    {
        Read = true;
        _messages.Clear();
        _messages.AddRange((data.At("messages") as JsonArray ?? []).Select(DiscordMessage.Parse).OfType<DiscordMessage>().DistinctBy(m => m.Id).OrderBy(m => m.At));
    }

    /// <returns>Чи щось змінилося.</returns>
    public bool Apply(string evt, JsonNode? data)
    {
        if (Json.Text(data.At("channel_id")) != channel) return false;
        var raw = data.At("message");
        int at = _messages.FindIndex(m => m.Id == Json.Text(raw.At("id")));
        if (evt == "MESSAGE_DELETE") { if (at >= 0) _messages.RemoveAt(at); return at >= 0; }
        if (evt is not ("MESSAGE_CREATE" or "MESSAGE_UPDATE") || DiscordMessage.Parse(raw) is not { } message) return false;
        if (at >= 0) _messages[at] = message;
        else if (evt == "MESSAGE_CREATE") { _messages.Add(message); if (_messages.Count > Most) _messages.RemoveAt(0); }
        else return false;
        return true;
    }
}

/// <summary>Розмови, з яких приходили сповіщення, від найновішої. Лише в пам'яті: на диск чужі розмови не пишемо.</summary>
public sealed class DiscordRecent
{
    private const int Most = 8;
    /// <param name="Where">Назва групи; порожньо для особистої розмови.</param>
    public sealed record Talk(string Channel, string Name, int Unread, string Where);
    private readonly List<Talk> _talks = [];
    public IReadOnlyList<Talk> Talks => _talks;
    public int Unread => _talks.Sum(t => t.Unread);

    public void Add(string channel, string name, string where = "")
    {
        int unread = _talks.Find(t => t.Channel == channel)?.Unread ?? 0;
        _talks.RemoveAll(t => t.Channel == channel);
        _talks.Insert(0, new(channel, name, unread + 1, where));
        if (_talks.Count > Most) _talks.RemoveAt(Most);
    }

    public void Seen(string channel) { int i = _talks.FindIndex(t => t.Channel == channel); if (i >= 0) _talks[i] = _talks[i] with { Unread = 0 }; }
    public void Clear() => _talks.Clear();
}
