namespace Scanlink.Web;

static class ShownName
{
    public static string WithSpaces(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return name ?? "";

        var built = new System.Text.StringBuilder(name.Length + 4);
        var prev = '\0';
        foreach (var letter in name)
        {
            if (built.Length > 0 && char.IsUpper(letter) && char.IsLetter(prev) && char.IsLower(prev))
                built.Append(' ');
            built.Append(letter);
            prev = letter;
        }

        return built.ToString();
    }
}
