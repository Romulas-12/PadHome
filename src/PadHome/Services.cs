using System.Diagnostics;
using System.IO;

namespace PadHome;

internal static class Log
{
    private static readonly object Gate = new();
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadHome", "padhome.log");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 1_000_000) File.Move(FilePath, FilePath + ".old", true);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>
/// Читає всі DualSense одразу: біля ПК може лежати один, а грають іншим, зокрема віртуальним зі стріму. Слухає той, на якому щось натиснули,
/// і сам перепідключається після сну чи вимкнення геймпада.
/// </summary>
internal sealed class PadReader(TimeSpan longPress, Action<PadEvent> onEvent, Action<PadButtons, PadSticks, TimeSpan> onState, Action<bool?> onMic)
{
    private sealed class Pad(string path)
    {
        public readonly bool Bluetooth = path.Contains("00001124", StringComparison.OrdinalIgnoreCase);
        public readonly MicButton Mic = new();
        public (int Percent, bool Charging)? Battery;
        public TimeSpan? PsDown;
        public string Kind => Bluetooth ? "Bluetooth" : "USB";
    }

    private readonly object _gate = new();   // кожен геймпад читає власна задача, а обробляємо звіти по одному
    private readonly PadChoice<Pad> _choice = new();
    private readonly PadInterpreter _interpreter = new(longPress, TimeSpan.FromMilliseconds(250));
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private int _connected;

    public async Task RunAsync(CancellationToken stop)
    {
        var reading = new Dictionary<string, Task>(StringComparer.OrdinalIgnoreCase);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                foreach (var path in reading.Where(r => r.Value.IsCompleted).Select(r => r.Key).ToList()) reading.Remove(path);
                foreach (var path in Native.FindDualSense())
                    if (!reading.ContainsKey(path) && Native.OpenShared(path) is { } stream) reading[path] = ReadAsync(path, stream, stop);
                // Пошук опитує всі пристрої HID, тому, коли геймпад уже є, шукаємо рідше.
                await Task.Delay(reading.Count > 0 ? 3000 : 1000, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Log.Write($"Помилка пошуку геймпада: {ex}"); await Task.Delay(2000, CancellationToken.None).ConfigureAwait(false); }
        }
        await Task.WhenAll(reading.Values).ConfigureAwait(false);
    }

    /// <summary>Читає один геймпад, доки його не від'єднають. Винятків не кидає.</summary>
    private async Task ReadAsync(string path, FileStream stream, CancellationToken stop)
    {
        var pad = new Pad(path);
        var buffer = new byte[547];   // найбільший звіт по Bluetooth
        using (stream)
        {
            try
            {
                lock (_gate) if (++_connected == 1) Input.Connected(true);
                Log.Write($"Геймпад підключено ({pad.Kind})");
                if (!pad.Bluetooth) PadSound.Plugged();
                while (true)
                {
                    int n = await stream.ReadAsync(buffer, stop).ConfigureAwait(false);
                    if (n == 0) break;
                    lock (_gate) Report(pad, buffer.AsSpan(0, n));
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException) { }
            catch (Exception ex) { Log.Write($"Помилка читання геймпада: {ex}"); }
        }
        lock (_gate)
        {
            if (_choice.Gone(pad)) { Release(); Batteries.SetPad(null); }
            if (--_connected == 0) Input.Connected(false);
        }
        Log.Write($"Геймпад від'єднано ({pad.Kind})");
    }

    private void Report(Pad pad, ReadOnlySpan<byte> report)
    {
        if (!DualSenseReport.TryParse(report, pad.Bluetooth, out var buttons)) return;
        var sticks = PadSticks.Parse(report);
        var now = _clock.Elapsed;
        // Скорочений звіт заряду не має; тоді лишається останнє відоме.
        pad.Battery = DualSenseBattery.Parse(report, pad.Bluetooth) ?? pad.Battery;
        bool mic = pad.Mic.Update(report, pad.Bluetooth, now, out var muted);
        if (_choice.Report(pad, buttons, sticks, now))
        {
            Release();
            pad.PsDown = null;
            if (_connected > 1) Log.Write($"Активний геймпад: {pad.Kind}");
        }
        if (_choice.Active != pad) return;

        bool ps = buttons.HasFlag(PadButtons.Ps);
        if (ps) pad.PsDown ??= now;
        else if (pad.PsDown is { } down) { Log.Write($"PS утримано {(now - down).TotalMilliseconds:F0} мс"); pad.PsDown = null; }
        Batteries.SetPad(pad.Battery);
        onState(buttons, sticks, now);
        if (mic) onMic(muted);
        foreach (var e in _interpreter.Update(buttons, now)) onEvent(e);
    }

    /// <summary>Відпустити те, що тримали на попередньому геймпаді.</summary>
    private void Release()
    {
        _interpreter.Reset();
        onState(PadButtons.None, default, _clock.Elapsed);
    }
}
