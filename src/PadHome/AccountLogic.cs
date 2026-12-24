using System.Text.Json;

namespace PadHome;

/// <summary>Гра з акаунта магазину, встановлена чи ні.</summary>
/// <param name="Kind">Порожньо: куплена. Інакше ключ налаштування, яке таку гру показує: «family», «free».</param>
/// <param name="Owner">Хто ділиться грою; порожньо, якщо вона своя.</param>
/// <param name="Face">Адреса його аватара.</param>
public sealed record OwnedGame(string Id, string Name, DateTime? LastPlayed = null, int Minutes = 0, string Kind = "", string Alias = "", string Owner = "", string Face = "")
{
    /// <summary>Додає назви іншою мовою: шукають і «Відьмак», і «Witcher».</summary>
    public static List<OwnedGame> WithAliases(List<OwnedGame> games, IEnumerable<OwnedGame>? other)
    {
        var names = (other ?? []).DistinctBy(g => g.Id).ToDictionary(g => g.Id, g => g.Name);
        return [.. games.Select(g => names.TryGetValue(g.Id, out var name) && name != g.Name ? g with { Alias = name } : g)];
    }
}

public static class GameSearch
{
    /// <summary>Кожне слово запиту має бути десь у назві; регістр, наголоси й розділові знаки не важать.</summary>
    public static bool Matches(string name, string query)
    {
        string plain = Plain(name), solid = plain.Replace(" ", "");
        var words = Plain(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.All(w => plain.Contains(w, StringComparison.Ordinal)) || (words.Length > 0 && solid.Contains(string.Concat(words), StringComparison.Ordinal));
    }

    /// <summary>
    /// Як ще можна прочитати набране: тими самими клавішами в іншій розкладці («штішву» замість «inside») або англійську назву українськими літерами («діабло»).
    /// </summary>
    /// <returns>Перше прочитання, яке щось знаходить; якщо такого нема, лишається без змін.</returns>
    public static Func<string, bool> Best(IReadOnlyCollection<string> names, string query)
    {
        string other = string.Concat(query.ToLowerInvariant().Select(Swap)), sound = Sound(query);
        Func<string, bool>[] ways = [n => Matches(n, query), n => Matches(n, other), n => sound.Length > 2 && Sound(n).Contains(sound, StringComparison.Ordinal)];
        return ways.FirstOrDefault(names.Any) ?? ways[0];
    }

    /// <summary>Що варто спитати в магазину: набране, а українськими літерами ще й інша розкладка та звучання.</summary>
    public static string[] Readings(string query) => query.Any(c => c is >= '\u0400' and < '\u0530') ? [query, string.Concat(query.ToLowerInvariant().Select(Swap)), Sound(query)] : [query];

    private const string Latin = "qwertyuiop[]asdfghjkl;'zxcvbnm,.", Ukrainian = "йцукенгшщзхїфівапролджєячсмитьбю";
    private static char Swap(char c) => Latin.IndexOf(c) is >= 0 and var i ? Ukrainian[i] : Ukrainian.IndexOf(c) is >= 0 and var j ? Latin[j] : c;

    /// <summary>Приблизне звучання: схожі літери зведено до однієї, подвоєння прибрано.</summary>
    private static string Sound(string text)
    {
        var result = new System.Text.StringBuilder();
        foreach (char c in Plain(text))
            foreach (char s in c switch
            {
                'а' => "a", 'б' => "b", 'в' or 'w' => "v", 'г' or 'ґ' => "g", 'д' => "d", 'е' or 'є' => "e", 'ж' => "zh", 'з' => "z", 'и' or 'і' or 'ї' or 'й' or 'y' => "i",
                'к' or 'ц' or 'c' or 'q' => "k", 'л' => "l", 'м' => "m", 'н' => "n", 'о' => "o", 'п' => "p", 'р' => "r", 'с' => "s", 'т' => "t", 'у' or 'ю' => "u", 'ф' => "f",
                'х' => "h", 'ч' => "kh", 'ш' or 'щ' => "sh", 'я' => "ia", 'x' => "ks", 'ь' or ' ' => "", _ => c.ToString()
            })
                if (result.Length == 0 || result[^1] != s) result.Append(s);
        return result.ToString();
    }

    private static string Plain(string text)
    {
        var result = new System.Text.StringBuilder(text.Length);
        foreach (char c in text.Normalize(System.Text.NormalizationForm.FormC).ToLowerInvariant())
        {
            // «й» та «ї» самостійні літери, а «é» шукають і як «e».
            char letter = c < 0x250 ? c.ToString().Normalize(System.Text.NormalizationForm.FormD)[0] : c;
            if (char.IsLetterOrDigit(letter)) result.Append(letter);
            else if (letter is not ('\'' or '’' or '.')) result.Append(' ');
        }
        return result.ToString();
    }
}
