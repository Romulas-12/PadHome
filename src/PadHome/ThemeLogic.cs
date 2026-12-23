using System.Globalization;
using System.Text.Json;

namespace PadHome;

/// <summary>Що вибрано у Windows: світлий режим застосунків і колір.</summary>
public readonly record struct WindowsLook(bool Light, int Accent)
{
    public static readonly WindowsLook Usual = new(false, 0x0078D4);
}

/// <summary>
/// Тема: лише дані, без коду. Кожне поле необов'язкове; невідоме або хибне значення не ламає тему, лишається значення з основи.
/// </summary>
public sealed record ThemeSpec
{
    public string Id { get; init; } = "";
    public string NameUk { get; init; } = "";
    public string NameEn { get; init; } = "";
    public string Author { get; init; } = "";

    public int[] Background { get; init; } = [0x1C1F22, 0x121416, 0x0C0D0F];   // згори вниз
    public int[] Switcher { get; init; } = [0x4A4D4C, 0x242626, 0x0E110F];
    public int Text { get; init; } = 0xFFFFFF;
    public int Dim { get; init; } = 0xB4B8BE;
    public int Focus { get; init; } = 0x4A5055;
    public int Panel { get; init; } = 0x262B2C;
    public int Outline { get; init; } = 0xFFFFFF;
    public int Accent { get; init; } = 0xE83A3A;
    public int Button { get; init; } = 0xFFFFFF;
    public int ButtonText { get; init; } = 0x10141A;
    public int[] Tiles { get; init; } = [0x1B5E8C, 0x2D6A4F, 0x6A3D8F, 0x9C4A1A, 0x8A2545, 0x2F4B9A, 0x3E5C66, 0x5B6B1F];
    public int[] Lights { get; init; } = [0x3A7BE0, 0x8A4FD0, 0x2F9E9E];

    /// <summary>Скільки кольору Windows домішати до тла й панелей.</summary>
    public double Tint { get; init; }

    public double Corners { get; init; } = 1;
    public double OutlineWidth { get; init; } = 3.5;
    public double Glow { get; init; }

    public bool SideMenu { get; init; }
    public string[] Sections { get; init; } = ["favorites", "info", "library"];
    public int Columns { get; init; } = 8;

    public bool GameArt { get; init; } = true;
    public bool Moves { get; init; } = true;
    public string? Image { get; init; }        // назва файлу поруч із theme.json
    public double ImageShade { get; init; } = 0.35;

    public double Speed { get; init; } = 1;
    public string Transition { get; init; } = "slide";

    public static readonly string[] KnownSections = ["favorites", "recent", "info", "library"];
    private static readonly string[] Transitions = ["slide", "fade", "none"];

    /// <summary>Накладає файл теми на основу. Кидає JsonException, якщо це не JSON-об'єкт.</summary>
    public static ThemeSpec Parse(string json, string id, ThemeSpec basis, WindowsLook look = default)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("тема має бути об'єктом");
        JsonElement colors = Part(root, "colors"), shape = Part(root, "shape"), layout = Part(root, "layout"), back = Part(root, "background"), motion = Part(root, "animation");
        var (uk, en) = Name(root, id);
        // Спершу спільні кольори, потім ті, що лише для світлого чи темного режиму.
        basis = WithColors(WithColors(basis, colors), Part(root, look.Light ? "light" : "dark"));
        var sections = Strings(layout, "sections").Where(KnownSections.Contains).Distinct().ToArray();
        return basis with
        {
            Id = id, NameUk = uk, NameEn = en, Author = String(root, "author") ?? "",
            Corners = Number(shape, "corners", 0, 3) ?? basis.Corners, OutlineWidth = Number(shape, "outline", 1, 10) ?? basis.OutlineWidth, Glow = Number(shape, "glow", 0, 1) ?? basis.Glow,
            SideMenu = String(layout, "menu") switch { "left" => true, "top" => false, _ => basis.SideMenu },
            // Без ігор головний екран не має сенсу, тому бібліотека чи останні мають лишитися.
            Sections = sections.Contains("library") || sections.Contains("recent") ? sections : basis.Sections,
            Columns = (int)(Number(layout, "columns", 5, 10) ?? basis.Columns),
            GameArt = Bool(back, "gameArt") ?? basis.GameArt, Moves = Bool(back, "moves") ?? basis.Moves,
            Image = FileName(String(back, "image")) ?? basis.Image, ImageShade = Number(back, "shade", 0, 1) ?? basis.ImageShade,
            Speed = Number(motion, "speed", 0.3, 3) ?? basis.Speed,
            Transition = String(motion, "transition") is { } t && Transitions.Contains(t) ? t : basis.Transition
        };
    }

    private static ThemeSpec WithColors(ThemeSpec basis, JsonElement colors) => basis with
    {
        Background = Colors(colors, "background", 3) ?? basis.Background, Switcher = Colors(colors, "switcher", 3) ?? basis.Switcher,
        Text = Color(colors, "text") ?? basis.Text, Dim = Color(colors, "dim") ?? basis.Dim, Focus = Color(colors, "focus") ?? basis.Focus, Panel = Color(colors, "panel") ?? basis.Panel,
        Outline = Color(colors, "outline") ?? basis.Outline, Accent = Color(colors, "accent") ?? basis.Accent,
        Button = Color(colors, "button") ?? basis.Button, ButtonText = Color(colors, "buttonText") ?? basis.ButtonText,
        Tiles = Colors(colors, "tiles", 0) ?? basis.Tiles, Lights = Colors(colors, "lights", -1) ?? basis.Lights, Tint = Number(colors, "tint", 0, 0.5) ?? basis.Tint
    };

    private const int FromWindows = -1, Auto = -2;

    /// <summary>Замінює «windows» і «auto» справжніми кольорами. Викликати останнім, коли тло вже відоме.</summary>
    public ThemeSpec Resolve(WindowsLook look)
    {
        int Tinted(int c) => c < 0 ? look.Accent : Mix(c, look.Accent, Tint);
        var back = Background.Select(Tinted).ToArray();
        int accent = Readable(look.Accent, back);
        int Own(int c) => c < 0 ? accent : c;
        int button = Own(Button);
        return this with
        {
            Background = back, Switcher = [.. Switcher.Select(Tinted)], Focus = Tinted(Focus), Panel = Tinted(Panel),
            Text = Own(Text), Dim = Own(Dim), Outline = Own(Outline), Accent = Own(Accent), Button = button,
            ButtonText = ButtonText < 0 ? Contrast(button, 0xFFFFFF) >= Contrast(button, 0x101418) ? 0xFFFFFF : 0x101418 : ButtonText,
            Tiles = [.. Tiles.Select(c => c < 0 ? Readable(look.Accent, [0xFFFFFF], 4.5) : c)], Lights = [.. Lights.Select(c => c < 0 ? look.Accent : c)]
        };
    }

    /// <summary>Той самий відтінок, але достатньо світлий чи темний, щоб його було видно на тлі.</summary>
    public static int Readable(int color, int[] back, double contrast = 3)
    {
        int toward = back.Average(Luminance) > 0.3 ? 0 : 0xFFFFFF;
        for (int step = 0; step < 20; step++)
        {
            int c = Mix(color, toward, step * 0.05);
            if (back.All(b => Contrast(c, b) >= contrast)) return c;
        }
        return toward;
    }

    public static int Mix(int a, int b, double part)
    {
        int One(int shift) => (int)Math.Round((a >> shift & 255) * (1 - part) + (b >> shift & 255) * part);
        return One(16) << 16 | One(8) << 8 | One(0);
    }

    private static double Luminance(int c)
    {
        static double Linear(int v) { double x = (v & 255) / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * Linear(c >> 16) + 0.7152 * Linear(c >> 8) + 0.0722 * Linear(c);
    }

    /// <summary>Контраст за WCAG, від 1 до 21.</summary>
    public static double Contrast(int a, int b) { double x = Luminance(a), y = Luminance(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }

    /// <summary>На якій темі ґрунтується файл; null, якщо не сказано.</summary>
    public static string? BaseOf(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        return document.RootElement.ValueKind == JsonValueKind.Object ? String(document.RootElement, "base") : null;
    }

    /// <summary>Лише картинка з тієї самої теки: тема з мережі не повинна діставати чужі файли.</summary>
    public static string? FileName(string? name) =>
        name is { Length: > 0 and < 100 } && name.IndexOfAny(['/', '\\', ':']) < 0 && !name.Contains("..", StringComparison.Ordinal)
        && (name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) ? name : null;

    internal static readonly JsonElement None = JsonDocument.Parse("{}").RootElement;
    internal static JsonElement Part(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Object ? v : None;
    internal static string? String(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    internal static bool? Bool(JsonElement e, string key) => e.TryGetProperty(key, out var v) ? v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null } : null;
    internal static double? Number(JsonElement e, string key, double min, double max) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? Math.Clamp(v.GetDouble(), min, max) : null;
    internal static IEnumerable<string> Strings(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.String).Select(i => i.GetString()!) : [];
    internal static int? Color(JsonElement e, string key) => Named(String(e, key));

    /// <param name="count">Скільки кольорів треба; 0: хоч один, -1: можна й жодного.</param>
    internal static int[]? Colors(JsonElement e, string key, int count)
    {
        if (!e.TryGetProperty(key, out var v) || v.ValueKind != JsonValueKind.Array) return null;
        var found = Strings(e, key).Select(Named).OfType<int>().Take(24).ToArray();
        return count switch { -1 => found, 0 => found.Length > 0 ? found : null, _ => found.Length == count ? found : null };
    }

    /// <summary>Колір, або «windows» чи «auto» замість нього.</summary>
    internal static int? Named(string? text) => text switch { "windows" => FromWindows, "auto" => Auto, _ => Hex(text) };
    internal static int? Hex(string? text) => text is { Length: 7 } && text[0] == '#' && int.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int c) ? c : null;

    internal static (string, string) Name(JsonElement root, string id)
    {
        if (String(root, "name") is { Length: > 0 } one) return (Short(one), Short(one));
        var both = Part(root, "name");
        string? uk = String(both, "uk"), en = String(both, "en");
        return (Short(uk ?? en ?? id), Short(en ?? uk ?? id));
    }
    internal static string Short(string s) => s.Length > 40 ? s[..40] : s;
}
