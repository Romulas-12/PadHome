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
    /// <summary>Про це варто сказати навіть поверх гри. З будь-якого потоку.</summary>
    event Action<ExtraNews>? News;
    /// <summary>Натиснули кнопку мікрофона на DualSense. З потоку геймпада.</summary>
    /// <param name="muted">Стан мікрофона самого геймпада, якщо він його перемкнув; null: просто натиснули.</param>
    void MicButton(bool? muted);
    /// <summary>Позначка біля значка; null, якщо сказати нема чого.</summary>
    ExtraBadge? Badge { get; }
    ExtraView View { get; }
    /// <summary>Вікно відкрили або закрили.</summary>
    void Watched(bool open);
    IEnumerable<ExtraOption> Options { get; }
}

/// <param name="Quick">Відповідь на дію користувача: одразу й ненадовго, не чекаючи черги.</param>
internal sealed record ExtraNews(string Glyph, string Text, bool Quick = false);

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
    /// <summary>Інша назва означає інший екран: вибір і прокрутка починаються спочатку.</summary>
    public string Key { get; init; } = "";
    /// <summary>Текст для читання: ↑ ↓ гортають, а спершу видно кінець.</summary>
    public bool Reading { get; init; }
    /// <summary>Кнопка △.</summary>
    public (string Name, Action Run)? Other { get; init; }
    /// <summary>Заголовок веде на рівень вище: перед ним стрілка ←, і його можна вибрати.</summary>
    public (string Verb, Action Run)? Up { get; init; }
    /// <summary>Куди веде ○; null: закриває вікно.</summary>
    public Action? Back { get; init; }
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
    /// <summary>Повідомлення: Text це автор, Note час, а тут сам текст на кілька рядків.</summary>
    public string? Body { get; init; }
    /// <summary>За чим вибирати колір кружка; інакше за Id.</summary>
    public string? Tint { get; init; }
    /// <summary>Літери у квадраті замість значка.</summary>
    public string? Initials { get; init; }
    /// <summary>Кружок із літерою, як у людини, але без відступу.</summary>
    public bool Face { get; init; }
    /// <summary>Веде далі: стрілка праворуч.</summary>
    public bool Into { get; init; }
    /// <summary>Скільки людей у голосі; зелений значок.</summary>
    public int Voices { get; init; }
    /// <summary>Коротка зелена позначка.</summary>
    public string? Near { get; init; }
    public int Unread { get; init; }
    /// <summary>Перед рядком риска.</summary>
    public bool Rule { get; init; }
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
