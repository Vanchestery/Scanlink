namespace Scanlink.Edf;

/// <summary>Файл не удалось разобрать как EDF или BDF.</summary>
public sealed class EdfFormatException : Exception
{
    public EdfFormatException(string message) : base(message)
    {
    }

    public EdfFormatException(string message, Exception inner) : base(message, inner)
    {
    }
}
