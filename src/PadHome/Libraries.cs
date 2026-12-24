using System.IO;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace PadHome;

/// <summary>
/// Бібліотеки користувачів цього ПК. Кожен записує лише свою, у спільну теку, а решту читає, щоб не стерти гру, у яку грає хтось інший.
/// У файлах самі ідентифікатори ігор. Стан міняється лише в потоці інтерфейсу.
/// </summary>
internal static class Libraries
{
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PadHome", "libraries");
    private static readonly string Me = WindowsIdentity.GetCurrent().User!.Value;
    private static Library? _mine;
    private static bool _saved;

    private static string FileOf(string user) => Path.Combine(Root, user + ".json");
    private static Library Mine
    {
        get
        {
            if (_mine is not null) return _mine;
            _saved = File.Exists(FileOf(Me));
            return _mine = SafeFile.Read<Library>(FileOf(Me), Log.Write) ?? new();
        }
    }

    public static bool Has(string game) => Mine.Games.Contains(game);

    public static void Add(string game)
    {
        if (Mine.Games.Add(game) | Mine.Waiting.Remove(game)) Save();
    }

    /// <summary>Прибирає гру лише в цього користувача.</summary>
    /// <param name="wait">Стерти файли згодом, коли стане відомо, що гри нема ні в кого.</param>
    public static void Drop(string game, bool wait = false)
    {
        if (Mine.Games.Remove(game) | (wait && Mine.Waiting.Add(game))) Save();
    }

    /// <summary>Наводить лад у бібліотеці після того, як прочитано встановлені ігри.</summary>
    /// <param name="own">Чи грав користувач у цю гру або чи належить вона йому.</param>
    public static void Refresh(IReadOnlyCollection<Game> installed, bool alone, Func<Game, bool> own)
    {
        bool changed = false;
        // Ділити ні з ким: усе встановлене належить єдиному користувачеві. Записуємо й це, бо інший може з'явитися згодом.
        if (alone) foreach (var g in installed) { changed |= Mine.Games.Add(g.Id) | Mine.Moved.Add(LibraryRules.StoreOf(g.Id)); }
        else changed = LibraryRules.Move(Mine, installed.Select(g => (g.Id, own(g))));
        // Порожня бібліотека теж потрібна на диску: з неї інші знають, що цей користувач уже має нову версію.
        if (changed || !_saved) Save();
    }

    public static Fate FateOf(string game) => LibraryRules.Remove(game, Others());

    /// <returns>Раніше видалені ігри, які вже нікому не потрібні.</returns>
    public static List<string> Settled(IReadOnlySet<string> installed)
    {
        if (Mine.Waiting.Count == 0) return [];
        var ready = LibraryRules.Settle(Mine, Others(), installed, out bool changed);
        if (changed) Save();
        return ready;
    }

    /// <summary>Чи PadHome на цьому ПК має лише цей користувач. Можна кликати з будь-якого потоку.</summary>
    public static bool Alone => !Users().Any();

    private static List<Library?> Others() => [.. Users().Select(u => SafeFile.Peek<Library>(FileOf(u), Log.Write))];

    /// <summary>Решта користувачів, які мають PadHome: з бібліотекою або зі старішою версією, яка її ще не записала.</summary>
    private static IEnumerable<string> Users()
    {
        using var profiles = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList");
        var found = new List<string>();
        foreach (var user in profiles?.GetSubKeyNames() ?? [])
        {
            if (user == Me || !user.StartsWith("S-1-", StringComparison.Ordinal) || user.Length < 12) continue;
            using var profile = profiles!.OpenSubKey(user);
            // Після видалення користувача запис про нього інколи лишається.
            if (profile?.GetValue("ProfileImagePath") is string folder && Directory.Exists(folder) && (File.Exists(FileOf(user)) || HasPackage(user))) found.Add(user);
        }
        return found;
    }

    private static bool HasPackage(string user)
    {
        try
        {
            using var packages = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Appx\PackageState\{user}");
            return packages?.GetSubKeyNames().Any(p => p.StartsWith("PadHome_", StringComparison.OrdinalIgnoreCase) || p.StartsWith("PadHome.", StringComparison.OrdinalIgnoreCase)) == true;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException) { return true; }   // не знаємо: обережніше вважати, що має
    }

    private static void Save()
    {
        try { SafeFile.Write(FileOf(Me), Mine); _saved = true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _saved = false; Log.Write($"Бібліотеку не збережено: {ex.Message}"); }   // спробуємо ще раз, коли перечитаємо ігри
    }
}
