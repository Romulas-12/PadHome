using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace PadHome.Setup
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Contains("--admin")) return Engine.Admin(args);
            var app = new Application();
            app.DispatcherUnhandledException += (_, e) => Log.Write($"Помилка: {e.Exception}");
            return app.Run(new SetupWindow(new Engine()));
        }

        public static bool Ukrainian { get; set; } = CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "uk" || CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "uk";
        public static string T(string uk, string en) => Ukrainian ? uk : en;
    }

    internal enum Mark { Done, Need, Busy, Bad }

    internal sealed class SetupWindow : Window
    {
        private static readonly Brush Fore = Rgb(0xE8EAED), Dim = Rgb(0xB4B8BE), Blue = Rgb(0x0A84E0), Sky = Rgb(0x4AA8F0), Green = Rgb(0x7BD88F), Red = Rgb(0xFF8A8A), Card = Rgb(0x1F2A36), Grey = Rgb(0x33475B), Thin = Rgb(0x2A3440);
        private static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        private const string Pad = "M84,88 h88 c26,0 36,16 42,42 l6,26 c5,24 -20,34 -34,16 l-12,-16 H82 l-12,16 c-14,18 -39,8 -34,-16 l6,-26 c6,-26 16,-42 42,-42 z M90,106 v32 M74,122 h32 M176,112 h0.1 M158,131 h0.1";

        private readonly Engine _engine;
        private readonly StackPanel _body = new StackPanel();
        private readonly DockPanel _foot = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 14, 0, 0) };
        private readonly Dictionary<string, (Mark Mark, string Name, string Note)> _steps = new Dictionary<string, (Mark, string, string)>();
        private StackPanel? _list;
        private CancellationTokenSource? _stop;
        private Download? _padHome, _runtime;
        private bool _developer = true, _busy;

        private static string T(string uk, string en) => Program.T(uk, en);
        private static Brush Rgb(int c) { var b = new SolidColorBrush(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)); b.Freeze(); return b; }

        public SetupWindow(Engine engine)
        {
            _engine = engine;
            Title = "PadHome"; Width = 640; Height = 540; ResizeMode = ResizeMode.CanMinimize; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new LinearGradientBrush(Color.FromRgb(0x1B, 0x26, 0x33), Color.FromRgb(0x0F, 0x15, 0x1C), 60);
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); Foreground = Fore;
            var root = new DockPanel { Margin = new Thickness(30, 24, 30, 24) };
            DockPanel.SetDock(_foot, Dock.Bottom);
            root.Children.Add(_foot);
            root.Children.Add(_body);
            Content = root;
            SourceInitialized += (_, __) => { int dark = 1; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, 4); };   // темний заголовок
            Closing += (_, e) => { if (_busy) { e.Cancel = true; _stop?.Cancel(); } };
            Loaded += async (_, __) => await LookAsync();
        }

        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        // ---------- екрани ----------

        private async Task LookAsync()
        {
            Screen("PadHome");
            Say(T("Перевіряю ПК…", "Checking the PC…"));
            if (!Engine.Suitable)
            {
                Screen(T("Цей ПК не підходить", "This PC is not suitable"));
                Say(T($"Потрібна 64-бітна Windows 11, збірка {SetupLogic.MinBuild} або новіша (24H2). Тут збірка {Engine.Build}. Оновіть Windows і спробуйте ще раз.", $"PadHome needs 64-bit Windows 11, build {SetupLogic.MinBuild} or later (24H2). This is build {Engine.Build}. Update Windows and try again."));
                Buttons((T("Закрити", "Close"), true, Close));
                return;
            }
            await TryAsync(async stop =>
            {
                _padHome = await Engine.LatestAsync(stop);
                _runtime = Engine.RuntimeHere ? null : await Engine.RuntimeAsync(stop);
                if (_engine.Installed is { } version) ShowInstalled(version); else ShowStart();
            }, T("Не вдалося дізнатися останню версію", "Could not get the latest version"), LookAsync);
        }

        public void ShowStart()
        {
            Screen($"{T("Встановлення", "Install")} PadHome {_padHome!.Version}");
            _list = null;
            _steps.Clear();
            Step("windows", Mark.Done, T("Windows 11, 64-бітна", "Windows 11, 64-bit"), T("підходить", "suitable"));
            if (_runtime is null) Step("runtime", Mark.Done, ".NET 10 Desktop Runtime", T("уже є", "already here"));
            else Step("runtime", Mark.Need, ".NET 10 Desktop Runtime", T("близько 60 МБ, із сайту Microsoft", "about 60 MB, from Microsoft"));
            Step("padhome", Mark.Need, "PadHome", $"{Math.Max(Math.Round(_padHome.Size / 1048576.0), 1)} {T("МБ, з GitHub", "MB, from GitHub")}");
            if (Engine.DeveloperMode) Step("developer", Mark.Done, T("Режим розробника Windows", "Windows Developer Mode"), T("уже ввімкнено", "already on"));
            else
            {
                var box = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Top, BorderThickness = new Thickness(1.5) };
                void Paint() { box.Background = _developer ? Blue : Brushes.Transparent; box.BorderBrush = _developer ? Blue : Dim; box.Child = _developer ? Glyph("\uE73E", Fore, 13) : null; }
                Paint();
                Tile(box, T("Увімкнути режим розробника Windows", "Turn on Windows Developer Mode"), T("Потрібен, щоб PadHome оновлювався сам. Дозволяє Windows ставити непідписані застосунки. Без нього PadHome теж працюватиме, але оновлювати його треба цим інсталятором.",
                    "Needed for PadHome to update itself. It lets Windows install unsigned apps. Without it PadHome still works, but you update it with this installer."), () => { _developer = !_developer; Paint(); });
            }
            Buttons((T("Закрити", "Close"), false, Close), (T("Встановити", "Install"), true, async () => await InstallAsync()));
        }

        private async Task InstallAsync()
        {
            Screen(T("Встановлюю…", "Installing…"));
            bool developer = _developer && !Engine.DeveloperMode, package = _developer || Engine.DeveloperMode;
            _list = null;
            _steps.Clear();
            Step("runtime", _runtime is null ? Mark.Done : Mark.Need, ".NET 10 Desktop Runtime", _runtime is null ? T("уже є", "already here") : "");
            if (package) Step("developer", developer ? Mark.Need : Mark.Done, T("Режим розробника", "Developer Mode"), developer ? "" : T("увімкнено", "on"));
            Step("padhome", Mark.Need, "PadHome", "");
            var bar = Bar();
            Say(T("Кожен завантажений файл звіряється з контрольною сумою.", "Every downloaded file is checked against its checksum."));
            Buttons((T("Скасувати", "Cancel"), false, () => _stop?.Cancel()));
            string now = "runtime";
            await TryAsync(async stop =>
            {
                string? runtime = null;
                Action<double> Loading(string id, double from, double to) => part => Dispatcher.BeginInvoke(new Action(() => { Step(id, Mark.Busy, null, $"{T("завантажую", "downloading")}, {(int)(part * 100)} %"); bar(from + (to - from) * part); }));
                if (_runtime is not null) runtime = await Engine.FetchAsync(_runtime, $"windowsdesktop-runtime-{_runtime.Version}-win-x64.exe", Loading("runtime", 0, 0.5), stop);
                now = "padhome";
                var archive = await Engine.FetchAsync(_padHome!, $"PadHome-{_padHome!.Version}.zip", Loading("padhome", 0.5, 0.7), stop);
                Step("padhome", Mark.Need, null, T("завантажено", "downloaded"));
                Buttons();   // далі скасовувати пізно: Windows уже ставить
                now = runtime is null ? "developer" : "runtime";
                if (runtime is not null) Step("runtime", Mark.Busy, null, T("встановлюю", "installing"));
                if (developer) Step("developer", runtime is null ? Mark.Busy : Mark.Need, null, "");
                await Engine.AsAdminAsync(runtime, _runtime?.Hash ?? "", developer);
                if (runtime is not null) { Step("runtime", Mark.Done, null, T("готово", "done")); _runtime = null; try { System.IO.File.Delete(runtime); } catch (System.IO.IOException) { } }
                if (developer) Step("developer", Mark.Done, null, T("увімкнено", "on"));
                now = "padhome";
                bar(0.85);
                Step("padhome", Mark.Busy, null, T("встановлюю", "installing"));
                await _engine.InstallAsync(archive, _padHome.Version, package);
                try { System.IO.File.Delete(archive); } catch (System.IO.IOException) { }
                Log.Write($"PadHome {_padHome.Version} встановлено{(package ? "" : ", без пакета")}");
                ShowDone(package);
            }, null, InstallAsync, () => now);
        }

        public void ShowDone(bool package)
        {
            Screen(T("PadHome встановлено", "PadHome is installed"));
            Say(package ? T("PadHome є в «Пуску» Windows. Далі він оновлюватиметься сам: «Налаштування» → «Оновлення».", "PadHome is in the Windows Start menu. From now on it updates itself: Settings → Updates.")
                : T("PadHome є в «Пуску» Windows. Щоб оновити його, запустіть цей інсталятор ще раз.", "PadHome is in the Windows Start menu. To update it, run this installer again."));
            Tile(Glyph("\uE946", Sky), T("Якщо кнопка PS відкриває Steam", "If the PS button opens Steam"), T("Steam → «Контролер» → вимкніть кнопку Guide.", "Steam → Controller → turn off the Guide button."));
            Tile(Glyph("\uE702", Sky), T("Під'єднати DualSense", "Connect a DualSense"), T("Тримайте Create і PS, доки світло не заблимає швидко, потім додайте його в Bluetooth.", "Hold Create and PS until the light flashes quickly, then add it in Bluetooth."));
            Buttons((T("Закрити", "Close"), false, Close), (T("Відкрити PadHome", "Open PadHome"), true, () => { _engine.Open(); Close(); }));
        }

        public void ShowInstalled(Version version)
        {
            bool newer = _padHome!.Version > version;
            Screen($"PadHome {version} {T("уже встановлено", "is already installed")}");
            _list = null;
            _steps.Clear();
            Step("state", newer ? Mark.Need : Mark.Done, newer ? $"{T("Є нова версія", "There is a new version")}: {_padHome.Version}" : T("Це остання версія", "This is the latest version"), "");
            if (!newer) Tile(Glyph("\uE90F", Sky), T("Полагодити", "Repair"), T("Встановити останню версію наново, налаштування лишаться.", "Install the latest version again; your settings stay."), async () => await InstallAsync());
            Tile(Glyph("\uE74D", Red), T("Видалити", "Uninstall"), T(".NET і режим розробника лишаться: ними можуть користуватися інші програми.", ".NET and Developer Mode stay: other programs may use them."), () => ShowRemove(version));
            Buttons((T("Закрити", "Close"), false, Close), newer ? (T("Оновити", "Update"), true, async () => await InstallAsync()) : (T("Відкрити PadHome", "Open PadHome"), true, () => { _engine.Open(); Close(); }));
        }

        public void ShowRemove(Version version)
        {
            bool data = false;
            Screen(T("Видалити PadHome?", "Uninstall PadHome?"));
            Say(T("Ігри, Steam і Battle.net лишаться на ПК.", "Your games, Steam and Battle.net stay on the PC."));
            var box = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Top, BorderThickness = new Thickness(1.5), BorderBrush = Dim };
            Tile(box, T("Стерти й налаштування", "Erase the settings too"), T("Улюблені, теми, входи в магазини. Повернути їх буде не можна.", "Favourites, themes, store sign-ins. They cannot be brought back."), () => { data = !data; box.Background = data ? Blue : Brushes.Transparent; box.Child = data ? Glyph("\uE73E", Fore, 13) : null; });
            async Task Remove()
            {
                Screen(T("Видаляю…", "Uninstalling…"));
                Buttons();
                await TryAsync(async _ =>
                {
                    await _engine.RemoveAsync(data);
                    Screen(T("PadHome видалено", "PadHome is uninstalled"));
                    Buttons((T("Закрити", "Close"), true, Close));
                }, T("Не вдалося видалити", "Could not uninstall"), Remove);
            }
            Buttons((T("Скасувати", "Cancel"), true, () => ShowInstalled(version)), (T("Видалити", "Uninstall"), false, async () => await Remove()));
        }

        // ---------- робота й помилки ----------

        /// <param name="where">Який крок позначити невдалим.</param>
        private async Task TryAsync(Func<CancellationToken, Task> work, string? title, Func<Task> again, Func<string>? where = null)
        {
            using (_stop = new CancellationTokenSource())
            {
                _busy = true;
                Exception? error = null;
                try { await work(_stop.Token); }
                catch (Exception ex) { error = ex; }
                _busy = false;
                if (error is null) return;
                if (error is OperationCanceledException && _stop.IsCancellationRequested) { if (_padHome is null) Close(); else ShowStart(); return; }
                Log.Write($"{where?.Invoke()} {error}");
                ShowError(error is SetupException s ? s.Reason : (Reason?)null, title, again, where?.Invoke());
            }
        }

        public void ShowError(Reason? reason, string? title, Func<Task> again, string? step)
        {
            var (note, text) = reason switch
            {
                Reason.Network => (T("нема зв'язку", "no connection"), T("Перевірте інтернет і спробуйте ще раз. Уже встановлене вдруге не завантажуватиметься.", "Check the internet connection and try again. What is already installed is not downloaded twice.")),
                Reason.Checksum => (T("файл не пройшов перевірку", "the file failed the check"), T("Завантажений файл пошкоджено або він не той. Його стерто, спробуйте ще раз.", "The downloaded file is damaged or not the right one. It was erased; try again.")),
                Reason.Declined => (T("дозвіл не надано", "permission not given"), T("Windows просила дозвіл адміністратора, без нього цей крок не виконати.", "Windows asked for administrator permission; this step needs it.")),
                Reason.Admin => (T("не вдалося", "failed"), T("Windows не дала змінити систему. Можливо, це заборонено на цьому ПК.", "Windows did not allow the change. It may be forbidden on this PC.")),
                Reason.Disk => (T("помилка диска", "disk error"), T("Не вдалося записати файли. Перевірте вільне місце й закрийте PadHome.", "Could not write the files. Check the free space and close PadHome.")),
                _ => (T("не вдалося", "failed"), T("Подробиці є в журналі.", "The log has the details."))
            };
            var steps = step is not null && _steps.ContainsKey(step) ? _steps.ToList() : null;
            Screen(title ?? T("Не вдалося встановити", "The installation failed"));
            if (steps is not null)
            {
                _list = null;
                _steps.Clear();
                foreach (var s in steps) Step(s.Key, s.Key == step ? Mark.Bad : s.Value.Mark == Mark.Busy ? Mark.Need : s.Value.Mark, s.Value.Name, s.Key == step ? note : s.Value.Note);
            }
            Say(text);
            Buttons((T("Закрити", "Close"), false, Close), (T("Ще раз", "Try again"), true, async () => await again()));
            var log = new TextBlock { Text = T("Показати журнал", "Show the log"), TextDecorations = TextDecorations.Underline, Foreground = Dim, FontSize = 14, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
            log.MouseLeftButtonUp += (_, __) => { using (Process.Start(new ProcessStartInfo("notepad.exe", $"\"{Log.File}\"") { UseShellExecute = false })) { } };
            DockPanel.SetDock(log, Dock.Left);
            _foot.Children.Add(log);
        }

        // ---------- складники ----------

        private void Screen(string title)
        {
            _body.Children.Clear();
            _foot.Children.Clear();
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) };
            line.Children.Add(new Path { Data = Geometry.Parse(Pad), Stroke = Fore, StrokeThickness = 2.4, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Stretch = Stretch.Uniform, Width = 36, Margin = new Thickness(0, 4, 14, 0), VerticalAlignment = VerticalAlignment.Center });
            line.Children.Add(new TextBlock { Text = title, FontSize = 24, FontWeight = FontWeights.SemiBold });
            _body.Children.Add(line);
        }

        private void Say(string text) => _body.Children.Add(new TextBlock { Text = text, FontSize = 15, Foreground = Dim, TextWrapping = TextWrapping.Wrap, LineHeight = 22, Margin = new Thickness(0, 12, 0, 0) });

        private static TextBlock Glyph(string glyph, Brush brush, double size = 18) => new TextBlock { Text = glyph, FontFamily = Icons, FontSize = size, Foreground = brush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        /// <param name="name">null: назва лишається.</param>
        private void Step(string id, Mark mark, string? name, string note)
        {
            _steps[id] = (mark, name ?? _steps[id].Name, note);
            if (_list is null) _body.Children.Add(_list = new StackPanel());
            _list.Children.Clear();
            foreach (var s in _steps.Values)
            {
                var row = new DockPanel();
                var icon = s.Mark switch { Mark.Done => Glyph("\uE73E", Green), Mark.Need => Glyph("\uE896", Sky), Mark.Busy => Glyph("\uE895", Sky), _ => Glyph("\uE711", Red) };
                icon.Margin = new Thickness(0, 0, 14, 0);
                var right = new TextBlock { Text = s.Note, FontSize = 14, Foreground = Dim, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(right, Dock.Right);
                row.Children.Add(icon); row.Children.Add(right);
                row.Children.Add(new TextBlock { Text = s.Name, FontSize = 16, FontWeight = FontWeights.SemiBold });
                _list.Children.Add(new Border { Child = row, Padding = new Thickness(0, 10, 0, 10), BorderBrush = Thin, BorderThickness = new Thickness(0, 0, 0, 1) });
            }
        }

        private void Tile(FrameworkElement icon, string name, string about, Action? press = null)
        {
            icon.Margin = new Thickness(0, 1, 14, 0);
            icon.VerticalAlignment = VerticalAlignment.Top;
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = name, FontSize = 16, FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock { Text = about, FontSize = 13.5, Foreground = Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            var row = new DockPanel();
            row.Children.Add(icon); row.Children.Add(text);
            var card = new Border { Child = row, Background = Card, CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 12, 14, 13), Margin = new Thickness(0, 12, 0, 0), BorderThickness = new Thickness(1.5), BorderBrush = Brushes.Transparent };
            if (press is not null) Pressable(card, name, press);
            _body.Children.Add(card);
        }

        /// <summary>Натискається мишею, Enter і пробілом; видно, де фокус.</summary>
        private static void Pressable(Border b, string name, Action press)
        {
            b.Cursor = Cursors.Hand; b.Focusable = true; b.FocusVisualStyle = null;
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            b.MouseLeftButtonUp += (_, __) => press();
            b.KeyDown += (_, e) => { if (e.Key == Key.Enter || e.Key == Key.Space) { e.Handled = true; press(); } };
            b.GotKeyboardFocus += (_, __) => b.BorderBrush = Fore;
            b.LostKeyboardFocus += (_, __) => b.BorderBrush = Brushes.Transparent;
            b.MouseEnter += (_, __) => b.Opacity = 0.88;
            b.MouseLeave += (_, __) => b.Opacity = 1;
        }

        private void Buttons(params (string Name, bool Main, Action Press)[] buttons)
        {
            _foot.Children.Clear();
            Border? main = null;
            foreach (var (name, first, press) in buttons.Reverse())
            {
                var b = new Border { Background = first ? Blue : Grey, CornerRadius = new CornerRadius(21), Height = 42, Padding = new Thickness(25, 0, 25, 0), Margin = new Thickness(12, 0, 0, 0), BorderThickness = new Thickness(1.5), BorderBrush = Brushes.Transparent,
                    Child = new TextBlock { Text = name, FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center } };
                Pressable(b, name, press);
                DockPanel.SetDock(b, Dock.Right);
                _foot.Children.Add(b);
                if (first) main = b;
            }
            if (main is not null) Dispatcher.BeginInvoke(new Action(() => main.Focus()), System.Windows.Threading.DispatcherPriority.Input);
        }

        private Action<double> Bar()
        {
            var fill = new Border { Background = Blue, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            var track = new Border { Child = fill, Background = Rgb(0x3A4552), CornerRadius = new CornerRadius(4), Height = 8, Margin = new Thickness(0, 18, 0, 0) };
            _body.Children.Add(track);
            return part => fill.Width = Math.Max(0, track.ActualWidth * Math.Min(part, 1));
        }
    }
}
