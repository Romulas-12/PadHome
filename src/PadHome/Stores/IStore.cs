namespace PadHome;

/// <summary>
/// Магазин ігор. Щоб додати новий, досить зробити в stores проєкт PadHome.Store.Назва з таким класом: PadHome сама його знайде.
/// Модуль лише читає файли магазину й просить його щось відкрити; вхід, покупки, підтвердження встановлення й видалення лишаються в самому магазині.
/// </summary>
internal interface IStore
{
    /// <summary>Не змінювати: ним починаються ідентифікатори ігор і він записаний у налаштуваннях.</summary>
    string Id { get; }
    string Name { get; }
    /// <summary>Підпис значка на головному екрані.</summary>
    string MenuName { get; }
    /// <summary>Файл програми магазину, або null, якщо його не встановлено.</summary>
    string? Client { get; }
    /// <summary>Встановлені ігри, готові до запуску. Викликається у фоновому потоці STA.</summary>
    List<Game> Games();
    /// <summary>Що встановлено й що встановлюється просто зараз. Викликається часто, у фоновому потоці.</summary>
    StoreState Watch();
    void Open();
    /// <summary>Чи належить магазину вікно програми з таким шляхом.</summary>
    bool Owns(string? path);
    /// <summary>Чи це вікно магазину, у якому користувач підтверджує встановлення або видалення.</summary>
    bool Asks(IntPtr window, string title);
    /// <summary>Питання щоразу з'являється в новому вікні, а не у звичайному вікні магазину.</summary>
    bool AsksApart { get; }
    /// <summary>Чи це вікно магазину, яке не розуміє геймпада: у ньому стик рухає курсор.</summary>
    bool NeedsCursor(string? path);
    /// <summary>Те саме, коли відповідь залежить від самого вікна.</summary>
    bool NeedsCursor(IntPtr window, string? path) => NeedsCursor(path);
}

/// <summary>
/// Клієнт магазину, що показує своє вікно, коли запускає гру. Головний екран закриває його собою, доки не з'явиться сама гра.
/// </summary>
/// <param name="Folder">Тека гри: за нею впізнаємо її вікно.</param>
/// <param name="Exe">Файл гри, якщо відомий.</param>
/// <param name="Owns">Чи належить вікно клієнту, за шляхом до програми.</param>
/// <param name="Again">Повторює запуск: клієнт, який щойно стартував, перше прохання губить.</param>
/// <param name="Title">Назва звичайного вікна клієнта. Вікно з іншою назвою про щось питає, його треба показати.</param>
internal sealed record ClientWindow(string Folder, string? Exe, Func<string?, bool> Owns, string Title, Action Again);

internal static class Stores
{
    private static volatile IStore[]? _all;
    /// <summary>Порожньо, доки модулі не завантажились.</summary>
    public static IStore[] All => _all ?? [];
    public static bool Ready => _all is not null;

    /// <summary>
    /// Кличе Program на старті, не з потоку інтерфейсу. Незнайому бібліотеку Windows перевіряє, перш ніж завантажити, інколи понад десять секунд:
    /// екран цього не чекає.
    /// </summary>
    public static void Load() { try { _all = Modules.Load(); } finally { _all ??= []; } }

    /// <summary>Підключені модулі, чий магазин встановлено.</summary>
    public static IEnumerable<IStore> Active => All.Where(s => IsOn(s) && s.Client is not null);
    public static bool IsOn(IStore store) => !Settings.Current.StoresOff.Contains(store.Id);
    public static bool NeedsCursor(IntPtr window, string? path) => path is not null && All.Any(s => s.NeedsCursor(window, path));

    public static bool SameFile(string? path, string name) => string.Equals(System.IO.Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Відкриває програму магазину й розгортає її вікно на весь екран.</summary>
    public static async void OpenMaximized(string client, Func<string?, bool> owns)
    {
        try
        {
            Games.Run(client, "");
            for (int i = 0; i < 240; i++)
            {
                await Task.Delay(250);
                var window = Native.AppWindows().FirstOrDefault(w => owns(Native.ProcessPath(w.Process))).Handle;
                if (window == IntPtr.Zero) continue;
                Native.Maximize(window);
                Native.BringToFront(window);
                return;
            }
        }
        catch (System.ComponentModel.Win32Exception ex) { Log.Write($"{System.IO.Path.GetFileName(client)}: {ex.Message}"); }
    }
}
