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

/// <summary>Читає перший доступний DualSense і сам перепідключається після сну чи вимкнення геймпада.</summary>
internal sealed class PadReader(TimeSpan longPress, Action<PadEvent> onEvent, Action<PadButtons, PadSticks, TimeSpan> onState, Action<bool?> onMic)
{
    public async Task RunAsync(CancellationToken stop)
    {
        var interpreter = new PadInterpreter(longPress, TimeSpan.FromMilliseconds(250));
        var clock = Stopwatch.StartNew();
        var buffer = new byte[547];   // найбільший звіт по Bluetooth
        while (!stop.IsCancellationRequested)
        {
            try
            {
                foreach (var path in Native.FindDualSense())
                {
                    using var stream = Native.OpenShared(path);
                    if (stream is null) continue;
                    bool bluetooth = path.Contains("00001124", StringComparison.OrdinalIgnoreCase);
                    Log.Write($"Геймпад підключено ({(bluetooth ? "Bluetooth" : "USB")})");
                    interpreter.Reset();
                    Input.Connected(true);
                    if (!bluetooth) PadSound.Plugged();
                    TimeSpan? psDown = null;
                    var mic = new MicButton();
                    try
                    {
                        while (true)
                        {
                            int n = await stream.ReadAsync(buffer, stop).ConfigureAwait(false);
                            if (n == 0) break;
                            if (!DualSenseReport.TryParse(buffer.AsSpan(0, n), bluetooth, out var buttons)) continue;
                            bool ps = buttons.HasFlag(PadButtons.Ps);
                            if (ps) psDown ??= clock.Elapsed;
                            else if (psDown is { } down) { Log.Write($"PS утримано {(clock.Elapsed - down).TotalMilliseconds:F0} мс"); psDown = null; }
                            // Скорочений звіт заряду не має; тоді лишається останнє відоме.
                            if (DualSenseBattery.Parse(buffer.AsSpan(0, n), bluetooth) is { } battery) Batteries.SetPad(battery);
                            onState(buttons, PadSticks.Parse(buffer), clock.Elapsed);
                            if (mic.Update(buffer.AsSpan(0, n), bluetooth, clock.Elapsed, out var muted)) onMic(muted);
                            foreach (var e in interpreter.Update(buttons, clock.Elapsed)) onEvent(e);
                        }
                    }
                    catch (IOException) { }
                    Input.Connected(false);
                    Batteries.SetPad(null);
                    onState(PadButtons.None, default, clock.Elapsed);   // відпустити затиснуте
                    Log.Write("Геймпад від'єднано");
                    break;
                }
                await Task.Delay(1000, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { Log.Write($"Помилка читання геймпада: {ex}"); await Task.Delay(2000, CancellationToken.None).ConfigureAwait(false); }
        }
    }
}
