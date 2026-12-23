namespace PadHome;

internal enum Device { Pad, Keys, Mouse }

/// <summary>
/// Чим зараз керують. Підказки показують кнопки геймпада, лише коли він увімкнений і ним користуються;
/// рамки довкола вибраного нема, коли його й так показує курсор миші.
/// </summary>
internal static class Input
{
    private static volatile bool _connected;
    private static volatile Device _device = Device.Keys;

    public static bool Pad => _connected && _device == Device.Pad;
    public static bool Mouse => _device == Device.Mouse;
    /// <summary>Не обов'язково з потоку інтерфейсу.</summary>
    public static event Action? Changed;

    public static void Connected(bool on)
    {
        _connected = on;
        if (on) Use(Device.Pad); else if (_device == Device.Pad) Use(Device.Keys);
    }

    public static void Use(Device device)
    {
        if (_device == device) return;
        _device = device;
        Changed?.Invoke();
    }

    /// <summary>Чи мишу справді посунули. Де вона стояла до першого руху, ще не рух, а легке тремтіння не відбирає керування в геймпада.</summary>
    public static bool Moved(ref System.Windows.Point? last, System.Windows.Point now)
    {
        if (last is not { } from) { last = now; return false; }
        if (from == now || (!Mouse && (now - from).Length <= 8)) return false;
        last = now;
        return true;
    }

    /// <summary>Клавіша, що робить те саме, що й кнопка.</summary>
    public static string Label(string button) => Pad ? button : button switch
    {
        "✕" => "Enter", "○" => "Esc", "□" => "Del", "△" => "Tab", "L1 R1" => "PgUp PgDn", "PS" => "Win", "◂ ▸" => "← →", _ => button
    };
}
