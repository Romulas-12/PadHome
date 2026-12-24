namespace PadHome;

/// <param name="At">Коли отримано; null, якщо ще ні.</param>
/// <param name="Percent">Скільки гравців уже має.</param>
/// <param name="Hidden">Магазин не каже наперед, що це.</param>
/// <param name="Icon">Адреса іконки: кольорової чи сірої, залежно від того, чи отримано.</param>
public sealed record Achievement(string Id, string Name, string Text, string Icon, double Percent, bool Hidden = false, DateTime? At = null)
{
    /// <summary>Спершу отримані, найновіші вгорі; далі решта, від найлегших.</summary>
    public static List<Achievement> Sorted(IEnumerable<Achievement> all) =>
        [.. all.OrderBy(a => a.At is null).ThenByDescending(a => a.At).ThenByDescending(a => a.Percent).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Те, чого минулого разу ще не було.</summary>
    public static List<Achievement> Fresh(IEnumerable<Achievement> before, IEnumerable<Achievement> now)
    {
        var had = before.Where(a => a.At is not null).Select(a => a.Id).ToHashSet();
        return [.. now.Where(a => a.At is not null && !had.Contains(a.Id)).OrderBy(a => a.Percent)];
    }

    public string Share => $"{(Percent >= 1 ? Percent.ToString("0", Lang.Culture) : Percent.ToString("0.0", Lang.Culture))} % {Lang.T("гравців", "of players")}";

    /// <summary>«Сьогодні, 21:10», «20 грудня», «8 серпня 2023».</summary>
    public string When(DateTime now) => At is not { } at ? "" : (now.Date - at.Date).Days switch
    {
        <= 0 => $"{Lang.T("Сьогодні", "Today")}, {at:HH:mm}",
        1 => $"{Lang.T("Вчора", "Yesterday")}, {at:HH:mm}",
        _ => at.ToString(at.Year == now.Year ? "d MMMM" : "d MMMM yyyy", Lang.Culture)
    };
}
