using Windows.UI.ViewManagement;

namespace PadHome;

/// <summary>Колір і режим застосунків, вибрані в «Параметрах» Windows.</summary>
internal static class WindowsColors
{
    private static readonly UISettings Ui = new();   // без посилання подія зникла б разом з об'єктом
    private static WindowsLook? _forced;

    public static WindowsLook Now { get; private set; } = Read();
    /// <summary>Не з потоку інтерфейсу.</summary>
    public static event Action? Changed;

    static WindowsColors() => Ui.ColorValuesChanged += (_, _) =>
    {
        var next = Read();   // Windows повідомляє кілька разів на одну зміну
        if (next == Now) return;
        Now = next;
        Changed?.Invoke();
    };

    /// <summary>Для авторів тем: --look=light,#0078D4 показує PadHome так, ніби у Windows вибрано це.</summary>
    public static void Force(string look)
    {
        var parts = look.Split(',');
        if (parts.Length == 2 && ThemeSpec.Hex(parts[1]) is { } accent) Now = (_forced = new(parts[0] == "light", accent)).Value;
    }

    private static WindowsLook Read()
    {
        if (_forced is { } forced) return forced;
        try
        {
            var accent = Ui.GetColorValue(UIColorType.Accent);
            var back = Ui.GetColorValue(UIColorType.Background);   // біле у світлому режимі, чорне в темному
            return new(back.R + back.G + back.B > 384, accent.R << 16 | accent.G << 8 | accent.B);
        }
        catch (Exception ex) { Log.Write($"Кольори Windows: {ex.Message}"); return WindowsLook.Usual; }
    }
}
