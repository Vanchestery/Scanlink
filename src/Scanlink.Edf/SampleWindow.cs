using System.Text;

namespace Scanlink.Edf;

/// <summary>
/// Отсчёты одного окна записи. Нулевой отсчёт относится к <see cref="Origin"/>.
/// </summary>
public sealed class SampleWindow
{
    public const double MaxSeconds = 180;
    public const int MaxSamples = 8_000_000;

    private readonly Dictionary<int, Channel> _channels;

    private SampleWindow(double origin, double span, Dictionary<int, Channel> channels)
    {
        Origin = origin;
        Span = span;
        _channels = channels;
    }

    public double Origin { get; }

    public double Span { get; }

    public bool Contains(int signal) => _channels.ContainsKey(signal);

    public static SampleWindow Of(double origin, double span, IReadOnlyList<SampleSeries> series)
    {
        var channels = new Dictionary<int, Channel>(series.Count);
        foreach (var item in series)
        {
            var count = Math.Min(item.Samples.Length, MaxSamples);
            var values = new float[count];
            for (var i = 0; i < count; i++)
                values[i] = (float)item.Samples[i];
            channels[item.Index] = new Channel(item.Rate, values);
        }

        return new SampleWindow(origin, span, channels);
    }

    public bool Covers(double start, double seconds)
    {
        if (seconds <= 0)
            return true;
        return start >= Origin - 1e-3 && start + seconds <= Origin + Span + 1e-3;
    }

    public double[] Read(int signal, double start, double seconds)
    {
        if (!_channels.TryGetValue(signal, out var channel) || channel.Rate <= 0 || seconds <= 0)
            return [];

        var zero = Index(Origin, channel.Rate);
        var from = Index(start, channel.Rate) - zero;
        var to = Index(start + seconds, channel.Rate) - zero;
        if (to < from)
            to = from;
        var count = (int)Math.Min(int.MaxValue, to - from);
        var output = new double[count];
        Array.Fill(output, double.NaN);
        for (var i = 0; i < count; i++)
        {
            var at = from + i;
            if ((ulong)at < (ulong)channel.Samples.Length)
                output[i] = channel.Samples[at];
        }

        return output;
    }

    public static byte[] Encode(double origin, double span, IReadOnlyList<SampleSeries> series)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true);
        writer.Write(Encoding.ASCII.GetBytes("SLW1"));
        writer.Write(origin);
        writer.Write(span);
        writer.Write(series.Count);
        foreach (var item in series)
        {
            var count = Math.Min(item.Samples.Length, MaxSamples);
            writer.Write(item.Index);
            writer.Write(item.Rate);
            writer.Write(count);
            for (var i = 0; i < count; i++)
                writer.Write((float)item.Samples[i]);
        }

        writer.Flush();
        return buffer.ToArray();
    }

    public static SampleWindow Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 4 + 8 + 8 + 4 || bytes[0] != (byte)'S' || bytes[1] != (byte)'L' || bytes[2] != (byte)'W' || bytes[3] != (byte)'1')
            throw new InvalidDataException("Окно записи не похоже на ответ сервера.");

        var offset = 4;
        var origin = ReadDouble(bytes, ref offset);
        var span = ReadDouble(bytes, ref offset);
        var count = ReadInt(bytes, ref offset);
        if (count < 0 || count > 1024)
            throw new InvalidDataException("В окне слишком много каналов.");

        var channels = new Dictionary<int, Channel>(count);
        for (var i = 0; i < count; i++)
        {
            var index = ReadInt(bytes, ref offset);
            var rate = ReadDouble(bytes, ref offset);
            var samples = ReadInt(bytes, ref offset);
            if (samples < 0 || samples > MaxSamples)
                throw new InvalidDataException("В окне слишком много отсчётов.");
            var values = new float[samples];
            for (var n = 0; n < samples; n++)
                values[n] = ReadSingle(bytes, ref offset);
            channels[index] = new Channel(rate, values);
        }

        return new SampleWindow(origin, span, channels);
    }

    private static long Index(double time, double rate) =>
        (long)Math.Round(time * rate, MidpointRounding.AwayFromZero);

    private static double ReadDouble(ReadOnlySpan<byte> bytes, ref int offset)
    {
        if ((uint)offset > (uint)(bytes.Length - 8))
            throw new InvalidDataException("Окно записи оборвалось.");
        var value = BitConverter.ToDouble(bytes.Slice(offset, 8));
        offset += 8;
        return value;
    }

    private static float ReadSingle(ReadOnlySpan<byte> bytes, ref int offset)
    {
        if ((uint)offset > (uint)(bytes.Length - 4))
            throw new InvalidDataException("Окно записи оборвалось.");
        var value = BitConverter.ToSingle(bytes.Slice(offset, 4));
        offset += 4;
        return value;
    }

    private static int ReadInt(ReadOnlySpan<byte> bytes, ref int offset)
    {
        if ((uint)offset > (uint)(bytes.Length - 4))
            throw new InvalidDataException("Окно записи оборвалось.");
        var value = BitConverter.ToInt32(bytes.Slice(offset, 4));
        offset += 4;
        return value;
    }

    private readonly record struct Channel(double Rate, float[] Samples);
}

public readonly record struct SampleSeries(int Index, double Rate, double[] Samples);
