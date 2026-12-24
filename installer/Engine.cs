using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace PadHome.Setup
{
    internal enum Reason { Network, Checksum, Declined, Admin, Package, Disk }

    /// <summary>Крок не вдався; Message уже для журналу, а вікно пояснює словами за Reason.</summary>
    internal sealed class SetupException : Exception
    {
        public SetupException(Reason reason, string message) : base(message) => Reason = reason;
        public Reason Reason { get; }
    }

    internal static class Log
    {
        public static readonly string File = Path.Combine(Path.GetTempPath(), "PadHome-Setup.log");
        public static void Write(string text)
        {
            try { System.IO.File.AppendAllText(File, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}"); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
    }

    /// <summary>Усе, що інсталятор робить із ПК.</summary>
    internal sealed class Engine
    {
        private const string LatestPadHome = "https://api.github.com/repos/Romulas-12/PadHome/releases/latest", DotnetReleases = "https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json";
        private const string AppModel = @"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock", DeveloperValue = "AllowDevelopmentWithoutDevLicense";
        private static readonly HttpClient Client = MakeClient();

        public Engine(string? root = null) => Root = root ?? Path.Combine(Local, "Programs", "PadHome");
        private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        public string Root { get; }
        /// <summary>Налаштування, улюблені, входи в магазини.</summary>
        public static string Data => Path.Combine(Local, "PadHome");
        private static string Shortcut => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "PadHome.lnk");

        private static HttpClient MakeClient()
        {
            var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("PadHome-Setup");   // без нього GitHub відмовляє
            return client;
        }

        // ---------- що є на ПК ----------

        public static int Build => int.TryParse(Machine(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber") as string, out int n) ? n : 0;
        public static bool Suitable => Environment.Is64BitOperatingSystem && Build >= SetupLogic.MinBuild && Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER")?.StartsWith("ARM", StringComparison.OrdinalIgnoreCase) != true;
        public static bool DeveloperMode => Machine(AppModel, DeveloperValue) is 1;
        public static bool RuntimeHere
        {
            get
            {
                var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "shared", "Microsoft.WindowsDesktop.App");
                return Directory.Exists(folder) && SetupLogic.HasRuntime(Directory.GetDirectories(folder));
            }
        }

        private static object? Machine(string path, string name)
        {
            using (var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = hive.OpenSubKey(path)) return key?.GetValue(name);
        }

        public static (string Full, string Name, string Family, Version Version)? Package
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                    return key is null ? null : SetupLogic.Installed(key.GetSubKeyNames());
            }
        }

        /// <summary>Встановлена версія: пакет або, без режиму розробника, проста тека з ярликом.</summary>
        public Version? Installed => Package?.Version ?? (File.Exists(Shortcut) ? Folders().FirstOrDefault().Version : null);

        private IEnumerable<(string Folder, Version Version)> Folders() => !Directory.Exists(Root) ? Enumerable.Empty<(string, Version)>()
            : Directory.GetDirectories(Root).Select(f => (Folder: f, Version: Version.TryParse(Path.GetFileName(f), out var v) ? v : null))
                .Where(f => f.Version is not null && File.Exists(Path.Combine(f.Folder, "PadHome.exe"))).Select(f => (f.Folder, f.Version!)).OrderByDescending(f => f.Item2);

        // ---------- завантаження ----------

        public static Task<Download> LatestAsync(CancellationToken stop) => Describe(LatestPadHome, SetupLogic.PadHome, stop);
        public static Task<Download> RuntimeAsync(CancellationToken stop) => Describe(DotnetReleases, SetupLogic.Runtime, stop);

        private static async Task<Download> Describe(string address, Func<string, Download?> parse, CancellationToken stop)
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(30));
                try
                {
                    using (var response = await Client.GetAsync(address, limit.Token))
                    {
                        response.EnsureSuccessStatusCode();
                        return parse(await response.Content.ReadAsStringAsync()) ?? throw new SetupException(Reason.Checksum, $"{address}: нема придатного файлу");
                    }
                }
                catch (HttpRequestException ex) { throw new SetupException(Reason.Network, $"{address}: {ex.GetBaseException().Message}"); }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new SetupException(Reason.Network, $"{address}: немає відповіді"); }
            }
        }

        /// <returns>Файл у тимчасовій теці; контрольну суму вже звірено.</returns>
        public static async Task<string> FetchAsync(Download item, string name, Action<double> progress, CancellationToken stop)
        {
            var file = Path.Combine(Path.GetTempPath(), name);
            if (File.Exists(file)) using (var had = File.OpenRead(file)) if (SetupLogic.Matches(had, item.Hash)) return file;   // лишився з минулої спроби
            try
            {
                using (var response = await Client.GetAsync(item.Address, HttpCompletionOption.ResponseHeadersRead, stop))
                {
                    response.EnsureSuccessStatusCode();
                    long total = item.Size > 0 ? item.Size : response.Content.Headers.ContentLength ?? 0, done = 0;
                    using (var from = await response.Content.ReadAsStreamAsync())
                    using (var to = File.Create(file))
                    {
                        var buffer = new byte[128 * 1024];
                        while (true)
                        {
                            // Зв'язок міг зникнути без жодної помилки.
                            var read = from.ReadAsync(buffer, 0, buffer.Length, stop);
                            if (await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(60), stop)) != read) { stop.ThrowIfCancellationRequested(); throw new SetupException(Reason.Network, $"{item.Address}: завантаження зупинилося"); }
                            int n = await read;
                            if (n == 0) break;
                            await to.WriteAsync(buffer, 0, n, stop);
                            done += n;
                            if (total > 0) progress(Math.Min((double)done / total, 1));
                        }
                    }
                }
            }
            catch (HttpRequestException ex) { throw new SetupException(Reason.Network, $"{item.Address}: {ex.GetBaseException().Message}"); }
            catch (IOException ex) when (!stop.IsCancellationRequested) { throw new SetupException(ex.InnerException is null ? Reason.Disk : Reason.Network, ex.Message); }
            using (var got = File.OpenRead(file)) if (SetupLogic.Matches(got, item.Hash)) return file;
            File.Delete(file);
            throw new SetupException(Reason.Checksum, $"{name}: контрольна сума не збігається");
        }

        // ---------- крок з правами адміністратора ----------

        private const int RuntimeFailed = 11, DeveloperFailed = 12;

        /// <summary>Запускає себе ще раз з правами адміністратора лише для цього кроку: Windows питає дозвіл один раз.</summary>
        public static async Task AsAdminAsync(string? runtime, string hash, bool developer)
        {
            if (runtime is null && !developer) return;
            string arguments = "--admin" + (developer ? " --developer" : "") + (runtime is null ? "" : $" --runtime \"{runtime}\" {hash}");
            int code;
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(typeof(Engine).Assembly.Location, arguments) { UseShellExecute = true, Verb = "runas" }))
                {
                    await Task.Run(() => p.WaitForExit());
                    code = p.ExitCode;
                }
            }
            catch (System.ComponentModel.Win32Exception ex) { throw new SetupException(ex.NativeErrorCode == 1223 ? Reason.Declined : Reason.Admin, ex.Message); }
            if (code != 0) throw new SetupException(Reason.Admin, code == RuntimeFailed ? ".NET не встановився" : code == DeveloperFailed ? "режим розробника не ввімкнувся" : $"код {code}");
        }

        /// <summary>Виконується вже адміністратором.</summary>
        public static int Admin(string[] args)
        {
            int at = Array.IndexOf(args, "--runtime");
            if (at >= 0)
            {
                if (args.Length < at + 3) return RuntimeFailed;
                // Файл тримаємо відкритим від перевірки до кінця: підмінити його тим часом не вийде.
                using (var file = new FileStream(args[at + 1], FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (!SetupLogic.Matches(file, args[at + 2])) { Log.Write(".NET: контрольна сума не збігається"); return RuntimeFailed; }
                    using (var p = Process.Start(new ProcessStartInfo(args[at + 1], "/install /quiet /norestart") { UseShellExecute = false }))
                    {
                        p.WaitForExit();
                        Log.Write($".NET: код {p.ExitCode}");
                        if (p.ExitCode != 0 && p.ExitCode != 3010 && p.ExitCode != 1638) return RuntimeFailed;   // 3010: потрібне перезавантаження, 1638: уже є новіша
                    }
                }
            }
            if (args.Contains("--developer"))
            {
                try { using (var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var key = hive.CreateSubKey(AppModel)) key.SetValue(DeveloperValue, 1, RegistryValueKind.DWord); }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is System.Security.SecurityException) { Log.Write($"Режим розробника: {ex.Message}"); return DeveloperFailed; }
                if (!DeveloperMode) return DeveloperFailed;
                Log.Write("Режим розробника ввімкнено");
            }
            return 0;
        }

        // ---------- PadHome ----------

        /// <summary>Розпаковує перевірений архів поруч з іншими версіями.</summary>
        /// <returns>Тека версії.</returns>
        public string Unpack(string archive, Version version, string name)
        {
            string target = Path.Combine(Root, version.ToString()), draft = target + ".new";
            try
            {
                if (Directory.Exists(draft)) Directory.Delete(draft, true);
                ZipFile.ExtractToDirectory(archive, draft);   // сам відкидає шляхи за межі теки
                var manifest = Path.Combine(draft, "AppxManifest.xml");
                if (!File.Exists(Path.Combine(draft, "PadHome.exe")) || !File.Exists(manifest) || SetupLogic.Rename(File.ReadAllText(manifest), version, name) is not { } text) throw new SetupException(Reason.Checksum, "в архіві не PadHome цієї версії");
                File.WriteAllText(manifest, text);
                if (Directory.Exists(target)) { Close(); Directory.Delete(target, true); }
                Directory.Move(draft, target);
                return target;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { throw new SetupException(Reason.Disk, ex.Message); }
        }

        /// <summary>Закриває лише той PadHome, що лежить у нашій теці.</summary>
        private void Close()
        {
            foreach (var p in Process.GetProcessesByName("PadHome"))
                using (p)
                {
                    try { if (p.MainModule.FileName.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); Thread.Sleep(500); } }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException) { }   // чужий сеанс або вже закрився
                }
        }

        public async Task InstallAsync(string archive, Version version, bool package) => await Task.Run(() =>
        {
            string name = package && Package is { } had ? had.Name : "PadHome";
            var folder = Unpack(archive, version, name);
            if (!package) { MakeShortcut(Path.Combine(folder, "PadHome.exe")); return; }
            var error = Register(folder);
            if (error is not null && name == "PadHome" && error.IndexOf("80073CFB", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Log.Write("PadHome уже має інший користувач ПК: беру власну назву пакета");
                using (var me = WindowsIdentity.GetCurrent()) name = SetupLogic.OtherName(me.User!.Value);
                error = Register(Unpack(archive, version, name));
            }
            if (error is not null) throw new SetupException(Reason.Package, error);
            if (File.Exists(Shortcut)) File.Delete(Shortcut);   // раніше стояв без пакета
        });

        private static string? Register(string folder) => PowerShell($"Add-AppxPackage -Register '{Path.Combine(folder, "AppxManifest.xml").Replace("'", "''")}' -ForceApplicationShutdown");

        /// <returns>null, якщо вдалося.</returns>
        private static string? PowerShell(string command)
        {
            var script = "$ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; try { " + command + " } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";
            var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
            using (var p = Process.Start(new ProcessStartInfo(exe, "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script))) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true }))
            {
                var error = p.StandardError.ReadToEnd();
                p.WaitForExit();
                return p.ExitCode == 0 ? null : error.Trim().Length > 0 ? error.Trim() : $"код {p.ExitCode}";
            }
        }

        private static void MakeShortcut(string exe)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            dynamic link = shell.CreateShortcut(Shortcut);
            link.TargetPath = exe;
            link.WorkingDirectory = Path.GetDirectoryName(exe);
            link.Save();
        }

        public void Open()
        {
            // Через Провідник: PadHome має працювати зі звичайними правами, навіть коли інсталятор запустили від адміністратора.
            var target = Package is { } p ? $@"shell:AppsFolder\{p.Family}!App" : Shortcut;
            using (Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = false })) { }
        }

        /// <param name="data">Стерти й налаштування.</param>
        public async Task RemoveAsync(bool data) => await Task.Run(() =>
        {
            Close();
            if (Package is { } p && PowerShell($"Remove-AppxPackage -Package '{p.Full}'") is { } error) throw new SetupException(Reason.Package, error);
            try
            {
                if (File.Exists(Shortcut)) File.Delete(Shortcut);
                foreach (var (folder, _) in Folders().ToList()) Directory.Delete(folder, true);   // лише власні теки версій
                if (Directory.Exists(Root) && !Directory.EnumerateFileSystemEntries(Root).Any()) Directory.Delete(Root);
                if (data && Directory.Exists(Data)) Directory.Delete(Data, true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { throw new SetupException(Reason.Disk, ex.Message); }
            Log.Write($"PadHome видалено{(data ? " разом з налаштуваннями" : "")}");
        });
    }
}
