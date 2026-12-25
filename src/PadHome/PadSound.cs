using System.IO;

namespace PadHome;

/// <summary>
/// Динамік, гніздо навушників і мікрофон DualSense, під'єднаного кабелем. Windows бачить їх сама, але динамік мовчить, доки його не ввімкнути командою,
/// мікрофон не працює, поки той самий геймпад під'єднано ще й через Bluetooth, а основний вихід звуку Windows перемикає на геймпад.
/// </summary>
internal static class PadSound
{
    private const int FirstVolume = 60;
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(2), Fresh = TimeSpan.FromSeconds(15), Settle = TimeSpan.FromSeconds(6);

    private static readonly SemaphoreSlim Now = new(0, 1);
    private static readonly PadNews News = new();
    private static OutputGuard _guard = new(null);
    private static string? _path;
    private static long _arrived, _ticked;
    private static int _drops, _turn;
    private static bool _worked, _told;
    private static volatile bool _plugged, _again;

    /// <summary>Вихід звуку геймпада; null без кабелю.</summary>
    public static string? Output { get; private set; }
    public static bool Headphones { get; private set; }
    public static bool MicMuted { get; private set; }
    public static int? Percent => Output is { } id ? Volume.PercentOf(id) : null;

    /// <summary>Не з потоку інтерфейсу.</summary>
    public static event Action? Changed;
    /// <summary>Геймпад під'єднали кабелем, звук готовий і геймпадом користуються. Під час запуску PadHome не повідомляє.</summary>
    public static event Action? Ready;
    /// <summary>Запам'ятати вихід звуку. Не з потоку інтерфейсу.</summary>
    public static event Action<string>? Keep;

    public static async Task RunAsync(CancellationToken stop)
    {
        _guard = new(Settings.Current.PadSoundOutput);
        bool first = true;
        while (!stop.IsCancellationRequested)
        {
            try { if (Native.SessionOnScreen) await TickAsync(first, stop).ConfigureAwait(false); first = false; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex) { Log.Write($"Звук геймпада: {ex.Message}"); }
            try { await Now.WaitAsync(Pause, stop).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    public static void Use(bool on)
    {
        Settings.Current.PadSound = on;
        Settings.Current.Save();
        Log.Write($"Звук геймпада: {(on ? "увімкнено" : "вимкнено")}");
        Wake();
    }

    /// <summary>Геймпад щойно з'явився на кабелі. Швидке перепід'єднання інакше можна й не помітити.</summary>
    public static void Plugged() { _plugged = true; Wake(); }

    /// <summary>На геймпаді щось натиснули. З потоку геймпада.</summary>
    public static void Used(bool here) { if (News.Used(TimeSpan.FromMilliseconds(Environment.TickCount64), here)) Ready?.Invoke(); }

    /// <summary>Надіслати команду ще раз: гра чи Steam могли перемкнути звук геймпада.</summary>
    public static void Again() { _again = true; Wake(); }

    private static void Wake()
    {
        try { if (Now.CurrentCount == 0) Now.Release(); }
        catch (SemaphoreFullException) { }   // уже розбудили
    }

    /// <summary>Старіші DualSense звуться просто Wireless Controller.</summary>
    public static string? Find(List<(string Id, string Name)> devices) => devices.FirstOrDefault(d => d.Name.Contains("Wireless Controller", StringComparison.OrdinalIgnoreCase)).Id;

    private static async Task TickAsync(bool first, CancellationToken stop)
    {
        long now = Environment.TickCount64;
        bool slept = _ticked != 0 && now - _ticked > 30_000;   // після сну Windows вибирає вихід заново
        _ticked = now;
        var outputs = Volume.Outputs();
        var output = Find(outputs);
        bool on = Settings.Current.PadSound, plugged = _plugged, again = _again;
        _plugged = _again = false;
        if (output is null) _path = null;
        if (output is null || !on) News.Gone();
        if (on && output is not null && (!_worked || slept || Output is null))
        {
            _arrived = now; _drops = 0; _told = first;
            if (Volume.PercentOf(output) == 0) Volume.Set(output, FirstVolume);   // Windows починає з нуля
        }
        else if (plugged) { _arrived = now; _drops = 0; }
        bool fresh = on && output is not null && now - _arrived < Fresh.TotalMilliseconds;

        var keep = _guard.Keep;
        if (_guard.Update(Volume.CurrentOutput, output, outputs.Select(o => o.Id), fresh) is { } back) { Log.Write("Звук геймпада: повертаю вихід звуку"); Volume.Use(back); }
        if (_guard.Keep is { } kept && kept != keep) Keep?.Invoke(kept);

        bool headphones = Headphones, muted = MicMuted, sent = false;
        if (output is not null && (on || _worked))
        {
            if (_path is null || fresh || ++_turn % 5 == 0) Look(on);
            if (_path is { } path) (headphones, muted, sent) = await SendAsync(path, on, again || on != _worked || now - _arrived < Settle.TotalMilliseconds, stop).ConfigureAwait(false);
        }
        bool changed = (output, headphones, muted, on) != (Output, Headphones, MicMuted, _worked);
        (Output, Headphones, MicMuted, _worked) = (output, headphones, muted, on);
        if (changed) Changed?.Invoke();
        if (on && sent && !_told) { _told = true; Log.Write($"Звук геймпада працює{(headphones ? ", навушники" : "")}"); if (News.Ready(TimeSpan.FromMilliseconds(now))) Ready?.Invoke(); }
    }

    /// <summary>Шукає канал USB і від'єднує той самий геймпад від Bluetooth. Кілька спроб на одне під'єднання: наполягати далі марно.</summary>
    private static void Look(bool on)
    {
        var all = Native.FindDualSense();
        _path = all.FirstOrDefault(p => !Wireless(p));
        if (!on || _path is null || _drops >= 5 || !all.Any(Wireless)) return;
        if (Native.HidFeature(_path, 0x09, 20) is not { } answer || DualSenseAudio.Address(answer) is not { } address) return;
        _drops++;
        if (Native.BluetoothDisconnect(address)) Log.Write("Звук геймпада: Bluetooth від'єднано, геймпад працює через кабель");
    }

    private static bool Wireless(string path) => path.Contains("00001124", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Читає стан гнізда, а команду надсилає лише за потреби: кожна обриває вібрацію, яку саме ввімкнула гра.
    /// Одразу після під'єднання кілька разів, бо геймпад може ще не бути готовим.
    /// </summary>
    private static async Task<(bool Headphones, bool Muted, bool Sent)> SendAsync(string path, bool on, bool send, CancellationToken stop)
    {
        using var stream = Native.OpenShared(path, write: true);
        if (stream is null) { _path = null; return (Headphones, MicMuted, false); }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(1000);
        try
        {
            var report = new byte[64];
            int n = await stream.ReadAsync(report, limit.Token).ConfigureAwait(false);
            var state = DualSenseAudio.Parse(report.AsSpan(0, n)) ?? (Headphones, MicMuted);
            if (send || state.Headphones != Headphones) await stream.WriteAsync(DualSenseAudio.Command(on, state.Headphones, Native.HidOutputLength(path)), limit.Token).ConfigureAwait(false);
            return (state.Headphones, state.MicMuted, true);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException && !stop.IsCancellationRequested) { _path = null; return (Headphones, MicMuted, false); }
    }
}
