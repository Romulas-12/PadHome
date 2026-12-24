using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PadHome;

/// <summary>Випуск PadHome на GitHub.</summary>
public sealed record Release(Version Version, string Body, string Address, string Sha256, long Size, string Page)
{
    public const string Repository = "https://github.com/Romulas-12/PadHome";
    private const long MaxSize = 200_000_000;

    /// <returns>null, якщо це не готовий випуск із файлом, який можна перевірити.</returns>
    public static Release? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Flag(root, "draft") || Flag(root, "prerelease")) return null;
            if (!Regex.IsMatch(Text(root, "tag_name"), @"\Av\d{1,4}\.\d{1,4}\.\d{1,4}\z") || !root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
            var version = Version.Parse(Text(root, "tag_name")[1..]);
            foreach (var a in assets.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.Object && Text(a, "name") == $"PadHome-{version}.zip"))
            {
                string address = Text(a, "browser_download_url"), digest = Text(a, "digest");
                long size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out long n) ? n : 0;
                if (address != $"{Repository}/releases/download/v{version}/PadHome-{version}.zip" || !Regex.IsMatch(digest, @"\Asha256:[0-9a-f]{64}\z") || size is <= 0 or > MaxSize) return null;
                return new(version, Text(root, "body"), address, digest[7..], size, $"{Repository}/releases/tag/v{version}");
            }
            return null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Що нового: пункти з розділу потрібною мовою, а якщо його нема, усі пункти.</summary>
    public string[] News(bool ukrainian)
    {
        var all = new List<string>(); var mine = new List<string>(); string section = "";
        foreach (var line in Body.Split('\n').Select(l => l.Trim()))
        {
            if (line.StartsWith('#')) section = line.TrimStart('#', ' ');
            if (!line.StartsWith("- ", StringComparison.Ordinal)) continue;
            all.Add(line[2..]);
            if (section == (ukrainian ? "Українською" : "English")) mine.Add(line[2..]);
        }
        return [.. (mine.Count > 0 ? mine : all).Take(20).Select(l => l.Length > 160 ? l[..160] : l)];
    }

    private static string Text(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    private static bool Flag(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
}

/// <summary>Кожна версія лежить у власній теці, тому нова не чіпає файлів тієї, що працює.</summary>
public static class UpdateFiles
{
    private const string Package = "PadHome";

    /// <summary>Перевіряє архів і розпаковує поруч з іншими версіями.</summary>
    /// <returns>Тека нової версії. Кидає InvalidDataException, якщо це не той файл.</returns>
    /// <param name="package">Назва пакета, під якою PadHome встановлено тут. Windows дає непідписаний пакет з однією назвою лише одному користувачеві ПК, тож у другого вона інша, і оновлення має її зберегти.</param>
    public static string Unpack(string archive, string root, Release release, string package = Package)
    {
        using (var stream = File.OpenRead(archive))
            if (stream.Length != release.Size || Convert.ToHexStringLower(SHA256.HashData(stream)) != release.Sha256) throw new InvalidDataException("файл пошкоджено або підмінено");
        string target = Path.Combine(root, release.Version.ToString()), draft = target + ".new";
        if (Directory.Exists(draft)) Directory.Delete(draft, true);   // лишилося від перерваного оновлення
        ZipFile.ExtractToDirectory(archive, draft);                   // сам відкидає шляхи за межі теки
        var manifest = Path.Combine(draft, "AppxManifest.xml");
        if (!File.Exists(Path.Combine(draft, "PadHome.exe")) || !File.Exists(manifest)
            || !Regex.IsMatch(File.ReadAllText(manifest), $@"<Identity Name=""PadHome"" [^>]*Version=""{Regex.Escape(release.Version.ToString())}\.0""")) throw new InvalidDataException("у файлі інша версія або не PadHome");
        if (package != Package)
        {
            if (!Regex.IsMatch(package, @"\A[A-Za-z0-9.-]{3,50}\z")) throw new InvalidDataException("неприпустима назва пакета");
            File.WriteAllText(manifest, File.ReadAllText(manifest).Replace($"<Identity Name=\"{Package}\" ", $"<Identity Name=\"{package}\" "));
        }
        if (Directory.Exists(target)) Directory.Delete(target, true);
        Directory.Move(draft, target);
        return target;
    }

    /// <summary>Лишає поточну версію й одну перед нею, щоб було куди повернутися.</summary>
    public static IReadOnlyList<string> Old(IEnumerable<string> folders, Version current)
    {
        var versions = folders.Select(f => (Folder: f, Version: Version.TryParse(Path.GetFileName(f), out var v) ? v : null)).Where(f => f.Version is not null).ToList();
        return [.. versions.Where(f => f.Version < current).OrderByDescending(f => f.Version).Skip(1).Select(f => f.Folder)];
    }
}
