using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using PadHome;

// Показує лише кількість, без імен і назв. Змінений мікрофон повертає. Вхід зберігає там само, де PadHome.
Console.OutputEncoding = Encoding.UTF8;
string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadHome", "extras", "discord.bin");

using (var rpc = await DiscordRpc.Connect(DiscordAuth.Application) ?? throw new IOException("Discord не запущено"))
{
    var token = DiscordAuth.Read(path);
    if (token is null) { Console.WriteLine("Підтвердь дозвіл у вікні Discord"); token = await DiscordAuth.Ask(rpc); DiscordAuth.Write(path, token); }
    if (args.Contains("--renew")) { token = await DiscordAuth.Renew(token); DiscordAuth.Write(path, token); Console.WriteLine($"Токен поновлено, до {token.Until:u}"); }
    await rpc.Call("AUTHENTICATE", new JsonObject { ["access_token"] = token.Access });
    var guilds = DiscordChannels.Guilds(await rpc.Call("GET_GUILDS"));
    for (int g = 0; g < guilds.Count; g++)
    {
        var channels = DiscordChannels.Voice(await rpc.Call("GET_CHANNELS", new JsonObject { ["guild_id"] = guilds[g].Id }));
        Console.Write($"Сервер {g + 1}: голосових {channels.Count}; людей у них:");
        foreach (var c in channels.Take(12)) Console.Write($" {DiscordChannels.People(await rpc.Call("GET_CHANNEL", new JsonObject { ["channel_id"] = c.Id }))?.ToString() ?? "?"}");
        Console.WriteLine();
    }
    var voice = new DiscordVoice();
    voice.Enter(await rpc.Call("GET_SELECTED_VOICE_CHANNEL"));
    voice.Settings(await rpc.Call("GET_VOICE_SETTINGS"));
    Console.WriteLine($"У каналі: {voice.Channel is not null}, людей {voice.People.Count}, мікрофон вимкнено: {voice.Muted}");
    if (!args.Contains("--reset") || voice.Muted) return;
    await rpc.Call("SET_VOICE_SETTINGS", new JsonObject { ["mute"] = true });
    Console.WriteLine("Мікрофон вимкнено, від'єднуюся");
    await Task.Delay(1000);
}
await Task.Delay(2500);
using (var rpc = await DiscordRpc.Connect(DiscordAuth.Application) ?? throw new IOException("Discord не запущено"))
{
    await rpc.Call("AUTHENTICATE", new JsonObject { ["access_token"] = DiscordAuth.Read(path)!.Access });
    bool still = Json.Flag((await rpc.Call("GET_VOICE_SETTINGS"))?["mute"]);
    Console.WriteLine($"Після від'єднання мікрофон досі вимкнено: {still}");
    if (still) await rpc.Call("SET_VOICE_SETTINGS", new JsonObject { ["mute"] = false });
}
