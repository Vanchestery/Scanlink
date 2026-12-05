namespace Scanlink.Edf;

/// <summary>Точка входа. Открывает файл или поток и возвращает запись, из которой читаются окна сигнала.</summary>
public static class EdfReader
{
    public static EdfRecording Open(string path) => EdfRecording.Open(path);

    public static EdfRecording Open(Stream stream) => EdfRecording.Open(stream);

    /// <summary>Сколько первых байт нужно <see cref="Recognizes"/>.</summary>
    public const int SignatureBytes = 8;

    /// <summary>Начинается ли файл как EDF («0» в поле версии) или BDF (байт FF и «BIOSEMI»). Остальной заголовок не проверяется.</summary>
    public static bool Recognizes(ReadOnlySpan<byte> head)
    {
        if (head.Length < SignatureBytes)
            return false;
        if (head[0] == (byte)'0')
            return true;
        return head[0] == 0xFF && head[1..SignatureBytes].SequenceEqual("BIOSEMI"u8);
    }
}
