namespace Scanlink.Host;

/// <summary>
/// Текст оповещения Яну. Без фамилии и имени файла. Комментарий из формы отправки входит в текст.
/// </summary>
public static class StudyNotice
{
    public static int RoundedMinutes(double seconds) =>
        Math.Max(0, (int)Math.Round(seconds / 60d, MidpointRounding.AwayFromZero));

    public static int? Rubles(int minutes) => Rubles(minutes, 500, 2500, 4000, 8000);

    public static int? Rubles(int minutes, int routine, int day, int night, int full)
    {
        int? price = minutes switch
        {
            >= 15 and <= 39 => routine,
            >= 60 and <= 4 * 60 => day,
            >= 6 * 60 and <= 9 * 60 => night,
            >= 23 * 60 + 30 and <= 24 * 60 + 30 => full,
            _ => null,
        };
        return price is > 0 ? price : null;
    }

    public static string Length(int minutes)
    {
        if (minutes < 60)
            return $"{minutes} мин";
        var hours = minutes / 60;
        var rest = minutes % 60;
        return rest == 0 ? $"{hours} ч" : $"{hours} ч {rest} мин";
    }

    public static string Compose(bool organization, string? organizationName, double? seconds, int? channels, string? comment = null, int? quoted = null)
    {
        var who = organization
            ? string.IsNullOrWhiteSpace(organizationName) ? "Организация." : $"Организация: {organizationName.Trim()}."
            : "Частное лицо.";
        var body = seconds is null || channels is null
            ? $"Новый запрос на ЭЭГ.\n{who}\nФайл не разобрался. Цену нужно вписать в кабинете."
            : Priced(organization, who, seconds.Value, channels.Value, quoted);
        var clean = comment?.Trim();
        if (string.IsNullOrEmpty(clean))
            return body;
        return body + "\nКомментарий: " + clean;
    }

    private static string Priced(bool organization, string who, double seconds, int channels, int? quoted)
    {
        var minutes = RoundedMinutes(seconds);
        var price = organization ? quoted ?? Rubles(minutes) : Rubles(minutes);
        var facts = $"{Length(minutes)}, {channels} кан., без видео.";
        var money = price is int rubles
            ? organization
                ? $"По прайсу {rubles} ₽."
                : $"По прайсу {rubles} ₽. Выберите срок."
            : organization
                ? "Длина вне прайса. Цену нужно вписать в кабинете."
                : "Длина вне прайса. Выберите срок, затем напишите цену.";
        return $"Новый запрос на ЭЭГ.\n{who}\n{facts}\n{money}";
    }
}
