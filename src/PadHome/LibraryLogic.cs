namespace PadHome;

/// <summary>Бібліотека одного користувача Windows. Ігри на диску спільні для всіх, а бібліотека в кожного своя.</summary>
public sealed class Library
{
    /// <summary>Ідентифікатори ігор разом із магазином: «steam:42».</summary>
    public HashSet<string> Games { get; set; } = [];
    /// <summary>Магазини, чиї давніші ігри вже перенесено до бібліотеки.</summary>
    public HashSet<string> Moved { get; set; } = [];
    /// <summary>Користувач видалив ці ігри, але чи нема їх у когось іншого, тоді не було відомо. Файли поки лишаються.</summary>
    public HashSet<string> Waiting { get; set; } = [];
}

/// <summary>Що зробити з файлами гри, яку користувач видаляє.</summary>
public enum Fate
{
    Erase,
    /// <summary>Гра є в бібліотеці іншого користувача.</summary>
    Keep,
    /// <summary>Чиясь бібліотека невідома: файли лишаються, доки не з'ясується.</summary>
    Wait
}

public static class LibraryRules
{
    /// <param name="others">Бібліотеки решти користувачів; null, якщо користувач має PadHome, а його бібліотеку прочитати не вдалося.</param>
    public static Fate Remove(string game, IReadOnlyCollection<Library?> others) =>
        others.Any(o => o?.Games.Contains(game) == true) ? Fate.Keep : others.Any(o => o is null) ? Fate.Wait : Fate.Erase;

    /// <summary>
    /// Переносить давніші ігри до бібліотеки, по одному разу на магазин. Поки в магазині нема жодної гри користувача, чекаємо:
    /// можливо, він ще не ввійшов.
    /// </summary>
    /// <param name="installed">Встановлені на ПК ігри і чи належать вони цьому користувачеві.</param>
    /// <returns>Чи щось змінилося.</returns>
    public static bool Move(Library mine, IEnumerable<(string Id, bool Own)> installed)
    {
        bool changed = false;
        foreach (var store in installed.GroupBy(g => StoreOf(g.Id)).Where(s => !mine.Moved.Contains(s.Key) && s.Any(g => g.Own)).ToList())
        {
            mine.Moved.Add(store.Key);
            mine.Games.UnionWith(store.Where(g => g.Own).Select(g => g.Id));
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Відкладені видалення. Гру, яку хтось додав або яку вже стерто, далі не чекаємо: інакше колись згодом зникла б гра, встановлена наново.
    /// </summary>
    /// <returns>Ігри, файли яких уже можна стерти.</returns>
    public static List<string> Settle(Library mine, IReadOnlyCollection<Library?> others, IReadOnlySet<string> installed, out bool changed)
    {
        changed = mine.Waiting.RemoveWhere(g => !installed.Contains(g) || mine.Games.Contains(g) || Remove(g, others) == Fate.Keep) > 0;
        return [.. mine.Waiting.Where(g => Remove(g, others) == Fate.Erase)];
    }

    public static string StoreOf(string game) => game[..Math.Max(game.IndexOf(':'), 0)];
}
