using System.Text.Json.Nodes;

namespace PadHome;

/// <param name="Volume">0–200, лише для цього користувача.</param>
/// <param name="Hushed">Користувач вимкнув цю людину для себе.</param>
public sealed record DiscordPerson(string Id, string Name, bool Muted, bool Deaf, int Volume, bool Hushed)
{
    /// <returns>null, якщо це не опис людини в каналі.</returns>
    public static DiscordPerson? Parse(JsonNode? n)
    {
        var user = n.At("user");
        if (Json.Text(user.At("id")) is not { Length: > 0 } id) return null;
        var state = n.At("voice_state");
        string name = new[] { n.At("nick"), user.At("global_name"), user.At("username") }.Select(Json.Text).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? id;
        return new(id, name, Json.Flag(state.At("self_mute")) || Json.Flag(state.At("mute")) || Json.Flag(state.At("suppress")), Json.Flag(state.At("self_deaf")) || Json.Flag(state.At("deaf")),
            Math.Clamp((int)Math.Round(Json.Number(n.At("volume")) ?? 100), 0, 200), Json.Flag(n.At("mute")));
    }
}

/// <param name="People">null: Discord не сказав.</param>
public sealed record DiscordChannel(string Id, string Name, int? People, int Position = int.MaxValue)
{
    /// <summary>Подробиці з відповіді GET_CHANNEL: у загальному переліку ні людей, ні місця каналу нема.</summary>
    public DiscordChannel With(JsonNode? channel) => this with { People = DiscordChannels.People(channel), Position = (int?)Json.Number(channel.At("position")) ?? Position };
}
public sealed record DiscordGuild(string Id, string Name)
{
    /// <summary>До двох перших літер слів, як у самому Discord.</summary>
    public string Initials => string.Concat(Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.FirstOrDefault(char.IsLetterOrDigit)).Where(c => c != 0).Take(2)).ToUpperInvariant();
}

/// <summary>Голосовий канал, у якому зараз користувач. Змінюється подіями Discord; читати й міняти під одним замком.</summary>
public sealed class DiscordVoice
{
    private readonly List<DiscordPerson> _people = [];
    private readonly HashSet<string> _talking = [];

    public string? Channel { get; private set; }
    public string? Guild { get; private set; }
    public string Name { get; private set; } = "";
    public bool Muted { get; private set; }
    public bool Deaf { get; private set; }
    public IReadOnlyList<DiscordPerson> People => _people;
    public bool Talks(string id) => _talking.Contains(id);

    /// <param name="channel">Відповідь GET_SELECTED_VOICE_CHANNEL; null: користувач не в каналі.</param>
    public void Enter(JsonNode? channel)
    {
        string? id = Json.Text(channel.At("id"));
        if (id != Channel) _talking.Clear();
        _people.Clear();
        (Channel, Guild, Name) = (id, Json.Text(channel.At("guild_id")), Json.Text(channel.At("name")) ?? "");
        if (id is null || channel.At("voice_states") is not JsonArray states) return;
        foreach (var s in states) if (DiscordPerson.Parse(s) is { } p) _people.Add(p);
        _talking.RemoveWhere(t => !_people.Exists(p => p.Id == t));
    }

    public void Settings(JsonNode? s) { if (s is not null) (Muted, Deaf) = (Json.Flag(s.At("mute")), Json.Flag(s.At("deaf"))); }

    /// <returns>Чи щось змінилося.</returns>
    public bool Apply(string evt, JsonNode? data)
    {
        switch (evt)
        {
            case "VOICE_SETTINGS_UPDATE":
                var before = (Muted, Deaf);
                Settings(data);
                return before != (Muted, Deaf);
            case "VOICE_STATE_CREATE" or "VOICE_STATE_UPDATE":
                if (DiscordPerson.Parse(data) is not { } person) return false;
                int at = _people.FindIndex(p => p.Id == person.Id);
                if (at >= 0 && _people[at] == person) return false;
                if (at >= 0) _people[at] = person; else _people.Add(person);
                return true;
            case "VOICE_STATE_DELETE":
                string? gone = Json.Text(data.At("user").At("id"));
                if (gone is not null) _talking.Remove(gone);
                return _people.RemoveAll(p => p.Id == gone) > 0;
            case "SPEAKING_START": return Json.Text(data.At("user_id")) is { } starts && _people.Exists(p => p.Id == starts) && _talking.Add(starts);
            case "SPEAKING_STOP": return Json.Text(data.At("user_id")) is { } stops && _talking.Remove(stops);
            default: return false;
        }
    }

    /// <summary>Одразу показує те, про що щойно попросили Discord.</summary>
    public void Set(DiscordPerson person) { int i = _people.FindIndex(p => p.Id == person.Id); if (i >= 0) _people[i] = person; }
}

public static class DiscordChannels
{
    /// <summary>Лише голосові канали з переліку GET_CHANNELS, ще без порядку й людей.</summary>
    public static List<DiscordChannel> Voice(JsonNode? data) => data.At("channels") is not JsonArray all ? [] :
        [.. all.Where(c => Json.Number(c.At("type")) == 2 && Json.Text(c.At("id")) is not null).Select(c => new DiscordChannel(Json.Text(c.At("id"))!, Json.Text(c.At("name")) ?? "", null))];

    public static List<DiscordGuild> Guilds(JsonNode? data) => data.At("guilds") is not JsonArray all ? [] :
        [.. all.Where(g => Json.Text(g.At("id")) is not null).Select(g => new DiscordGuild(Json.Text(g.At("id"))!, Json.Text(g.At("name")) ?? ""))];

    /// <summary>Текстові канали й оголошення.</summary>
    public static List<DiscordChannel> Text(JsonNode? data) => data.At("channels") is not JsonArray all ? [] :
        [.. all.Where(c => Json.Number(c.At("type")) is 0 or 5 && Json.Text(c.At("id")) is not null).Select(c => new DiscordChannel(Json.Text(c.At("id"))!, Json.Text(c.At("name")) ?? "", null))];

    /// <returns>null, якщо у відповіді GET_CHANNEL людей не вказано.</returns>
    public static int? People(JsonNode? channel) => (channel.At("voice_states") as JsonArray)?.Count;
}

/// <summary>Читання полів чужого JSON: неочікуваний тип означає «нема».</summary>
internal static class Json
{
    public static JsonNode? At(this JsonNode? n, string key) => (n as JsonObject)?[key];
    public static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue(out string? s) ? s : null;
    public static bool Flag(JsonNode? n) => n is JsonValue v && v.TryGetValue(out bool b) && b;
    public static double? Number(JsonNode? n) => n is JsonValue v && v.TryGetValue(out double d) ? d : null;
}
