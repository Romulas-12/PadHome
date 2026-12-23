namespace PadHome;

public readonly record struct Box(double X, double Y, double Width, double Height)
{
    public static Box Lerp(Box a, Box b, double t) => new(
        a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Width + (b.Width - a.Width) * t, a.Height + (b.Height - a.Height) * t);
}

/// <summary>Розташування карток перемикача: вибрана по центру на пів екрана, сусідні менші й частково за краєм.</summary>
public static class CardLayout
{
    private const double Wide = 0.506, Small = 0.685, Next = 0.585, Further = 0.40, CenterY = 0.476;

    /// <param name="position">Яка картка по центру; дробове значення під час руху.</param>
    public static Box Card(int index, double position, double width, double height)
    {
        double d = index - position, near = Math.Min(Math.Abs(d), 1), far = Math.Max(Math.Abs(d) - 1, 0);
        double scale = 1 + (Small - 1) * near;
        double w = width * Wide * scale, h = w * 9 / 16;
        double center = width / 2 + Math.Sign(d) * (near * Next + far * Further) * width;
        return new Box(center - w / 2, height * CenterY - h / 2, w, h);
    }

    /// <summary>Вписує вікно в картку, не змінюючи пропорцій.</summary>
    public static Box Fit(Box card, double sourceWidth, double sourceHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0) return card;
        double k = Math.Min(card.Width / sourceWidth, card.Height / sourceHeight), w = sourceWidth * k, h = sourceHeight * k;
        return new Box(card.X + (card.Width - w) / 2, card.Y + (card.Height - h) / 2, w, h);
    }
}

public enum Move { Up, Down, Left, Right }

/// <summary>
/// Плитки «Пуску» як у Windows 8: групи йдуть зліва направо, усередині групи плитки заповнюють стовпці зверху вниз.
/// </summary>
public sealed class TileGrid
{
    private readonly int[] _starts, _columns;   // перший стовпець групи та кількість стовпців у ній
    private readonly int[] _sizes;

    public int Rows { get; }
    public int Count { get; }

    public TileGrid(IReadOnlyList<int> groupSizes, int rows)
    {
        Rows = rows;
        _sizes = groupSizes.ToArray();
        _columns = _sizes.Select(n => (n + rows - 1) / rows).ToArray();
        _starts = new int[_sizes.Length];
        for (int g = 1; g < _sizes.Length; g++) _starts[g] = _starts[g - 1] + _columns[g - 1];
        Count = _sizes.Sum();
    }

    public (int Group, int Column, int Row) Place(int index)
    {
        int group = 0;
        while (index >= _sizes[group]) index -= _sizes[group++];
        return (group, _starts[group] + index / Rows, index % Rows);
    }

    public int Go(int index, Move move, int steps = 1)
    {
        for (; steps > 0; steps--) index = Step(index, move);
        return index;
    }

    private int Step(int index, Move move)
    {
        if (Count == 0) return 0;
        var (group, column, row) = Place(index);
        switch (move)
        {
            case Move.Up: return row > 0 ? index - 1 : index;
            case Move.Down: return row < Rows - 1 && index + 1 < Count && Place(index + 1).Group == group ? index + 1 : index;
            default:
                int target = column + (move == Move.Left ? -1 : 1);
                return target < 0 || target >= _starts[^1] + _columns[^1] ? index : At(target, row);
        }
    }

    /// <summary>Плитка в стовпці; якщо стовпець коротший, його остання.</summary>
    private int At(int column, int row)
    {
        int first = 0;
        for (int g = 0; g < _sizes.Length; first += _sizes[g++])
            if (column < _starts[g] + _columns[g] && _columns[g] > 0)
                return first + Math.Min((column - _starts[g]) * Rows + row, _sizes[g] - 1);
        return Count - 1;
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
