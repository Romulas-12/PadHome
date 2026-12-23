namespace PadHome;

public enum Move { Up, Down, Left, Right }

/// <summary>Плитки «Пуску»: групи одна під одною, у кожній плитки заповнюють ряди зліва направо.</summary>
public sealed class TileGrid
{
    private readonly int[] _sizes, _rows, _tops;   // скільки плиток і рядів у групі та який її ряд перший

    public int Columns { get; }
    public int Count { get; }

    public TileGrid(IReadOnlyList<int> groupSizes, int columns)
    {
        Columns = columns;
        _sizes = [.. groupSizes];
        _rows = [.. _sizes.Select(n => (n + columns - 1) / columns)];
        _tops = [.. _rows.Select((_, g) => _rows.Take(g).Sum())];
        Count = _sizes.Sum();
    }

    /// <summary>Ряд рахуємо від початку всіх груп.</summary>
    public (int Group, int Column, int Row) Place(int index)
    {
        int group = 0;
        while (index >= _sizes[group]) index -= _sizes[group++];
        return (group, index % Columns, _tops[group] + index / Columns);
    }

    /// <returns>Та сама плитка, якщо далі нема куди.</returns>
    public int Go(int index, Move move)
    {
        if (Count == 0) return 0;
        var (_, column, row) = Place(index);
        return move switch
        {
            Move.Left => column > 0 ? index - 1 : index,
            Move.Right => index + 1 < Count && Place(index + 1).Row == row ? index + 1 : index,
            Move.Up => row > 0 ? At(row - 1, column) : index,
            _ => row + 1 < _rows.Sum() ? At(row + 1, column) : index
        };
    }

    /// <summary>Плитка в ряду; якщо ряд коротший, його остання.</summary>
    private int At(int row, int column)
    {
        int first = 0, group = 0;
        while (row >= _tops[group] + _rows[group]) first += _sizes[group++];
        return first + Math.Min((row - _tops[group]) * Columns + column, _sizes[group] - 1);
    }
}


/// <summary>Рух сіткою, що заповнюється рядами.</summary>
public static class GridMove
{
    /// <returns>Новий номер, або null, якщо рух ліворуч виводить із сітки в меню.</returns>
    public static int? Go(int index, Move move, int count, int columns) => move switch
    {
        Move.Left => index % columns == 0 || count == 0 ? null : index - 1,
        Move.Right => index % columns < columns - 1 && index + 1 < count ? index + 1 : index,
        Move.Up => index >= columns ? index - columns : index,
        _ => index / columns < (count - 1) / columns ? Math.Min(index + columns, count - 1) : index
    };
}
