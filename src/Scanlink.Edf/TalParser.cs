using System.Globalization;
using System.Text;

namespace Scanlink.Edf;

/// <summary>
/// TAL — список меток внутри канала аннотаций.
/// Метка: время, необязательная длительность после байта 21, тексты между байтами 20, конец — байт 0.
/// Пустой текст — это служебная метка «этот блок начинается здесь», её отдаём наружу отдельно.
/// </summary>
internal static class TalParser
{
    internal readonly record struct Tal(double OnsetSeconds, double? DurationSeconds, string Text);

    public static List<Tal> Parse(ReadOnlySpan<byte> bytes)
    {
        var result = new List<Tal>();
        var index = 0;
        while (index < bytes.Length)
        {
            if (bytes[index] == 0)
            {
                index++;
                continue;
            }

            if (bytes[index] is not ((byte)'+' or (byte)'-'))
                break;

            if (!TryReadNumber(bytes, ref index, out var onset))
                break;

            double? duration = null;
            if (index < bytes.Length && bytes[index] == 21)
            {
                index++;
                if (!TryReadNumber(bytes, ref index, out var parsedDuration))
                    break;
                duration = parsedDuration;
            }

            if (index >= bytes.Length || bytes[index] != 20)
                break;

            index++;
            var anyText = false;
            while (index < bytes.Length && bytes[index] != 0)
            {
                var start = index;
                while (index < bytes.Length && bytes[index] != 20 && bytes[index] != 0)
                    index++;

                var text = Encoding.UTF8.GetString(bytes[start..index]);
                result.Add(new Tal(onset, duration, text));
                anyText = true;
                if (index < bytes.Length && bytes[index] == 20)
                    index++;
            }

            if (!anyText)
                result.Add(new Tal(onset, duration, ""));

            if (index < bytes.Length && bytes[index] == 0)
                index++;
        }

        return result;
    }

    private static bool TryReadNumber(ReadOnlySpan<byte> bytes, ref int index, out double value)
    {
        var start = index;
        if (index < bytes.Length && bytes[index] is (byte)'+' or (byte)'-')
            index++;

        var sawDigit = false;
        while (index < bytes.Length)
        {
            var current = bytes[index];
            if (current is (>= (byte)'0' and <= (byte)'9') or (byte)'.')
            {
                if (current != (byte)'.')
                    sawDigit = true;
                index++;
                continue;
            }

            break;
        }

        if (!sawDigit)
        {
            value = 0;
            return false;
        }

        var text = Encoding.ASCII.GetString(bytes[start..index]);
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
