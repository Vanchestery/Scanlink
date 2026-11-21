namespace Scanlink.Edf;

/// <summary>Точка входа. Открывает файл или поток и возвращает запись, из которой читаются окна сигнала.</summary>
public static class EdfReader
{
    public static EdfRecording Open(string path) => EdfRecording.Open(path);

    public static EdfRecording Open(Stream stream) => EdfRecording.Open(stream);
}
