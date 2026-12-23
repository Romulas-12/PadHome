using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using static PadHome.Paint;

namespace PadHome;

/// <summary>Коротка підказка внизу поверх чужого вікна. Не забирає фокуса й пропускає мишу.</summary>
internal sealed class Hint
{
    private readonly Func<(string Button, string Text)[]> _items;
    private Window? _window;
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(7) };

    public Hint(Func<(string, string)[]> items) { _items = items; _timer.Tick += (_, _) => Hide(); }

    private Window Make()
    {
        var items = _items();
        double w = SystemParameters.PrimaryScreenWidth, h = SystemParameters.PrimaryScreenHeight, width = HintsWidth(items) + 56, height = 52;
        var window = new Window
        {
            Title = "PadHome", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent,
            Topmost = true, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = (w - width) / 2, Top = h - height - 74, Width = width, Height = height,
            Content = new Surface(dc =>
            {
                dc.DrawRoundedRectangle(PanelFill, new Pen(Focus, 1), new Rect(1, 1, width - 2, height - 2), 14, 14);
                Hints(dc, 28, (height - 20) / 2, false, items);
            })
        };
        Native.PassThrough(new WindowInteropHelper(window).EnsureHandle());
        return window;
    }

    public void Show() { Hide(); _window = Make(); _window.Show(); _timer.Start(); }
    public void Hide() { _timer.Stop(); _window?.Close(); _window = null; }
}
