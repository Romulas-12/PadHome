using System.Net.Http;

namespace PadHome;

/// <summary>
/// Керування Steam на цьому ПК через сервер Steam: так само сайт Steam ставить ігри на ПК віддалено.
/// Токен береться з входу в профілі браузера й лишається тільки в пам'яті.
/// </summary>
internal sealed class SteamRemote(Func<Browser, Task<(string User, string Token)?>> signIn, Action start)
{
    private const string Api = "https://api.steampowered.com/IClientCommService";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly SemaphoreSlim _one = new(1);
    private (string Token, string Client, DateTime At)? _session;
    private DateTime _failed;

    /// <summary>В акаунт могли ввійти наново.</summary>
    public void Forget() => _session = null;

    /// <returns>null, якщо вхід не діє або не ясно, який зі Steam акаунта саме тут.</returns>
    private async Task<(string Token, string Client)?> Session(string profile)
    {
        await _one.WaitAsync();
        try
        {
            if (_session is { } known && DateTime.Now - known.At < TimeSpan.FromMinutes(30)) return (known.Token, known.Client);
            string token;
            using (var browser = await Browser.Open(profile))
            {
                if (await signIn(browser) is not { } account) return null;
                token = account.Token;
            }
            bool asked = false;
            for (int i = 0; i < 25; i++)
            {
                var (count, client) = SteamClient.Here(await Http.GetStringAsync($"{Api}/GetAllClientLogonInfo/v1/?access_token={Uri.EscapeDataString(token)}"), Environment.MachineName);
                if (count > 1) { Log.Write("Steam: на цьому ПК кілька входів, який наш, не ясно"); return null; }
                if (client is not null) { _session = (token, client, DateTime.Now); return (token, client); }
                if (!asked) { asked = true; start(); }   // Steam закритий: запускаємо без вікон і чекаємо
                await Task.Delay(1500);
            }
            return null;
        }
        finally { _one.Release(); }
    }

    /// <summary>Стан усіх ігор, які Steam на цьому ПК знає.</summary>
    public async Task<string?> Apps(string profile)
    {
        if (await Session(profile) is not { } s) return null;
        try { return await Http.GetStringAsync($"{Api}/GetClientAppList/v1/?access_token={Uri.EscapeDataString(s.Token)}&client_instanceid={s.Client}&fields=games&filters=none&language=english"); }
        catch (HttpRequestException) { _session = null; throw; }   // токен чи сеанс міг застаріти
    }

    public async Task<bool> Do(string profile, string method, string app)
    {
        if (await Session(profile) is not { } s) return false;
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["access_token"] = s.Token, ["appid"] = app, ["client_instanceid"] = s.Client });
        using var answer = await Http.PostAsync($"{Api}/{method}/v1/", form);
        string result = answer.Headers.TryGetValues("x-eresult", out var codes) ? codes.First() : "?";
        Log.Write($"Steam {method} {app}: {(int)answer.StatusCode}, результат {result}");
        if (!answer.IsSuccessStatusCode) _session = null;
        return answer.IsSuccessStatusCode && result == "1";
    }

    // ---------- перебіг ----------

    private volatile string? _apps;
    private DateTime _appsAt;
    private int _asking;

    /// <summary>Останній відомий перебіг; свіжіший просить у фоні, тому перший раз відповіді ще нема.</summary>
    public InstallState? Progress(string profile, string app, System.Windows.Threading.Dispatcher ui)
    {
        if (DateTime.Now - _failed > TimeSpan.FromMinutes(2) && Interlocked.Exchange(ref _asking, 1) == 0)
            ui.BeginInvoke(async () =>   // браузер живе лише в потоці інтерфейсу
            {
                try { if (await Apps(profile) is { } apps) (_apps, _appsAt) = (apps, DateTime.Now); else _failed = DateTime.Now; }
                catch (Exception ex) { _failed = DateTime.Now; Log.Write($"Steam, перебіг: {ex.GetType().Name}"); }
                finally { Interlocked.Exchange(ref _asking, 0); }
            });
        return _apps is { } last && DateTime.Now - _appsAt < TimeSpan.FromSeconds(15) ? SteamClient.State(last, app) : null;
    }
}
