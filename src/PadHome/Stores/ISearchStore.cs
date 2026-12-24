namespace PadHome;

/// <summary>Модуль, що вміє шукати в самому магазині ігри, яких на акаунті ще нема.</summary>
internal interface ISearchStore : IAccountStore
{
    /// <summary>Чи дозволив користувач надсилати набране магазину.</summary>
    bool CanSearch { get; }
    /// <returns>Ігри з Price; Launch безкоштовної відкриває встановлення, платної її сторінку. Помилки кидає.</returns>
    Task<List<Game>> Search(string query, CancellationToken stop);
}
