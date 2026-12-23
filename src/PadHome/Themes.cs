using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PadHome;

/// <summary>Знаходить теми: вбудовані поруч із програмою й додані користувачем. Кожна тема: тека з theme.json і картинками.</summary>
internal static class Themes
{
    /// <summary>Вбудована тема: її не можна ні видалити, ні підмінити.</summary>
    public const string Standard = "default";
    private static readonly Packs Packs = new("themes", "theme.json", Standard);

    private static Dictionary<string, string> _files = [];
    public static IReadOnlyList<ThemeSpec> All { get; private set; } = [];
    public static ThemeSpec Current { get; private set; } = new();
    /// <summary>Фонова картинка теми, якщо є.</summary>
    public static ImageSource? Image { get; private set; }

    public static string NameOf(ThemeSpec t) => Lang.T(t.NameUk, t.NameEn);

    /// <summary>Перечитує теки: щойно додана чи змінена тема з'являється без перезапуску.</summary>
    public static void Refresh()
    {
        _files = Packs.Find();
        All = [.. _files.Keys.Select(id => Read(id, 0)).OfType<ThemeSpec>().Select(t => t.Resolve(WindowsColors.Now)).OrderBy(t => t.Id != Standard)];
        Current = All.FirstOrDefault(t => t.Id == Settings.Current.Theme) ?? All.FirstOrDefault() ?? new ThemeSpec { NameUk = "Проста", NameEn = "Plain" };
        Image = PictureOf(Current, 1920);
    }

    private static ThemeSpec? Read(string id, int depth)
    {
        if (depth > 4 || !_files.TryGetValue(id, out var dir)) return null;   // теми можуть посилатися одна на одну по колу
        try
        {
            var text = File.ReadAllText(Path.Combine(dir, "theme.json"));
            var basis = ThemeSpec.BaseOf(text) is { } parent && parent != id ? Read(parent, depth + 1) : null;
            return ThemeSpec.Parse(text, id, basis ?? new ThemeSpec(), WindowsColors.Now);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { Log.Write($"Тема {id}: {ex.Message}"); return null; }
    }

    public static ImageSource? PictureOf(ThemeSpec t, int width = 480) => t.Image is { } name && _files.ContainsKey(t.Id) ? Picture(t.Id, name, width) : null;

    /// <summary>Картинка може лежати й у теки теми-основи.</summary>
    private static ImageSource? Picture(string id, string name, int width)
    {
        for (int depth = 0; depth < 5 && _files.TryGetValue(id, out var dir); depth++)
        {
            var file = Path.Combine(dir, name);
            if (File.Exists(file)) return new FileInfo(file).Length <= Packs.MaxFile ? Games.LoadImage(file, width) : null;
            try { if (ThemeSpec.BaseOf(File.ReadAllText(Path.Combine(dir, "theme.json"))) is not { } parent) return null; id = parent; }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
        }
        return null;
    }

    public static void Remove(ThemeSpec t) => Packs.Remove(t.Id);
    public static void OpenFolder() => Packs.OpenFolder();
}
