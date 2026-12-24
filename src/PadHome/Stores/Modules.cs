using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;

namespace PadHome;

/// <summary>
/// Угода між PadHome і модулями магазинів: усе внутрішнє, чим модулі користуються. Якщо щось із цього зникає, змінюється або з'являється
/// нове, потрібне модулю, збільште Version: інакше новий модуль потрапить до старої PadHome, якій він не підходить.
/// </summary>
internal static class StoreContract { public const int Version = 3; }

/// <param name="order">Місце магазину в меню.</param>
[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class StoreModuleAttribute(int contract, int order) : Attribute
{
    public int Contract => contract;
    public int Order => order;
}

/// <summary>Завантажує магазини. Кожен лежить в окремій бібліотеці з власною версією й оновлюється без самої PadHome.</summary>
internal static class Modules
{
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadHome", "modules");
    private static readonly List<ModuleFile> Loaded = [];
    /// <summary>Модулі, чия новіша версія не запустилася.</summary>
    private static readonly HashSet<string> Rejected = [];

    public static ModuleFile? Of(IStore store) => Loaded.FirstOrDefault(m => m.Id == store.Id);
    public static bool FellBack(IStore store) => Rejected.Contains(store.Id);

    public static IStore[] Load()
    {
        var stores = new List<(int Order, IStore Store)>();
        Dictionary<string, List<ModuleFile>> found;
        try { found = ModuleFiles.Find(Path.Combine(AppContext.BaseDirectory, "modules"), Root, VersionOf); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"Модулі: {ex.Message}"); found = ModuleFiles.Find(Path.Combine(AppContext.BaseDirectory, "modules"), "", VersionOf); }
        foreach (var (id, files) in found)
            foreach (var file in files)
            {
                try
                {
                    int tries = file.Own ? ModuleFiles.Tries(file.Path) : 0;
                    if (tries >= ModuleFiles.MaxTries) { Rejected.Add(id); Log.Write($"Модуль {id} {file.Version} не запускався, пропускаю"); continue; }
                    bool fresh = file.Own && (tries > 0 || !File.Exists(ModuleFiles.TriesFile(file.Path)));
                    if (fresh) ModuleFiles.SetTries(file.Path, tries + 1);   // доки не доведе, що працює
                    stores.Add(Start(file, fresh));
                    Loaded.Add(file);
                    Log.Write($"Модуль {id} {file.Version}{(file.Own ? ", встановлений окремо" : "")}");
                    break;
                }
                catch (Exception ex)
                {
                    if (file.Own) { Rejected.Add(id); try { ModuleFiles.SetTries(file.Path, ModuleFiles.MaxTries); } catch (IOException) { } }
                    Log.Write($"Модуль {id} {file.Version} не підходить: {(ex.InnerException ?? ex).Message}");
                }
            }
        return [.. stores.OrderBy(s => s.Order).Select(s => s.Store)];
    }

    /// <summary>
    /// Windows перевіряє незнайому бібліотеку, коли її завантажують уперше, і це може тривати секунди. Завантажуємо нові файли заздалегідь,
    /// в окремому контексті: код із них не виконується, а після перезапуску вони вже знайомі. Викликати лише для файлів з перевіреною контрольною сумою.
    /// </summary>
    public static void Introduce(IEnumerable<string> libraries)
    {
        var context = new AssemblyLoadContext("introduce", isCollectible: true);
        foreach (var path in libraries)
        {
            try { context.LoadFromAssemblyPath(path); }
            catch (Exception ex) when (ex is BadImageFormatException or IOException or UnauthorizedAccessException) { }   // не бібліотека .NET: завантажиться, коли знадобиться
        }
        context.Unload();
    }

    /// <param name="check">Перевірити посилання: якщо модулю бракує чогось у цій PadHome, краще дізнатися одразу.</param>
    private static (int, IStore) Start(ModuleFile file, bool check)
    {
        // Окремий контекст: якщо версія не підійде, можна взяти іншу з такою самою назвою. PadHome й решту він знаходить у спільному.
        var library = new AssemblyLoadContext($"{file.Id} {file.Version}").LoadFromAssemblyPath(file.Path);
        if (library.GetCustomAttribute<StoreModuleAttribute>() is not { } about) throw new InvalidDataException("це не модуль магазину");
        if (about.Contract != StoreContract.Version) throw new InvalidDataException($"потрібна інша версія PadHome (угода {about.Contract}, а тут {StoreContract.Version})");
        var types = library.GetTypes();
        if (check) CheckReferences(library, file.Path);
        var store = (IStore)Activator.CreateInstance(types.Single(t => t.IsClass && !t.IsAbstract && typeof(IStore).IsAssignableFrom(t)), nonPublic: true)!;
        if (store.Id != file.Id) throw new InvalidDataException($"модуль називає себе {store.Id}");
        return (about.Order, store);
    }

    /// <summary>.NET скаржиться на відсутній метод, лише коли його викликають. Шукаємо все, на що модуль посилається, наперед.</summary>
    private static void CheckReferences(Assembly library, string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        int count = pe.GetMetadataReader().GetTableRowCount(TableIndex.MemberRef);
        for (int i = 1; i <= count; i++)
        {
            try { library.ManifestModule.ResolveMember(MetadataTokens.GetToken(MetadataTokens.MemberReferenceHandle(i))); }
            catch (Exception ex) when (ex is ArgumentException or BadImageFormatException) { }   // узагальнені типи без контексту так не знайти
        }
    }

    /// <summary>PadHome пропрацювала досить: нові модулі не винні в тому, що вона закривалася. Заразом прибирає старі версії.</summary>
    public static void Confirm()
    {
        foreach (var file in Loaded.Where(m => m.Own))
        {
            try
            {
                if (ModuleFiles.Tries(file.Path) != 0) ModuleFiles.SetTries(file.Path, 0);
                // Одна попередня лишається, щоб було куди повернутися.
                foreach (var old in UpdateFiles.Old(Directory.EnumerateDirectories(Path.Combine(Root, file.Id)), file.Version)) Directory.Delete(old, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"Модуль {file.Id}: {ex.Message}"); }
        }
    }

    public static Version? VersionOf(string path)
    {
        try { return AssemblyName.GetAssemblyName(path).Version is { } v ? new(v.Major, v.Minor, v.Build) : null; }
        catch (Exception ex) when (ex is BadImageFormatException or IOException or System.Security.SecurityException or UnauthorizedAccessException) { return null; }
    }
}
