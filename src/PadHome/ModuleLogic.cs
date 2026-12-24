using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PadHome;

/// <summary>Окремий випуск модуля магазину на GitHub: тег «steam-v1.2.0», файл «PadHome.Store.Steam-1.2.0-c1.dll», де c1 це номер угоди з PadHome.</summary>
/// <param name="File">Назва бібліотеки без версії.</param>
public sealed record ModuleRelease(string Id, Version Version, string File, string Address, string Sha256, long Size, string Body)
{
    private const long MaxSize = 20_000_000;

    /// <summary>Найновіший придатний випуск кожного модуля з переліку випусків.</summary>
    public static Dictionary<string, ModuleRelease> Parse(string json, int contract)
    {
        var found = new Dictionary<string, ModuleRelease>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return found;
            foreach (var release in document.RootElement.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.Object))
                if (One(release, contract) is { } one && (!found.TryGetValue(one.Id, out var known) || one.Version > known.Version)) found[one.Id] = one;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { }
        return found;
    }

    private static ModuleRelease? One(JsonElement release, int contract)
    {
        var tag = Regex.Match(Text(release, "tag_name"), @"\A([a-z]{2,30})-v(\d{1,4}\.\d{1,4}\.\d{1,4})\z");
        if (!tag.Success || Flag(release, "draft") || Flag(release, "prerelease") || !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        string id = tag.Groups[1].Value, version = tag.Groups[2].Value;
        foreach (var a in assets.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.Object))
        {
            var name = Regex.Match(Text(a, "name"), $@"\A(PadHome\.Store\.([A-Za-z]{{2,30}}))-{Regex.Escape(version)}-c{contract}\.dll\z");
            string digest = Text(a, "digest"), address = Text(a, "browser_download_url");
            long size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out long n) ? n : 0;
            if (name.Success && name.Groups[2].Value.Equals(id, StringComparison.OrdinalIgnoreCase) && address == $"{Release.Repository}/releases/download/{tag.Value}/{name.Value}"
                && Regex.IsMatch(digest, @"\Asha256:[0-9a-f]{64}\z") && size is > 0 and <= MaxSize)
                return new(id, Version.Parse(version), name.Groups[1].Value, address, digest[7..], size, Text(release, "body"));
        }
        return null;   // зокрема для іншої угоди: тоді спершу потрібна нова PadHome
    }

    public string[] News(bool ukrainian) => new Release(Version, Body, "", "", 0, "").News(ukrainian);

    /// <summary>Кладе перевірений файл у теку своєї версії.</summary>
    /// <returns>Шлях до бібліотеки. Кидає InvalidDataException, якщо це не той файл.</returns>
    public string Place(byte[] content, string root)
    {
        if (content.LongLength != Size || Convert.ToHexStringLower(SHA256.HashData(content)) != Sha256) throw new InvalidDataException("файл пошкоджено або підмінено");
        string folder = Path.Combine(root, Id, Version.ToString()), path = Path.Combine(folder, File + ".dll");
        Directory.CreateDirectory(folder);
        System.IO.File.Delete(ModuleFiles.TriesFile(path));
        System.IO.File.WriteAllBytes(path + ".tmp", content);
        System.IO.File.Move(path + ".tmp", path, true);
        return path;
    }

    private static string Text(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    private static bool Flag(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
}

/// <param name="Own">Поставлений окремо, а не разом із PadHome.</param>
public sealed record ModuleFile(string Id, Version Version, string Path, bool Own);

/// <summary>Файли модулів: вбудовані поруч із PadHome і новіші в теці користувача.</summary>
public static class ModuleFiles
{
    private const string Prefix = "PadHome.Store.";
    /// <summary>Скільки разів PadHome може не дожити до підтвердження з новим модулем, перш ніж повернеться до попереднього.</summary>
    public const int MaxTries = 2;

    /// <returns>Для кожного магазину всі версії, від найновішої. Старіші за вбудовану не беремо.</returns>
    public static Dictionary<string, List<ModuleFile>> Find(string builtIn, string own, Func<string, Version?> version)
    {
        var all = new List<ModuleFile>();
        void Add(string path, bool mine, string? id = null)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            if (!name.StartsWith(Prefix, StringComparison.Ordinal) || version(path) is not { } v) return;
            string actual = name[Prefix.Length..].ToLowerInvariant();
            if (id is null || id == actual) all.Add(new(actual, v, path, mine));
        }
        if (Directory.Exists(builtIn)) foreach (var f in Directory.EnumerateFiles(builtIn, Prefix + "*.dll")) Add(f, false);
        if (Directory.Exists(own))
            foreach (var dir in Directory.EnumerateDirectories(own))
                foreach (var folder in Directory.EnumerateDirectories(dir))
                    foreach (var f in Directory.EnumerateFiles(folder, Prefix + "*.dll")) Add(f, true, Path.GetFileName(dir));
        return all.GroupBy(m => m.Id).ToDictionary(g => g.Key, g =>
        {
            var basic = g.FirstOrDefault(m => !m.Own)?.Version;
            return g.Where(m => !m.Own || basic is null || m.Version > basic).OrderByDescending(m => m.Version).ToList();
        });
    }

    public static string TriesFile(string module) => module + ".tries";
    /// <summary>Нуль: модуль уже довів, що працює.</summary>
    public static int Tries(string module) => File.Exists(TriesFile(module)) && int.TryParse(File.ReadAllText(TriesFile(module)), out int n) ? n : 0;
    public static void SetTries(string module, int tries) => File.WriteAllText(TriesFile(module), tries.ToString());
}
