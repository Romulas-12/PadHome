using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using Windows.Management.Deployment;

namespace PadHome;

/// <summary>Нові версії з GitHub. Перевіряє сам, але встановлює лише на прохання користувача.</summary>
internal static class Updates
{
    private const string Releases = "https://api.github.com/repos/Romulas-12/PadHome/releases", Latest = Releases + "/latest";
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "PadHome");
    private static readonly HttpClient Client = MakeClient();
    private static int _busy;

    public static Version Current { get; } = Version.TryParse(System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyFileVersionAttribute>(typeof(Updates).Assembly)?.Version, out var v) ? new(v.Major, v.Minor, v.Build) : new(0, 0, 0);
    /// <summary>Новіша за поточну.</summary>
    public static Release? Available { get; private set; }
    private static Dictionary<string, ModuleRelease> _modules = [];
    /// <summary>Новіший за завантажений модуль цього магазину.</summary>
    public static ModuleRelease? ModuleFor(IStore store) => _modules.TryGetValue(store.Id, out var r) && r.Version > Modules.Of(store)?.Version && ModuleFiles.Tries(Path.Combine(Modules.Root, r.Id, r.Version.ToString(), r.File + ".dll")) < ModuleFiles.MaxTries ? r : null;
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
        // Модулі магазинів мають власні випуски, не позначені як останні.
        _modules = ModuleRelease.Parse(await Client.GetStringAsync(Releases + "?per_page=50"), StoreContract.Version);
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
            var folder = UpdateFiles.Unpack(archive, Root, release, Windows.ApplicationModel.Package.Current.Id.Name);
            Modules.Introduce(Directory.EnumerateFiles(folder, "PadHome*.dll", SearchOption.AllDirectories));
            File.Delete(archive);   // далі нас закриють, і finally вже не спрацює
            Log.Write($"Оновлення: {Current} → {release.Version}");
            RestartLater();
            var options = new RegisterPackageOptions { DeveloperMode = true, ForceAppShutdown = true };
            var result = await new PackageManager().RegisterPackageByUriAsync(new Uri(Path.Combine(folder, "AppxManifest.xml")), options);
            if (!result.IsRegistered) throw new InvalidOperationException($"{result.ExtendedErrorCode?.HResult:X8} {result.ErrorText}");
        }
        finally { try { File.Delete(archive); } catch (IOException) { } }
    });

    /// <summary>Ставить новий модуль і перезапускає PadHome. Права на теку програми не потрібні: модулі лежать у даних користувача.</summary>
    public static void InstallModule(ModuleRelease release, Action close) => Run(async () =>
    {
        Status = Lang.T("Завантажую…", "Downloading…");
        Changed?.Invoke();
        using var response = await Client.GetAsync(release.Address, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > release.Size) throw new InvalidDataException("файл більший, ніж має бути");
        var path = release.Place(await response.Content.ReadAsByteArrayAsync(), Modules.Root);
        if (Modules.VersionOf(path) != release.Version) { File.Delete(path); throw new InvalidDataException("у файлі інша версія модуля"); }
        Modules.Introduce([path]);
        Log.Write($"Модуль {release.Id}: встановлено {release.Version}");
        Status = Lang.T("PadHome зараз перезапуститься…", "PadHome will restart now…");
        Changed?.Invoke();
        if (Native.Packaged) RestartLater();
        else StartOutside($"powershell.exe -NoProfile -WindowStyle Hidden -Command \"Start-Sleep 3; Start-Process '{Environment.ProcessPath!.Replace("'", "''")}'\"");
        close();
    });

    /// <summary>
    /// Під час заміни Windows закриває нас. У режимі Xbox вона сама одразу відкриває домашній застосунок знову, а на робочому столі
    /// нову версію відкриває маленький помічник. Його створює служба Windows (WMI), а не ми: наші власні процеси закрили б разом з нами.
    /// </summary>
    private static void RestartLater()
    {
        if (Native.XboxModeActive == true) return;
        try { StartOutside($"powershell.exe -NoProfile -WindowStyle Hidden -Command \"Start-Sleep 3; explorer.exe 'shell:AppsFolder\\{Windows.ApplicationModel.Package.Current.Id.FamilyName}!App'\""); }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { Log.Write($"Перезапуск: {ex.Message}"); }   // тоді PadHome відкриє користувач
    }

    private static void StartOutside(string command)
    {
        dynamic wmi = Marshal.BindToMoniker(@"winmgmts:root\cimv2");
        dynamic startup = wmi.Get("Win32_ProcessStartup").SpawnInstance_();
        startup.Properties_.Item("ShowWindow").Value = 0;
        dynamic process = wmi.Get("Win32_Process");
        dynamic input = process.Methods_.Item("Create").InParameters.SpawnInstance_();
        input.Properties_.Item("CommandLine").Value = command;
        input.Properties_.Item("ProcessStartupInformation").Value = startup;
        int result = process.ExecMethod_("Create", input).Properties_.Item("ReturnValue").Value;
        if (result != 0) Log.Write($"Перезапуск: код {result}");
    }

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
