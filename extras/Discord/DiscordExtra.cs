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
        /// <summary>Згадки й нові повідомлення поверх гри; текст окремо, бо телевізор бачать усі.</summary>
        public bool Notify { get; set; } = true;
        public bool NotifyText { get; set; }
        public bool NotifyPeople { get; set; }
        public bool PadMic { get; set; } = true;
        /// <summary>Гучність людей, яку вибрав користувач: Discord забуває її, коли PadHome від'єднується.</summary>
        public Dictionary<string, int> Volumes { get; set; } = [];
        public List<string> Hushed { get; set; } = [];
    }

    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadHome", "extras");
    private static readonly string TokenFile = Path.Combine(Folder, "discord.bin"), SavedFile = Path.Combine(Folder, "discord.json");

    private readonly object _gate = new();   // усе нижче читає й потік інтерфейсу
    private readonly DiscordVoice _voice = new();
    private List<DiscordGuild> _guilds = [];
    private readonly Dictionary<string, List<DiscordChannel>> _voices = [], _texts = [];   // канали груп, які вже прочитано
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

    /// <summary>Голос: групи, далі канали групи. Чати: останні розмови й групи, далі канали групи, далі сам чат.</summary>
    private enum Screen { Groups, Voice, ChatGroups, Texts, Chat }
    private Screen _screen;
    private bool _own;          // вікно відкрилося просто на каналі користувача, а не через список груп
    private string? _textGuild;
    private DiscordChat? _chat;
    private Screen _chatFrom;   // звідки відкрили чат: туди й повертатися
    private readonly DiscordRecent _recent = new();

    public string Id => "discord";
    public string Name => "Discord";
    public string About => T("Голос, сповіщення й чати", "Voice, notifications and chats");
    public event Action? Changed;
    public event Action<ExtraNews>? News;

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
        // Без дозволу у фоні нема чого робити, а згорнутий Discord без входу в режимі Xbox узагалі не видно.
        if (_saved.Autostart && File.Exists(TokenFile)) Launch();
        Task.Run(() => Run(stop.Token));
    }

    public void Stop()
    {
        if (_stop is not { } stop) return;
        _stop = null;
        stop.Cancel();
        _rpc?.Dispose();
        lock (_gate) { _stage = Stage.Off; _voice.Enter(null); _recent.Clear(); _voices.Clear(); _texts.Clear(); (_chat, _screen) = (null, Screen.Groups); }
        Changed?.Invoke();
    }

    /// <summary>Відкриває Discord у фоні. Запущеного не чіпає: інакше він показав би своє вікно.</summary>
    private void Launch()
    {
        if (Client is not { } client || Running()) return;
        var start = new ProcessStartInfo(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(client))!, "Update.exe")) { UseShellExecute = false };
        foreach (var a in new[] { "--processStart", "Discord.exe", "--process-start-args", "--start-minimized" }) start.ArgumentList.Add(a);
        try { using (Process.Start(start)) { } Log.Write("Discord: запускаю"); }
        catch (System.ComponentModel.Win32Exception ex) { Log.Write($"Discord не запустився: {ex.Message}"); }
    }

    private static bool Running()
    {
        using var me = Process.GetCurrentProcess();
        var all = Process.GetProcessesByName("Discord");
        bool here = all.Any(p => p.SessionId == me.SessionId);
        foreach (var p in all) p.Dispose();
        return here;
    }

    private bool _silent;   // Discord запущено, але він не відповідає: найчастіше чекає на вхід

    private void Set(Stage stage, string? error = null)
    {
        lock (_gate) { if (_stage == stage && _error == error) return; (_stage, _error) = (stage, error); }
        Changed?.Invoke();
    }

    private async Task Run(CancellationToken stop)
    {
        string? told = null;
        DateTime? silentSince = null;
        while (!stop.IsCancellationRequested)
        {
            int wait = 5;
            try
            {
                var token = DiscordAuth.Read(TokenFile);
                if (token is { Rights: < DiscordToken.AllRights })
                {
                    token = null;   // дозвіл давали ще до чатів
                    lock (_gate) _error ??= T("Для сповіщень і чатів Discord має дати дозвіл ще раз", "Notifications and chats need your permission once more");
                }
                if (token is null && !Asked) { Set(Stage.SignedOut, _error); await _wake.WaitAsync(stop); continue; }
                using var rpc = await DiscordRpc.Connect(DiscordAuth.Application);
                if (rpc is null)
                {
                    // Звичайний запуск Discord триває кілька секунд: про вхід кажемо, лише коли він мовчить довше.
                    silentSince = Running() ? silentSince ?? DateTime.UtcNow : null;
                    bool silent = DateTime.UtcNow - silentSince > TimeSpan.FromSeconds(20);
                    lock (_gate) _silent = silent;
                    Set(token is null ? Stage.Connecting : Stage.NotRunning);
                    await Wait(token is null ? 2 : 5, stop);   // саме тут: continue обминає паузу внизу
                    continue;
                }
                if (token is null)
                {
                    _askUntil = default;
                    Set(Stage.Asking);
                    token = await DiscordAuth.Ask(rpc);
                    DiscordAuth.Write(TokenFile, token);
                    Log.Write("Discord: дозвіл отримано");
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Native.BringToFront(Native.HomeWindow));   // Discord свою справу зробив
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
                silentSince = null;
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
                if (_rpc is not null)
                {
                    _rpc = null;
                    lock (_gate) { _following.Clear(); _voice.Enter(null); }
                    Changed?.Invoke();
                }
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
        foreach (var e in new[] { "VOICE_CHANNEL_SELECT", "VOICE_SETTINGS_UPDATE", "GUILD_CREATE", "CHANNEL_CREATE", "NOTIFICATION_CREATE" }) await rpc.Call("SUBSCRIBE", null, e);
        var settings = await rpc.Call("GET_VOICE_SETTINGS");
        lock (_gate) _voice.Settings(settings);
        await ReadGuilds(rpc);
        await ReadVoice(rpc);
        if (_chat is { } chat) await ReadChat(rpc, chat);
    }

    // ---------- дані ----------

    private async Task ReadGuilds(DiscordRpc rpc)
    {
        var guilds = DiscordChannels.Guilds(await rpc.Call("GET_GUILDS"));
        lock (_gate) _guilds = guilds;
        Changed?.Invoke();
        await ReadShown(rpc);
    }

    /// <summary>Голосові канали групи й люди в них.</summary>
    private async Task ReadGroup(DiscordRpc rpc, string guild)
    {
        var channels = DiscordChannels.Voice(await rpc.Call("GET_CHANNELS", new JsonObject { ["guild_id"] = guild }));
        // Порядок відомий лише з подробиць кожного каналу; показуємо вже впорядковане, щоб рядки не стрибали.
        channels = [.. (await Details(rpc, channels)).OrderBy(c => c.Position)];
        lock (_gate) _voices[guild] = channels;
        Changed?.Invoke();
    }

    private readonly SemaphoreSlim _reading = new(1, 1);
    private DateTime _groupsAgain;

    /// <summary>Оновлює те, що зараз на екрані. Подій про чужі канали нема, тому питаємо, лише поки вікно відкрите.</summary>
    private async Task ReadShown(DiscordRpc rpc)
    {
        if (!_open || !_reading.Wait(0)) return;
        try
        {
            Screen screen; string? guild; List<string> all;
            lock (_gate) (screen, guild, all) = (_screen, _guild, [.. _guilds.Select(g => g.Id)]);
            if (screen == Screen.Voice && guild is not null) await ReadGroup(rpc, guild);
            if (screen != Screen.Groups || DateTime.UtcNow < _groupsAgain) return;
            var time = Stopwatch.StartNew();
            foreach (var id in all)
            {
                if (!_open || _screen != Screen.Groups) return;
                try { await ReadGroup(rpc, id); } catch (DiscordException) { }
            }
            // У кого груп багато, у того й питаємо рідше.
            _groupsAgain = DateTime.UtcNow + TimeSpan.FromSeconds(Math.Max(4, time.Elapsed.TotalSeconds * 10));
        }
        finally { _reading.Release(); }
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
        await ReadShown(rpc);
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
            case "CHANNEL_CREATE": lock (_gate) _texts.Clear(); Do(ReadShown); return;
            case "NOTIFICATION_CREATE": Do(r => Notified(r, data)); return;
        }
        bool changed;
        lock (_gate) changed = _voice.Apply(evt, data) || (_chat?.Apply(evt, data) ?? false);
        if (changed && _saved.NotifyPeople && evt is "VOICE_STATE_CREATE" or "VOICE_STATE_DELETE" && DiscordPerson.Parse(data) is { } who && who.Id != _self)
            News?.Invoke(new("\uE716", $"{(evt == "VOICE_STATE_CREATE" ? T("Тепер у каналі", "Joined") : T("Уже не в каналі", "Left"))}: {who.Name}"));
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

    // ---------- чати й сповіщення ----------

    private static readonly string[] ChatEvents = ["MESSAGE_CREATE", "MESSAGE_UPDATE", "MESSAGE_DELETE"];

    private async Task Notified(DiscordRpc rpc, JsonNode? data)
    {
        if (Json.Text(data.At("channel_id")) is not { } id) return;
        string title = Json.Text(data.At("title")) ?? "Discord", body = DiscordText.Clean(Json.Text(data.At("body")) ?? "").Replace('\n', ' ');
        bool here;
        lock (_gate) here = _open && _screen == Screen.Chat && _chat?.Channel == id;
        if (here) return;   // саме цю розмову зараз читають
        string name = title, where = "";
        try
        {
            var channel = await rpc.Call("GET_CHANNEL", new JsonObject { ["channel_id"] = id });
            // В особистій розмові заголовок уже каже, хто пише.
            if (Json.Number(channel.At("type")) is not (1 or 3) && Json.Text(channel.At("name")) is { Length: > 0 } called)
            {
                name = "# " + called;
                lock (_gate) where = _guilds.Find(g => g.Id == Json.Text(channel.At("guild_id")))?.Name ?? "Discord";
            }
        }
        catch (DiscordException) { }
        lock (_gate) _recent.Add(id, name, where);
        Changed?.Invoke();
        if (!_saved.Notify) return;
        string text = _saved.NotifyText && body.Length > 0 ? $"{title}: {body}" : $"{T("Повідомлення", "Message")}: {title}";
        News?.Invoke(new("\uE8BD", text.Length > 160 ? text[..160] + "…" : text));
    }

    private void OpenChat(string id, string name, Screen from)
    {
        DiscordChat? old;
        var chat = new DiscordChat(id, name);
        lock (_gate) { old = _chat; (_chat, _screen, _chatFrom) = (chat, Screen.Chat, from); _recent.Seen(id); }
        Changed?.Invoke();
        Do(async rpc => { if (old is not null) await Follow(rpc, old, false); await ReadChat(rpc, chat); });
    }

    private async Task ReadChat(DiscordRpc rpc, DiscordChat chat)
    {
        // Спершу підписка, потім читання: повідомлення між ними не загубиться.
        await Follow(rpc, chat, true);
        var data = await rpc.Call("GET_CHANNEL", new JsonObject { ["channel_id"] = chat.Channel });
        bool stale;
        lock (_gate) { chat.Fill(data); stale = _chat != chat; }
        if (stale) await Follow(rpc, chat, false);
        Changed?.Invoke();
    }

    private static async Task Follow(DiscordRpc rpc, DiscordChat chat, bool on)
    {
        foreach (var e in ChatEvents)
            try { await rpc.Call(on ? "SUBSCRIBE" : "UNSUBSCRIBE", new JsonObject { ["channel_id"] = chat.Channel }, e); }
            catch (DiscordException) { }
    }

    private async Task ReadTexts(DiscordRpc rpc, string guild)
    {
        lock (_gate) if (_texts.ContainsKey(guild)) return;
        var list = DiscordChannels.Text(await rpc.Call("GET_CHANNELS", new JsonObject { ["guild_id"] = guild }));
        list = [.. (await Details(rpc, list)).OrderBy(c => c.Position)];
        lock (_gate) _texts[guild] = list;
        Changed?.Invoke();
    }

    // ---------- переходи ----------

    private void Go(Screen screen)
    {
        lock (_gate) (_screen, _own) = (screen, false);
        Changed?.Invoke();
        if (screen == Screen.Groups) { _groupsAgain = default; Do(ReadShown); }
    }

    /// <summary>Просто до каналу, у якому зараз користувач.</summary>
    private void GoOwn()
    {
        lock (_gate) (_screen, _own, _guild) = (Screen.Voice, true, _voice.Guild);
        Changed?.Invoke();
        Do(ReadShown);
    }

    private void GoVoice() { if (_voice.Channel is null) Go(Screen.Groups); else GoOwn(); }

    private void OpenGroup(string guild)
    {
        lock (_gate) (_screen, _own, _guild, _saved.Guild) = (Screen.Voice, false, guild, guild);
        Save();
        Changed?.Invoke();
        Do(rpc => ReadGroup(rpc, guild));
    }

    private void OpenTexts(string guild)
    {
        lock (_gate) (_screen, _textGuild, _saved.Guild) = (Screen.Texts, guild, guild);
        Save();
        Changed?.Invoke();
        Do(rpc => ReadTexts(rpc, guild));
    }

    /// <summary>До сусіднього каналу тієї самої групи.</summary>
    private void TurnChat(int by)
    {
        DiscordChannel next;
        lock (_gate)
        {
            if (_textGuild is null || !_texts.TryGetValue(_textGuild, out var all) || all.Count == 0) return;
            int at = all.FindIndex(c => c.Id == _chat?.Channel);
            next = all[at < 0 ? 0 : (at + by + all.Count) % all.Count];
        }
        OpenChat(next.Id, "# " + next.Name, Screen.Texts);
    }

    /// <summary>Писати за користувача Discord стороннім програмам не дозволяє, тому відкриваємо розмову в ньому самому.</summary>
    private void Reply(string channel) => Do(async rpc =>
    {
        await rpc.Call("SELECT_TEXT_CHANNEL", new JsonObject { ["channel_id"] = channel });
        ShowClient();
    });

    private void ShowClient()
    {
        if (Client is { } client) System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Stores.OpenMaximized(client, p => Stores.SameFile(p, "Discord.exe")));
    }

    public void MicButton(bool? muted)
    {
        bool on;
        lock (_gate)
        {
            if (!_saved.PadMic || _stage != Stage.Ready || _voice.Channel is null) return;
            on = muted ?? !_voice.Muted;
        }
        Voice("mute", on);
        News?.Invoke(new(on ? MicOff : Mic, on ? T("Мікрофон вимкнено", "Microphone is off") : T("Мікрофон увімкнено", "Microphone is on"), Quick: true));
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

    private void Flip(Action<Saved> change) { lock (_gate) change(_saved); Save(); }

    private void Save()
    {
        try { lock (_gate) SafeFile.Write(SavedFile, _saved); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"Discord, налаштування: {ex.Message}"); }
    }

    /// <summary>Вікно Discord потрібне одразу: у ньому входять в акаунт і підтверджують дозвіл. Часу стільки, щоб устигнути ввійти.</summary>
    private void SignIn() { ShowClient(); _askUntil = DateTime.UtcNow.AddMinutes(5); lock (_gate) _error = null; Set(Stage.Connecting); _wake.Release(); }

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
        GoVoice();
        var stop = _watching = new();
        Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            try { while (await timer.WaitForNextTickAsync(stop.Token)) Do(ReadShown); }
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
                if (_stage != Stage.Ready) return null;
                if (_voice.Channel is null) return _recent.Unread > 0 ? new("\uE8BD", _recent.Unread.ToString(), false) : null;
                return new(_voice.Deaf ? SpeakerOff : _voice.Muted ? MicOff : Mic, $"{_voice.People.Count} {T("у каналі", "in voice")}", _voice.Muted || _voice.Deaf);
            }
        }
    }

    private static ExtraView Told(string text, string glyph, params ExtraButton[] buttons) => new("Discord", null, [new("told", text) { Glyph = glyph }], buttons) { Start = buttons.FirstOrDefault()?.Id };

    private ExtraButton Window => new("window", "\uE8A7", T("Показати Discord", "Show Discord"), T("Показати Discord", "Show Discord"), ShowClient);

    public ExtraView View
    {
        get
        {
            lock (_gate)
            {
                switch (_stage)
                {
                    case Stage.SignedOut: return Told(_error ?? T("Дозвольте PadHome керувати голосом", "Let PadHome control your voice chat"), "\uE72E", new ExtraButton("sign", "\uE8FA", T("Підключити", "Connect"), T("Підключити", "Connect"), SignIn));
                    case Stage.Asking: return Told(T("Підтвердьте у вікні Discord", "Confirm in the Discord window"), "\uE8D7", Window);
                    case Stage.Connecting when Asked: return Told(T("Увійдіть у Discord", "Sign in to Discord"), "\uE77B", Window);
                    case Stage.NotRunning when _silent: return Told(T("Discord не відповідає. Може, чекає на вхід", "Discord does not answer. It may need you to sign in"), "\uE77B", Window);
                    case Stage.Connecting or Stage.Off: return Told(T("З'єднуюся…", "Connecting…"), "\uE895");
                    case Stage.NotRunning: return Told(T("Discord не запущено", "Discord is not running"), "\uE783", new ExtraButton("launch", "\uE768", T("Запустити", "Start"), T("Запустити", "Start"), () => Launch()));
                }
                var view = _screen switch
                {
                    Screen.Voice => VoiceView(),
                    Screen.ChatGroups => ChatGroupsView(),
                    Screen.Texts => TextsView(),
                    Screen.Chat when _chat is not null => ChatView(_chat),
                    _ => GroupsView()
                };
                return _error is null ? view : view with { Lines = [new("error", _error) { Glyph = "\uE783" }, .. view.Lines] };
            }
        }
    }

    private (string, Action) ToChats => (T("Чати", "Chats") + (_recent.Unread > 0 ? $" ({_recent.Unread})" : ""), () => Go(Screen.ChatGroups));

    /// <summary>Мікрофон, звук і вихід: на кожному екрані голосу, поки користувач у каналі.</summary>
    private ExtraView WithVoice(ExtraView view)
    {
        view = view with { Other = ToChats };
        if (_voice.Channel is null) return view;
        bool muted = _voice.Muted, deaf = _voice.Deaf;
        void Toggle() => Voice("mute", !muted);
        return view with
        {
            Quick = (T("Мікрофон", "Microphone"), Toggle),
            Buttons =
            [
                new("mute", muted ? MicOff : Mic, muted ? T("Увімкнути", "Unmute") : T("Мікрофон", "Microphone"), muted ? T("Увімкнути мікрофон", "Unmute") : T("Вимкнути мікрофон", "Mute"), Toggle) { Alarm = muted },
                new("deaf", deaf ? SpeakerOff : Phones, deaf ? T("Увімкнути", "Undeafen") : T("Звук", "Sound"), deaf ? T("Увімкнути звук", "Undeafen") : T("Вимкнути звук", "Deafen"), () => Voice("deaf", !deaf)) { Alarm = deaf },
                new("leave", HangUp, T("Відключитися", "Disconnect"), T("Відключитися", "Disconnect"), () => Join(null))
            ]
        };
    }

    private IEnumerable<ExtraLine> GroupLines(bool voice) => _guilds.Select(g =>
    {
        bool here = voice && _voice.Channel is not null && g.Id == _voice.Guild;
        int people = !voice || !_voices.TryGetValue(g.Id, out var channels) ? 0 : channels.Sum(c => c.Id == _voice.Channel ? _voice.People.Count : c.People ?? 0);
        return new ExtraLine("g" + g.Id, g.Name) { Initials = g.Initials, Into = true, Voices = people, Near = here ? T("ви тут", "you are here") : null, Press = () => { if (voice) OpenGroup(g.Id); else OpenTexts(g.Id); }, Verb = T("Відкрити групу", "Open") };
    });

    private ExtraView GroupsView() => WithVoice(new(T("Групи", "Servers"), null, _guilds.Count > 0 ? [.. GroupLines(true)] : [new("none", T("Груп нема", "No servers"))], [])
        { Key = "groups", Start = "g" + (_guild ?? _saved.Guild), Back = _voice.Channel is null ? null : GoOwn });

    private ExtraView VoiceView()
    {
        var guild = _guilds.Find(g => g.Id == _guild);
        var lines = new List<ExtraLine>();
        bool shown = false, known = _guild is null || _voices.ContainsKey(_guild);
        foreach (var c in _guild is not null && _voices.TryGetValue(_guild, out var channels) ? channels : [])
        {
            bool here = c.Id == _voice.Channel;
            lines.Add(new(c.Id, c.Name) { Glyph = Speaker, Here = here, Note = (here ? _voice.People.Count : c.People) is > 0 and var n ? n.ToString() : "", Press = here ? null : () => Join(c.Id), Verb = T("Зайти", "Join") });
            if (here) { shown = true; lines.AddRange(People()); }
        }
        // Свій канал видно лише у своїй групі; особистий дзвінок ні до якої не належить.
        if (_voice.Channel is not null && !shown && _voice.Guild == _guild) lines.InsertRange(0, [new(_voice.Channel, _voice.Name.Length > 0 ? _voice.Name : T("Дзвінок", "Call")) { Glyph = Speaker, Here = true, Note = _voice.People.Count.ToString() }, .. People()]);
        if (lines.Count == 0) lines.Add(new("none", known ? T("Голосових каналів нема", "No voice channels") : T("Читаю…", "Reading…")));
        bool own = _own && _voice.Channel is not null;
        return WithVoice(new(guild?.Name ?? T("Дзвінок", "Call"), guild?.Initials, lines, [])
            { Key = "voice" + _guild, Up = (T("До груп", "To servers"), () => Go(Screen.Groups)), Back = own ? null : () => Go(Screen.Groups), Start = own ? "mute" : null });
    }

    private static string When(DateTime at) => at == default ? "" : at.Date == DateTime.Today ? at.ToString("HH:mm") : at.ToString("d MMM, HH:mm", Culture);

    private ExtraView ChatGroupsView()
    {
        List<ExtraLine> lines = [.. _recent.Talks.Select(t => new ExtraLine("r" + t.Channel, t.Name)
            { Face = t.Where.Length == 0, Glyph = "\uE8BD", Tint = t.Name, Note = t.Where, Unread = t.Unread, Press = () => OpenChat(t.Channel, t.Name, Screen.ChatGroups), Verb = T("Читати", "Read") })];
        int recent = lines.Count;
        lines.AddRange(GroupLines(false).Select((g, i) => i == 0 && recent > 0 ? g with { Rule = true } : g));
        if (lines.Count == 0) lines.Add(new("none", T("Чатів нема", "No chats")));
        return new(T("Чати", "Chats"), null, lines, []) { Key = "chats", Start = recent > 0 && _recent.Unread > 0 ? lines[0].Id : "g" + _saved.Guild, Other = (T("Голос", "Voice"), GoVoice) };
    }

    private ExtraView TextsView()
    {
        var guild = _guilds.Find(g => g.Id == _textGuild);
        List<ExtraLine> lines = _textGuild is null || !_texts.TryGetValue(_textGuild, out var texts) ? [new("wait", T("Читаю…", "Reading…"))]
            : texts.Count == 0 ? [new("none", T("Текстових каналів нема", "No text channels"))]
            : [.. texts.Select(c => new ExtraLine(c.Id, c.Name) { Glyph = "\uE8BD", Press = () => OpenChat(c.Id, "# " + c.Name, Screen.Texts), Verb = T("Читати", "Read") })];
        return new(guild?.Name ?? "Discord", guild?.Initials, lines, [])
            { Key = "texts" + _textGuild, Start = _chat?.Channel, Up = (T("До груп", "To servers"), () => Go(Screen.ChatGroups)), Back = () => Go(Screen.ChatGroups), Other = (T("Голос", "Voice"), GoVoice) };
    }

    private ExtraView ChatView(DiscordChat chat)
    {
        List<ExtraLine> lines = [.. chat.Messages.Select(m => new ExtraLine(m.Id, m.Author) { Body = m.Text, Note = When(m.At), Tint = m.AuthorId })];
        if (lines.Count == 0) lines.Add(new("none", chat.Read ? T("Повідомлень нема", "No messages") : T("Читаю…", "Reading…")));
        bool many = _chatFrom == Screen.Texts && _textGuild is not null && _texts.TryGetValue(_textGuild, out var all) && all.Count > 1;
        var from = _chatFrom;
        return new(chat.Name, null, lines, [new("reply", "\uE8A7", T("Відповісти в Discord", "Reply in Discord"), T("Відповісти в Discord", "Reply in Discord"), () => Reply(chat.Channel))])
            { Reading = true, Key = "chat" + chat.Channel, Start = "reply", Turn = many ? TurnChat : null, TurnName = T("Канал", "Channel"), Up = (T("Назад", "Back"), () => Go(from)), Back = () => Go(from), Other = (T("Голос", "Voice"), GoVoice) };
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
                Stage.Asking => new(name, T("Підтвердьте у вікні Discord", "Confirm in the Discord window"), ShowClient, Button: T("Показати Discord", "Show Discord")),
                Stage.Connecting when Asked => new(name, T("Увійдіть у Discord, далі PadHome під'єднається сама", "Sign in to Discord, then PadHome connects by itself"), ShowClient, Button: T("Показати Discord", "Show Discord")),
                _ => new(name, stage switch { Stage.Ready => T("Підключено", "Connected"), Stage.NotRunning => T("Discord не запущено", "Discord is not running"), _ => T("З'єднуюся…", "Connecting…") }, SignOut, Button: T("Від'єднати", "Disconnect"))
            };
            if (stage == Stage.SignedOut) yield return new(T("Доступ поки обмежений", "Access is limited for now"), T("Доки Discord не схвалить PadHome, під'єднатися можуть лише запрошені", "Until Discord approves PadHome, only invited users can connect"), null);
            if (stage == Stage.NotRunning && _silent) yield return new(T("Вікно Discord", "Discord window"), T("Discord не відповідає. Може, чекає на вхід", "Discord does not answer. It may need you to sign in"), ShowClient, Button: T("Показати Discord", "Show Discord"));
            yield return new(T("Відкривати Discord разом із PadHome", "Open Discord together with PadHome"), T("У фоні, без вікна", "In the background, without a window"), () => Flip(s => s.Autostart = !s.Autostart), () => _saved.Autostart);
            yield return new(T("Повідомлення поверх гри", "Messages over the game"), T("Те, про що сповіщає сам Discord", "Whatever Discord itself notifies about"), () => Flip(s => s.Notify = !s.Notify), () => _saved.Notify);
            if (_saved.Notify) yield return new(T("Показувати текст повідомлення", "Show the text of a message"), T("Інакше видно лише, хто написав", "Otherwise only who wrote is shown"), () => Flip(s => s.NotifyText = !s.NotifyText), () => _saved.NotifyText);
            yield return new(T("Хто зайшов у канал і вийшов", "Who joins and leaves the channel"), T("Коротко, поверх гри", "Briefly, over the game"), () => Flip(s => s.NotifyPeople = !s.NotifyPeople), () => _saved.NotifyPeople);
            yield return new(T("Кнопка мікрофона на DualSense", "Microphone button of DualSense"), T("Вимикає мікрофон у Discord і під час гри; через Bluetooth може не діяти", "Mutes you in Discord, also while playing; may not work over Bluetooth"), () => Flip(s => s.PadMic = !s.PadMic), () => _saved.PadMic);
        }
    }
}
