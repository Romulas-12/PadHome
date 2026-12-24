using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace PadHome;

/// <summary>Угода з розширеннями. Окрема від StoreContract, щоб зміна тут не вимагала нових випусків магазинів.</summary>
internal static class ExtraContract { public const int Version = 1; }

[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class ExtraModuleAttribute(int contract) : Attribute { public int Contract => contract; }

/// <summary>Розширення з кодом, що йдуть разом із PadHome: modules\PadHome.Extra.*.dll.</summary>
internal static class Extras
{
    private static volatile IExtra[] _all = [];
    public static IReadOnlyList<IExtra> All => _all;
    /// <summary>Для кожного знайденого, ще до запуску.</summary>
    public static event Action<IExtra>? Found;
    public static bool IsOn(IExtra e) => Settings.Current.ExtrasOn.Contains(e.Id);
    /// <summary>Увімкнені, чию програму встановлено.</summary>
    public static IEnumerable<IExtra> Active => _all.Where(e => IsOn(e) && e.Client is not null);

    /// <summary>Не з потоку інтерфейсу: незнайому бібліотеку Windows перевіряє, перш ніж завантажити.</summary>
    public static void Load()
    {
        var found = new List<IExtra>();
        var folder = Path.Combine(AppContext.BaseDirectory, "modules");
        if (Directory.Exists(folder))
            foreach (var path in Directory.EnumerateFiles(folder, "PadHome.Extra.*.dll").Order())
            {
                try
                {
                    var library = AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
                    int? contract = library.GetCustomAttribute<ExtraModuleAttribute>()?.Contract;
                    if (contract != ExtraContract.Version) { Log.Write($"{Path.GetFileName(path)}: інша угода ({contract})"); continue; }
                    found.Add((IExtra)Activator.CreateInstance(library.GetTypes().Single(t => t.IsClass && !t.IsAbstract && typeof(IExtra).IsAssignableFrom(t)), nonPublic: true)!);
                }
                catch (Exception ex) { Log.Write($"{Path.GetFileName(path)} не підходить: {(ex.InnerException ?? ex).Message}"); }
            }
        _all = [.. found];
        foreach (var e in found) Found?.Invoke(e);
        foreach (var e in Active) Run(e, e.Start);
    }

    public static void Switch(IExtra e, bool on)
    {
        var list = Settings.Current.ExtrasOn;
        if (on == list.Contains(e.Id)) return;
        if (on) list.Add(e.Id); else list.Remove(e.Id);
        Settings.Current.Save();
        Run(e, on ? e.Start : e.Stop);
    }

    public static void StopAll() { foreach (var e in Active) Run(e, e.Stop); }

    private static void Run(IExtra e, Action act)
    {
        try { act(); }
        catch (Exception ex) { Log.Write($"{e.Name}: {ex}"); }
    }
}
