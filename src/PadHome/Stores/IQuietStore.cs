namespace PadHome;

/// <summary>Що показати перед встановленням.</summary>
/// <param name="Needed">Байтів на диску.</param>
/// <param name="Where">Куди встановиться, для людини.</param>
internal sealed record Offer(long Needed, long Free, string Where);

/// <summary>
/// Модуль, який уміє встановлювати й видаляти без вікон магазину; підтвердження тоді питає PadHome.
/// Такі способи неофіційні, тому за найменшого сумніву модуль відмовляється, і PadHome відкриває вікно магазину.
/// </summary>
internal interface IQuietStore : IStore
{
    /// <summary>Чи варто пробувати: для цього потрібен вхід в акаунт. Мережі не чіпає.</summary>
    bool Quiet { get; }
    /// <returns>null, якщо цю гру так не встановити. Помилки кидає.</returns>
    Task<Offer?> Offer(Game game);
    /// <returns>Чи магазин узявся до справи. Помилки кидає.</returns>
    Task<bool> Install(Game game);
    Task<bool> Uninstall(Game game);
}
