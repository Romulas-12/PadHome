using System.Windows.Input;

namespace PadHome;

/// <summary>Клавіатура робить те саме, що геймпад.</summary>
internal static class Keys
{
    public static PadEvent? Map(Key key) => key switch
    {
        Key.Up => PadEvent.Up, Key.Down => PadEvent.Down, Key.Left => PadEvent.Left, Key.Right => PadEvent.Right, Key.PageUp => PadEvent.PageLeft,
        Key.PageDown => PadEvent.PageRight, Key.Enter => PadEvent.Accept, Key.Escape => PadEvent.Back, Key.Delete => PadEvent.Close, Key.Tab => PadEvent.More, _ => null
    };
}
