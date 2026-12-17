using System.Buffers;

namespace Scanlink.Signal;

/// <summary>Фильтры экрана. Пустая частота значит «выключен».</summary>
public readonly record struct DisplayFilter(double? HighPassHz, double? LowPassHz, double? NotchHz)
{
    public static DisplayFilter Clinical { get; } = new(0.7, 60, 50);
}

/// <summary>
/// Фильтры показа ЭЭГ. Баттерворт второго порядка, проход вперёд и назад,
/// чтобы кривая не уезжала по времени. Режектор — узкая вырезка выбранной частоты.
/// </summary>
public static class DisplayFilterEngine
{
    /// <summary>
    /// Сколько секунд до и после видимого окна стоит прочитать, чтобы переходный процесс
    /// фильтра не попал на экран. Для ФВЧ 0,7 Гц это около четырёх секунд.
    /// </summary>
    public static double RecommendedPadSeconds(DisplayFilter filter)
    {
        var pad = 0.5;
        if (filter.HighPassHz is double highPass && highPass > 0)
            pad = Math.Max(pad, Math.Min(8, 3 / highPass));
        return pad;
    }

    public static void Apply(double[] samples, double sampleRateHz, DisplayFilter filter)
    {
        if (samples.Length == 0 || sampleRateHz <= 0)
            return;

        var finite = true;
        for (var i = 0; i < samples.Length; i++)
        {
            if (double.IsNaN(samples[i]))
            {
                finite = false;
                break;
            }
        }

        if (finite)
        {
            if (samples.Length >= 8)
                FilterSegment(samples, sampleRateHz, filter);
            return;
        }

        var index = 0;
        while (index < samples.Length)
        {
            while (index < samples.Length && double.IsNaN(samples[index]))
                index++;

            var start = index;
            while (index < samples.Length && !double.IsNaN(samples[index]))
                index++;

            var length = index - start;
            if (length < 8)
                continue;

            var segment = new double[length];
            Array.Copy(samples, start, segment, 0, length);
            FilterSegment(segment, sampleRateHz, filter);
            Array.Copy(segment, 0, samples, start, length);
        }
    }

    /// <summary>
    /// Коэффициенты тех же звеньев, что применяет <see cref="Apply"/>, по порядку:
    /// ФВЧ, ФНЧ, режектор. Пустой массив — фильтр выключен.
    /// </summary>
    public static double[][] Coefficients(double sampleRateHz, DisplayFilter filter)
    {
        if (sampleRateHz <= 0)
            return [];

        var steps = new List<double[]>(3);
        var nyquist = sampleRateHz * 0.45;
        if (filter.HighPassHz is double highPass && highPass > 0 && highPass < nyquist)
            steps.Add(Biquad.HighPass(highPass, sampleRateHz).Terms());
        if (filter.LowPassHz is double lowPass && lowPass > 0 && lowPass < nyquist)
            steps.Add(Biquad.LowPass(lowPass, sampleRateHz).Terms());
        if (filter.NotchHz is double notch && notch > 0 && notch < nyquist)
            steps.Add(Biquad.Notch(notch, sampleRateHz, quality: 30).Terms());
        return steps.ToArray();
    }

    private static void FilterSegment(double[] samples, double sampleRateHz, DisplayFilter filter)
    {
        var nyquist = sampleRateHz * 0.45;
        if (filter.HighPassHz is double highPass && highPass > 0 && highPass < nyquist)
            ZeroPhase(samples, () => Biquad.HighPass(highPass, sampleRateHz));
        if (filter.LowPassHz is double lowPass && lowPass > 0 && lowPass < nyquist)
            ZeroPhase(samples, () => Biquad.LowPass(lowPass, sampleRateHz));
        if (filter.NotchHz is double notch && notch > 0 && notch < nyquist)
            ZeroPhase(samples, () => Biquad.Notch(notch, sampleRateHz, quality: 30));
    }

    private static void ZeroPhase(double[] samples, Func<Biquad> create)
    {
        var pad = Math.Min(samples.Length - 1, Math.Max(64, samples.Length / 10));
        if (pad < 1)
            return;

        var length = samples.Length + pad * 2;
        var extended = ArrayPool<double>.Shared.Rent(length);
        try
        {
            for (var i = 0; i < pad; i++)
                extended[pad - 1 - i] = 2 * samples[0] - samples[i + 1];
            Array.Copy(samples, 0, extended, pad, samples.Length);
            for (var i = 0; i < pad; i++)
                extended[pad + samples.Length + i] = 2 * samples[^1] - samples[^(i + 2)];

            Filter(extended, length, create());
            Array.Reverse(extended, 0, length);
            Filter(extended, length, create());
            Array.Reverse(extended, 0, length);
            Array.Copy(extended, pad, samples, 0, samples.Length);
        }
        finally
        {
            ArrayPool<double>.Shared.Return(extended);
        }
    }

    private static void Filter(double[] samples, int count, Biquad biquad)
    {
        for (var i = 0; i < count; i++)
            samples[i] = biquad.Process(samples[i]);
    }
}
