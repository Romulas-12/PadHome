namespace PadHome;

/// <summary>
/// Розширення з власним кодом: значок правіше «Пуску» і невелике вікно під ним. Є лише ті, що йдуть разом із PadHome; додані користувачем
/// розширення (Extensions) містять самі дані. Вимкнене, доки його не ввімкнуть. Модуль каже, що показати, а малює і слухає кнопки PadHome.
/// </summary>
internal interface IExtra
{
    /// <summary>Не змінювати: записаний у налаштуваннях.</summary>
    string Id { get; }
    string Name { get; }
    string About { get; }
    /// <summary>Програма, з якою працює розширення, або null, якщо її не встановлено. З неї береться значок.</summary>
    string? Client { get; }
    void Start();
    /// <summary>Повертає все, що змінило в програмі, і від'єднується.</summary>
    void Stop();
    /// <summary>Не обов'язково з потоку інтерфейсу.</summary>
    event Action? Changed;
    /// <summary>Позначка біля значка; null, якщо сказати нема чого.</summary>
    ExtraBadge? Badge { get; }
    ExtraView View { get; }
    /// <summary>Вікно відкрили або закрили.</summary>
    void Watched(bool open);
    IEnumerable<ExtraOption> Options { get; }
}

/// <param name="Alarm">Червоним: на це варто зважити.</param>
internal sealed record ExtraBadge(string Glyph, string Text, bool Alarm);

/// <summary>Рядок у налаштуваннях розширення: або перемикач (On), або кнопка (Button).</summary>
internal sealed record ExtraOption(string Name, string Note, Action? Press, Func<bool>? On = null, string? Button = null);

/// <param name="Initials">Кілька літер у квадраті ліворуч від заголовка.</param>
/// <param name="Turn">L1 і R1: −1 або 1; null, якщо гортати нема чого.</param>
/// <param name="Quick">Кнопка □ з будь-якого місця вікна.</param>
/// <param name="Start">Що вибрати, коли вікно щойно відкрили.</param>
internal sealed record ExtraView(string Title, string? Initials, IReadOnlyList<ExtraLine> Lines, IReadOnlyList<ExtraButton> Buttons)
{
    public Action<int>? Turn { get; init; }
    public string TurnName { get; init; } = "";
    public (string Name, Action Run)? Quick { get; init; }
    public string? Start { get; init; }
}

/// <param name="Id">За ним вибір лишається на місці, коли список міняється сам.</param>
internal sealed record ExtraLine(string Id, string Text)
{
    public string? Glyph { get; init; }
    public string Note { get; init; } = "";
    /// <summary>Зеленим: користувач зараз тут.</summary>
    public bool Here { get; init; }
    /// <summary>Людина: кружок із літерою й відступ.</summary>
    public bool Person { get; init; }
    public bool Talking { get; init; }
    /// <summary>Червоний значок праворуч.</summary>
    public string? Mark { get; init; }
    /// <summary>Повзунок 0–200, видно на вибраному рядку.</summary>
    public int? Level { get; init; }
    /// <summary>← →, −1 або 1.</summary>
    public Action<int>? Slide { get; init; }
    public Action? Press { get; init; }
    /// <summary>Підпис кнопки ✕.</summary>
    public string Verb { get; init; } = "";
    public bool CanSelect => Press is not null || Slide is not null;
}

internal sealed record ExtraButton(string Id, string Glyph, string Name, string Verb, Action Press) { public bool Alarm { get; init; } }
