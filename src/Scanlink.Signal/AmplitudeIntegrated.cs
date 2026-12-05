namespace Scanlink.Signal;

/// <summary>
/// Амплитудно-интегрированная ЭЭГ: полоса 2–15 Гц и полулогарифм до 250 мкВ.
/// На каждом коротком отрезке считается размах от пика до пика.
/// Верх рисунка — наибольший такой размах, низ — наименьший.
/// </summary>
public static class AmplitudeIntegrated
{
    public const double HighPassHz = 2;
    public const double LowPassHz = 15;
    public const double KneeMicrovolts = 10;
    public const double CeilingMicrovolts = 250;

    /// <summary>
    /// Секунда, внутри которой ищутся волны. Верх — самый большой размах, низ — самый маленький.
    /// Один размах на окно даёт линию и снова похож на сырую ЭЭГ.
    /// </summary>
    public const double WindowSeconds = 1;

    /// <summary>Шаг окон. Совпадает с окном: соседние секунды не делят одну волну дважды.</summary>
    public const double StepSeconds = 1;

    public static readonly double[] MarkMicrovolts = [1, 2, 5, 10, 25, 50, 100, 250];

    public static BandScale Full { get; } = new(0, CeilingMicrovolts);

    /// <summary>
    /// Шкала по фактическому размаху: низ — ближайшая отметка под тихими секундами,
    /// верх — над громкими. Пустых микровольт снизу и сверху не остаётся.
    /// </summary>
    public static BandScale Fit(ReadOnlySpan<BandSample> bins)
    {
        var lowers = new List<double>();
        var uppers = new List<double>();
        foreach (var bin in bins)
        {
            if (!bin.HasValue)
                continue;
            lowers.Add(bin.Lower);
            uppers.Add(bin.Upper);
        }

        if (lowers.Count == 0)
            return Full;

        var quiet = Percentile(lowers, 0.01);
        var loud = Percentile(uppers, 0.995);
        var floor = 0d;
        foreach (var mark in MarkMicrovolts)
        {
            if (mark <= quiet * 0.9)
                floor = mark;
        }

        var ceiling = CeilingMicrovolts;
        foreach (var mark in MarkMicrovolts)
        {
            if (mark >= loud * 1.1)
            {
                ceiling = mark;
                break;
            }
        }

        if (ceiling <= floor)
        {
            ceiling = CeilingMicrovolts;
            foreach (var mark in MarkMicrovolts)
            {
                if (mark > floor)
                {
                    ceiling = mark;
                    break;
                }
            }
        }

        return new BandScale(floor, ceiling);
    }

    private static double Percentile(List<double> values, double share)
    {
        values.Sort();
        var index = (int)Math.Round(share * (values.Count - 1));
        return values[Math.Clamp(index, 0, values.Count - 1)];
    }

    /// <summary>0 внизу, 1 вверху. Ниже 10 мкВ линейно, выше логарифм, как на мониторах.</summary>
    public static double Place(double microvolts, BandScale scale)
    {
        var floor = scale.Floor;
        var ceiling = scale.Ceiling;
        if (double.IsNaN(microvolts) || microvolts <= floor)
            return 0;
        if (microvolts >= ceiling)
            return 1;

        var logLow = Math.Max(KneeMicrovolts, floor);
        var decades = ceiling > logLow ? Math.Log10(ceiling / logLow) : 0;
        var linear = floor < KneeMicrovolts ? (Math.Min(KneeMicrovolts, ceiling) - floor) / KneeMicrovolts : 0;
        var total = linear + decades;
        if (total <= 0)
            return 0;
        if (microvolts < logLow)
            return (microvolts - floor) / KneeMicrovolts / total;

        return (linear + Math.Log10(microvolts / logLow)) / total;
    }

    public static bool BandFits(double sampleRateHz) =>
        sampleRateHz > 0
        && HighPassHz < sampleRateHz * 0.45
        && LowPassHz < sampleRateHz * 0.45;

    public static double Place(double microvolts) => Place(microvolts, Full);

    public static int BinCount(double spanSeconds)
    {
        if (spanSeconds <= 0)
            return 0;
        if (spanSeconds <= StepSeconds)
            return 1;
        return (int)Math.Ceiling(spanSeconds / StepSeconds - 1e-9);
    }

    public static BandSample[] Measure(double[] samples, double sampleRateHz, double spanSeconds)
    {
        if (samples.Length == 0 || !BandFits(sampleRateHz))
            return [];

        DisplayFilterEngine.Apply(samples, sampleRateHz, new DisplayFilter(HighPassHz, LowPassHz, null));
        var span = spanSeconds > 0 ? spanSeconds : samples.Length / sampleRateHz;
        var bins = new BandSample[BinCount(span)];
        Array.Fill(bins, BandSample.Empty);
        WriteBins(samples, sampleRateHz, 0, bins, 0, double.PositiveInfinity);
        return bins;
    }

    /// <summary>
    /// Длинную запись читают кусками. <paramref name="read"/> возвращает отсчёты с заданного времени.
    /// Края куска перекрываются, чтобы срез 2 Гц не резал размах посередине.
    /// </summary>
    public static BandSample[] MeasureChunks(
        double spanSeconds,
        double sampleRateHz,
        Func<double, double, double[]> read,
        double chunkSeconds = 600)
    {
        var bins = new BandSample[BinCount(spanSeconds)];
        Array.Fill(bins, BandSample.Empty);
        if (!BandFits(sampleRateHz) || bins.Length == 0 || chunkSeconds <= 0)
            return bins;

        const double pad = 8;
        for (var origin = 0.0; origin < spanSeconds; origin += chunkSeconds)
        {
            var keepEnd = Math.Min(spanSeconds, origin + chunkSeconds);
            var readStart = Math.Max(0, origin - pad);
            var readEnd = Math.Min(spanSeconds, keepEnd + pad);
            var samples = read(readStart, Math.Max(0, readEnd - readStart));
            if (samples.Length < 8)
                continue;

            DisplayFilterEngine.Apply(samples, sampleRateHz, new DisplayFilter(HighPassHz, LowPassHz, null));
            WriteBins(samples, sampleRateHz, readStart, bins, origin, keepEnd);
        }

        return bins;
    }

    public static void WriteBins(
        ReadOnlySpan<double> samples,
        double sampleRateHz,
        double firstSampleSeconds,
        BandSample[] bins,
        double keepStart,
        double keepEnd)
    {
        if (sampleRateHz <= 0 || bins.Length == 0)
            return;

        var window = Math.Max(1, (int)Math.Round(sampleRateHz * WindowSeconds));
        var half = Math.Max(1, window / 2);
        for (var bin = 0; bin < bins.Length; bin++)
        {
            var start = bin * StepSeconds;
            if (start < keepStart || start >= keepEnd)
                continue;

            var index = (int)Math.Round((start - firstSampleSeconds) * sampleRateHz);
            var end = index + window;
            if (index < 0)
                index = 0;
            if (end > samples.Length)
                end = samples.Length;
            if (end - index < half)
                continue;

            bins[bin] = Swing(samples, index, end, sampleRateHz);
        }
    }

    /// <summary>
    /// Одна общая полоса: на каждой секунде низ — середина нижних границ каналов,
    /// верх — середина верхних. Крайний канал не растягивает шкалу.
    /// </summary>
    public static BandSample[] Common(IReadOnlyList<BandSample[]> channels)
    {
        var length = 0;
        foreach (var channel in channels)
            length = Math.Max(length, channel.Length);

        var result = new BandSample[length];
        Array.Fill(result, BandSample.Empty);
        var lowers = new List<double>();
        var uppers = new List<double>();
        for (var i = 0; i < length; i++)
        {
            lowers.Clear();
            uppers.Clear();
            foreach (var channel in channels)
            {
                if (i >= channel.Length || !channel[i].HasValue)
                    continue;
                lowers.Add(channel[i].Lower);
                uppers.Add(channel[i].Upper);
            }

            if (lowers.Count == 0)
                continue;

            result[i] = new BandSample(Middle(lowers), Middle(uppers));
        }

        return result;
    }

    private static double Middle(List<double> values)
    {
        values.Sort();
        var mid = values.Count / 2;
        return values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2;
    }

    public static void Columns(ReadOnlySpan<BandSample> bins, Span<double> lower, Span<double> upper)
    {
        var columns = Math.Min(lower.Length, upper.Length);
        for (var column = 0; column < columns; column++)
        {
            if (bins.Length == 0)
            {
                lower[column] = double.NaN;
                upper[column] = double.NaN;
                continue;
            }

            var start = (int)((long)column * bins.Length / columns);
            var end = (int)((long)(column + 1) * bins.Length / columns);
            if (end <= start)
                end = Math.Min(bins.Length, start + 1);

            double low = double.PositiveInfinity;
            double high = double.NegativeInfinity;
            var any = false;
            for (var i = start; i < end && i < bins.Length; i++)
            {
                if (!bins[i].HasValue)
                    continue;
                any = true;
                if (bins[i].Lower < low)
                    low = bins[i].Lower;
                if (bins[i].Upper > high)
                    high = bins[i].Upper;
            }

            if (!any)
            {
                lower[column] = double.NaN;
                upper[column] = double.NaN;
            }
            else
            {
                lower[column] = low;
                upper[column] = high;
            }
        }
    }

    /// <summary>
    /// За каждую секунду низ — самый тихий размах полусекундного окна, верх — самый громкий.
    /// Мелкая отдельная волна больше не тянет низ к нулю.
    /// </summary>
    private static BandSample Swing(ReadOnlySpan<double> samples, int start, int end, double sampleRateHz)
    {
        var inner = Math.Max(1, (int)Math.Round(sampleRateHz * 0.5));
        var hop = Math.Max(1, inner / 2);
        var low = double.PositiveInfinity;
        var high = double.NegativeInfinity;
        var count = 0;
        for (var from = start; from < end; from += hop)
        {
            var to = Math.Min(end, from + inner);
            if (to - from < inner / 2)
                break;

            var lo = double.PositiveInfinity;
            var hi = double.NegativeInfinity;
            var any = false;
            for (var i = from; i < to; i++)
            {
                var sample = samples[i];
                if (double.IsNaN(sample))
                    continue;
                any = true;
                if (sample < lo)
                    lo = sample;
                if (sample > hi)
                    hi = sample;
            }

            if (!any)
                continue;

            var swing = hi - lo;
            if (swing < low)
                low = swing;
            if (swing > high)
                high = swing;
            count++;
        }

        return count == 0 ? BandSample.Empty : new BandSample(low, high);
    }
}

/// <summary>Края шкалы аЭЭГ в микровольтах.</summary>
public readonly record struct BandScale(double Floor, double Ceiling);

/// <summary>Нижняя и верхняя граница одной секунды. Пустое значение — секунда без волны.</summary>
public readonly record struct BandSample(double Lower, double Upper)
{
    public static BandSample Empty { get; } = new(double.NaN, double.NaN);

    public bool HasValue => !double.IsNaN(Lower) && !double.IsNaN(Upper);
}
