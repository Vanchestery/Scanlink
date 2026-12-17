using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Scanlink.Edf;

namespace Scanlink.Host;

/// <summary>
/// Заголовок записи и отсчёты одного окна. Хвост файла по сети не уходит.
/// </summary>
readonly record struct TapeOpen(IResult? Result, Stream? Stream);

static class StudyTape
{
    private static readonly ConcurrentDictionary<string, double[]> OnsetCache = new();

    public static double[] Onsets(string key, Stream stream)
    {
        if (OnsetCache.TryGetValue(key, out var cached))
            return cached;

        using var recording = EdfReader.Open(stream);
        if (recording.Kind is not EdfFileKind.EdfPlusD and not EdfFileKind.BdfPlusD)
            return [];

        var built = recording.CopyOnsets();
        OnsetCache[key] = built;
        return built;
    }

    public static IResult Preface(Stream stream)
    {
        var head = new byte[256];
        if (stream.Read(head) != head.Length)
            return Results.UnprocessableEntity();

        var headerBytes = AsciiInt(head.AsSpan(184, 8));
        if (headerBytes < 256 || headerBytes > 256 * 1025)
            return Results.UnprocessableEntity();

        var preface = new byte[headerBytes];
        head.AsSpan().CopyTo(preface);
        if (headerBytes > head.Length)
            stream.ReadExactly(preface, head.Length, headerBytes - head.Length);
        return Results.Bytes(preface, "application/octet-stream");
    }

    public static IResult Samples(string key, Stream stream, double start, double seconds)
    {
        using var recording = EdfReader.Open(stream);
        if (recording.Kind is EdfFileKind.EdfPlusD or EdfFileKind.BdfPlusD)
        {
            if (OnsetCache.TryGetValue(key, out var cached) && cached.Length == recording.DataRecordCount)
                recording.InstallOnsets(cached);
            else
                OnsetCache[key] = recording.CopyOnsets();
        }
        var span = recording.RecordedSpanSeconds;
        if (double.IsNaN(start) || start < 0)
            start = 0;
        if (span > 0 && start >= span)
            start = Math.Max(0, span - 0.05);
        if (double.IsNaN(seconds) || seconds <= 0)
            seconds = 0.05;
        seconds = Math.Min(seconds, SampleWindow.MaxSeconds);
        if (span > 0)
            seconds = Math.Min(seconds, Math.Max(0.05, span - start));

        var series = new List<SampleSeries>();
        foreach (var signal in recording.Signals)
        {
            if (signal.IsAnnotation || signal.SampleRateHz is not double rate || rate <= 0)
                continue;
            var window = recording.ReadPhysical(signal.Index, start, seconds);
            series.Add(new SampleSeries(signal.Index, window.SampleRateHz, window.Samples));
        }

        return Results.Bytes(SampleWindow.Encode(start, seconds, series), "application/octet-stream");
    }

    public static IResult Marks(Stream stream)
    {
        using var recording = EdfReader.Open(stream);
        var marks = recording.ReadAnnotations()
            .Where(item => item.Text.Length > 0)
            .Select(item => new
            {
                onset = item.OnsetSeconds,
                duration = item.DurationSeconds,
                text = item.Text,
            })
            .ToArray();
        return Results.Ok(marks);
    }

    private static int AsciiInt(ReadOnlySpan<byte> bytes)
    {
        var text = Encoding.ASCII.GetString(bytes).Trim();
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : -1;
    }
}
