using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using static PadHome.Lang;
using static PadHome.Paint;

namespace PadHome;

/// <summary>Відлік до сну поверх усіх вікон. Не забирає фокуса й пропускає мишу.</summary>
internal sealed class SleepNotice
{
    private const double Width = 560, Height = 66;
    private Window? _window;
    private Surface? _surface;
    private int _seconds;

    public void Show(int seconds)
    {
        if (_window is not null && _seconds == seconds) return;
        _seconds = seconds;
        if (_window is null)
        {
            var (w, h) = Native.ScreenPixels;
            _surface = new Surface(Draw);
            _window = new Window
            {
                Title = "PadHome", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent,
                Topmost = true, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
                Left = (w / Scale - Width) / 2, Top = h / Scale - Height - 70, Width = Width, Height = Height, Content = _surface
            };
            Native.PassThrough(new WindowInteropHelper(_window).EnsureHandle());
            _window.Show();
        }
        _surface!.InvalidateVisual();
    }

    public void Hide() { _window?.Close(); (_window, _surface) = (null, null); }

    private void Draw(DrawingContext dc)
    {
        dc.DrawRoundedRectangle(PanelFill, new Pen(Focus, 1.5), new Rect(1, 1, Width - 2, Height - 2), 18, 18);
        Write(dc, "\uE708", 38, 21, 24, Fore, Glyphs, center: true);
        Write(dc, $"{T("Усе завантажено. Сон через", "All downloaded. Sleep in")} {_seconds} {T("с", "s")}", 66, 20, 18, Fore, Font);
        Write(dc, T("будь-яка кнопка скасує", "any button cancels"), Width - 24, 23, 14, Dim, Font, right: true);
    }
}
