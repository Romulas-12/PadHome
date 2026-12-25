namespace PadHome;

/// <summary>Запущені ігри: чий це процес і скільки гра вже працює.</summary>
public static class RunLogic
{
    /// <summary>Гра, у теці якої лежить програма. Коли теки вкладені, наприклад у різних версій WoW, перемагає глибша.</summary>
    public static string? Owner(string path, IEnumerable<(string Id, string Folder)> games) =>
        games.Where(g => g.Folder.Length > 3 && path.StartsWith(g.Folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)).OrderByDescending(g => g.Folder.Length).Select(g => g.Id).FirstOrDefault();

    /// <summary>
    /// Ігри, чиї вікна видно, і ті, чиє вікно зникло, а процес живе: перемикаючи повний екран, гра на мить лишається без вікна.
    /// </summary>
    public static Dictionary<string, T> Still<T>(IReadOnlyDictionary<string, T> before, IReadOnlyDictionary<string, T> seen, Func<string, T, bool> alive)
    {
        var now = new Dictionary<string, T>(seen);
        foreach (var (id, run) in before) if (!now.ContainsKey(id) && alive(id, run)) now[id] = run;
        return now;
    }

    /// <summary>«Працює 1 год 12 хв».</summary>
    public static string Worked(TimeSpan time)
    {
        string running = Lang.T("Працює", "Running"), min = Lang.T("хв", "min"), hour = Lang.T("год", "h");
        if (time.TotalMinutes < 1) return Lang.T("Щойно запущено", "Just started");
        return time.TotalHours < 1 ? $"{running} {time.Minutes} {min}" : time.Minutes == 0 ? $"{running} {(int)time.TotalHours} {hour}" : $"{running} {(int)time.TotalHours} {hour} {time.Minutes} {min}";
    }
}

public enum SleepStep { Off, Waiting, Countdown, Now }

/// <summary>Сон після завантаження: чекає, доки все завантажиться, попереджає й аж тоді присипляє.</summary>
public sealed class SleepAfter
{
    /// <summary>Між завантаженнями з черги буває коротка пауза: це ще не кінець.</summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(10), Warning = TimeSpan.FromSeconds(60);
    private TimeSpan? _idle;   // відколи нічого не завантажується

    public bool On { get; private set; }
    public int SecondsLeft { get; private set; }
    public void Set(bool on) => (On, _idle) = (on, null);

    /// <param name="busy">Щось завантажується чи встановлюється.</param>
    /// <param name="hold">Зараз засинати не можна: грають або за ПК інший користувач.</param>
    public SleepStep Update(TimeSpan now, bool busy, bool hold)
    {
        if (!On) return SleepStep.Off;
        if (busy || hold) { _idle = null; return SleepStep.Waiting; }
        _idle ??= now;
        var left = _idle.Value + Quiet + Warning - now;
        if (left > Warning) return SleepStep.Waiting;
        if (left <= TimeSpan.Zero) { Set(false); return SleepStep.Now; }
        SecondsLeft = (int)Math.Ceiling(left.TotalSeconds);
        return SleepStep.Countdown;
    }
}

/// <summary>Коли після гри повертати HDR, як було. Чекає трохи: гра могла перезапустити себе через свою програму запуску.</summary>
public sealed class HdrWatch
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(8);
    private TimeSpan? _idle;

    /// <param name="needed">Гра з HDR працює або саме відкривається.</param>
    /// <returns>true один раз: час вимикати.</returns>
    public bool Off(TimeSpan now, bool needed)
    {
        if (needed) { _idle = null; return false; }
        _idle ??= now;
        if (now - _idle < Patience) return false;
        _idle = null;
        return true;
    }
}
