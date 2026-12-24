using System.Globalization;

namespace PadHome;

public enum InstallPhase { Queued, Downloading, Paused, Finishing }

/// <summary>Перебіг встановлення гри. Обсяги в байтах; Total нуль, поки магазин його не порахував.</summary>
/// <param name="Speed">Байтів за секунду; нуль, якщо невідомо.</param>
public sealed record InstallState(InstallPhase Phase, long Done = 0, long Total = 0, double Speed = 0)
{
    /// <summary>Від 0 до 1. Сто відсотків каже лише магазин, тому до кінця показуємо не більше 99.</summary>
    public double? Part => Phase == InstallPhase.Finishing ? 1 : Total > 0 ? Math.Clamp((double)Done / Total, 0, 0.99) : null;

    /// <summary>Для кнопки й плитки.</summary>
    public string Short => Phase switch
    {
        InstallPhase.Finishing => Lang.T("Завершую…", "Finishing…"),
        InstallPhase.Paused => Lang.T("Пауза", "Paused"),
        InstallPhase.Queued when Part is null or 0 => Lang.T("У черзі", "Queued"),
        _ => Part is { } part ? $"{(int)(part * 100)} %" : "…"
    };

    /// <summary>«11,4 з 26,1 ГБ · лишилося близько 6 хв».</summary>
    public string Line
    {
        get
        {
            var parts = new List<string>();
            if (Phase == InstallPhase.Paused) parts.Add(Lang.T("Призупинено", "Paused"));
            else if (Phase == InstallPhase.Queued) parts.Add(Lang.T("У черзі", "Queued"));
            else if (Phase == InstallPhase.Finishing) return Lang.T("Завантажено, магазин завершує встановлення", "Downloaded, the store is finishing the installation");
            // Дуже малий обсяг означає, що магазин назвав лише частку.
            if (Total >= Mega) parts.Add($"{Size(Math.Min(Done, Total), Total)} {Lang.T("з", "of")} {Size(Total, Total)} {Unit(Total)}");
            else if (parts.Count == 0 && Total > 0) parts.Add(Lang.T("Встановлюється", "Installing"));
            else if (parts.Count == 0) parts.Add(Lang.T("Готується до завантаження", "Preparing the download"));
            if (Phase == InstallPhase.Downloading && Total > 0 && Speed > 0)
            {
                double minutes = (Total - Math.Min(Done, Total)) / Speed / 60;
                parts.Add(minutes < 1 ? Lang.T("лишилося менше хвилини", "less than a minute left")
                    : minutes < 60 ? $"{Lang.T("лишилося близько", "about")} {Math.Ceiling(minutes)} {Lang.T("хв", "min left")}"
                    : $"{Lang.T("лишилося близько", "about")} {Math.Round(minutes / 60)} {Lang.T("год", "h left")}");
            }
            return string.Join("   ·   ", parts);
        }
    }

    private const double Giga = 1024 * 1024 * 1024, Mega = 1024 * 1024;
    private static string Unit(long of) => of >= Giga ? Lang.T("ГБ", "GB") : Lang.T("МБ", "MB");
    private static string Size(long bytes, long of) => of >= Giga ? (bytes / Giga).ToString("0.0", Lang.Culture) : (bytes / Mega).ToString("0", Lang.Culture);
    public static string Size(long bytes) => $"{Size(bytes, bytes)} {Unit(bytes)}";
}

/// <summary>
/// Перебіг завантаження з журналу Steam (logs\content_log.txt). Швидкість Steam пише туди приблизно раз на хвилину,
/// тому між записами завантажене рахуємо за нею; це оцінка.
/// </summary>
public static class SteamDownloads
{
    /// <returns>Стан на вказаний час і коли завантаження почалося або продовжилося; null, якщо журнал про гру мовчить.</returns>
    public static (InstallState State, DateTime Started)? Read(string log, string app, DateTime now)
    {
        string mine = $"AppID {app} ";
        double done = 0, rate = 0;
        long total = 0;
        bool known = false, loading = false;
        var phase = InstallPhase.Queued;
        DateTime last = default, started = default;
        void Advance(DateTime to, double speed) { if (loading && to > last) done += speed * (to - last).TotalSeconds; last = to; }

        foreach (var line in log.AsSpan().EnumerateLines())
        {
            if (line.Length < 23 || line[0] != '[' || line[20] != ']'
                || !DateTime.TryParseExact(line[1..20], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) continue;
            var text = line[22..].Trim();
            if (Rate(text) is { } speed) { Advance(time, speed); rate = speed; continue; }
            if (!text.StartsWith(mine, StringComparison.Ordinal)) continue;
            text = text[mine.Length..];
            if (text.StartsWith("update started : download ", StringComparison.Ordinal))
            {
                var numbers = text["update started : download ".Length..];
                int slash = numbers.IndexOf('/'), end = numbers.IndexOf(',');
                if (slash < 1 || end < slash || !long.TryParse(numbers[..slash], out long from) || !long.TryParse(numbers[(slash + 1)..end], out long to)) continue;
                (done, total, last, started, rate, known) = (from, to, time, time, 0, true);
            }
            else if (text.StartsWith("state changed : ", StringComparison.Ordinal))
            {
                known = true;
                if (text.Contains(" Uninstalled", StringComparison.Ordinal))
                {
                    // Далі вже інше встановлення.
                    (done, total, rate, loading, known, phase) = (0, 0, 0, false, false, InstallPhase.Queued);
                    continue;
                }
                if (text.Contains("Update Running", StringComparison.Ordinal)) { if (phase == InstallPhase.Paused) phase = InstallPhase.Queued; continue; }
                Advance(time, rate);
                loading = false;
                phase = text.Contains("Paused", StringComparison.Ordinal) || text.Contains("Suspended", StringComparison.Ordinal) || total > 0 ? InstallPhase.Paused : InstallPhase.Queued;
            }
            else if (text.StartsWith("App update changed : ", StringComparison.Ordinal))
            {
                Advance(time, rate);
                loading = text.Contains("Downloading", StringComparison.Ordinal);
                if (loading) phase = InstallPhase.Downloading;
                else if (text.Contains("Committing", StringComparison.Ordinal)) phase = InstallPhase.Finishing;
            }
        }
        if (!known) return null;
        Advance(now, rate);
        return (new(phase, total > 0 ? (long)Math.Min(done, total) : 0, total, loading ? rate : 0), started);
    }

    /// <summary>Байтів за секунду.</summary>
    private static double? Rate(ReadOnlySpan<char> text)
    {
        const string current = "Current download rate: ", now = ", now ";
        if (text.StartsWith(current, StringComparison.Ordinal)) text = text[current.Length..];
        else if (text.Contains("(rate was", StringComparison.Ordinal) && text.IndexOf(now, StringComparison.Ordinal) is > 0 and var at) text = text[(at + now.Length)..];
        else return null;
        int end = text.IndexOfAnyExcept("0123456789.");
        return double.TryParse(end < 0 ? text : text[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out double megabits) ? megabits * 125_000 : null;
    }
}
