using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using Windows.Management.Deployment;

namespace PadHome;

/// <summary>Нові версії з GitHub. Перевіряє сам, але встановлює лише на прохання користувача.</summary>
internal static class Updates
{
    private const string Latest = "https://api.github.com/repos/Romulas-12/PadHome/releases/latest";
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "PadHome");
    private static readonly HttpClient Client = MakeClient();
    private static int _busy;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterApplicationRestart(string? arguments, int flags);

    public static Version Current { get; } = typeof(Updates).Assembly.GetName().Version is { } v ? new(v.Major, v.Minor, v.Build) : new(0, 0, 0);
    /// <summary>Новіша за поточну.</summary>
    public static Release? Available { get; private set; }
    public static DateTime? CheckedAt { get; private set; }
    public static string Status { get; private set; } = "";
    public static bool Busy => _busy != 0;
    /// <summary>Замінити можна лише версію, встановлену в теці користувача: в інші PadHome писати не має права.</summary>
    public static bool CanInstall { get; } = Native.Packaged && AppContext.BaseDirectory.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Не з потоку інтерфейсу.</summary>
    public static event Action? Changed;

    private static HttpClient MakeClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PadHome", null));   // без нього GitHub відмовляє; версії чи ПК не називаємо
        return client;
    }

    public static void Check() => Run(async () =>
    {
        Status = Lang.T("Перевіряю…", "Checking…");
        Changed?.Invoke();
        using var response = await Client.GetAsync(Latest);
        if (response.StatusCode != System.Net.HttpStatusCode.NotFound) response.EnsureSuccessStatusCode();   // 404: випусків ще не було
        var release = response.IsSuccessStatusCode ? Release.Parse(await response.Content.ReadAsStringAsync()) : null;
        Available = release?.Version > Current ? release : null;
        CheckedAt = DateTime.Now;
        Status = "";
        if (Available is not null) Log.Write($"Доступна версія {Available.Version}");
    });

    public static void Install() => Run(async () =>
    {
        if (Available is not { } release || !CanInstall) return;
        var archive = Path.Combine(Path.GetTempPath(), $"PadHome-{release.Version}.zip");
        try
        {
            using (var response = await Client.GetAsync(release.Address, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                await using var from = await response.Content.ReadAsStreamAsync();
                await using var to = File.Create(archive);
                var buffer = new byte[128 * 1024];
                long done = 0; int shown = -1;
                for (int n; (n = await from.ReadAsync(buffer)) > 0;)
                {
                    if ((done += n) > release.Size) throw new InvalidDataException("файл більший, ніж має бути");
                    await to.WriteAsync(buffer.AsMemory(0, n));
                    int percent = (int)(done * 100 / release.Size);
                    if (percent == shown) continue;
                    shown = percent;
                    Status = $"{Lang.T("Завантажую", "Downloading")}: {percent}%";
                    Changed?.Invoke();
                }
            }
            Status = Lang.T("Встановлюю, PadHome зараз перезапуститься…", "Installing, PadHome will restart now…");
            Changed?.Invoke();
            var folder = UpdateFiles.Unpack(archive, Root, release);
            Log.Write($"Оновлення: {Current} → {release.Version}");
            _ = RegisterApplicationRestart(null, 0);   // Windows закриє нас і після заміни запустить нову версію
            // Тих, хто працює менше хвилини, Windows не перезапускає.
            var early = TimeSpan.FromSeconds(63) - (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime);
            if (early > TimeSpan.Zero) await Task.Delay(early);
            var options = new RegisterPackageOptions { DeveloperMode = true, ForceAppShutdown = true };
            var result = await new PackageManager().RegisterPackageByUriAsync(new Uri(Path.Combine(folder, "AppxManifest.xml")), options);
            if (!result.IsRegistered) throw new InvalidOperationException($"{result.ExtendedErrorCode?.HResult:X8} {result.ErrorText}");
        }
        finally { try { File.Delete(archive); } catch (IOException) { } }
    });

    /// <summary>Прибирає версії, до яких уже не повертатимуться.</summary>
    public static void Clean() => Task.Run(() =>
    {
        if (!CanInstall) return;
        try { foreach (var folder in UpdateFiles.Old(Directory.EnumerateDirectories(Root), Current)) { Directory.Delete(folder, true); Log.Write($"Прибрано стару версію: {Path.GetFileName(folder)}"); } }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"Старі версії: {ex.Message}"); }
    });

    private static async void Run(Func<Task> work)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try { await Task.Run(work); }
        catch (Exception ex)
        {
            Log.Write($"Оновлення: {ex.Message}");
            Status = ex is HttpRequestException or TaskCanceledException ? Lang.T("GitHub не відповідає, спробуйте пізніше", "GitHub is not responding, try again later") : Lang.T("Не вдалося оновити, лишається поточна версія", "The update failed, the current version stays");
        }
        finally { _busy = 0; }
        Changed?.Invoke();
    }
}
