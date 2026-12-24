using System.IO;
using System.Text.Json;

namespace PadHome;

/// <summary>
/// Невеликі файли JSON, які не можна втратити, коли під час запису зникає живлення. Новий вміст спершу повністю лягає на диск поруч,
/// потім замінює старий, а старий лишається копією .bak. Непридатний файл відкладається як .bad, і читається копія.
/// </summary>
public static class SafeFile
{
    private static readonly object Gate = new();   // заміна не вдається, поки файл хтось читає

    /// <returns>null, якщо нема ні файлу, ні придатної копії.</returns>
    public static T? Read<T>(string path, Action<string> log) where T : class
    {
        lock (Gate)
        {
            if (Parse<T>(path, log, out bool bad) is { } value) return value;
            if (bad)
            {
                // Прибираємо, щоб наступний запис не зробив із нього копію замість справжньої.
                try { File.Move(path, path + ".bad", true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log($"{Path.GetFileName(path)} не відкладено: {ex.Message}"); }
            }
            if (Parse<T>(path + ".bak", log, out _) is not { } copy) return null;
            log($"{Path.GetFileName(path)}: взято попередню копію");
            return copy;
        }
    }

    /// <param name="bad">Файл прочитано, але вміст непридатний. Зайнятий або недоступний файл сюди не входить.</param>
    private static T? Parse<T>(string path, Action<string> log, out bool bad) where T : class
    {
        bad = false;
        try
        {
            if (JsonSerializer.Deserialize<T>(File.ReadAllText(path)) is { } value) return value;
            bad = true;
            log($"{Path.GetFileName(path)}: порожньо");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
        catch (JsonException ex) { bad = true; log($"{Path.GetFileName(path)} зіпсовано: {ex.Message}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log($"{Path.GetFileName(path)}: {ex.Message}"); }
        return null;
    }

    /// <summary>Файл іншого користувача: лише читаємо, нічого не лагодимо й не заважаємо йому писати.</summary>
    /// <returns>null, якщо файлу нема або він непридатний.</returns>
    public static T? Peek<T>(string path, Action<string> log) where T : class
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize<T>(stream);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { log($"{Path.GetFileName(path)}: {ex.Message}"); return null; }
    }

    /// <summary>Кидає IOException або UnauthorizedAccessException; попередній файл тоді лишається цілим.</summary>
    public static void Write<T>(string path, T value)
    {
        lock (Gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string draft = path + ".tmp";
            using (var stream = new FileStream(draft, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, value);
                stream.Flush(true);   // на сам диск, а не лише в пам'ять Windows
            }
            if (File.Exists(path)) File.Replace(draft, path, path + ".bak", true); else File.Move(draft, path);
        }
    }

    /// <summary>Разом з усіма копіями.</summary>
    public static void Delete(string path)
    {
        lock (Gate) foreach (var end in new[] { "", ".bak", ".bad", ".tmp" }) if (File.Exists(path + end)) File.Delete(path + end);
    }
}
