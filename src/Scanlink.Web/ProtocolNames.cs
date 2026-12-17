using System.Globalization;
using System.Text;

namespace Scanlink.Web;

public static class ProtocolNames
{
    public static string File(string? surname, DateTime? exam) => Named(surname, exam, "Протокол ЭЭГ.pdf");

    public static string Tape(string? surname, DateTime? exam) => Named(surname, exam, "Лента ЭЭГ.pdf");

    public static string Signed(string? surname, DateTime? exam) => Named(surname, exam, "Подписанный.pdf");

    private static string Named(string? surname, DateTime? exam, string tail)
    {
        var family = Clean(surname);
        var date = exam?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (family.Length > 0 && date is not null)
            return $"{family}_{date}_{tail}";
        if (family.Length > 0)
            return $"{family}_{tail}";
        if (date is not null)
            return $"{date}_{tail}";
        return tail;
    }

    private static string Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";
        var banned = Path.GetInvalidFileNameChars();
        var built = new StringBuilder(value.Length);
        foreach (var letter in value.Trim())
        {
            if (letter < ' ' || Array.IndexOf(banned, letter) >= 0)
                continue;
            built.Append(letter);
        }

        return built.ToString().Trim().Trim('.');
    }
}
