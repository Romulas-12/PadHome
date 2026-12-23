namespace PadHome;

/// <summary>Чим зараз керують: підказки показують кнопки геймпада, лише коли він увімкнений і ним користуються.</summary>
internal static class Input
{
    private static volatile bool _connected, _pad;

    public static bool Pad => _connected && _pad;
    /// <summary>Не обов'язково з потоку інтерфейсу.</summary>
    public static event Action? Changed;

    public static void Connected(bool on) { _connected = on; Use(on); }

    public static void Use(bool pad)
    {
        if (_pad == pad) return;
        _pad = pad;
        Changed?.Invoke();
    }

    /// <summary>Клавіша, що робить те саме, що й кнопка.</summary>
    public static string Label(string button) => Pad ? button : button switch
    {
        "✕" => "Enter", "○" => "Esc", "□" => "Del", "△" => "Tab", "L1 R1" => "PgUp PgDn", "PS" => "Ctrl+Alt+M", "◂ ▸" => "← →", _ => button
    };
}
