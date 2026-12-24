using System.IO;

namespace PadHome;

/// <summary>Налаштування користувача, settings.json поруч із журналом.</summary>
internal sealed class Settings
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadHome", "settings.json");

    public string Language { get; set; } = "auto";
    public string Theme { get; set; } = Themes.Standard;
    /// <summary>Видалені з налаштувань модулі магазинів: їхніх ігор і значків нема на головному екрані.</summary>
    public List<string> StoresOff { get; set; } = [];
    /// <summary>Перемкнуті налаштування магазинів, «магазин:ключ».</summary>
    public List<string> StoreOptions { get; set; } = [];
    public List<string> ExtensionsOff { get; set; } = [];
    /// <summary>Увімкнені розширення з кодом: на відміну від решти, спершу вони вимкнені.</summary>
    public List<string> ExtrasOn { get; set; } = [];
    /// <summary>Курсор зі стика: що користувач додав і прибрав сам.</summary>
    public List<string> CursorOn { get; set; } = [];
    public List<string> CursorOff { get; set; } = [];
    public List<string> Favorites { get; set; } = [];
    /// <summary>Порядок ігор, назва з GameOrder; для кожного екрана свій.</summary>
    public string LibraryOrder { get; set; } = nameof(GameOrder.Recent);
    public string AllOrder { get; set; } = nameof(GameOrder.Name);
    /// <summary>Через скільки хвилин простою з'являється заставка; нуль: ніколи.</summary>
    public int SaverMinutes { get; set; } = 10;
    /// <summary>Ігри, для яких вмикати HDR.</summary>
    public List<string> HdrGames { get; set; } = [];
    /// <summary>HDR зараз увімкнув PadHome. Записуємо, щоб повернути й тоді, коли PadHome закрився посеред гри.</summary>
    public bool HdrIsOurs { get; set; }

    /// <summary>Динамік і мікрофон геймпада, під'єднаного кабелем.</summary>
    public bool PadSound { get; set; }
    /// <summary>Вихід звуку, який був до під'єднання геймпада.</summary>
    public string? PadSoundOutput { get; set; }

    public static Settings Current { get; } = Load();

    private static Settings Load() => SafeFile.Read<Settings>(FilePath, Log.Write) ?? new();

    public void Save()
    {
        try { SafeFile.Write(FilePath, this); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"Налаштування не збережено: {ex.Message}"); }
    }
}
