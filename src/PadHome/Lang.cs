using System.Globalization;

namespace PadHome;

/// <summary>Мова інтерфейсу. Обидва написи стоять поруч у коді, тому переклад не розходиться з оригіналом.</summary>
public static class Lang
{
    public static bool English { get; private set; }
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("uk-UA");

    /// <param name="choice">«uk», «en» або «auto»: українська, якщо нею користується Windows, інакше англійська.</param>
    public static void Use(string choice)
    {
        English = choice == "en" || (choice != "uk" && CultureInfo.InstalledUICulture.TwoLetterISOLanguageName != "uk" && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "uk");
        Culture = CultureInfo.GetCultureInfo(English ? "en-GB" : "uk-UA");
    }

    public static string T(string ukrainian, string english) => English ? english : ukrainian;
}
