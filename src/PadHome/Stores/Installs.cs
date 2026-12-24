using System.IO;

namespace PadHome;

/// <summary>Гра, яку магазин зараз встановлює.</summary>
/// <param name="Game">Page у неї веде туди, де магазин показує завантаження: пауза й скасування лишаються за ним.</param>
internal sealed record Installation(Game Game, InstallState State);

/// <param name="Installed">Ідентифікатори ігор, готових до запуску.</param>
internal sealed record StoreState(List<Installation> Installing, HashSet<string> Installed);

/// <summary>Що магазини встановили й що встановлюють. Лише читає їхні файли, тож помічає й те, що робили повз PadHome.</summary>
internal static class Installs
{
    /// <returns>null, якщо зараз не прочитати. Не з потоку інтерфейсу.</returns>
    public static StoreState? Read()
    {
        var all = new StoreState([], []);
        foreach (var store in Stores.Active)
        {
            try
            {
                var state = store.Watch();
                all.Installing.AddRange(state.Installing);
                all.Installed.UnionWith(state.Installed);
            }
            // Магазин саме переписує файл: краще пропустити раз, ніж вирішити, що ігор не стало.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
        return all;
    }
}
