using System.Globalization;
using System.Text;

namespace Scanlink.Web;

public static class ProtocolNames
{
    public static string File(string? surname, DateTime? exam)
    {
        var family = Clean(surname);
        var date = exam?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        const string tail = "Протокол ЭЭГ.pdf";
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
