namespace PadHome;

/// <summary>Модуль, що знає досягнення ігор.</summary>
internal interface IAchievementStore : IStore
{
    /// <summary>Викликається у фоновому потоці. Помилки мережі й читання кидає.</summary>
    /// <param name="game">Ідентифікатор гри в магазині, без назви магазину.</param>
    /// <returns>null, якщо досягнень у грі нема або магазин про них не знає.</returns>
    Task<List<Achievement>?> Achievements(string game);
}
