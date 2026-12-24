using System.IO;
using System.Text.Json;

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
    /// <summary>Курсор зі стика: що користувач додав і прибрав сам.</summary>
    public List<string> CursorOn { get; set; } = [];
    public List<string> CursorOff { get; set; } = [];
    public List<string> Favorites { get; set; } = [];

    public static Settings Current { get; } = Load();

    private static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!); File.WriteAllText(FilePath, JsonSerializer.Serialize(this)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"Налаштування не збережено: {ex.Message}"); }
    }
}
