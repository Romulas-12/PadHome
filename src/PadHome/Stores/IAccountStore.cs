namespace PadHome;

/// <summary>Налаштування списку ігор, яке пропонує модуль. Ключ збігається з OwnedGame.Kind.</summary>
internal sealed record StoreOption(string Key, string Name, string Note, bool Default);

/// <summary>
/// Модуль, що вміє показати всі ігри акаунта, якщо користувач захоче увійти. Вхід відбувається на сторінці самого магазину;
/// модуль каже лише, яка це сторінка, чи вхід завершено і як отримати список.
/// </summary>
internal interface IAccountStore : IStore
{
    string SignInPage { get; }
    /// <summary>Перевіряється після кожної сторінки у вікні входу.</summary>
    Task<bool> SignedIn(Browser browser);
    /// <returns>Ігри акаунта; null, якщо вхід більше не діє. Мережеві помилки кидає.</returns>
    Task<List<OwnedGame>?> Fetch(Browser browser);
    IReadOnlyList<StoreOption> Options { get; }
    /// <summary>Невстановлена гра: Launch відкриває встановлення в магазині.</summary>
    Game Available(OwnedGame game);
}
