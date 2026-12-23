using System.Text.Json;
using static PadHome.ThemeSpec;

namespace PadHome;

/// <summary>Розширення: лише дані, без коду.</summary>
public sealed record ExtensionSpec(string Id, string NameUk, string NameEn, string Author)
{
    public string[] Cursor { get; init; } = [];

    /// <returns>null, якщо розширення нічого не додає. Кидає JsonException, якщо це не JSON-об'єкт.</returns>
    public static ExtensionSpec? Parse(string json, string id)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("розширення має бути об'єктом");
        var (uk, en) = Name(root, id);
        var spec = new ExtensionSpec(id, uk, en, Short(String(root, "author") ?? ""))
        {
            Cursor = [.. Strings(root, "cursor").Where(IsProgram).Select(c => c.ToLowerInvariant()).Distinct().Take(50)]
        };
        return spec.Cursor.Length > 0 ? spec : null;
    }

    private static bool IsProgram(string name) => name.Length is > 4 and < 100 && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && name.IndexOfAny(['/', '\\', ':']) < 0;
}

/// <summary>Коли попереджати про малий заряд: раз на розряджання, а не щохвилини.</summary>
public sealed class BatteryAlert
{
    private readonly HashSet<string> _told = [];

    /// <returns>true, якщо про цей пристрій час сказати.</returns>
    public bool Update(string device, int percent, bool charging, int low = 15)
    {
        if (charging || percent >= low + 10) { _told.Remove(device); return false; }
        return percent <= low && _told.Add(device);
    }
}

/// <summary>
/// Програми, у яких стик рухає курсор: звичні й з розширень, плюс додані користувачем, мінус прибрані ним.
/// Запам'ятовуємо файл програми та її ідентифікатор у Windows: є те чи інше.
/// </summary>
public static class CursorApps
{
    /// <summary>Геймпада не розуміють, але на консолі часто потрібні.</summary>
    public static readonly string[] Usual = ["msedge.exe", "chrome.exe", "firefox.exe", "opera.exe", "brave.exe", "vivaldi.exe", "discord.exe", "telegram.exe"];

    public static bool Has(IReadOnlyCollection<string> basis, ICollection<string> on, ICollection<string> off, string? exe, string? id)
    {
        string[] names = Names(exe, id);
        return !names.Any(n => Contains(off, n)) && names.Any(n => Contains(on, n) || Contains(basis, n));
    }

    /// <summary>Вмикає або вимикає програму; повертає новий стан.</summary>
    public static bool Toggle(IReadOnlyCollection<string> basis, List<string> on, List<string> off, string? exe, string id)
    {
        bool add = !Has(basis, on, off, exe, id);
        string[] names = Names(exe, id);
        foreach (var list in new[] { on, off }) list.RemoveAll(c => names.Contains(c, StringComparer.OrdinalIgnoreCase));
        if (add && !names.Any(n => Contains(basis, n))) on.AddRange(names);
        if (!add && names.Any(n => Contains(basis, n))) off.AddRange(names);
        return add;
    }

    private static string[] Names(string? exe, string? id) => [.. new[] { exe is null ? null : FileOf(exe), id }.Where(n => n is { Length: > 0 }).Select(n => n!)];
    private static bool Contains(IEnumerable<string> list, string value) => list.Contains(value, StringComparer.OrdinalIgnoreCase);
    private static string FileOf(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..].ToLowerInvariant();
}
