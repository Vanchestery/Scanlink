namespace Scanlink.Signal;

/// <summary>
/// Одна волна под курсором: частота по периоду между соседними пиками,
/// амплитуда от пика до соседней впадины.
/// </summary>
public readonly record struct WaveAt(double FrequencyHz, double AmplitudeUv, double StartSeconds, double EndSeconds)
{
    public static WaveAt? Measure(ReadOnlySpan<double> samples, double sampleRateHz, double atSeconds)
    {
        if (sampleRateHz < 1 || samples.Length < 8 || double.IsNaN(atSeconds))
            return null;

        var radius = Math.Max(2, (int)Math.Round(sampleRateHz * 0.012));
        var extrema = new List<Extremum>(64);
        for (var i = radius; i < samples.Length - radius; i++)
        {
            var value = samples[i];
            if (double.IsNaN(value))
                continue;

            var peak = true;
            var trough = true;
            for (var k = 1; k <= radius; k++)
            {
                var left = samples[i - k];
                var right = samples[i + k];
                if (double.IsNaN(left) || double.IsNaN(right))
                {
                    peak = false;
                    trough = false;
                    break;
                }

                if (value < left || value < right)
                    peak = false;
                if (value > left || value > right)
                    trough = false;
            }

            if (peak == trough)
                continue;

            if (extrema.Count > 0 && extrema[^1].Peak == peak && i - extrema[^1].Index <= radius * 2)
            {
                if ((peak && value >= extrema[^1].Value) || (!peak && value <= extrema[^1].Value))
                    extrema[^1] = new Extremum(i, value, peak);
                continue;
            }

            extrema.Add(new Extremum(i, value, peak));
        }

        if (extrema.Count < 2)
            return null;

        var cursor = (int)Math.Round(atSeconds * sampleRateHz, MidpointRounding.AwayFromZero);
        var best = 0;
        var bestDist = int.MaxValue;
        for (var i = 0; i < extrema.Count; i++)
        {
            var dist = Math.Abs(extrema[i].Index - cursor);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = i;
            }
        }

        if (bestDist > sampleRateHz * 0.25)
            return null;

        var here = extrema[best];
        var prevSame = -1;
        var nextSame = -1;
        var prevOpp = -1;
        var nextOpp = -1;
        for (var i = best - 1; i >= 0; i--)
        {
            if (extrema[i].Peak == here.Peak)
            {
                prevSame = i;
                break;
            }

            if (prevOpp < 0)
                prevOpp = i;
        }

        for (var i = best + 1; i < extrema.Count; i++)
        {
            if (extrema[i].Peak == here.Peak)
            {
                nextSame = i;
                break;
            }

            if (nextOpp < 0)
                nextOpp = i;
        }

        double? period = null;
        if (prevSame >= 0)
            period = (here.Index - extrema[prevSame].Index) / sampleRateHz;
        if (nextSame >= 0)
        {
            var forward = (extrema[nextSame].Index - here.Index) / sampleRateHz;
            period = period is null ? forward : (period.Value + forward) / 2;
        }

        if (period is null && prevOpp >= 0)
            period = 2 * (here.Index - extrema[prevOpp].Index) / sampleRateHz;
        if (period is null && nextOpp >= 0)
            period = 2 * (extrema[nextOpp].Index - here.Index) / sampleRateHz;
        if (period is null || period < 1 / 70d || period > 2)
            return null;

        double? amplitude = null;
        if (prevOpp >= 0)
            amplitude = Math.Abs(here.Value - extrema[prevOpp].Value);
        if (nextOpp >= 0)
        {
            var other = Math.Abs(here.Value - extrema[nextOpp].Value);
            amplitude = amplitude is null ? other : Math.Max(amplitude.Value, other);
        }

        if (amplitude is null)
            return null;

        var from = prevOpp >= 0 ? extrema[prevOpp].Index : here.Index - period.Value * sampleRateHz / 2;
        var to = nextOpp >= 0 ? extrema[nextOpp].Index : here.Index + period.Value * sampleRateHz / 2;
        return new WaveAt(1 / period.Value, amplitude.Value, Math.Max(0, from) / sampleRateHz, Math.Max(from, to) / sampleRateHz);
    }

    /// <summary>
    /// Отрезок оси между ближайшими слева и справа пересечениями нуля.
    /// </summary>
    public static AxisSpan? Crossings(ReadOnlySpan<double> samples, double sampleRateHz, double atSeconds)
    {
        if (sampleRateHz < 1 || samples.Length < 4 || double.IsNaN(atSeconds))
            return null;

        var cursor = atSeconds * sampleRateHz;
        if (cursor < 0 || cursor > samples.Length - 1)
            return null;

        var left = CrossingBefore(samples, cursor);
        var right = CrossingAfter(samples, cursor);
        if (left is null || right is null || right.Value <= left.Value)
            return null;

        return new AxisSpan(left.Value / sampleRateHz, right.Value / sampleRateHz);
    }

    private static double? CrossingBefore(ReadOnlySpan<double> samples, double cursor)
    {
        var start = Math.Min(samples.Length - 1, (int)Math.Floor(cursor));
        for (var index = start; index > 0; index--)
        {
            if (!Crossed(samples[index - 1], samples[index]))
                continue;
            var at = index - 1 + ZeroFraction(samples[index - 1], samples[index]);
            if (at < cursor - 1e-6)
                return at;
        }

        return null;
    }

    private static double? CrossingAfter(ReadOnlySpan<double> samples, double cursor)
    {
        var start = Math.Max(0, (int)Math.Floor(cursor));
        for (var index = start; index < samples.Length - 1; index++)
        {
            if (!Crossed(samples[index], samples[index + 1]))
                continue;
            var at = index + ZeroFraction(samples[index], samples[index + 1]);
            if (at > cursor + 1e-6)
                return at;
        }

        return null;
    }

    private static bool Crossed(double earlier, double later)
    {
        if (double.IsNaN(earlier) || double.IsNaN(later))
            return false;
        if (earlier == 0 && later == 0)
            return false;
        if (earlier == 0 || later == 0)
            return true;
        return earlier < 0 != later < 0;
    }

    private static double ZeroFraction(double earlier, double later)
    {
        var span = later - earlier;
        if (Math.Abs(span) < 1e-12)
            return 0;
        return Math.Clamp((0 - earlier) / span, 0, 1);
    }

    private record struct Extremum(int Index, double Value, bool Peak);
}

public readonly record struct AxisSpan(double LeftSeconds, double RightSeconds);
