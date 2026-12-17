namespace Scanlink.Web;

public static class PatientPassport
{
    public static bool TryName(string surname, string name, string patronymic, out string full, out string? error)
    {
        full = "";
        var family = surname.Trim();
        var given = name.Trim();
        var middle = patronymic.Trim();
        if (!Part(family) || !Part(given))
        {
            error = "Напишите фамилию и имя: буквами, до 40 знаков.";
            return false;
        }

        if (middle.Length > 0 && !Part(middle))
        {
            error = "Отчество: буквами, до 40 знаков, или оставьте пустым.";
            return false;
        }

        full = string.Join(' ', middle.Length == 0 ? new[] { family, given } : new[] { family, given, middle });
        if (full.Length > 80)
        {
            error = "ФИО длиннее 80 знаков.";
            return false;
        }

        error = null;
        return true;
    }

    public static (string Surname, string Given, string Patronymic) Split(string? full)
    {
        var parts = (full ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var surname = parts.Length > 0 ? parts[0] : "";
        var given = parts.Length > 1 ? parts[1] : "";
        var patronymic = parts.Length > 2 ? string.Join(' ', parts.Skip(2)) : "";
        return (surname, given, patronymic);
    }

    public static string Join(string? surname, string? given, string? patronymic)
    {
        var parts = new[] { surname?.Trim() ?? "", given?.Trim() ?? "", patronymic?.Trim() ?? "" };
        return string.Join(' ', parts.Where(part => part.Length > 0));
    }

    public static string? Check(string sex, string yearsText, string monthsText, string diagnosis, out int years, out int? months)
    {
        years = 0;
        months = null;
        if (sex is not "Мужской" and not "Женский")
            return "Укажите пол.";
        if (!int.TryParse(yearsText.Trim(), out years) || years is < 0 or > 120)
            return "Укажите возраст в годах, от 0 до 120.";
        if (years < 2)
        {
            if (!int.TryParse(monthsText.Trim(), out var month) || month is < 0 or > 11)
                return "До двух лет укажите месяцы, от 0 до 11.";
            months = month;
        }

        if (diagnosis.Trim().Length > 500)
            return "Предварительный диагноз длиннее 500 знаков.";
        return null;
    }

    public static string Phrase(int years, int months)
    {
        if (years >= 2)
            return Count(years, "год", "года", "лет");
        var tail = Count(months, "месяц", "месяца", "месяцев");
        return years <= 0 ? tail : Count(years, "год", "года", "лет") + " " + tail;
    }

    public static string Line(string sex, int? years, int? months)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(sex))
            parts.Add(sex.Trim());
        if (years is int age)
            parts.Add(Phrase(age, age < 2 ? months ?? 0 : 0));
        return string.Join(", ", parts);
    }

    public static string Fault(string? code) => code switch
    {
        "sex" => "Укажите пол.",
        "age" => "Укажите возраст: годы от 0 до 120, а до двух лет ещё и месяцы от 0 до 11.",
        "diagnosis" => "Предварительный диагноз длиннее 500 знаков.",
        _ => "",
    };

    private static bool Part(string value)
    {
        if (value.Length is < 1 or > 40)
            return false;
        foreach (var letter in value)
        {
            if (char.IsLetterOrDigit(letter) || letter is ' ' or '-' or '.')
                continue;
            return false;
        }

        return true;
    }

    private static string Count(int value, string one, string few, string many)
    {
        var mod100 = value % 100;
        var mod10 = value % 10;
        var word = mod100 is >= 11 and <= 14 ? many
            : mod10 == 1 ? one
            : mod10 is >= 2 and <= 4 ? few
            : many;
        return value + " " + word;
    }
}
