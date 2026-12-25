using System.IO;
using System.Net.Http;

namespace PadHome;

/// <summary>Досягнення встановлених ігор. Читаємо лише ті ігри, на які дивляться. Лише з потоку інтерфейсу.</summary>
internal static class Achievements
{
    private static readonly TimeSpan Again = TimeSpan.FromMinutes(5);
    private static readonly Dictionary<string, (Game Game, List<Achievement>? List, DateTime At)> Known = [];
    private static readonly HashSet<string> Busy = [];

    public static event Action? Changed;

    /// <returns>null, якщо їх нема або ще не прочитано.</returns>
    public static List<Achievement>? Of(Game game)
    {
        if (!game.Installed) return null;
        bool known = Known.TryGetValue(game.Id, out var state);
        if (!known || (state.List is null && DateTime.Now - state.At > Again)) Read(game);
        return state.List;
    }

    /// <summary>Мова могла змінитися.</summary>
    public static void Forget() => Known.Clear();

    /// <summary>Перечитує все, що вже показували: гру могли закрити непомітно для нас або грати на іншому ПК.</summary>
    public static void Refresh() { foreach (var (game, _, _) in Known.Values.ToList()) Read(game); }

    /// <param name="fresh">Що з'явилося відтоді, як читали востаннє.</param>
    public static async void Read(Game game, Action<List<Achievement>>? fresh = null)
    {
        if (Stores.Active.OfType<IAchievementStore>().FirstOrDefault(s => s.Name == game.Store) is not { } store || !Busy.Add(game.Id)) return;
        List<Achievement>? list = null;
        bool failed = false;
        try { list = await Task.Run(() => store.Achievements(game.Id[(game.Id.IndexOf(':') + 1)..])); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException) { failed = true; Log.Write($"Досягнення {game.Id}: {ex.GetType().Name}"); }
        catch (Exception ex) { failed = true; Log.Write($"Досягнення {game.Id}: {ex}"); }
        finally { Busy.Remove(game.Id); }
        var before = Known.GetValueOrDefault(game.Id).List;
        if (failed && before is not null) return;   // лишається те, що знали
        Known[game.Id] = (game, list is { Count: > 0 } ? Achievement.Sorted(list) : null, DateTime.Now);
        if (before is not null && list is not null && Achievement.Fresh(before, list) is { Count: > 0 } news) fresh?.Invoke(news);
        Changed?.Invoke();
    }
}
