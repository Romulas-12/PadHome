using System.IO;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace PadHome;

/// <summary>
/// Сторінки магазинів у WebView2, компоненті самої Windows. У кожного магазину власний профіль, тож вони не бачать входів одне одного;
/// кукі в ньому шифрує Windows для цього користувача. Лише з потоку інтерфейсу.
/// </summary>
internal sealed class Browser : IDisposable
{
    private static readonly IntPtr Nowhere = new(-3);   // вікно без зображення: для запитів у фоні
    private readonly CoreWebView2Controller _controller;

    public CoreWebView2 Web => _controller.CoreWebView2;
    public CoreWebView2Controller View => _controller;

    private Browser(CoreWebView2Controller controller) => _controller = controller;

    public static async Task<Browser> Open(string profile, IntPtr window = default)
    {
        Directory.CreateDirectory(profile);
        var environment = await CoreWebView2Environment.CreateAsync(null, profile);
        var controller = await environment.CreateCoreWebView2ControllerAsync(window == default ? Nowhere : window);
        var settings = controller.CoreWebView2.Settings;
        settings.AreDevToolsEnabled = settings.AreDefaultContextMenusEnabled = settings.IsStatusBarEnabled = false;
        settings.IsPasswordAutosaveEnabled = settings.IsGeneralAutofillEnabled = false;   // паролів не зберігаємо навіть тут
        controller.CoreWebView2.DownloadStarting += (_, e) => e.Cancel = true;
        return new Browser(controller);
    }

    /// <summary>Відкриває сторінку й чекає, доки вона завантажиться разом з усіма переадресаціями.</summary>
    public async Task Go(string address)
    {
        var done = new TaskCompletionSource<CoreWebView2WebErrorStatus?>();
        void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e) => done.TrySetResult(e.IsSuccess || e.HttpStatusCode > 0 ? null : e.WebErrorStatus);
        Web.NavigationCompleted += Completed;
        try
        {
            Web.Navigate(address);
            if (await Task.WhenAny(done.Task, Task.Delay(45_000)) != done.Task) throw new TimeoutException($"{new Uri(address).Host} не відповідає");
            if (done.Task.Result is { } error and not CoreWebView2WebErrorStatus.OperationCanceled) throw new IOException($"{new Uri(address).Host}: {error}");
        }
        finally { Web.NavigationCompleted -= Completed; }
    }

    /// <summary>Запит до сайту відкритої сторінки, з її входом.</summary>
    public async Task<string> Ask(string path) => JsonSerializer.Deserialize<string>(await Web.ExecuteScriptAsync(
        $"(() => {{ const r = new XMLHttpRequest(); r.open('GET', {JsonSerializer.Serialize(path)}, false); try {{ r.send(); return r.responseText; }} catch {{ return ''; }} }})()")) ?? "";

    public async Task<string?> Cookie(string address, string name) => (await Web.CookieManager.GetCookiesAsync(address)).FirstOrDefault(c => c.Name == name)?.Value;

    /// <summary>
    /// Частина сайтів тримає вхід лише до закриття браузера, а наш закривається одразу. Лишаємо такі кукі на місяць, у тому самому зашифрованому профілі;
    /// коли завершити вхід насправді, однаково вирішує сайт, а «Вийти» стирає все.
    /// </summary>
    public async Task KeepSession()
    {
        foreach (var c in (await Web.CookieManager.GetCookiesAsync(null)).Where(c => c.IsSession))
        {
            c.Expires = DateTime.Now.AddDays(30);
            Web.CookieManager.AddOrUpdateCookie(c);
        }
    }

    /// <summary>Вікно закривається, а сторінка працює далі у фоні.</summary>
    public void Detach() { View.IsVisible = false; View.ParentWindow = Hidden.Value.Handle; }
    private static readonly Lazy<System.Windows.Interop.HwndSource> Hidden = new(() => new(new System.Windows.Interop.HwndSourceParameters("PadHome web", 1, 1) { WindowStyle = unchecked((int)0x80000000) }));   // справжнє, але невидиме вікно

    public Uri? Address => Uri.TryCreate(Web.Source, UriKind.Absolute, out var uri) ? uri : null;

    public void Dispose() => _controller.Close();
}
