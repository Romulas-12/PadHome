using System.IO;
using System.Media;

namespace PadHome;

/// <summary>Звук переходу між кнопками. Складаємо його самі, тому файлів зі звуками в PadHome нема.</summary>
internal static class Sounds
{
    private static readonly SoundPlayer Tick = new(Wave());

    /// <summary>Грає у фоні; новий звук обриває попередній.</summary>
    public static void Move()
    {
        try { Tick.Play(); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException) { Log.Write($"Звук: {ex.Message}"); }
    }

    /// <summary>М'який клік, що затихає за 45 мс.</summary>
    private static MemoryStream Wave()
    {
        const int rate = 48000, sound = rate * 45 / 1000;
        // Тиша після звуку тримає HDMI увімкненим: телевізор прокидається повільно й з'їдав би кожен такий короткий клік.
        const int samples = sound + rate * 2;
        var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, System.Text.Encoding.ASCII, true))
        {
            w.Write("RIFF"u8); w.Write(36 + samples * 2); w.Write("WAVEfmt "u8);
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8); w.Write(samples * 2);
            for (int i = 0; i < samples; i++)
            {
                double t = (double)i / rate, value = 0;
                if (i < sound)
                {
                    double envelope = Math.Min(t / 0.002, 1) * Math.Exp(-t * 95) * Math.Min((sound - i) / 240.0, 1);   // без різких країв, інакше тріщить
                    value = envelope * (Math.Sin(2 * Math.PI * 880 * t) + 0.35 * Math.Sin(2 * Math.PI * 1760 * t)) * 0.16;
                }
                w.Write((short)(value * short.MaxValue));
            }
        }
        stream.Position = 0;
        return stream;
    }
}
