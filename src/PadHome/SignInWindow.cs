using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using static PadHome.Lang;
using static PadHome.Paint;

namespace PadHome;

/// <summary>
/// Сторінка входу магазину на весь екран PadHome. Угорі завжди справжня адреса сайту. PadHome не читає того, що вводять на сторінці,
/// лише перевіряє після кожного переходу, чи вхід уже завершено.
/// </summary>
internal sealed class SignInWindow
{
    /// <summary>Відкрите вікно входу: у ньому стик рухає курсор.</summary>
    public static IntPtr Handle { get; private set; }

    private readonly double _w = SystemParameters.PrimaryScreenWidth, _h = SystemParameters.PrimaryScreenHeight, _k;
    private readonly IAccountStore _store;
    private readonly Window _window;
    private readonly Surface _surface;
    private readonly TaskCompletionSource<bool> _done = new();
    private readonly Brush _backdrop;
    private Browser? _browser;
    private bool _over, _overHint;
    private Rect _closeHint = Rect.Empty;   // підказка «Закрити» внизу

    /// <returns>Браузер із виконаним входом; null, якщо користувач передумав.</returns>
    public static async Task<Browser?> Show(IAccountStore store, string profile)
    {
        if (Handle != IntPtr.Zero) return null;
        var window = new SignInWindow(store);
        bool done = false;
        try
        {
            done = await window.Run(profile);
            if (done) window._browser!.Detach();
            return done ? window._browser : null;
        }
        finally { window.Close(!done); }
    }

    private Rect Bar => new((_w - 1100 * _k) / 2, 56 * _k, 1100 * _k, 60 * _k);
    private Rect Body => new(Bar.X, Bar.Bottom, Bar.Width, _h - Bar.Bottom - 70 * _k);
    private Rect CloseBox => new(Bar.Right - 134 * _k, Bar.Y + 10 * _k, 120 * _k, 40 * _k);

    private SignInWindow(IAccountStore store)
    {
        _k = Math.Min(_w / 1600, _h / 900);
        _store = store;
        _backdrop = Backdrop(_w, _h, Themes.Current.Background, 0.6);
        _surface = new Surface(Draw);
        _window = new Window
        {
            Title = $"{T("Вхід", "Sign in")}: {store.Name}", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Background = Brushes.Black,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Width = _w, Height = _h, Content = _surface, ShowInTaskbar = false
        };
        _window.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) _done.TrySetResult(false); };
        _window.MouseMove += (_, e) => { var p = e.GetPosition(_surface); bool over = CloseBox.Contains(p), hint = _closeHint.Contains(p); if (over != _over || hint != _overHint) { (_over, _overHint) = (over, hint); _surface.InvalidateVisual(); if (over || hint) Sounds.Move(); } };
        _window.MouseLeftButtonUp += (_, e) => { var p = e.GetPosition(_surface); if (CloseBox.Contains(p) || _closeHint.Contains(p)) _done.TrySetResult(false); };
        _window.Closed += (_, _) => _done.TrySetResult(false);
    }

    private async Task<bool> Run(string profile)
    {
        Handle = new WindowInteropHelper(_window).EnsureHandle();
        _window.Show();
        Native.BringToFront(Handle);
        _browser = await Browser.Open(profile, Handle);
        double scale = Paint.Scale;
        _browser.View.Bounds = new((int)(Body.X * scale), (int)(Body.Y * scale), (int)(Body.Width * scale), (int)(Body.Height * scale));
        _browser.View.IsVisible = true;
        var web = _browser.Web;
        web.SourceChanged += (_, _) => _surface.InvalidateVisual();
        // Вхід через Google чи Apple відкриває нове вікно: воно має лишитися тут, з видимою адресою.
        web.NewWindowRequested += (_, e) => { e.Handled = true; if (e.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) web.Navigate(e.Uri); };
        web.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && e.Uri != "about:blank") e.Cancel = true; };
        web.NavigationCompleted += async (_, _) =>
        {
            try { if (!_done.Task.IsCompleted && await _store.SignedIn(_browser)) _done.TrySetResult(true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { }   // вікно вже закривають
        };
        _browser.View.AcceleratorKeyPressed += (_, e) => { if (e.VirtualKey == 0x1B && e.KeyEventKind == Microsoft.Web.WebView2.Core.CoreWebView2KeyEventKind.KeyDown) { e.Handled = true; _done.TrySetResult(false); } };
        web.Navigate(_store.SignInPage);
        _browser.View.MoveFocus(Microsoft.Web.WebView2.Core.CoreWebView2MoveFocusReason.Programmatic);
        return await _done.Task;
    }

    private void Close(bool browser)
    {
        Handle = IntPtr.Zero;
        if (browser) _browser?.Dispose();
        _window.Close();
    }

    private void Draw(DrawingContext dc)
    {
        dc.DrawRectangle(_backdrop, null, new Rect(0, 0, _w, _h));
        var bar = Bar;
        dc.DrawRoundedRectangle(PanelFill, null, new Rect(bar.X, bar.Y, bar.Width, bar.Height + 20 * _k), 16 * _k, 16 * _k);
        dc.DrawRectangle(PanelFill, null, Body);
        var title = Layout(_window.Title, 21 * _k, Fore, Font, 0, 1);
        dc.DrawText(title, new Point(bar.X + 24 * _k, bar.Y + (bar.Height - title.Height) / 2));
        if (_browser?.Address is { Host.Length: > 0 } address)
        {
            double x = bar.X + title.Width + 50 * _k;
            Write(dc, "\uE72E", x, bar.Y + 22 * _k, 16 * _k, Dim, Glyphs);
            Write(dc, address.Host, x + 24 * _k, bar.Y + 18 * _k, 18 * _k, Dim, Font, max: CloseBox.X - x - 40 * _k);
        }
        else Write(dc, T("Відкриваю сторінку…", "Opening the page…"), _w / 2, _h / 2, 22 * _k, Dim, Font, center: true);
        dc.DrawRoundedRectangle(_over ? ButtonFill : Focus, new Pen(Dim, 1.2 * _k), CloseBox, 20 * _k, 20 * _k);
        Write(dc, T("Закрити", "Close"), CloseBox.X + CloseBox.Width / 2, CloseBox.Y + 9 * _k, 17 * _k, _over ? ButtonInk : Fore, Font, center: true);
        (string, string)[] hints = Input.Pad
            ? [(T("Правий стик", "Right stick"), T("Курсор", "Cursor")), ("R2", T("Натиснути", "Click")), (T("Лівий стик", "Left stick"), T("Гортати", "Scroll")), ("△", T("Клавіатура", "Keyboard")), ("○", T("Закрити", "Close"))]
            : [("○", T("Закрити", "Close"))];
        _closeHint = Hints(dc, bar.X, _h - 46 * _k, false, hints).Find(h => h.Button == "○")?.Box ?? Rect.Empty;
        if (_overHint) { dc.PushOpacity(0.12); dc.DrawRoundedRectangle(Fore, null, _closeHint, 10, 10); dc.Pop(); }
    }
}
