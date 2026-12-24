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
