using Microsoft.AspNetCore.Components.Forms;
using Scanlink.Edf;

namespace Scanlink.Web;

public static class StudyFile
{
    public const long MaxBytes = 256L * 1024 * 1024;

    public const string Hint = "Подходит файл ЭЭГ в формате EDF или BDF (.edf, .bdf), до 256 МБ. PDF и снимки экрана не подойдут.";

    public static async Task<string?> Problem(IBrowserFile file)
    {
        var extension = Path.GetExtension(file.Name);
        if (!extension.Equals(".edf", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".bdf", StringComparison.OrdinalIgnoreCase))
            return $"«{file.Name}» не подходит: нужен файл EDF или BDF.";
        if (file.Size == 0)
            return "Файл пустой.";
        if (file.Size > MaxBytes)
            return "Файл больше 256 МБ.";

        var head = new byte[EdfReader.SignatureBytes];
        await using var stream = file.OpenReadStream(MaxBytes);
        var read = await stream.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false);
        return read == head.Length && EdfReader.Recognizes(head)
            ? null
            : $"«{file.Name}» назван как EDF, но внутри другой файл. Выгрузите запись из программы ЭЭГ в EDF.";
    }
}
