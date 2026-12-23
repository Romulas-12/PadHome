using System.IO;
using System.Text.Json;

namespace PadHome;

/// <summary>Розширення: дані про те, які вміння PadHome увімкнути й з чим. Чужого коду тут нема.</summary>
internal static class Extensions
{
    private static readonly Packs Packs = new("extensions", "extension.json");

    public static IReadOnlyList<ExtensionSpec> All { get; private set; } = [];
    private static IEnumerable<ExtensionSpec> Active => All.Where(IsOn);
    public static bool IsOn(ExtensionSpec e) => !Settings.Current.ExtensionsOff.Contains(e.Id);

    /// <summary>Програми, де стик рухає курсор. Читає й потік геймпада, тому список щоразу новий.</summary>
    public static IReadOnlyCollection<string> Cursor { get; private set; } = CursorApps.Usual;

    public static bool HasCursor(string? exe, string? id) => CursorApps.Has(Cursor, Settings.Current.CursorOn, Settings.Current.CursorOff, exe, id);

    public static string NameOf(ExtensionSpec e) => Lang.T(e.NameUk, e.NameEn);

    /// <summary>Перечитує теки: щойно додане розширення з'являється без перезапуску.</summary>
    public static void Refresh()
    {
        var found = new List<ExtensionSpec>();
        foreach (var (id, dir) in Packs.Find())
        {
            try
            {
                if (ExtensionSpec.Parse(File.ReadAllText(Path.Combine(dir, "extension.json")), id) is { } e) found.Add(e);
                else Log.Write($"Розширення {id}: нічого не додає");
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { Log.Write($"Розширення {id}: {ex.Message}"); }
        }
        All = [.. found.OrderBy(e => e.NameEn, StringComparer.OrdinalIgnoreCase)];
        Cursor = [.. CursorApps.Usual, .. Active.SelectMany(e => e.Cursor)];
    }

    public static void OpenFolder() => Packs.OpenFolder();
}
