using System.Runtime.InteropServices;

namespace PadHome;

/// <summary>Програє в геймпаді тон, слухає, чи чує його мікрофон, а далі показує гучність голосу. Звук лишається в пам'яті й одразу забувається.</summary>
internal static class PadCheck
{
    public enum Step { None, Playing, Listening, Silent, Failed }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IClient
    {
        [PreserveSig] int Initialize(int mode, uint flags, long duration, long period, IntPtr format, IntPtr session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int mode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long usual, out long shortest);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICapture
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong time);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IRender
    {
        [PreserveSig] int GetBuffer(uint frames, out IntPtr data);
        [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
    }

    private const double Frequency = 1000;
    private const int PlayFrom = 500, PlayTo = 1300, Judge = 1700, End = 10_000;   // мс

    private static CancellationTokenSource? _stop;

    public static Step State { get; private set; }
    /// <summary>Мікрофон почув тон.</summary>
    public static bool Heard { get; private set; }
    public static int Level { get; private set; }
    /// <summary>Не з потоку інтерфейсу.</summary>
    public static event Action? Changed;

    public static void Start(string output)
    {
        Stop();
        var stop = _stop = new CancellationTokenSource();
        (State, Heard, Level) = (Step.Playing, false, 0);
        Changed?.Invoke();
        PadSound.Again();
        Task.Factory.StartNew(() =>
        {
            Step end;
            try { end = Run(output, stop.Token); }
            catch (Exception ex) { Log.Write($"Перевірка геймпада: {ex.Message}"); end = Step.Failed; }
            if (stop.IsCancellationRequested) return;
            (State, Level) = (end, 0);
            Changed?.Invoke();
        }, TaskCreationOptions.LongRunning);
    }

    public static void Stop()
    {
        _stop?.Cancel();
        _stop = null;
        (State, Level) = (Step.None, 0);
    }

    private static Step Run(string output, CancellationToken stop)
    {
        if (PadSound.Find(Volume.Inputs()) is not { } input) return Step.Silent;
        var (microphone, inChannels, inRate) = Open(input);
        var (speaker, outChannels, outRate) = Open(output);
        var capture = Service<ICapture>(microphone);
        var render = Service<IRender>(speaker);
        Marshal.ThrowExceptionForHR(speaker.GetBufferSize(out uint size));
        var sound = new List<float>();
        double before = 0, tone = 0;
        float peak = 0;
        bool any = false;
        long played = 0, shown = 0;
        int window = inRate / 10;
        Marshal.ThrowExceptionForHR(microphone.Start());
        Marshal.ThrowExceptionForHR(speaker.Start());
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!stop.IsCancellationRequested && clock.ElapsedMilliseconds is var ms && ms < End)
            {
                if (ms < Judge && speaker.GetCurrentPadding(out uint waiting) == 0 && size - waiting is > 0 and var free && render.GetBuffer(free, out var data) == 0)
                {
                    var wave = new float[free * outChannels];
                    for (int i = 0; i < free; i++, played++)
                    {
                        double t = played * 1000.0 / outRate, edge = Math.Min(t - PlayFrom, PlayTo - t) / 30;   // плавні краї, інакше тріщить
                        if (edge <= 0) continue;
                        // Лише перші два канали: решта в DualSense керує вібрацією.
                        for (int c = 0; c < Math.Min(outChannels, 2); c++) wave[i * outChannels + c] = (float)(0.25 * Math.Min(edge, 1) * Math.Sin(2 * Math.PI * Frequency * played / outRate));
                    }
                    Marshal.Copy(wave, 0, data, wave.Length);
                    render.ReleaseBuffer(free, 0);
                }
                while (capture.GetNextPacketSize(out uint next) == 0 && next > 0 && capture.GetBuffer(out var packet, out uint frames, out uint flags, out _, out _) == 0)
                {
                    any = true;
                    var part = new float[frames * inChannels];
                    if ((flags & 2) == 0) Marshal.Copy(packet, part, 0, part.Length);   // 2: тиша
                    capture.ReleaseBuffer(frames);
                    for (int i = 0; i < part.Length; i += inChannels) { peak = Math.Max(peak, Math.Abs(part[i])); if (ms < Judge) sound.Add(part[i]); }
                }
                while (sound.Count >= window)
                {
                    double now = DualSenseAudio.Tone(CollectionsMarshal.AsSpan(sound)[..window], Frequency, inRate);
                    if (ms < PlayFrom) before = Math.Max(before, now); else tone = Math.Max(tone, now);
                    sound.RemoveRange(0, window);
                }
                if (ms >= Judge && State == Step.Playing)
                {
                    Heard = tone > 0.004 && tone > before * 5;
                    Log.Write($"Перевірка геймпада: тон {tone:F4}, до нього {before:F4}, мікрофон {(any ? "працює" : "мовчить")}");
                    if (!any) return Step.Silent;
                    State = Step.Listening;
                    peak = 0;
                }
                if (State == Step.Listening && ms - shown >= 80)
                {
                    shown = ms;
                    Level = Math.Max(DualSenseAudio.Level(peak), Level - 8);   // спадає плавно
                    peak = 0;
                    Changed?.Invoke();
                }
                Thread.Sleep(10);
            }
        }
        finally { microphone.Stop(); speaker.Stop(); }
        return Step.None;
    }

    private static (IClient Client, int Channels, int Rate) Open(string id)
    {
        var client = Volume.Open<IClient>(id) ?? throw new InvalidOperationException("пристрою нема");
        Marshal.ThrowExceptionForHR(client.GetMixFormat(out var format));
        try
        {
            if (Marshal.ReadInt16(format, 14) != 32) throw new InvalidOperationException("незнайомий формат звуку");
            Marshal.ThrowExceptionForHR(client.Initialize(0, 0, 1_000_000, 0, format, IntPtr.Zero));   // 0,1 с
            return (client, Marshal.ReadInt16(format, 2), Marshal.ReadInt32(format, 4));
        }
        finally { Marshal.FreeCoTaskMem(format); }
    }

    private static T Service<T>(IClient client)
    {
        var id = typeof(T).GUID;
        Marshal.ThrowExceptionForHR(client.GetService(ref id, out var service));
        return (T)service;
    }
}
