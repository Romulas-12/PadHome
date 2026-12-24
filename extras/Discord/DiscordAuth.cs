using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PadHome;

/// <param name="Rights">Які дозволи дано: 2 разом зі сповіщеннями й чатами.</param>
public sealed record DiscordToken(string Access, string Refresh, DateTime Until, int Rights = 0)
{
    public const int AllRights = 2;
    public bool Old => DateTime.UtcNow > Until - TimeSpan.FromDays(2);
}

/// <summary>Вхід без секретного ключа (PKCE): PadHome відкрита, ключа в ній сховати ніде. Пароля PadHome не бачить, дозвіл підтверджують у вікні Discord.</summary>
public static class DiscordAuth
{
    /// <summary>Публічний номер застосунку в Discord Developer Portal. Без схвалення Discord ним можуть користуватися лише власник і запрошені тестувальники.</summary>
    public const string Application = "1585654230830678189";
    private const string Redirect = "https://127.0.0.1", TokenAddress = "https://discord.com/api/oauth2/token";
    private static readonly string[] Scopes = ["identify", "rpc", "rpc.voice.read", "rpc.voice.write", "rpc.notifications.read", "messages.read"];
    private static readonly byte[] Salt = Encoding.ASCII.GetBytes("PadHome.Discord");
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>Discord показує своє вікно з проханням; чекаємо до трьох хвилин.</summary>
    public static async Task<DiscordToken> Ask(DiscordRpc rpc)
    {
        string verifier = Url(RandomNumberGenerator.GetBytes(48));
        var answer = await rpc.Call("AUTHORIZE", new JsonObject
        {
            ["client_id"] = Application, ["scopes"] = new JsonArray([.. Scopes.Select(s => (JsonNode)s)]),
            ["code_challenge"] = Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))), ["code_challenge_method"] = "S256"
        }, seconds: 180);
        return await Request(new() { ["grant_type"] = "authorization_code", ["code"] = Json.Text(answer?["code"]) ?? throw new InvalidDataException("Discord не дав коду"), ["redirect_uri"] = Redirect, ["code_verifier"] = verifier });
    }

    public static Task<DiscordToken> Renew(DiscordToken old) => Request(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = old.Refresh });

    /// <summary>Кидає InvalidDataException, якщо Discord відмовив, HttpRequestException або TaskCanceledException, якщо нема мережі. У повідомленнях токенів нема.</summary>
    private static async Task<DiscordToken> Request(Dictionary<string, string> form)
    {
        form["client_id"] = Application;
        using var answer = await Client.PostAsync(TokenAddress, new FormUrlEncodedContent(form));
        if ((int)answer.StatusCode is 429 or >= 500) throw new HttpRequestException($"Discord: {(int)answer.StatusCode}");
        JsonNode? json = null;
        try { json = JsonNode.Parse(await answer.Content.ReadAsStringAsync()); } catch (JsonException) { }
        if (!answer.IsSuccessStatusCode || Json.Text(json?["access_token"]) is not { } access) throw new InvalidDataException($"Discord відмовив: {(int)answer.StatusCode} {Json.Text(json?["error"])}");
        return new(access, Json.Text(json!["refresh_token"]) ?? "", DateTime.UtcNow.AddSeconds(Json.Number(json["expires_in"]) ?? 3600), DiscordToken.AllRights);
    }

    private static string Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <returns>null, якщо файлу нема або його зашифрував інший користувач.</returns>
    public static DiscordToken? Read(string path)
    {
        try { return JsonSerializer.Deserialize<DiscordToken>(ProtectedData.Unprotect(File.ReadAllBytes(path), Salt, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException) { return null; }
    }

    public static void Write(string path, DiscordToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path + ".tmp", ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(token), Salt, DataProtectionScope.CurrentUser));
        File.Move(path + ".tmp", path, true);
    }
}
