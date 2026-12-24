using System.Globalization;
using System.Text;

namespace PadHome;

public static class GameText
{
    public static string CleanName(string name) => string.Join(' ', name.Replace("™", "").Replace("®", "").Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>«Грали вчора, 42 год».</summary>
    public static string Played(DateTime? last, TimeSpan total, DateTime now)
    {
        if (last is not { } day) return Lang.T("Ще не грали", "Not played yet");
        string when = (now.Date - day.Date).Days switch
        {
            <= 0 => Lang.T("сьогодні", "today"),
            1 => Lang.T("вчора", "yesterday"),
            < 300 => day.ToString("d MMMM", Lang.Culture),
            _ => day.ToString("d MMMM yyyy", Lang.Culture)
        };
        string time = total.TotalMinutes < 1 ? "" : total.TotalHours < 1 ? $", {total.Minutes} {Lang.T("хв", "min")}" : $", {(int)total.TotalHours} {Lang.T("год", "h")}";
        return $"{Lang.T("Грали", "Played")} {when}{time}";
    }
}

public enum GameOrder { Recent, Name, Time, Size }

/// <summary>Порядок ігор у бібліотеці й у списку всіх ігор.</summary>
public static class GameSort
{
    /// <summary>У налаштуваннях лежить слово: незнайоме, наприклад від новішої версії, не зіпсує решти налаштувань.</summary>
    public static GameOrder Parse(string? text, GameOrder usual) =>
        Enum.GetValues<GameOrder>().Cast<GameOrder?>().FirstOrDefault(o => string.Equals(o.ToString(), text, StringComparison.OrdinalIgnoreCase)) ?? usual;

    public static string NameOf(GameOrder order) => order switch
    {
        GameOrder.Name => Lang.T("За назвою", "By name"),
        GameOrder.Time => Lang.T("Час гри", "Play time"),
        GameOrder.Size => Lang.T("Розмір на диску", "Size on disk"),
        _ => Lang.T("Останні", "Recent")
    };

    /// <summary>Ігри, про які потрібного не відомо, стають у кінець; однакові йдуть за назвою.</summary>
    public static List<T> By<T>(IEnumerable<T> games, GameOrder order, Func<T, (string Name, DateTime? Last, TimeSpan Total, long Size)> about)
    {
        var all = games.Select(g => (Game: g, About: about(g)));
        var sorted = order switch
        {
            GameOrder.Recent => all.OrderByDescending(g => g.About.Last ?? DateTime.MinValue),
            GameOrder.Time => all.OrderByDescending(g => g.About.Total),
            GameOrder.Size => all.OrderByDescending(g => g.About.Size),
            _ => all.OrderBy(_ => 0)
        };
        return [.. sorted.ThenBy(g => g.About.Name, StringComparer.CurrentCultureIgnoreCase).Select(g => g.Game)];
    }
}
