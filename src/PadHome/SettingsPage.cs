using System.Windows;
using System.Windows.Media;
using static PadHome.Lang;
using static PadHome.Paint;

namespace PadHome;

/// <summary>Налаштування: ліворуч розділи, праворуч вміст вибраного. Звідти можна зайти ще на крок глибше: у список вибору чи дії з одним пристроєм.</summary>
internal sealed class SettingsPage : Page
{
    /// <param name="Check">Пункт списку вибору: чи вибрано саме його.</param>
    /// <param name="On">Стан перемикача.</param>
    /// <param name="Button">Команда: рядок має кнопку з цим написом. Без неї натискання веде далі, тому стоїть стрілка.</param>
    /// <param name="Level">Повзунок, 0–100.</param>
    /// <param name="Slide">На скільки відсотків посунути повзунок.</param>
    /// <param name="Meter">Смужка, яку користувач не рухає, 0–100.</param>
    private sealed record Row(string Name, string Note = "", Func<string>? Value = null, Action? Press = null, Func<bool>? On = null, Func<int?>? Level = null, Func<bool>? Check = null, Func<string>? Button = null, Action<int>? Slide = null, Func<int>? Meter = null);

    private sealed record Part(string Id, string Glyph, string Name, Func<string> Note, Func<IEnumerable<Row>> Rows);
    /// <summary>Вкладений екран.</summary>
    private sealed record Sub(string Title, Func<string> Note, Func<IEnumerable<Row>> Rows);
    /// <summary>Остання плашка додає нову тему.</summary>
    private int ThemeCards => Themes.All.Count + 1;

    private readonly Action _changed, _redraw;
    private readonly Func<IStore, int> _games;
    private Part[]? _parts;
    private Row[]? _rows;
    private IStore[]? _stores;
    private Dictionary<string, ImageSource?> _icons = [];
    private int _part, _index, _from;
    private Sub? _sub;
    private bool _inside;              // вибір праворуч
    private string? _sure;             // що чекає другого натискання
    private double _scroll;
    private List<(string Id, string Name)> _outputs = [];
    private string? _output;
    private int? _volume, _padVolume;

    public SettingsPage(double width, double height, double k, Action changed, Action redraw, Func<IStore, int> games) : base(width, height, k)
    {
        (_changed, _redraw, _games) = (changed, redraw, games);
        var dispatcher = Application.Current.Dispatcher;
        Bluetooth.Changed += () => dispatcher.BeginInvoke(() => Reread("bluetooth"));
        PadSound.Changed += () => dispatcher.BeginInvoke(() => { _padVolume = PadSound.Percent; Reread("sound"); });
        PadCheck.Changed += () => dispatcher.BeginInvoke(() => Reread("sound"));
        Updates.Changed += () => dispatcher.BeginInvoke(() => { Reread("update"); Reread("stores"); });
    }

    /// <summary>Вміст розділу змінився сам, не від натискання.</summary>
    public void Reread(string part)
    {
        if (Now.Id != part) return;
        // Перелік пристроїв росте на очах: вибраний рядок лишається вибраним.
        var chosen = _rows?.ElementAtOrDefault(_index)?.Name;
        _rows = null;
        int same = Array.FindIndex(Rows, r => r.Name == chosen);
        _index = same >= 0 ? same : Math.Clamp(_index, 0, Math.Max(Count - 1, 0));
        _redraw();
    }

    private Part[] Parts => _parts ??=
    [
        new("sound", "\uE767", T("Звук", "Sound"), () => T("Гучність і куди виводити звук", "Volume and where the sound goes"), SoundRows),
        new("bluetooth", "\uE702", "Bluetooth", () => Bluetooth.Status.Length > 0 ? Bluetooth.Status : T("Пристрої, додані у Windows", "Devices added to Windows"), BluetoothRows),
        new("themes", "\uE771", T("Теми", "Themes"), () => T("Виберіть вигляд або додайте свій", "Choose a look or add your own"), () => []),
        new("screen", "\uE7F4", T("Екран", "Screen"), () => T("Заставка й HDR", "Screen saver and HDR"), ScreenRows),
        new("stores", "\uE719", T("Магазини", "Stores"), () => T("Підключені магазини", "Connected stores"), () => []),
        new("extras", "\uEA86", T("Розширення", "Extensions"), () => T("Додаткові вміння PadHome", "Extra abilities of PadHome"), ExtraRows),
        new("language", "\uE774", T("Мова", "Language"), () => T("Мова PadHome", "PadHome language"), LanguageRows),
        new("update", "\uE896", T("Оновлення", "Updates"), () => $"PadHome {Updates.Current}", UpdateRows)
    ];
    private Part Now => Parts[_part];
    private bool InThemes => _sub is null && Now.Id == "themes";
    private bool InStores => _sub is null && Now.Id == "stores";
    private bool Cards => InThemes || InStores;
    private Row[] Rows => _rows ??= [.. (_sub?.Rows ?? Now.Rows)()];
    /// <summary>Підключені магазини, чию програму встановлено.</summary>
    private IStore[] Connected => _stores ??= [.. Stores.Active];
    private int Count => InThemes ? ThemeCards : InStores ? Connected.Length + 1 : Rows.Length;

    // ---------- вміст ----------

    private IEnumerable<Row> SoundRows() =>
    [
        new(T("Гучність", "Volume"), Level: () => _volume, Slide: by => { Volume.Change(by); _volume = Volume.Percent; }),
        new(T("Вихід звуку", "Sound output"), Value: () => _outputs.FirstOrDefault(o => o.Id == _output).Name ?? T("нема", "none"), Press: () =>
        {
            if (_outputs.Count > 0) Open(new(T("Вихід звуку", "Sound output"), () => T("Куди виводити звук", "Where the sound goes"),
                () => _outputs.Select(o => new Row(o.Name, Press: () => { if (o.Id != _output) Volume.Use(o.Id); Refresh(); }, Check: () => o.Id == _output))), _outputs.FindIndex(o => o.Id == _output));
        }),
        .. PadRows()
    ];

    private IEnumerable<Row> PadRows()
    {
        bool on = Settings.Current.PadSound, ready = on && PadSound.Output is not null;
        yield return new(ready && PadSound.Headphones ? T("Навушники й мікрофон геймпада", "Controller headphones and microphone") : T("Динамік і мікрофон геймпада", "Controller speaker and microphone"),
            !on ? T("Для розмов у Discord, поки гра звучить у телевізорі", "For Discord calls while the game plays on the TV")
            : ready ? T("Для розмов: у Discord один раз виберіть DualSense", "For calls: choose DualSense in Discord once")
            : T("Під'єднайте геймпад кабелем USB: через Bluetooth не працює", "Connect the controller with a USB cable: it does not work over Bluetooth"),
            Press: () => { PadCheck.Stop(); PadSound.Use(!on); _rows = null; }, On: () => Settings.Current.PadSound);
        if (!ready) yield break;
        yield return new(T("Гучність геймпада", "Controller volume"), Level: () => _padVolume, Slide: by =>
        {
            if (PadSound.Output is not { } id || PadSound.Percent is not { } now) return;
            Volume.Set(id, now + by);
            _padVolume = PadSound.Percent;
        });
        Action check = () => { if (PadSound.Output is { } id) PadCheck.Start(id); };
        Func<string> button = () => T("Перевірити", "Check");
        string muted = T("Мікрофон вимкнено кнопкою на геймпаді", "The microphone is muted with the button on the controller");
        yield return PadCheck.State switch
        {
            PadCheck.Step.Playing => new(T("Програю звук…", "Playing a sound…"), T("Мікрофон слухає, чи чути його", "The microphone listens for it"), Press: check, Meter: () => 0),
            PadCheck.Step.Listening => new(PadCheck.Heard ? T("Динамік працює", "The speaker works") : PadSound.Headphones ? T("Чи був звук у навушниках?", "Did you hear it in the headphones?") : T("Мікрофон не почув динаміка", "The microphone did not hear the speaker"),
                PadSound.MicMuted ? muted : T("Тепер скажіть кілька слів", "Now say a few words"), Press: check, Meter: () => PadCheck.Level),
            PadCheck.Step.Silent => new(T("Мікрофон мовчить", "The microphone is silent"), PadSound.MicMuted ? muted : T("Від'єднайте кабель і під'єднайте знову", "Unplug the cable and plug it in again"), Press: check, Button: button),
            PadCheck.Step.Failed => new(T("Перевірити не вдалося", "The check failed"), T("Звук геймпада зайнято або його від'єднали", "The controller sound is in use or was unplugged"), Press: check, Button: button),
            _ => new(T("Перевірити геймпад", "Check the controller"), T("Програє звук і покаже, чи чує мікрофон", "Plays a sound and shows if the microphone hears you"), Press: check, Button: button)
        };
    }

    private IEnumerable<Row> BluetoothRows()
    {
        if (Bluetooth.Present is null) { yield return new(T("Читаю пристрої…", "Reading devices…")); yield break; }
        if (Bluetooth.Present is false) { yield return new(T("Bluetooth на цьому ПК не знайдено", "This PC has no Bluetooth")); yield break; }
        if (!Bluetooth.On) { yield return new(T("Bluetooth вимкнено", "Bluetooth is off"), Press: Bluetooth.TurnOn, Button: () => T("Увімкнути", "Turn on")); yield break; }
        yield return new(T("Додати пристрій", "Add a device"), T("Спершу ввімкніть на пристрої режим з'єднання", "Put the device in pairing mode first"), Press: () =>
        {
            Bluetooth.Search();
            Open(new(T("Додати пристрій", "Add a device"), SearchNote, FoundRows));
        });
        foreach (var d in Bluetooth.Paired)
            yield return new(d.Name, Value: () => d.Connected ? T("Під'єднано", "Connected") : T("Не під'єднано", "Not connected"), Press: () =>
            {
                Bluetooth.ClearStatus();
                Open(new(d.Name, () => d.Connected ? T("Під'єднано", "Connected") : T("Не під'єднано", "Not connected"), () =>
                    [Sure("bt" + d.Id, T("Видалити пристрій", "Remove the device"), T("Windows його забуде; щоб користуватися знову, треба буде додати", "Windows forgets it; add it again to use it"), () => { Bluetooth.Remove(d); Back(); })]));
            });
    }

    private static string SearchNote() => Bluetooth.Status.Length > 0 ? Bluetooth.Status : T("DualSense: тримайте Create і PS, доки світло не заблимає швидко", "DualSense: hold Create and PS until the light flashes quickly");

    private IEnumerable<Row> FoundRows()
    {
        if (Bluetooth.Code is { } code)
        {
            yield return new($"{T("Код збігається", "The code matches")}: {code}", Press: () => Bluetooth.Answer(true), Button: () => T("Так", "Yes"));
            yield return new(T("Код інший", "The code is different"), Press: () => Bluetooth.Answer(false), Button: () => T("Скасувати", "Cancel"));
            yield break;
        }
        foreach (var d in Bluetooth.Found) yield return new(d.Name, Button: () => T("Додати", "Add"), Press: () => Bluetooth.Pair(d.Id));
        yield return Bluetooth.Searching ? new(T("Шукаю пристрої поруч…", "Looking for devices nearby…")) : new(T("Пошук завершено", "Search finished"), Press: Bluetooth.Search, Button: () => T("Шукати ще", "Search again"));
    }

    private void OpenStore(int i)
    {
        if (i >= Connected.Length) { Open(new(T("Підключити магазин", "Connect a store"), () => T("Модулі, які є в PadHome", "Modules that PadHome has"), FreeStores)); return; }
        var store = Connected[i];
        Open(new(store.Name, () => StoreNote(store), () =>
        [
            new(T("Магазин", "Store"), Press: store.Open, Button: () => T("Відкрити", "Open")),
            .. store is IAccountStore account ? AccountRows(account) : [],
            ModuleRow(store),
            Sure("store" + store.Id, T("Видалити модуль", "Remove the module"), T("Ігри зникнуть з PadHome, але лишаться на ПК; модуль можна підключити знову", "The games leave PadHome but stay on the PC; you can connect the module again"),
                () => { Back(); Save(s => { if (!s.StoresOff.Contains(store.Id)) s.StoresOff.Add(store.Id); }); })
        ]));
    }

    private static Row ModuleRow(IStore store)
    {
        string name = $"{T("Модуль", "Module")} {Modules.Of(store)?.Version}";
        if (Updates.Busy && Updates.Status.Length > 0) return new(name, Updates.Status);
        if (Updates.ModuleFor(store) is { } release)
            return new(name, $"{T("Є новий", "New")}: {release.Version}{(release.News(T("uk", "en") == "uk") is { Length: > 0 } news ? " · " + news[0] : "")}",
                Press: () => Updates.InstallModule(release, () => Application.Current.Dispatcher.BeginInvoke(() => Application.Current.Shutdown())), Button: () => T("Оновити", "Update"));
        return new(name, Modules.FellBack(store) ? T("Новіший не запустився, працює попередній", "The newer one did not start, the previous one works")
            : T("Оновлюється окремо від PadHome", "Updates separately from PadHome"), Press: Updates.Check, Button: () => T("Перевірити", "Check"));
    }

    private string StoreNote(IStore store) => Accounts.Of(store) is { SignedIn: true, Games.Count: > 0 } a
        ? $"{T("Ігор на акаунті", "Games on the account")}: {a.Games.Count}, {T("встановлено", "installed")}: {_games(store)}" : $"{T("Ігор у бібліотеці", "Games in the library")}: {_games(store)}";

    private IEnumerable<Row> AccountRows(IAccountStore store)
    {
        var state = Accounts.Of(store);
        string name = T("Акаунт", "Account"), date = state.UpdatedAt is { } at ? at.ToString(at.Date == DateTime.Today ? "HH:mm" : "d MMMM, HH:mm", Lang.Culture) : "";
        if (!state.SignedIn)
        {
            yield return new(name, state.Error.Length > 0 ? state.Error : T("Увійдіть, щоб бачити всі свої ігри, а не лише встановлені", "Sign in to see all your games, not only the installed ones"), Press: () => Accounts.SignIn(store), Button: () => T("Увійти", "Sign in"));
            yield break;
        }
        if (state.Expired) yield return new(name, $"{store.Name} {T("завершив вхід", "has ended the session")}", Press: () => Accounts.SignIn(store), Button: () => T("Увійти ще раз", "Sign in again"));
        yield return new(state.Expired ? T("Забути акаунт", "Forget the account") : name, state.Expired ? T("Стерти список ігор із цього ПК", "Erase the list of games from this PC") : T("Ви ввійшли", "You are signed in"), Press: () => Accounts.SignOut(store), Button: () => T("Вийти", "Sign out"));
        foreach (var option in store.Options) yield return new(option.Name, option.Note, Press: () => Accounts.Toggle(store, option), On: () => Accounts.IsOn(store, option));
        yield return new(T("Список ігор", "List of games"), state.Busy ? T("Читаю…", "Reading…") : state.Error.Length > 0 ? state.Error : date.Length > 0 ? $"{T("Оновлено", "Updated")} {date}" : "",
            Press: state.Busy ? null : () => { Accounts.Refresh(store); Achievements.Refresh(); }, Button: state.Busy ? null : () => T("Оновити", "Refresh"));
    }

    private void OpenTheme(ThemeSpec theme)
    {
        bool standard = theme.Id == Themes.Standard;
        Row use = new(T("Використовувати цю тему", "Use this theme"), Press: () => { if (theme.Id != Themes.Current.Id) Save(s => s.Theme = theme.Id); }, Check: () => theme.Id == Themes.Current.Id);
        Open(new(Themes.NameOf(theme), () => standard ? T("Колір і режим такі, як у Windows", "Colour and mode follow Windows") : theme.Author, () => standard
            ? [use, new(T("Колір і режим Windows", "Windows colour and mode"), WindowsColors.Now.Light ? T("Зараз світлий режим", "Light mode now") : T("Зараз темний режим", "Dark mode now"),
                Press: () => Games.Open("ms-settings:colors"), Button: () => T("Змінити", "Change"))]
            : [use, Sure("theme" + theme.Id, T("Видалити тему", "Delete the theme"), T("Тека теми піде в кошик Windows", "The theme folder goes to the Recycle Bin"),
                () => { Themes.Remove(theme); Back(); Save(s => { if (s.Theme == theme.Id) s.Theme = Themes.Standard; }); })]));
    }

    private IEnumerable<Row> FreeStores()
    {
        var free = Stores.All.Where(s => !Connected.Contains(s)).ToList();
        if (free.Count == 0) yield return new(T("Усі модулі вже підключено", "All modules are connected"));
        foreach (var s in free)
            yield return s.Client is null ? new(s.Name, T("Програму магазину не встановлено на цьому ПК", "The store app is not installed on this PC"))
                : new(s.Name, Button: () => T("Підключити", "Connect"), Press: () => { Back(); Save(c => c.StoresOff.Remove(s.Id)); });
    }

    private void OpenExtra(IExtra e) => Open(new(e.Name, () => e.About, () =>
    [
        new(T("Увімкнено", "On"), T("Значок правіше «Пуску»", "An icon to the right of Start"), Press: () => { Extras.Switch(e, !Extras.IsOn(e)); Save(_ => { }); }, On: () => Extras.IsOn(e)),
        .. Extras.IsOn(e) ? e.Options.Select(o => new Row(o.Name, o.Note, Press: o.Press is { } act ? () => { act(); _rows = null; } : null, On: o.On, Button: o.Button is { } text ? () => text : null)) : []
    ]));

    private IEnumerable<Row> ExtraRows() =>
    [
        .. Extras.All.Select(e => e.Client is null ? new Row(e.Name, T("Програму не встановлено на цьому ПК", "The app is not installed on this PC"))
            : new Row(e.Name, e.About, Value: () => Extras.IsOn(e) ? T("Увімкнено", "On") : T("Вимкнено", "Off"), Press: () => OpenExtra(e))),
        .. Extensions.All.Select(e => new Row(Extensions.NameOf(e), e.Author, Press: () => Save(s => { if (!s.ExtensionsOff.Remove(e.Id)) s.ExtensionsOff.Add(e.Id); }), On: () => Extensions.IsOn(e))),
        new(T("Додати розширення", "Add an extension"), T("Відкриється тека: покладіть туди розширення або .zip і поверніться", "A folder opens: put the extension or a .zip there and come back"), Press: Extensions.OpenFolder, Button: () => T("Відкрити теку", "Open folder"))
    ];

    /// <summary>Встановлені ігри, за назвою.</summary>
    public Func<IReadOnlyList<Game>> Library { get; set; } = () => [];

    private static string CountOf(int n) => n == 0 ? T("Вимкнено", "Off") : T(n % 10 == 1 && n % 100 != 11 ? $"{n} гра" : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? $"{n} гри" : $"{n} ігор", n == 1 ? "1 game" : $"{n} games");

    /// <summary>Лише коли екран уміє HDR.</summary>
    private IEnumerable<Row> HdrRows()
    {
        if (Hdr.State() is not { } on) yield break;
        yield return new(T("HDR під час гри", "HDR while playing"), T("PadHome вмикає HDR перед грою й вимикає після неї", "PadHome turns HDR on before a game and off after it"), Value: () => CountOf(Library().Count(g => Settings.Current.HdrGames.Contains(g.Id))), Press: () =>
            Open(new(T("HDR під час гри", "HDR while playing"), () => T("Увімкніть для ігор, що підтримують HDR", "Turn it on for games that support HDR"), () => Library().Select(g => new Row(g.Name, g.Store,
                Press: () => { var list = Settings.Current.HdrGames; if (!list.Remove(g.Id)) list.Add(g.Id); Settings.Current.Save(); }, On: () => Settings.Current.HdrGames.Contains(g.Id))))));
        yield return new(T("HDR у Windows", "HDR in Windows"), on ? T("Зараз увімкнено. Яскравість, автоматичний HDR", "On now. Brightness, Auto HDR") : T("Зараз вимкнено. Яскравість, автоматичний HDR", "Off now. Brightness, Auto HDR"), Press: () => Games.Open("ms-settings:display-hdr"), Button: () => T("Відкрити", "Open"));
    }

    private static string Minutes(int m) => m == 0 ? T("Ніколи", "Never") : $"{m} {T("хв", "min")}";
    private IEnumerable<Row> ScreenRows() =>
    [
        new(T("Заставка", "Screen saver"), T("Картини ваших ігор і годинник, лише на екранах PadHome", "Art of your games and a clock, only over PadHome itself"), Value: () => Minutes(Settings.Current.SaverMinutes), Press: () =>
        {
            int[] choices = [0, 5, 10, 20, 30];
            Open(new(T("Заставка", "Screen saver"), () => T("Через скільки з'являється", "When it appears"),
                () => choices.Select(m => new Row(Minutes(m), Press: () => { Settings.Current.SaverMinutes = m; Settings.Current.Save(); }, Check: () => Settings.Current.SaverMinutes == m))), Array.IndexOf(choices, Settings.Current.SaverMinutes));
        }),
        .. HdrRows()
    ];

    private IEnumerable<Row> LanguageRows() => new[] { ("auto", T("Як у Windows", "Same as Windows")), ("uk", "Українська"), ("en", "English") }
        .Select(l => new Row(l.Item2, Press: () => Save(s => s.Language = l.Item1), Check: () => Settings.Current.Language == l.Item1));

    /// <summary>Дія, яку треба підтвердити другим натисканням.</summary>
    private Row Sure(string id, string name, string note, Action act) =>
        new(name, note, Press: () => { if (_sure == id) { _sure = null; act(); } else _sure = id; }, Button: () => _sure == id ? T("Натисніть ще раз", "Press again") : T("Видалити", "Remove"));

    private IEnumerable<Row> UpdateRows()
    {
        // Перевірка й стан в одному рядку: окремого меню для неї не треба.
        Func<string>? check = Updates.Busy ? null : () => T("Перевірити", "Check");
        Action? run = Updates.Busy ? null : Updates.Check;
        string at = Updates.CheckedAt is { } time ? $"{T("Перевірено о", "Checked at")} {time:HH:mm}" : T("Ще не перевіряли", "Not checked yet");
        if (Updates.Available is { } release)
        {
            string name = $"{T("Нова версія", "New version")} {release.Version}";
            if (Updates.Status.Length > 0) yield return new(Updates.Status);
            if (!Updates.Busy)
                yield return Updates.CanInstall
                    ? new(name, T("PadHome перезапуститься, відкриті ігри не закриються", "PadHome restarts, open games stay open"), Press: Updates.Install, Button: () => T("Оновити", "Update"))
                    : new(name, T("Ця копія PadHome сама оновитися не може", "This copy of PadHome cannot update itself"), Press: () => Games.Open(release.Page), Button: () => T("Відкрити сторінку", "Open the page"));
            foreach (var line in release.News(Lang.T("uk", "en") == "uk")) yield return new("•  " + line);
            if (!Updates.Busy) yield return new(T("Перевірка оновлень", "Update check"), at, Press: run, Button: check);
        }
        else yield return new(Updates.Status.Length > 0 ? Updates.Status : Updates.CheckedAt is null ? T("Перевірка оновлень", "Update check") : T("У вас остання версія", "You have the latest version"), at, Press: run, Button: check);
    }

    private void Save(Action<Settings> change) { change(Settings.Current); Settings.Current.Save(); _changed(); }

    /// <summary>Мова, перелік тем, магазинів чи розширень могли змінитися.</summary>
    public void Rebuild() { _parts = null; _rows = null; _stores = null; _index = Math.Clamp(_index, 0, Math.Max(Count - 1, 0)); }

    // ---------- керування ----------

    public override (string, string)[] Hints => !_inside
        ? [("✕", T("Відкрити", "Open")), ("○", T("Вийти з налаштувань", "Leave settings"))]
        : [.. !Cards && Rows.ElementAtOrDefault(_index) is { Level: not null } ? [("◂ ▸", T("Змінити", "Change"))] : Cards || Rows.ElementAtOrDefault(_index)?.Press is not null ? [("✕", T("Вибрати", "Select"))] : Array.Empty<(string, string)>(),
            ("○", _sub is null ? T("До розділів", "Back to sections") : T("Назад", "Back"))];

    public override void Enter() { Show(0); _inside = false; Rebuild(); Refresh(); }
    public override void Exit() { Bluetooth.StopSearch(); PadCheck.Stop(); }

    /// <summary>Те, що могло змінитися й поза PadHome.</summary>
    public void Refresh()
    {
        _outputs = Volume.Outputs(); _output = Volume.CurrentOutput; _volume = Volume.Percent; _padVolume = PadSound.Percent;
        if (Now.Id == "bluetooth") Bluetooth.Refresh();
    }

    private void Show(int part)
    {
        Bluetooth.StopSearch();
        PadCheck.Stop();
        (_part, _sub, _rows, _index, _scroll, _sure) = (part, null, null, 0, 0, null);
        Unwheel();
        if (Now.Id == "bluetooth") { Bluetooth.ClearStatus(); Bluetooth.Refresh(); }
    }

    private void Open(Sub sub, int at = 0) { _from = _index; (_sub, _rows, _index, _scroll, _sure) = (sub, null, Math.Max(at, 0), 0, null); Unwheel(); }

    /// <summary>На крок назад.</summary>
    private void Back()
    {
        _sure = null;
        if (_sub is null) { _inside = false; return; }
        Bluetooth.StopSearch();
        Unwheel();
        (_sub, _rows) = (null, null);
        _index = Math.Clamp(_from, 0, Math.Max(Count - 1, 0));
    }

    private void GoInside()
    {
        if (Count == 0) return;
        _inside = true;
        _index = InThemes ? Math.Max(Themes.All.ToList().FindIndex(t => t.Id == Themes.Current.Id), 0) : Cards ? 0 : Math.Max(Array.FindIndex(Rows, r => r.Check?.Invoke() == true), 0);
    }

    public override object Selection => (_inside, _part, _index, _sub, _volume, _padVolume);

    public override Leave Do(PadEvent e)
    {
        if (e != PadEvent.Accept) _sure = null;
        if (!_inside)
        {
            switch (e)
            {
                case PadEvent.Up when _part == 0: return Edge(Move.Up);
                case PadEvent.Up: Show(_part - 1); break;
                case PadEvent.Down: if (_part < Parts.Length - 1) Show(_part + 1); break;
                case PadEvent.Left: return Edge(Move.Left);
                case PadEvent.Right or PadEvent.Accept: GoInside(); break;
                case PadEvent.Back: return Leave.Back;
            }
            return Leave.Stay;
        }
        switch (e)
        {
            case PadEvent.Back: Back(); break;
            case PadEvent.Accept: Press(_index); break;
            case PadEvent.Up or PadEvent.Down or PadEvent.Left or PadEvent.Right when Cards:
                var next = GridMove.Go(_index, e switch { PadEvent.Up => Move.Up, PadEvent.Down => Move.Down, PadEvent.Left => Move.Left, _ => Move.Right }, Count, Columns);
                if (next is { } at) _index = at; else Back();
                break;
            case PadEvent.Up: _index = Math.Max(_index - 1, 0); break;
            case PadEvent.Down: _index = Math.Min(_index + 1, Rows.Length - 1); break;
            case PadEvent.Left or PadEvent.Right when Rows[_index].Slide is not null: Rows[_index].Slide!(e == PadEvent.Left ? -5 : 5); break;
            case PadEvent.Left: Back(); break;
        }
        return Leave.Stay;
    }

    private void Press(int i)
    {
        if (InStores) OpenStore(i);
        else if (!InThemes) Rows[i].Press?.Invoke();
        else if (i >= Themes.All.Count) Themes.OpenFolder();
        else OpenTheme(Themes.All[i]);
    }

    public override Hover? Under(Point p)
    {
        if (BackBox.Contains(p)) return new("back", BackBox, 23 * K);
        if (_sub is not null && StepBox.Contains(p)) return new("step", StepBox, 20 * K);
        for (int i = 0; i < Parts.Length; i++) if (PartBox(i).Contains(p)) return new(("part", i), PartBox(i), Round(16));
        if (!List.Contains(p)) return null;
        // Рядок, який лише щось повідомляє, не кнопка.
        for (int i = 0; i < Count; i++) if (Box(i).Contains(p)) return Cards || Rows[i].Press is not null || Rows[i].Level is not null ? new(("row", _part, i), Box(i), Cards ? Round(12) : Round(14)) : null;
        return null;
    }

    public override Leave Click(Point p)
    {
        if (BackBox.Contains(p)) return Leave.Back;
        if (_sub is not null && StepBox.Contains(p)) { Back(); return Leave.Stay; }
        for (int i = 0; i < Parts.Length; i++) if (PartBox(i).Contains(p)) { Show(i); _inside = false; return Leave.Stay; }
        if (!List.Contains(p)) return Leave.Stay;
        for (int i = 0; i < Count; i++)
        {
            var box = Box(i);
            if (!box.Contains(p)) continue;
            if (_index != i) _sure = null;
            (_inside, _index) = (true, i);
            if (Cards || Rows[i].Level is null) Press(i);
            else if (Rows[i].Level!() is { } now && Bar(box) is var bar && p.X >= bar.X - 12 * K && p.X <= bar.Right + 12 * K) Rows[i].Slide?.Invoke((int)Math.Round(Math.Clamp((p.X - bar.X) / bar.Width, 0, 1) * 100) - now);
            return Leave.Stay;
        }
        return Leave.Stay;
    }

    // ---------- розташування ----------

    private const double Top = 176, Bottom = 800, PartPitch = 78, RowPitch = 84;
    private const int Columns = 4;
    private static double PanelX => Left + 400;
    private static double PanelW => 1500 - PanelX;
    private static double CardW => (PanelW - 60 - 3 * 20) / Columns;
    private static double CardH => CardW * 9 / 16;
    private static double CardPitch => CardH + 48;

    private Rect BackBox => Place(Left, SideMenu ? 72 : 110, 46, 46);
    /// <summary>Вихід із вкладеного екрана. У самому розділі її нема: решту розділів видно ліворуч.</summary>
    private Rect StepBox => Place(PanelX + 20, Top + 13, 40, 40);
    private Rect PartBox(int i) => Place(Left, Top + i * PartPitch, 370, 70);
    /// <summary>Видима частина праворуч, під поясненням розділу.</summary>
    private Rect List => Place(PanelX, Top + 56, PanelW, Bottom - Top - 60);

    private Rect Box(int i)
    {
        var r = Cards ? Place(PanelX + 30 + i % Columns * (CardW + 20), Top + 78 + i / Columns * CardPitch, CardW, CardH) : Place(PanelX + 18, Top + 72 + i * RowPitch, PanelW - 36, 76);
        r.Y -= _scroll;
        return r;
    }

    private Rect Bar(Rect row) => new(row.Right - 330 * K, row.Y + row.Height / 2 - 4 * K, 230 * K, 8 * K);

    private const double Room = Bottom - Top - 88;
    private double Pitch => Cards ? CardPitch : RowPitch;
    protected override (double At, double End) Scrolled => (_scroll, Math.Max((Cards ? (Count + Columns - 1) / Columns : Count) * Pitch - Room, 0) * K);
    private double TargetScroll() => ScrollTo(_inside ? Math.Clamp(((Cards ? _index / Columns : _index) * Pitch - (Room - Pitch) / 2) * K, 0, Scrolled.End) : 0);
    public override void Wheel(Point p, double by) { if (List.Contains(p)) base.Wheel(p, by); }

    // ---------- малювання ----------

    private static readonly Brush Heard = Solid(0x4C, 0xC3, 0x8A);

    private readonly Glide _outline = new();

    public override bool Step(double dt) => Slide(ref _scroll, TargetScroll(), dt) | _outline.Step(_inside && Count > 0 ? Box(_index) : PartBox(_part), Focused, dt);

    public override void Draw(DrawingContext dc)
    {
        var back = BackBox;
        dc.DrawEllipse(PanelGlass, new Pen(Focus, 1.5 * K), new Point(back.X + back.Width / 2, back.Y + back.Height / 2), back.Width / 2, back.Height / 2);
        Write(dc, "\uE72B", back.X + back.Width / 2, back.Y + 13 * K, 20 * K, Fore, Glyphs, center: true);
        Write(dc, T("Налаштування", "Settings"), back.Right + 18 * K, back.Y - 6 * K, 44 * K, Fore, Light);

        for (int i = 0; i < Parts.Length; i++)
        {
            var b = PartBox(i);
            bool here = i == _part;
            dc.DrawRoundedRectangle(here ? Focus : PanelGlass, null, b, Round(16), Round(16));
            // Кольорові значки, як плитки в «Пуску».
            var chip = new Rect(b.X + 12 * K, b.Y + 12 * K, 46 * K, 46 * K);
            dc.DrawRoundedRectangle(Tiles[i % Tiles.Length], null, chip, Round(12), Round(12));
            Icon(dc, Parts[i].Glyph, chip.X + chip.Width / 2, chip.Y + 11 * K, 24 * K, White);
            var name = Layout(Parts[i].Name, 20 * K, here ? Fore : Dim, Font, b.Width - 110 * K, 1);
            dc.DrawText(name, new Point(chip.Right + 18 * K, b.Y + (b.Height - name.Height) / 2));
            if (here) Write(dc, "\uE76C", b.Right - 34 * K, b.Y + 27 * K, 16 * K, Fore, Glyphs);
        }

        dc.DrawRoundedRectangle(PanelGlass, null, Place(PanelX, Top, PanelW, Bottom - Top), Round(20), Round(20));
        double x = (PanelX + 30) * K;
        if (_sub is { } sub)
        {
            var step = StepBox;
            dc.DrawEllipse(Focus, null, new Point(step.X + step.Width / 2, step.Y + step.Height / 2), step.Width / 2, step.Height / 2);
            Write(dc, "\uE72B", step.X + step.Width / 2, step.Y + 11 * K, 18 * K, Fore, Glyphs, center: true);
            x = step.Right + 14 * K;
            var title = Layout($"{sub.Title}   ", 18 * K, Fore, Font, 420 * K, 1);
            dc.DrawText(title, new Point(x, (Top + 24) * K));
            x += title.WidthIncludingTrailingWhitespace + 8 * K;
        }
        Write(dc, (_sub?.Note ?? Now.Note)(), x, (Top + 24) * K, 18 * K, Dim, Font, max: (PanelX + PanelW - 30) * K - x);

        dc.PushClip(new RectangleGeometry(List));
        if (InThemes) DrawThemes(dc); else if (InStores) DrawStores(dc); else for (int i = 0; i < Rows.Length; i++) DrawRow(dc, i);
        if (_inside) Outline(dc, _outline, Cards ? Round(12) : Round(14));
        dc.Pop();
        if (!_inside) Outline(dc, _outline, Round(16));
    }

    private void DrawThemes(DrawingContext dc)
    {
        for (int i = 0; i < Themes.All.Count; i++)
        {
            var b = Box(i); var theme = Themes.All[i];
            bool used = theme.Id == Themes.Current.Id;
            dc.PushClip(new RectangleGeometry(b, Round(12), Round(12)));
            ThemePreview.Draw(dc, theme, b);
            dc.Pop();
            dc.DrawRoundedRectangle(null, new Pen(Focus, 1.5 * K), b, Round(12), Round(12));
            double x = b.X + 2 * K;
            if (used)
            {
                dc.DrawEllipse(ButtonFill, null, new Point(x + 10 * K, b.Bottom + 21 * K), 10 * K, 10 * K);
                Write(dc, "\uE73E", x + 10 * K, b.Bottom + 15 * K, 12 * K, ButtonInk, Glyphs, center: true);
                x += 28 * K;
            }
            string by = theme.Author is { Length: > 0 } a && a != "PadHome" ? $" · {a}" : "";
            Write(dc, Themes.NameOf(theme) + by, x, b.Bottom + 9 * K, 17 * K, used || _inside && i == _index ? Fore : Dim, Font, max: b.Right - x);
        }
        DrawAdd(dc, Themes.All.Count, T("Додати тему", "Add a theme"));
    }

    private void DrawAdd(DrawingContext dc, int i, string name)
    {
        var b = Box(i);
        dc.DrawRoundedRectangle(PanelGlass, new Pen(Dim, 1.5 * K) { DashStyle = DashStyles.Dash }, b, Round(12), Round(12));
        Write(dc, "\uE710", b.X + b.Width / 2, b.Y + b.Height / 2 - 18 * K, 36 * K, Fore, Glyphs, center: true);
        Write(dc, name, b.X + 2 * K, b.Bottom + 9 * K, 17 * K, _inside && i == _index ? Fore : Dim, Font, max: b.Width);
    }

    private void DrawStores(DrawingContext dc)
    {
        for (int i = 0; i < Connected.Length; i++)
        {
            var b = Box(i); var store = Connected[i];
            dc.DrawRoundedRectangle(Tiles[Math.Abs(StableHash(store.Id)) % Tiles.Length], null, b, Round(12), Round(12));
            if (!_icons.TryGetValue(store.Id, out var icon)) _icons[store.Id] = icon = store.Client is { } exe ? Apps.FileIcon(exe) : null;
            if (icon is not null) dc.DrawImage(icon, new Rect(b.X + b.Width / 2 - 32 * K, b.Y + b.Height / 2 - 32 * K, 64 * K, 64 * K));
            bool fresh = Updates.ModuleFor(store) is not null;
            Write(dc, store.Name, b.X + 2 * K, b.Bottom + 9 * K, 17 * K, _inside && i == _index ? Fore : Dim, Font, max: b.Width);
            Write(dc, $"{T("Модуль", "Module")} {Modules.Of(store)?.Version}{(fresh ? " · " + T("є новий", "new one") : "")}", b.X + 2 * K, b.Bottom + 33 * K, 14 * K, fresh ? Fore : Dim, Font, max: b.Width);
        }
        DrawAdd(dc, Connected.Length, T("Підключити", "Connect"));
    }

    private void DrawRow(DrawingContext dc, int i)
    {
        var b = Box(i); var row = Rows[i];
        bool on = Focused && _inside && i == _index;
        if (on) dc.DrawRoundedRectangle(Focus, null, b, Round(14), Round(14));
        else if (i < Rows.Length - 1) dc.DrawRectangle(Focus, null, new Rect(b.X + 16 * K, b.Bottom + 3 * K, b.Width - 32 * K, 1 * K));
        bool plain = row.Press is null && row.Level is null;   // рядок лише повідомляє: місце праворуч вільне
        var name = Layout(row.Name, 20 * K, Fore, Font, plain ? b.Width - 36 * K : 520 * K, plain ? 2 : 1);
        var note = row.Note.Length > 0 ? Layout(row.Note, 15 * K, Dim, Font, (row.Value?.Invoke() is { Length: > 0 } || row.Button is not null || row.Meter is not null ? 600 : 800) * K, 1) : null;
        double y = b.Y + (b.Height - name.Height - (note?.Height + 2 * K ?? 0)) / 2, right = b.Right - 20 * K, middle = b.Y + b.Height / 2;
        dc.DrawText(name, new Point(b.X + 18 * K, y));
        if (note is not null) dc.DrawText(note, new Point(b.X + 18 * K, y + name.Height + 2 * K));

        if (row.On is { } state)
        {
            bool yes = state();
            var pill = new Rect(right - 58 * K, middle - 16 * K, 58 * K, 32 * K);
            dc.DrawRoundedRectangle(yes ? ButtonFill : null, new Pen(yes ? ButtonFill : Dim, 2 * K), pill, 16 * K, 16 * K);
            dc.DrawEllipse(yes ? ButtonInk : Dim, null, new Point(yes ? pill.Right - 16 * K : pill.X + 16 * K, middle), 9 * K, 9 * K);
        }
        else if (row.Level is { } level)
        {
            var bar = Bar(b);
            if (level() is not { } percent) { Write(dc, T("нема звуку", "no sound"), right, middle - 13 * K, 19 * K, Dim, Font, right: true); return; }
            dc.DrawRoundedRectangle(on ? Dim : Focus, null, bar, 4 * K, 4 * K);
            dc.DrawRoundedRectangle(ButtonFill, null, new Rect(bar.X, bar.Y, bar.Width * percent / 100, bar.Height), 4 * K, 4 * K);
            dc.DrawEllipse(ButtonFill, null, new Point(bar.X + bar.Width * percent / 100, middle), 10 * K, 10 * K);
            Write(dc, $"{percent}%", right, middle - 13 * K, 19 * K, Fore, Font, right: true);
        }
        else if (row.Meter is { } meter)
        {
            var bar = new Rect(right - 300 * K, middle - 4 * K, 300 * K, 8 * K);
            dc.DrawRoundedRectangle(on ? Dim : Focus, null, bar, 4 * K, 4 * K);
            dc.DrawRoundedRectangle(Heard, null, new Rect(bar.X, bar.Y, bar.Width * meter() / 100, bar.Height), 4 * K, 4 * K);
        }
        else if (row.Check is { } check)
        {
            var center = new Point(right - 13 * K, middle);
            dc.DrawEllipse(check() ? ButtonFill : null, new Pen(check() ? ButtonFill : Dim, 2 * K), center, 12 * K, 12 * K);
            if (check()) Write(dc, "\uE73E", center.X, middle - 7 * K, 14 * K, ButtonInk, Glyphs, center: true);
        }
        else if (row.Button is { } button)
        {
            var label = Layout(button(), 17 * K, on ? ButtonInk : Fore, Font, 260 * K, 1);
            var pill = new Rect(right - label.Width - 44 * K, middle - 20 * K, label.Width + 44 * K, 40 * K);
            dc.DrawRoundedRectangle(on ? ButtonFill : Focus, on ? null : new Pen(Dim, 1.2 * K), pill, Math.Min(Round(20), 20 * K), Math.Min(Round(20), 20 * K));
            dc.DrawText(label, new Point(pill.X + 22 * K, middle - label.Height / 2));
        }
        else if (row.Press is not null)
        {
            Write(dc, "\uE76C", right - 14 * K, middle - 7 * K, 14 * K, on ? Fore : Dim, Glyphs);
            if (row.Value?.Invoke() is { Length: > 0 } text) { var value = Layout(text, 19 * K, on ? Fore : Dim, Font, 380 * K, 1); dc.DrawText(value, new Point(right - 30 * K - value.Width, middle - value.Height / 2)); }
        }
    }
}
