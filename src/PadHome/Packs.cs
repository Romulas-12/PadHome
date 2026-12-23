using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using Microsoft.VisualBasic.FileIO;

namespace PadHome;

/// <summary>Теми й розширення: теки з файлом опису, вбудовані поруч із програмою й додані користувачем, також архівами .zip.</summary>
/// <param name="locked">Вбудоване, яке додане користувачем не замінює.</param>
internal sealed class Packs(string kind, string file, string? locked = null)
{
    public const long MaxFile = 20_000_000;
    private readonly string _builtIn = Path.Combine(AppContext.BaseDirectory, kind);
    private readonly string _folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PadHome", kind);

    /// <returns>Назва теки та шлях до неї. Додане користувачем замінює вбудоване з такою самою назвою.</returns>
    public Dictionary<string, string> Find()
    {
        Unpack();
        var found = new Dictionary<string, string>();
        foreach (var root in new[] { _builtIn, _folder })
            if (Directory.Exists(root))
                foreach (var dir in Directory.EnumerateDirectories(root).Order())
                    if (File.Exists(Path.Combine(dir, file)) && !(root == _folder && Path.GetFileName(dir) == locked)) found[Path.GetFileName(dir)] = dir;
        return found;
    }

    /// <summary>Розпаковує нові архіви. Бере лише файл опису й картинки, решту вмісту ігнорує.</summary>
    private void Unpack()
    {
        if (!Directory.Exists(_folder)) return;
        foreach (var archive in Directory.EnumerateFiles(_folder, "*.zip"))
        {
            var target = Path.Combine(_folder, Path.GetFileNameWithoutExtension(archive));
            if (Directory.Exists(target)) continue;
            try
            {
                using var zip = ZipFile.OpenRead(archive);
                var wanted = zip.Entries.Where(e => (e.Name.Equals(file, StringComparison.OrdinalIgnoreCase) || ThemeSpec.FileName(e.Name) is not null) && e.Length <= MaxFile).Take(20).ToList();
                if (!wanted.Any(e => e.Name.Equals(file, StringComparison.OrdinalIgnoreCase))) { Log.Write($"{Path.GetFileName(archive)}: нема {file}"); continue; }
                Directory.CreateDirectory(target);
                foreach (var e in wanted) e.ExtractToFile(Path.Combine(target, e.Name), true);   // сама назва без теки: шлях з архіву не виведе за межі
                Log.Write($"Розпаковано: {kind}\\{Path.GetFileName(target)}");
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { Log.Write($"{Path.GetFileName(archive)}: {ex.Message}"); }
        }
    }

    /// <summary>Додане користувачем іде в кошик Windows, разом з архівом, з якого розпаковане: інакше воно з'явилося б знову.</summary>
    public void Remove(string id)
    {
        var dir = Path.Combine(_folder, id);
        if (id.Length == 0 || id == locked || Path.GetDirectoryName(Path.GetFullPath(dir)) != _folder) return;
        try
        {
            if (File.Exists(dir + ".zip")) FileSystem.DeleteFile(dir + ".zip", UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            if (Directory.Exists(dir)) FileSystem.DeleteDirectory(dir, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            Log.Write($"Видалено в кошик: {kind}\\{id}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { Log.Write($"Не видалено {kind}\\{id}: {ex.Message}"); }
    }

    public void OpenFolder()
    {
        Directory.CreateDirectory(_folder);
        using (Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { _folder }, UseShellExecute = false })) { }
    }
}
