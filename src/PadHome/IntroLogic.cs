namespace PadHome;

/// <summary>Перебіг заставки під час запуску: значок складається, чекає на бібліотеку й розсипається. Час у секундах.</summary>
internal sealed class IntroClock
{
    /// <summary>Найменше триває стільки, щоб значок устиг скластися й постояти.</summary>
    public const double Least = 2.1;
    /// <summary>Після цього видно напис, а кнопка веде на головний екран, навіть якщо бібліотека ще не готова.</summary>
    public const double Patience = 4;
    /// <summary>Довше не тримаємо: магазин міг не відповісти зовсім.</summary>
    public const double Limit = 20;
    private const double Leaving = 0.95, Cutting = 0.6;

    private bool _ready, _hurry;

    public double Time { get; private set; }
    /// <summary>Коли значок почав розсипатися.</summary>
    public double? End { get; private set; }
    /// <summary>Коли заставку пропустили кнопкою: вона просто гасне.</summary>
    public double? Cut { get; private set; }

    /// <summary>Головного екрана ще не видно, тож натискання йдуть заставці.</summary>
    public bool Holds => End is null && Cut is null;
    public bool Done => Time - End >= Leaving || Time - Cut >= Cutting;
    /// <summary>Скільки минуло від кінця збирання; від'ємного не буває.</summary>
    public double After => End is { } end ? Time - end : 0;
    public double Opacity => Cut is { } cut ? 1 - Part(Time, cut, 0.25) : 1;
    /// <summary>Наскільки з'явився головний екран, від 0 до 1.</summary>
    public double Home => End is { } end ? Out(Part(Time, end + 0.1, 0.6)) : Cut is { } cut ? Out(Part(Time, cut + 0.05, 0.5)) : 0;
    public double Message => Part(Time, Patience, 0.5) * (1 - Part(After, 0, 0.3));

    public void Step(double dt)
    {
        Time += dt;
        if (Holds && ((_ready && Time >= Least) || Time >= Limit)) End = Time;
    }

    /// <summary>Бібліотеку прочитано.</summary>
    public void Arrived() { _ready = true; if (_hurry) Skip(); }

    /// <summary>Натиснули будь-що. Поки бібліотеки нема, спершу чекаємо на неї: порожній екран гірший за заставку.</summary>
    public void Press() { _hurry = true; if (_ready || Time >= Patience) Skip(); }

    private void Skip() { if (Holds) Cut = Time; }

    /// <summary>Яка частина проміжку минула, від 0 до 1.</summary>
    public static double Part(double time, double from, double length) => Math.Clamp((time - from) / length, 0, 1);
    public static double Out(double x) => 1 - Math.Pow(1 - x, 3);
    public static double InOut(double x) => x < 0.5 ? 4 * x * x * x : 1 - Math.Pow(2 - 2 * x, 3) / 2;
}

/// <summary>Іскра: одна крапка значка. Місце в координатах іконки, 256×256.</summary>
/// <param name="Ink">Колір: 0 дах і геймпад, 1 стіни, 2 кнопки.</param>
/// <param name="At">Коли сідає на місце.</param>
/// <param name="Angle">Звідки прилітає.</param>
/// <param name="Far">Як здалека, в одиницях екрана 1600×900.</param>
/// <param name="Out">Коли відривається від початку розпаду.</param>
internal readonly record struct Spark(double X, double Y, int Ink, double At, double Angle, double Far, double Out)
{
    /// <summary>Крок сітки й радіус крапки: кола такого радіуса закривають усе без проміжків.</summary>
    public const double Step = 4 * 256 / 300.0, Radius = 2.6 * 256 / 300.0;
    /// <summary>Скільки летить на місце.</summary>
    public const double Flight = 0.75;

    /// <param name="ink">Колір значка під крапкою; null: там порожньо.</param>
    public static List<Spark> Lay(Func<double, double, int?> ink)
    {
        var random = new Random(12);   // щоразу однаково
        double R() => random.NextDouble();
        var sparks = new List<Spark>();
        int row = 0;
        for (double y = 0; y <= 256; y += Step * Math.Sqrt(3) / 2, row++)
            for (double x = row % 2 * Step / 2; x <= 256; x += Step)
            {
                if (ink(x, y) is not { } color) continue;
                // Дах зліва направо, стіни згори вниз, геймпад зліва направо.
                double at = color == 1 ? 1.05 + Math.Clamp((y - 70) / 70, 0, 1) * 0.35
                    : y < 138 ? 0.7 + Math.Clamp((x - 24) / 208, 0, 1) * 0.55
                    : 1.2 + Math.Clamp((x - 50) / 156, 0, 1) * 0.55;
                sparks.Add(new(x, y, color, at + (R() - 0.5) * 0.2, Math.Atan2(y - 128, x - 128) + (R() - 0.5) * 1.5, 330 + R() * 480, R() * 0.3));
            }
        return sparks;
    }

    /// <summary>Де крапка зараз: 0 далеко, 1 на місці; і як її видно. null: сидить у значку або вже зникла.</summary>
    public (double Near, double Opacity)? Fly(double time, double after)
    {
        if (time < At)
        {
            double near = IntroClock.InOut(IntroClock.Part(time, At - Flight, Flight));
            return (near, IntroClock.Part(time, 0, 0.35) * (0.3 + 0.7 * near));
        }
        double gone = IntroClock.Part(after, Out, 0.6);
        return gone is > 0 and < 1 ? (1 - IntroClock.Out(gone) * 0.55, Math.Pow(1 - gone, 1.5)) : null;
    }

    public bool Sits(double time, double after) => time >= At && after <= Out;
}
