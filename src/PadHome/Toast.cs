using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using static PadHome.Paint;

namespace PadHome;

/// <summary>Коротке повідомлення вгорі поверх гри. Не забирає фокуса й пропускає мишу.</summary>
internal sealed class Toast
{
    private Window? _window;
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(8) };

    private readonly Queue<(string Glyph, string Text)> _waiting = new();

    public Toast() => _timer.Tick += (_, _) => { Hide(); Next(); };

    /// <summary>Одразу замість поточного й ненадовго.</summary>
    public void ShowNow(string glyph, string text)
    {
        Hide();
        Open(glyph, text);
        _timer.Interval = TimeSpan.FromSeconds(2);
    }

    /// <summary>Кілька повідомлень показуються по черзі.</summary>
    public void Show(string glyph, string text)
    {
        _waiting.Enqueue((glyph, text));
        if (_window is null) Next();
    }

    private void Next()
    {
        if (_waiting.TryDequeue(out var next)) Open(next.Glyph, next.Text);
    }

    private void Open(string glyph, string text)
    {
        _timer.Interval = TimeSpan.FromSeconds(8);
        var line = Layout(text, 19, Fore, Font, 900, 1);
        double width = line.Width + 96, height = 60;
        _window = new Window
        {
            Title = "PadHome", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent,
            Topmost = true, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = (SystemParameters.PrimaryScreenWidth - width) / 2, Top = 34, Width = width, Height = height,
            Content = new Surface(dc =>
            {
                dc.DrawRoundedRectangle(PanelFill, new Pen(Accent, 2), new Rect(1, 1, width - 2, height - 2), 29, 29);
                Icon(dc, glyph, 40, 17, 25, Fore);
                dc.DrawText(line, new Point(66, (height - line.Height) / 2));
            })
        };
        Native.PassThrough(new WindowInteropHelper(_window).EnsureHandle());
        _window.Show();
        _timer.Start();
    }

    private void Hide() { _timer.Stop(); _window?.Close(); _window = null; }
}
