namespace Scanlink.Signal;

/// <summary>
/// Куски ленты одной длины. Момент на границе принадлежит только следующему куску:
/// ни столбец, ни отсчёт не попадают в два куска и не выпадают между ними.
/// </summary>
public static class TapeTiles
{
    public const double Seconds = 10;

    public static int Count(double spanSeconds)
    {
        if (spanSeconds <= 0 || double.IsNaN(spanSeconds) || double.IsInfinity(spanSeconds))
            return 0;
        return (int)Math.Ceiling(spanSeconds / Seconds - 1e-9);
    }

    public static (double Origin, double Span) Bounds(int index, double spanSeconds)
    {
        var origin = index * Seconds;
        var span = Math.Max(0, Math.Min(Seconds, spanSeconds - origin));
        return (origin, span);
    }

    public static int IndexAt(double timeSeconds, int count)
    {
        if (count <= 0)
            return 0;
        var index = (int)Math.Floor(timeSeconds / Seconds);
        return Math.Clamp(index, 0, count - 1);
    }

    public static int AtSample(double timeSeconds, double sampleRateHz) =>
        (int)Math.Round(timeSeconds * sampleRateHz, MidpointRounding.AwayFromZero);

    public static int ColumnAt(double timeSeconds, double pixelsPerSecond) =>
        (int)Math.Round(timeSeconds * pixelsPerSecond, MidpointRounding.AwayFromZero);

    public static int Columns(double origin, double span, double pixelsPerSecond)
    {
        var count = ColumnAt(origin + span, pixelsPerSecond) - ColumnAt(origin, pixelsPerSecond);
        return Math.Max(1, count);
    }

    /// <summary>
    /// Кусок отсчётов внутри уже прочитанного окна с запасом фильтра.
    /// <paramref name="readStart"/> — начало прочитанного, <paramref name="origin"/> — начало куска.
    /// </summary>
    public static (int From, int Count) Slice(double readStart, double origin, double span, double sampleRateHz, int sampleLength)
    {
        if (sampleRateHz <= 0 || sampleLength <= 0 || span <= 0)
            return (0, 0);

        var from = AtSample(origin, sampleRateHz) - AtSample(readStart, sampleRateHz);
        var count = AtSample(origin + span, sampleRateHz) - AtSample(origin, sampleRateHz);
        if (from < 0)
        {
            count += from;
            from = 0;
        }

        if (from >= sampleLength || count <= 0)
            return (Math.Clamp(from, 0, sampleLength), 0);
        if (from + count > sampleLength)
            count = sampleLength - from;
        return (from, count);
    }

    /// <summary>
    /// Сначала пустой кусок у места просмотра и дальше к концу.
    /// Когда до конца пустот нет, ближайшая дырка позади.
    /// </summary>
    public static int NextMissing(ReadOnlySpan<bool> ready, int viewIndex)
    {
        if (ready.Length == 0)
            return -1;

        viewIndex = Math.Clamp(viewIndex, 0, ready.Length - 1);
        for (var i = viewIndex; i < ready.Length; i++)
        {
            if (!ready[i])
                return i;
        }

        for (var i = viewIndex - 1; i >= 0; i--)
        {
            if (!ready[i])
                return i;
        }

        return -1;
    }
}
