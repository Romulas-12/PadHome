namespace PadHome;

[Flags]
public enum PadButtons { None = 0, Up = 1, Down = 2, Left = 4, Right = 8, Cross = 16, Circle = 32, Ps = 64, Square = 128, Triangle = 256, L1 = 512, R1 = 1024, L2 = 2048, R2 = 4096, Create = 8192, Options = 16384 }

/// <summary>Розбирає звіти DualSense. USB і повний звіт Bluetooth мають однакове розташування, зсунуте на байт.</summary>
public static class DualSenseReport
{
    private const int StickLow = 64, StickHigh = 192;

    public static bool TryParse(ReadOnlySpan<byte> r, bool bluetooth, out PadButtons buttons)
    {
        buttons = PadButtons.None;
        if (r.Length < 1) return false;
        int stick, face, ps;
        switch (r[0])
        {
            case 0x31: stick = 2; face = 9; ps = 11; break;
            case 0x01 when bluetooth: stick = 1; face = 5; ps = 7; break;   // скорочений звіт
            case 0x01: stick = 1; face = 8; ps = 10; break;
            default: return false;
        }
        if (r.Length <= ps) return false;

        // Хрестовина: 0 = вгору, далі за годинниковою стрілкою, 8 = не натиснуто.
        buttons |= (r[face] & 0x0F) switch
        {
            0 => PadButtons.Up,
            1 => PadButtons.Up | PadButtons.Right,
            2 => PadButtons.Right,
            3 => PadButtons.Right | PadButtons.Down,
            4 => PadButtons.Down,
            5 => PadButtons.Down | PadButtons.Left,
            6 => PadButtons.Left,
            7 => PadButtons.Left | PadButtons.Up,
            _ => PadButtons.None
        };
        if ((r[face] & 0x10) != 0) buttons |= PadButtons.Square;
        if ((r[face] & 0x20) != 0) buttons |= PadButtons.Cross;
        if ((r[face] & 0x40) != 0) buttons |= PadButtons.Circle;
        if ((r[face] & 0x80) != 0) buttons |= PadButtons.Triangle;
        byte shoulder = r[face + 1];
        if ((shoulder & 0x01) != 0) buttons |= PadButtons.L1;
        if ((shoulder & 0x02) != 0) buttons |= PadButtons.R1;
        if ((shoulder & 0x04) != 0) buttons |= PadButtons.L2;
        if ((shoulder & 0x08) != 0) buttons |= PadButtons.R2;
        if ((shoulder & 0x10) != 0) buttons |= PadButtons.Create;
        if ((shoulder & 0x20) != 0) buttons |= PadButtons.Options;
        if ((r[ps] & 0x01) != 0) buttons |= PadButtons.Ps;
        if (r[stick] < StickLow) buttons |= PadButtons.Left;
        if (r[stick] > StickHigh) buttons |= PadButtons.Right;
        if (r[stick + 1] < StickLow) buttons |= PadButtons.Up;
        if (r[stick + 1] > StickHigh) buttons |= PadButtons.Down;
        return true;
    }
}

/// <summary>
/// Кнопка мікрофона. Під'єднаний кабелем геймпад ще й сам вимикає свій мікрофон, але повідомляє про це трохи згодом: тоді важить його стан,
/// інакше він і програма розійшлися б. У скороченому звіті Bluetooth цієї кнопки не шукаємо.
/// </summary>
public sealed class MicButton
{
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(200);
    private bool _down, _before;
    private TimeSpan? _due;

    /// <param name="muted">Новий стан мікрофона геймпада; null, якщо він не змінився.</param>
    /// <returns>true раз на кожне натискання.</returns>
    public bool Update(ReadOnlySpan<byte> r, bool bluetooth, TimeSpan time, out bool? muted)
    {
        muted = null;
        int button = r.Length > 0 ? r[0] switch { 0x31 => 11, 0x01 when !bluetooth => 10, _ => -1 } : -1, state = button + 44;
        if (button < 0 || r.Length <= state) return false;
        bool down = (r[button] & 0x04) != 0, now = (r[state] & 0x04) != 0;
        if (down && !_down && _due is null) (_due, _before) = (time + Settle, _was);
        (_down, _was) = (down, now);
        if (_due is not { } due || time < due) return false;
        _due = null;
        if (now != _before) muted = now;
        return true;
    }
    private bool _was;
}

/// <summary>
/// Перекладає кнопки DualSense на клавіші геймпада Windows (VK_GAMEPAD_*), які розуміють системний перемикач і застосунок Xbox.
/// Натиснуту клавішу завжди відпускає, навіть якщо вікно тим часом змінилося. Напрямки повторює, поки їх тримають.
/// </summary>
public sealed class GamepadKeys
{
    private const PadButtons Directions = PadButtons.Up | PadButtons.Down | PadButtons.Left | PadButtons.Right;
    private static readonly TimeSpan FirstRepeat = TimeSpan.FromMilliseconds(450), NextRepeat = TimeSpan.FromMilliseconds(120);
    private static readonly (PadButtons Button, ushort Key)[] Map =
    [
        (PadButtons.Cross, 0xC3), (PadButtons.Circle, 0xC4), (PadButtons.Square, 0xC5), (PadButtons.Triangle, 0xC6),
        (PadButtons.R1, 0xC7), (PadButtons.L1, 0xC8), (PadButtons.L2, 0xC9), (PadButtons.R2, 0xCA),
        (PadButtons.Up, 0xCB), (PadButtons.Down, 0xCC), (PadButtons.Left, 0xCD), (PadButtons.Right, 0xCE),
        (PadButtons.Options, 0xCF), (PadButtons.Create, 0xD0)
    ];
    private PadButtons _previous, _sent;
    private TimeSpan _repeatAt;

    /// <param name="active">Чи спереду вікно Windows, яке чекає на геймпад Xbox; питаємо, лише коли є що надіслати.</param>
    public List<(ushort Key, bool Up)> Update(PadButtons now, TimeSpan time, Func<bool> active)
    {
        var result = new List<(ushort, bool)>();
        var pressed = now & ~_previous;
        var released = _sent & ~now;
        var held = _sent & now & Directions;
        bool repeat = held != 0 && time >= _repeatAt;
        _previous = now;
        foreach (var (button, key) in Map) if (released.HasFlag(button)) result.Add((key, true));
        _sent &= now;
        if ((pressed == 0 && !repeat) || !active()) return result;
        foreach (var (button, key) in Map)
        {
            if (pressed.HasFlag(button)) { result.Add((key, false)); _sent |= button; }
            else if (repeat && held.HasFlag(button)) result.Add((key, false));
        }
        if ((pressed & Directions) != 0) _repeatAt = time + FirstRepeat;
        else if (repeat) _repeatAt = time + NextRepeat;
        return result;
    }
}

public enum PadEvent { PsShort, PsDouble, PsLong, Up, Down, Left, Right, Accept, Back, Close, PageLeft, PageRight, More }

/// <summary>
/// Перетворює стан кнопок на події. Довге натискання PS спрацьовує ще до відпускання, як на PS5.
/// Коротке чекає doublePress: раптом це перше з двох.
/// </summary>
public sealed class PadInterpreter(TimeSpan longPress, TimeSpan doublePress)
{
    private static readonly (PadButtons Button, PadEvent Event)[] Simple =
    [
        (PadButtons.Up, PadEvent.Up), (PadButtons.Down, PadEvent.Down), (PadButtons.Left, PadEvent.Left), (PadButtons.Right, PadEvent.Right),
        (PadButtons.Cross, PadEvent.Accept), (PadButtons.Circle, PadEvent.Back), (PadButtons.Square, PadEvent.Close), (PadButtons.Triangle, PadEvent.More),
        (PadButtons.L1, PadEvent.PageLeft), (PadButtons.R1, PadEvent.PageRight)
    ];
    private PadButtons _previous;
    private TimeSpan _psDownAt;
    private TimeSpan? _shortAt;   // коли відпустили перше коротке натискання
    private TimeSpan _repeatAt;
    private const PadButtons Repeating = PadButtons.Up | PadButtons.Down | PadButtons.Left | PadButtons.Right;
    private bool _handled;        // поточне натискання PS уже дало подію

    public IEnumerable<PadEvent> Update(PadButtons now, TimeSpan time)
    {
        var events = new List<PadEvent>();
        var pressed = now & ~_previous;
        bool psNow = now.HasFlag(PadButtons.Ps), psBefore = _previous.HasFlag(PadButtons.Ps);

        if (_shortAt is { } at && time - at > doublePress) { _shortAt = null; events.Add(PadEvent.PsShort); }
        if (psNow && !psBefore)
        {
            _psDownAt = time;
            _handled = _shortAt is not null;
            if (_handled) { _shortAt = null; events.Add(PadEvent.PsDouble); }
        }
        else if (!_handled && (psNow || psBefore) && time - _psDownAt >= longPress) { _handled = true; events.Add(PadEvent.PsLong); }
        else if (!_handled && !psNow && psBefore) _shortAt = time;

        // Напрямки повторюються, поки їх тримають.
        bool repeat = (now & _previous & Repeating) != 0 && time >= _repeatAt;
        foreach (var (button, e) in Simple)
            if (pressed.HasFlag(button) || (repeat && (now & Repeating).HasFlag(button))) events.Add(e);
        if ((pressed & Repeating) != 0) _repeatAt = time + TimeSpan.FromMilliseconds(450);
        else if (repeat) _repeatAt = time + TimeSpan.FromMilliseconds(120);
        _previous = now;
        return events;
    }

    /// <summary>Геймпад від'єднався: натиснуті кнопки вважаємо забутими, а не відпущеними.</summary>
    public void Reset() { _previous = PadButtons.None; _shortAt = null; _handled = false; }
}

/// <summary>Куди веде подвійне натискання PS: попереднє вікно, або null, якщо іншого нема.</summary>
public static class WindowOrder
{
    public static T? Previous<T>(IReadOnlyList<T> topToBottom, T foreground) where T : struct
    {
        foreach (var w in topToBottom) if (!w.Equals(foreground)) return w;
        return null;
    }
}

/// <summary>Стики від -1 до 1, вниз і вправо додатні.</summary>
public readonly record struct PadSticks(double LeftY, double RightX, double RightY)
{
    /// <summary>Викликати після вдалого DualSenseReport.TryParse: довжину там уже перевірено.</summary>
    public static PadSticks Parse(ReadOnlySpan<byte> r)
    {
        int left = r[0] == 0x31 ? 2 : 1;
        static double Axis(byte b) => Math.Clamp((b - 128) / 127.0, -1, 1);
        return new(Axis(r[left + 1]), Axis(r[left + 2]), Axis(r[left + 3]));
    }
}

/// <summary>
/// Який із кількох геймпадів слухати: перший, а далі той, на якому щось натиснули. Поки на активному щось тримають, інший його не перебиває:
/// інакше той самий геймпад, видний і через кабель, і через Bluetooth, натискав би двічі. Затиснуте без змін довше за Stuck не рахуємо:
/// геймпад може просто лежати кнопкою вниз.
/// </summary>
public sealed class PadChoice<T> where T : class
{
    private static readonly TimeSpan Stuck = TimeSpan.FromSeconds(2);
    private const double StickUsed = 0.4;
    private readonly Dictionary<T, (PadButtons Buttons, bool Stick, TimeSpan Changed)> _pads = [];

    public T? Active { get; private set; }

    /// <returns>true, якщо цей геймпад щойно став активним.</returns>
    public bool Report(T pad, PadButtons buttons, PadSticks sticks, TimeSpan time)
    {
        bool stick = Math.Abs(sticks.RightX) > StickUsed || Math.Abs(sticks.RightY) > StickUsed;
        bool known = _pads.TryGetValue(pad, out var was);
        // Те, що було затиснуто ще до під'єднання, натисканням не вважаємо.
        bool pressed = known && ((buttons & ~was.Buttons) != 0 || (stick && !was.Stick));
        if (!known || (buttons, stick) != (was.Buttons, was.Stick)) _pads[pad] = (buttons, stick, time);
        if (Active == pad || (Active is not null && (!pressed || Busy(time)))) return false;
        Active = pad;
        return true;
    }

    /// <returns>true, якщо від'єднали активний.</returns>
    public bool Gone(T pad)
    {
        _pads.Remove(pad);
        if (Active != pad) return false;
        Active = null;
        return true;
    }

    private bool Busy(TimeSpan time) => Active is { } pad && _pads[pad] is var p && (p.Buttons != PadButtons.None || p.Stick) && time - p.Changed < Stuck;
}

/// <param name="Left">true: натиснути ліву кнопку миші, false: відпустити.</param>
public readonly record struct CursorStep(int X, int Y, int Wheel, bool? Left, bool Escape, bool Keyboard);

/// <summary>
/// Миша з геймпада для програм, які геймпада не розуміють: правий стик рухає курсор, лівий гортає, R2 або ✕ натискає,
/// ○ це Esc, △ екранна клавіатура. Кнопка, натиснута ще в іншому вікні, нічого не робить, а затиснуту завжди відпускаємо.
/// </summary>
public sealed class StickCursor(double pixelsPerSecond)
{
    private const double DeadZone = 0.12, WheelPerSecond = 1800;   // 120 одиниць це одна поділка коліщатка
    private const PadButtons Click = PadButtons.R2 | PadButtons.Cross;
    /// <summary>Пікселів за секунду, коли стик відхилено повністю.</summary>
    public double Speed { get; set; } = pixelsPerSecond;
    private PadButtons _previous;
    private TimeSpan _last;
    private double _x, _y, _wheel;
    private bool _down;

    public CursorStep Update(PadButtons buttons, PadSticks sticks, TimeSpan time, bool active)
    {
        double dt = Math.Clamp((time - _last).TotalSeconds, 0, 0.05);
        _last = time;
        var pressed = buttons & ~_previous;
        _previous = buttons;
        bool? left = null;
        if (_down && (!active || (buttons & Click) == 0)) { _down = false; left = false; }
        if (!active) { _x = _y = _wheel = 0; return new(0, 0, 0, left, false, false); }
        if (!_down && (pressed & Click) != 0) { _down = true; left = true; }

        // Чим далі відхилено стик, тим швидше: біля центра курсор точний.
        double raw = Math.Sqrt(sticks.RightX * sticks.RightX + sticks.RightY * sticks.RightY), length = Math.Min(raw, 1);
        if (length > DeadZone)
        {
            double k = Math.Pow((length - DeadZone) / (1 - DeadZone), 2) / raw * Speed * dt;
            _x += sticks.RightX * k; _y += sticks.RightY * k;
        }
        double scroll = Math.Abs(sticks.LeftY);
        if (scroll > DeadZone) _wheel -= Math.Sign(sticks.LeftY) * Math.Pow((scroll - DeadZone) / (1 - DeadZone), 2) * WheelPerSecond * dt;
        int x = (int)_x, y = (int)_y, wheel = (int)(_wheel / 20) * 20;   // дрібніші кроки частина програм ігнорує
        _x -= x; _y -= y; _wheel -= wheel;
        return new(x, y, wheel, left, pressed.HasFlag(PadButtons.Circle), pressed.HasFlag(PadButtons.Triangle));
    }
}


/// <summary>Заряд DualSense: є лише в повних звітів, скорочений звіт Bluetooth його не має.</summary>
public static class DualSenseBattery
{
    public static (int Percent, bool Charging)? Parse(ReadOnlySpan<byte> r, bool bluetooth)
    {
        int at = r.Length > 0 ? r[0] switch { 0x31 => 54, 0x01 when !bluetooth => 53, _ => -1 } : -1;
        if (at < 0 || r.Length <= at) return null;
        int level = Math.Min((r[at] & 0x0F) * 10 + 5, 100);
        return (r[at] >> 4) switch { 0 => (level, false), 1 => (level, true), 2 => (100, true), _ => null };   // решта: помилка живлення
    }
}

/// <summary>Звук DualSense через кабель: стан гнізда й мікрофона та команда, куди виводити звук.</summary>
public static class DualSenseAudio
{
    /// <summary>Лише для звіту через USB.</summary>
    public static (bool Headphones, bool MicMuted)? Parse(ReadOnlySpan<byte> r) =>
        r.Length > 54 && r[0] == 0x01 ? ((r[54] & 0x01) != 0, (r[54] & 0x04) != 0) : null;

    /// <summary>Сам геймпад вбудований динамік не вмикає. Вібрації, курків і світла команда не чіпає: їхні позначки не виставлено.</summary>
    /// <param name="on">false: як було без PadHome.</param>
    public static byte[] Command(bool on, bool headphones, int length)
    {
        var r = new byte[Math.Max(length, 48)];
        r[0] = 0x02;
        r[1] = 0x80;   // куди виводити звук
        if (!on) return r;
        // Завжди вбудований мікрофон: навіть навушники без мікрофона геймпад часом має за гарнітуру й слухає тишу.
        r[8] = 0x01;
        if (headphones) return r;
        r[1] |= 0x20;   // гучність динаміка
        r[2] = 0x80;    // підсилення
        r[6] = 0x64;
        r[8] |= 0x30;   // динамік замість навушників
        r[38] = 0x02;
        return r;
    }

    /// <summary>Адреса Bluetooth з відповіді 0x09, молодший байт перший.</summary>
    public static ulong? Address(ReadOnlySpan<byte> r)
    {
        if (r.Length < 7 || r[0] != 0x09) return null;
        ulong address = 0;
        for (int i = 6; i >= 1; i--) address = address << 8 | r[i];
        return address == 0 ? null : address;
    }

    /// <summary>Наскільки сильно у звуці чути тон, 0–1.</summary>
    public static double Tone(ReadOnlySpan<float> sound, double frequency, double rate)
    {
        if (sound.Length == 0) return 0;
        double re = 0, im = 0;
        for (int i = 0; i < sound.Length; i++)
        {
            double angle = 2 * Math.PI * frequency * i / rate;
            re += sound[i] * Math.Cos(angle); im += sound[i] * Math.Sin(angle);
        }
        return 2 * Math.Sqrt(re * re + im * im) / sound.Length;
    }

    /// <summary>Гучність голосу для смужки, 0–100: від −60 дБ до 0.</summary>
    public static int Level(double peak) => peak <= 0 ? 0 : (int)Math.Clamp((20 * Math.Log10(peak) + 60) / 60 * 100, 0, 100);
}

/// <summary>
/// Коли сказати, що звук геймпада працює. На кабелі геймпад завжди видно й він безперервно шле звіти, навіть коли ним не користуються,
/// тому ввімкненим вважаємо той, на якому щось натиснули: щойно або вперше після під'єднання.
/// </summary>
public sealed class PadNews
{
    private static readonly TimeSpan Recent = TimeSpan.FromSeconds(60);
    private readonly object _gate = new();   // звук і кнопки читають різні потоки
    private TimeSpan? _used;
    private bool _waiting;

    /// <summary>Звук готовий.</summary>
    /// <returns>true: сказати зараз.</returns>
    public bool Ready(TimeSpan now)
    {
        lock (_gate) return !(_waiting = _used is not { } used || now - used > Recent);
    }

    /// <summary>На геймпаді щось натиснули.</summary>
    /// <param name="here">На екрані сеанс цього користувача.</param>
    /// <returns>true: сказати зараз те, що чекало.</returns>
    public bool Used(TimeSpan now, bool here)
    {
        lock (_gate)
        {
            _used = now;
            if (!_waiting || !here) return false;
            _waiting = false;
            return true;
        }
    }

    /// <summary>Геймпад від'єднали або звук вимкнули.</summary>
    public void Gone() { lock (_gate) _waiting = false; }
}

/// <summary>Щойно під'єднаний геймпад Windows робить основним виходом. Повертає той, що був; вибраного користувачем пізніше не чіпає.</summary>
public sealed class OutputGuard(string? keep)
{
    public string? Keep { get; private set; } = keep;

    /// <returns>Вихід, який треба повернути.</returns>
    public string? Update(string? current, string? pad, IEnumerable<string> outputs, bool fresh)
    {
        if (current is null) return null;
        if (current != pad) { Keep = current; return null; }
        return fresh && Keep is { } old && old != pad && outputs.Contains(old) ? old : null;
    }
}

/// <summary>Запит заряду миші ROG і відповідь на нього.</summary>
public static class RogMouseReport
{
    public static readonly byte[] Question = [0x03, 0x12, 0x07];
    public static (int Percent, bool Charging)? Parse(ReadOnlySpan<byte> r) =>
        r.Length > 10 && r[..3].SequenceEqual(Question) && r[5] <= 100 ? (r[5], r[10] > 0) : null;
}
