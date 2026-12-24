using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using PadHome;
using static PadHome.Lang;

[assembly: ExtraModule(1)]

namespace PadHome;

/// <summary>Голос у Discord: канали, люди, мікрофон. Керує запущеним клієнтом через його локальний канал, самого клієнта не змінює.</summary>
internal sealed class DiscordExtra : IExtra
{
    private enum Stage { Off, NotRunning, SignedOut, Asking, Connecting, Ready }

    private sealed class Saved
    {
        public string? Guild { get; set; }
        public bool Autostart { get; set; } = true;
        /// <summary>Гучність людей, яку вибрав користувач: Discord забуває її, коли PadHome від'єднується.</summary>
        public Dictionary<string, int> Volumes { get; set; } = [];
        public List<string> Hushed { get; set; } = [];
    }

    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadHome", "extras");
    private static readonly string TokenFile = Path.Combine(Folder, "discord.bin"), SavedFile = Path.Combine(Folder, "discord.json");

    private readonly object _gate = new();   // усе нижче читає й потік інтерфейсу
    private readonly DiscordVoice _voice = new();
    private List<DiscordGuild> _guilds = [];
    private List<DiscordChannel> _channels = [];
    private Saved _saved = new();
    private string? _guild, _error;
    private Stage _stage;
    private DiscordRpc? _rpc;
    private CancellationTokenSource? _stop;
    private SemaphoreSlim _wake = new(0);
    private volatile bool _open;
    private DateTime _askUntil;   // доки пробувати вхід, про який попросив користувач: Discord може ще відкриватися
    private bool Asked => DateTime.UtcNow < _askUntil;
    private readonly List<(string Event, string Channel)> _following = [];

    public string Id => "discord";
    public string Name => "Discord";
    public string About => T("Голосові канали, мікрофон і гучність друзів", "Voice channels, microphone and friends' volume");
    public event Action? Changed;

    public string? Client
    {
        get
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Discord");
            if (!File.Exists(Path.Combine(root, "Update.exe"))) return null;
            try { return Directory.EnumerateDirectories(root, "app-*").Select(d => Path.Combine(d, "Discord.exe")).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault(); }
            catch (IOException) { return null; }
        }
    }

    // ---------- з'єднання ----------

    public void Start()
    {
        if (_stop is not null) return;
        _saved = SafeFile.Read<Saved>(SavedFile, Log.Write) ?? new();
        _guild = _saved.Guild;
        _wake = new(0);
        var stop = _stop = new();
        if (_saved.Autostart) Launch();
        Task.Run(() => Run(stop.Token));
    }

    public void Stop()
    {
        if (_stop is not { } stop) return;
        _stop = null;
        stop.Cancel();
        _rpc?.Dispose();
        lock (_gate) { _stage = Stage.Off; _voice.Enter(null); }
        Changed?.Invoke();
    }

    /// <summary>Відкриває Discord у фоні. Запущеного не чіпає: інакше він показав би своє вікно.</summary>
    private void Launch(bool window = false)
    {
        using var me = Process.GetCurrentProcess();
        var running = Process.GetProcessesByName("Discord");
        bool here = running.Any(p => p.SessionId == me.SessionId);
        foreach (var p in running) p.Dispose();
        if (Client is not { } client || (here && !window)) return;
        var start = new ProcessStartInfo(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(client))!, "Update.exe")) { UseShellExecute = false };
        foreach (var a in window ? new[] { "--processStart", "Discord.exe" } : ["--processStart", "Discord.exe", "--process-start-args", "--start-minimized"]) start.ArgumentList.Add(a);
        try { using (Process.Start(start)) { } Log.Write("Discord: запускаю"); }
        catch (System.ComponentModel.Win32Exception ex) { Log.Write($"Discord не запустився: {ex.Message}"); }
    }

    private void Set(Stage stage, string? error = null)
    {
        lock (_gate) { if (_stage == stage && _error == error) return; (_stage, _error) = (stage, error); }
        Changed?.Invoke();
    }

    private async Task Run(CancellationToken stop)
    {
        string? told = null;
        while (!stop.IsCancellationRequested)
        {
            int wait = 5;
            try
            {
                var token = DiscordAuth.Read(TokenFile);
                if (token is null && !Asked) { Set(Stage.SignedOut, _error); await _wake.WaitAsync(stop); continue; }
                using var rpc = await DiscordRpc.Connect(DiscordAuth.Application);
                if (rpc is null) { Set(token is null ? Stage.Connecting : Stage.NotRunning); wait = token is null ? 2 : 5; continue; }
                if (token is null)
                {
                    _askUntil = default;
                    Set(Stage.Asking);
                    token = await DiscordAuth.Ask(rpc);
                    DiscordAuth.Write(TokenFile, token);
                    Log.Write("Discord: дозвіл отримано");
                }
                else if (token.Old)
                {
                    Set(Stage.Connecting);
                    try { token = await DiscordAuth.Renew(token); DiscordAuth.Write(TokenFile, token); }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && token.Until > DateTime.UtcNow) { Log.Write("Discord: вхід поновлю пізніше, нема мережі"); }
                }
                Set(Stage.Connecting);
                try { _self = Json.Text((await rpc.Call("AUTHENTICATE", new JsonObject { ["access_token"] = token.Access }))?["user"]?["id"]); }
                catch (DiscordException ex) when (ex.Code is 4009 or 4006) { throw new InvalidDataException(ex.Message); }
                rpc.Event += OnEvent;
                _rpc = rpc;
                await Greet(rpc);
                told = null;
                Log.Write("Discord: під'єднано");
                Set(Stage.Ready);
                var why = await rpc.Closed.WaitAsync(stop);
                Log.Write($"Discord: {why.Message}");
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (InvalidDataException ex)
            {
                // Дозвіл відкликано або в Discord увійшли іншим акаунтом.
                Log.Write($"Discord, вхід: {ex.Message}");
                Forget();
                Set(Stage.SignedOut, T("Discord просить дозвіл ще раз", "Discord asks for permission again"));
            }
            catch (Exception ex)
            {
                if (told != ex.Message) Log.Write($"Discord: {ex.GetType().Name}, {ex.Message}");
                told = ex.Message;
                if (_stage == Stage.Asking) Set(Stage.SignedOut, T("Дозвіл не надано", "Permission was not given"));
                wait = 15;
            }
            finally
            {
                _rpc = null;
                lock (_gate) { _following.Clear(); _voice.Enter(null); }
                Changed?.Invoke();
            }
            if (_stage is Stage.Ready || (_stage == Stage.Connecting && !Asked)) Set(Stage.NotRunning);
            try { await Wait(wait, stop); } catch (OperationCanceledException) { return; }
        }
    }

    private Task Wait(int seconds, CancellationToken stop) => _wake.WaitAsync(TimeSpan.FromSeconds(seconds), stop);
    private static void Forget() { try { File.Delete(TokenFile); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"Discord: {ex.Message}"); } }

    /// <summary>Перше, що треба знати після входу.</summary>
    private async Task Greet(DiscordRpc rpc)
    {
        foreach (var e in new[] { "VOICE_CHANNEL_SELECT", "VOICE_SETTINGS_UPDATE", "GUILD_CREATE", "CHANNEL_CREATE" }) await rpc.Call("SUBSCRIBE", null, e);
        var settings = await rpc.Call("GET_VOICE_SETTINGS");
        lock (_gate) _voice.Settings(settings);
        await ReadGuilds(rpc);
        await ReadVoice(rpc);
    }

    // ---------- дані ----------

    private async Task ReadGuilds(DiscordRpc rpc)
    {
        var guilds = DiscordChannels.Guilds(await rpc.Call("GET_GUILDS"));
        lock (_gate)
        {
            _guilds = guilds;
            if (!guilds.Exists(g => g.Id == _guild)) _guild = guilds.FirstOrDefault()?.Id;
        }
        await ReadChannels(rpc);
    }

    private async Task ReadChannels(DiscordRpc rpc)
    {
        if (_guild is not { } guild) return;
        var channels = DiscordChannels.Voice(await rpc.Call("GET_CHANNELS", new JsonObject { ["guild_id"] = guild }));
        // Порядок відомий лише з подробиць кожного каналу; показуємо вже впорядковане, щоб рядки не стрибали.
        channels = [.. (await Details(rpc, channels)).OrderBy(c => c.Position)];
        lock (_gate)
        {
            if (guild != _guild) return;   // тим часом погортали далі
            _channels = channels;
        }
        Changed?.Invoke();
    }

    private static async Task<List<DiscordChannel>> Details(DiscordRpc rpc, List<DiscordChannel> channels)
    {
        var result = new List<DiscordChannel>();
        foreach (var c in channels)
        {
            if (result.Count >= 60) { result.Add(c); continue; }   // дуже великий сервер: решту показуємо без подробиць
            try { result.Add(c.With(await rpc.Call("GET_CHANNEL", new JsonObject { ["channel_id"] = c.Id }))); }
            catch (DiscordException) { result.Add(c); }   // канал, до якого нема доступу
        }
        return result;
    }

    /// <summary>Скільки людей у каналах, куди користувач ще не зайшов. Подій про них нема, тому питаємо, лише поки вікно відкрите.</summary>
    private async Task ReadPeople(DiscordRpc rpc)
    {
        List<DiscordChannel> channels;
        lock (_gate) channels = _channels;
        var fresh = await Details(rpc, channels);
        lock (_gate) { if (_channels != channels) return; _channels = [.. fresh.OrderBy(c => c.Position)]; }
        Changed?.Invoke();
    }

    private readonly SemaphoreSlim _entering = new(1, 1);

    private async Task ReadVoice(DiscordRpc rpc)
    {
        await _entering.WaitAsync();
        try
        {
            var channel = await rpc.Call("GET_SELECTED_VOICE_CHANNEL");
            string? id = Json.Text(channel?["id"]);
            bool moved;
            lock (_gate) { moved = id != _voice.Channel; _voice.Enter(channel); }
            foreach (var (evt, at) in _following.Where(f => f.Channel != id).ToList())
            {
                _following.Remove((evt, at));
                try { await rpc.Call("UNSUBSCRIBE", new JsonObject { ["channel_id"] = at }, evt); } catch (DiscordException) { }
            }
            if (id is not null)
                foreach (var evt in new[] { "VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE", "SPEAKING_START", "SPEAKING_STOP" }.Where(e => !_following.Contains((e, id))))
                {
                    await rpc.Call("SUBSCRIBE", new JsonObject { ["channel_id"] = id }, evt);
                    _following.Add((evt, id));
                }
            if (moved && id is not null) { List<DiscordPerson> people; lock (_gate) people = [.. _voice.People]; foreach (var p in people) await Restore(rpc, p); }
        }
        finally { _entering.Release(); }
        Changed?.Invoke();
        if (_open) await ReadPeople(rpc);
    }

    /// <summary>Повертає вибрану колись гучність людини.</summary>
    private async Task Restore(DiscordRpc rpc, DiscordPerson p)
    {
        int? volume; bool hush;
        lock (_gate) { volume = _saved.Volumes.TryGetValue(p.Id, out int v) ? v : null; hush = _saved.Hushed.Contains(p.Id); }
        if ((volume is null || volume == p.Volume) && (!hush || p.Hushed)) return;
        await SetPerson(rpc, p with { Volume = volume ?? p.Volume, Hushed = hush || p.Hushed });
    }

    private static Task SetPerson(DiscordRpc rpc, DiscordPerson p) => rpc.Call("SET_USER_VOICE_SETTINGS", new JsonObject { ["user_id"] = p.Id, ["volume"] = p.Volume, ["mute"] = p.Hushed });

    /// <summary>З потоку читання: чекати на відповіді тут не можна.</summary>
    private void OnEvent(string evt, JsonNode? data)
    {
        if (_rpc is not { } rpc) return;
        switch (evt)
        {
            case "VOICE_CHANNEL_SELECT": Do(ReadVoice); return;
            case "GUILD_CREATE": Do(ReadGuilds); return;
            case "CHANNEL_CREATE": Do(ReadChannels); return;
        }
        bool changed;
        lock (_gate) changed = _voice.Apply(evt, data);
        if (evt == "VOICE_STATE_CREATE" && DiscordPerson.Parse(data) is { } came) Do(r => Restore(r, came));
        if (changed) Changed?.Invoke();
    }

    private void Do(Func<DiscordRpc, Task> work)
    {
        if (_rpc is not { } rpc) return;
        Task.Run(async () =>
        {
            try { await work(rpc); lock (_gate) if (_stage == Stage.Ready) _error = null; }
            catch (Exception ex)
            {
                Log.Write($"Discord: {ex.Message}");
                lock (_gate) if (_stage == Stage.Ready) _error = T("Discord не виконав прохання", "Discord did not do that");
                Changed?.Invoke();
            }
        });
    }

    // ---------- дії ----------

    private void Join(string? channel) => Do(async rpc =>
    {
        // force: користувач сам вибрав інший канал, тож переходимо без питання.
        await rpc.Call("SELECT_VOICE_CHANNEL", new JsonObject { ["channel_id"] = channel, ["force"] = true, ["navigate"] = false }, seconds: 30);
        await ReadVoice(rpc);
    });

    private void Voice(string what, bool on) => Do(async rpc =>
    {
        var now = await rpc.Call("SET_VOICE_SETTINGS", new JsonObject { [what] = on });
        lock (_gate) _voice.Settings(now);
        Changed?.Invoke();
    });

    private void Change(string id, Func<DiscordPerson, DiscordPerson> how)
    {
        DiscordPerson next;
        lock (_gate)
        {
            if (_voice.People.FirstOrDefault(p => p.Id == id) is not { } p) return;
            _voice.Set(next = how(p));
            if (next.Volume == 100) _saved.Volumes.Remove(id); else _saved.Volumes[id] = next.Volume;
            _saved.Hushed.Remove(id);
            if (next.Hushed) _saved.Hushed.Add(id);
        }
        Save();
        Changed?.Invoke();
        Do(rpc => SetPerson(rpc, next));
    }

    private void Turn(int by)
    {
        lock (_gate)
        {
            if (_guilds.Count < 2) return;
            int at = _guilds.FindIndex(g => g.Id == _guild);
            _guild = _saved.Guild = _guilds[(at + by + _guilds.Count) % _guilds.Count].Id;
            _channels = [];
        }
        Save();
        Changed?.Invoke();
        Do(ReadChannels);
    }

    private void Save()
    {
        try { lock (_gate) SafeFile.Write(SavedFile, _saved); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"Discord, налаштування: {ex.Message}"); }
    }

    private void SignIn() { Launch(); _askUntil = DateTime.UtcNow.AddSeconds(60); lock (_gate) _error = null; Set(Stage.Connecting); _wake.Release(); }

    private void SignOut()
    {
        Forget();
        lock (_gate) _error = null;
        Set(Stage.SignedOut);
        _rpc?.Dispose();
    }

    private CancellationTokenSource? _watching;
    public void Watched(bool open)
    {
        _open = open;
        _watching?.Cancel();
        _watching = null;
        if (!open) return;
        _wake.Release();   // Discord могли щойно відкрити
        lock (_gate) if (_voice.Guild is { } here && _guilds.Exists(g => g.Id == here) && _guild != here) (_guild, _channels) = (here, []);
        var stop = _watching = new();
        Task.Run(async () =>
        {
            Do(ReadChannels);
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            try { while (await timer.WaitForNextTickAsync(stop.Token)) Do(ReadPeople); }
            catch (OperationCanceledException) { }
        });
    }

    // ---------- що показати ----------

    private const string Mic = "\uE720", MicOff = "\uEC54", Speaker = "\uE767", SpeakerOff = "\uE74F", Phones = "\uE7F6", HangUp = "\uE778";

    public ExtraBadge? Badge
    {
        get
        {
            lock (_gate)
            {
                if (_stage != Stage.Ready || _voice.Channel is null) return null;
                return new(_voice.Deaf ? SpeakerOff : _voice.Muted ? MicOff : Mic, $"{_voice.People.Count} {T("у каналі", "in voice")}", _voice.Muted || _voice.Deaf);
            }
        }
    }

    private static ExtraView Told(string text, string glyph, params ExtraButton[] buttons) => new("Discord", null, [new("told", text) { Glyph = glyph }], buttons) { Start = buttons.FirstOrDefault()?.Id };

    public ExtraView View
    {
        get
        {
            lock (_gate)
            {
                switch (_stage)
                {
                    case Stage.SignedOut: return Told(_error ?? T("Дозвольте PadHome керувати голосом", "Let PadHome control your voice chat"), "\uE72E", new ExtraButton("sign", "\uE8FA", T("Підключити", "Connect"), T("Підключити", "Connect"), SignIn));
                    case Stage.Asking: return Told(T("Підтвердьте у вікні Discord", "Confirm in the Discord window"), "\uE8D7", new ExtraButton("window", "\uE8A7", T("Показати Discord", "Show Discord"), T("Показати", "Show"), () => Launch(true)));
                    case Stage.Connecting or Stage.Off: return Told(T("З'єднуюся…", "Connecting…"), "\uE895");
                    case Stage.NotRunning: return Told(T("Discord не запущено", "Discord is not running"), "\uE783", new ExtraButton("launch", "\uE768", T("Запустити", "Start"), T("Запустити", "Start"), () => Launch()));
                }
                var guild = _guilds.Find(g => g.Id == _guild);
                var lines = new List<ExtraLine>();
                if (_error is not null) lines.Add(new("error", _error) { Glyph = "\uE783" });
                bool shown = false;
                foreach (var c in _channels)
                {
                    bool here = c.Id == _voice.Channel;
                    lines.Add(new(c.Id, c.Name) { Glyph = Speaker, Here = here, Note = (here ? _voice.People.Count : c.People) is > 0 and var n ? n.ToString() : "", Press = here ? null : () => Join(c.Id), Verb = T("Зайти", "Join") });
                    if (here) { shown = true; lines.AddRange(People()); }
                }
                // Канал на іншому сервері або особистий дзвінок.
                if (_voice.Channel is not null && !shown) lines.InsertRange(0, [new(_voice.Channel, (_voice.Name.Length > 0 ? _voice.Name : T("Дзвінок", "Call")) + (_guilds.Find(g => g.Id == _voice.Guild) is { } other ? $" · {other.Name}" : "")) { Glyph = Speaker, Here = true, Note = _voice.People.Count.ToString() }, .. People()]);
                if (lines.Count == 0) lines.Add(new("none", T("Голосових каналів нема", "No voice channels")));
                bool muted = _voice.Muted, deaf = _voice.Deaf;
                void Toggle() => Voice("mute", !muted);
                string verb = muted ? T("Увімкнути мікрофон", "Unmute") : T("Вимкнути мікрофон", "Mute");
                return new(guild?.Name ?? "Discord", guild?.Initials, lines, _voice.Channel is null ? [] :
                [
                    new("mute", muted ? MicOff : Mic, muted ? T("Увімкнути", "Unmute") : T("Мікрофон", "Microphone"), verb, Toggle) { Alarm = muted },
                    new("deaf", deaf ? SpeakerOff : Phones, deaf ? T("Увімкнути", "Undeafen") : T("Звук", "Sound"), deaf ? T("Увімкнути звук", "Undeafen") : T("Вимкнути звук", "Deafen"), () => Voice("deaf", !deaf)) { Alarm = deaf },
                    new("leave", HangUp, T("Відключитися", "Disconnect"), T("Відключитися", "Disconnect"), () => Join(null))
                ]) { Turn = _guilds.Count > 1 ? Turn : null, TurnName = T("Сервер", "Server"), Quick = _voice.Channel is null ? null : (T("Мікрофон", "Microphone"), Toggle), Start = _voice.Channel is null ? null : "mute" };
            }
        }
    }

    private string? _self;
    private IEnumerable<ExtraLine> People() => _voice.People.Select(p => new ExtraLine(p.Id, p.Name)
    {
        Person = true, Talking = _voice.Talks(p.Id), Mark = p.Hushed ? SpeakerOff : p.Deaf ? SpeakerOff : p.Muted ? MicOff : null,
        Level = p.Id == _self ? null : p.Volume,
        Slide = p.Id == _self ? null : by => Change(p.Id, x => x with { Volume = Math.Clamp((x.Volume / 10 + by) * 10, 0, 200) }),
        Press = p.Id == _self ? null : () => Change(p.Id, x => x with { Hushed = !x.Hushed }),
        Verb = p.Hushed ? T("Чути", "Unmute them") : T("Не чути", "Mute them")
    });

    public IEnumerable<ExtraOption> Options
    {
        get
        {
            Stage stage; string? error;
            lock (_gate) (stage, error) = (_stage, _error);
            string name = T("Акаунт Discord", "Discord account");
            yield return stage switch
            {
                Stage.SignedOut => new(name, error ?? T("Дозвіл підтверджують у вікні Discord, пароля PadHome не бачить", "You confirm in the Discord window; PadHome never sees the password"), SignIn, Button: T("Підключити", "Connect")),
                Stage.Asking => new(name, T("Підтвердьте у вікні Discord", "Confirm in the Discord window"), null),
                _ => new(name, stage switch { Stage.Ready => T("Підключено", "Connected"), Stage.NotRunning => T("Discord не запущено", "Discord is not running"), _ => T("З'єднуюся…", "Connecting…") }, SignOut, Button: T("Від'єднати", "Disconnect"))
            };
            yield return new(T("Відкривати Discord разом із PadHome", "Open Discord together with PadHome"), T("У фоні, без вікна", "In the background, without a window"), () => { lock (_gate) _saved.Autostart = !_saved.Autostart; Save(); }, () => _saved.Autostart);
        }
    }
}
