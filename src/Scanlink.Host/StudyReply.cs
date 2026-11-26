namespace Scanlink.Host;

/// <summary>
/// Срок и фраза, которую частное лицо видит после подтверждения Яна.
/// Кнопки в Телеграме и форма в кабинете задают один и тот же срок.
/// </summary>
public static class StudyReply
{
    public const int MaxHours = 48;

    public static bool WaitOk(int minutes) =>
        minutes == 30 || (minutes % 60 == 0 && minutes is >= 60 and <= MaxHours * 60);

    public static string About(int minutes)
    {
        if (minutes == 30)
            return "около 30 минут";
        var hours = minutes / 60;
        if (hours == 1)
            return "около часа";
        var mod10 = hours % 10;
        var mod100 = hours % 100;
        var word = mod10 == 1 && mod100 != 11 ? "часа" : "часов";
        return $"около {hours} {word}";
    }

    public static string Sentence(int minutes, int rubles) =>
        $"Ваша заявка принята. Примерное время ожидания заключения составит {About(minutes)}. Стоимость — {rubles} ₽.";

    public static TelegramButton[][] WaitRows(string id) =>
    [
        [
            new("30 минут", $"a:{id}:30"),
            new("1 час", $"a:{id}:60"),
            new("2 часа", $"a:{id}:120"),
        ],
        [
            new("3 часа", $"a:{id}:180"),
            new("Другое", $"a:{id}:x"),
        ],
    ];

    public static bool TryWait(string data, out string id, out int? minutes)
    {
        id = "";
        minutes = null;
        var parts = data.Split(':');
        if (parts.Length != 3 || parts[0] != "a" || parts[1].Length != 32 || !parts[1].All(static letter => letter is >= '0' and <= '9' or >= 'a' and <= 'f'))
            return false;
        if (parts[2] == "x")
        {
            id = parts[1];
            return true;
        }

        if (!int.TryParse(parts[2], out var value) || !WaitOk(value))
            return false;
        id = parts[1];
        minutes = value;
        return true;
    }
}
