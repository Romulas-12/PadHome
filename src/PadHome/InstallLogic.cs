using System.Globalization;
using System.Text.Json;

namespace PadHome;

public enum InstallPhase { Queued, Downloading, Paused, Finishing }

/// <summary>Перебіг встановлення гри. Обсяги в байтах; Total нуль, поки магазин його не порахував.</summary>
/// <param name="Speed">Байтів за секунду; нуль, якщо невідомо.</param>
/// <param name="Seconds">Скільки лишилося, якщо це каже сам магазин.</param>
public sealed record InstallState(InstallPhase Phase, long Done = 0, long Total = 0, double Speed = 0, int? Seconds = null)
{
    /// <summary>Від 0 до 1. Сто відсотків каже лише магазин, тому до кінця показуємо не більше 99.</summary>
    public double? Part => Phase == InstallPhase.Finishing ? 1 : Total > 0 ? Math.Clamp((double)Done / Total, 0, 0.99) : null;

    /// <summary>Для кнопки й плитки.</summary>
    public string Short => Phase switch
    {
        InstallPhase.Finishing => Lang.T("Завершую…", "Finishing…"),
        InstallPhase.Paused => Lang.T("Пауза", "Paused"),
        InstallPhase.Queued when Part is null or 0 => Lang.T("У черзі", "Queued"),
        _ => Part is { } part ? $"{(int)(part * 100)} %" : Lang.T("Готується", "Preparing")
    };

    /// <summary>«11,4 з 26,1 ГБ · лишилося близько 6 хв».</summary>
    public string Line
    {
        get
        {
            var parts = new List<string>();
            if (Phase == InstallPhase.Paused) parts.Add(Lang.T("Призупинено", "Paused"));
            else if (Phase == InstallPhase.Queued) parts.Add(Lang.T("У черзі", "Queued"));
            else if (Phase == InstallPhase.Finishing) return Lang.T("Завантажено, магазин завершує встановлення", "Downloaded, the store is finishing the installation");
            // Дуже малий обсяг означає, що магазин назвав лише частку.
            if (Total >= Mega) parts.Add($"{Size(Math.Min(Done, Total), Total)} {Lang.T("з", "of")} {Size(Total, Total)} {Unit(Total)}");
            else if (parts.Count == 0 && Total > 0) parts.Add(Lang.T("Встановлюється", "Installing"));
            else if (parts.Count == 0) parts.Add(Lang.T("Готується до завантаження", "Preparing the download"));
            if (Phase == InstallPhase.Downloading && Total > 0 && (Speed > 0 || Seconds > 0))
            {
                double minutes = Seconds is > 0 and var told ? told / 60.0 : (Total - Math.Min(Done, Total)) / Speed / 60;
                parts.Add(minutes < 1 ? Lang.T("лишилося менше хвилини", "less than a minute left")
                    : minutes < 60 ? $"{Lang.T("лишилося близько", "about")} {Math.Ceiling(minutes)} {Lang.T("хв", "min left")}"
                    : $"{Lang.T("лишилося близько", "about")} {Math.Round(minutes / 60)} {Lang.T("год", "h left")}");
            }
            return string.Join("   ·   ", parts);
        }
    }

    private const double Mega = 1024 * 1024, Giga = Mega * 1024, Tera = Giga * 1024;
    private static string Unit(long of) => of >= Tera ? Lang.T("ТБ", "TB") : of >= Giga ? Lang.T("ГБ", "GB") : Lang.T("МБ", "MB");
    private static string Size(long bytes, long of) => of >= Tera ? (bytes / Tera).ToString("0.0", Lang.Culture) : of >= Giga ? (bytes / Giga).ToString("0.0", Lang.Culture) : (bytes / Mega).ToString("0", Lang.Culture);
    public static string Size(long bytes) => $"{Size(bytes, bytes)} {Unit(bytes)}";
}
