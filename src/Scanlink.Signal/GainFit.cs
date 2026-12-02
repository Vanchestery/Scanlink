namespace Scanlink.Signal;

/// <summary>
/// Подбор мкВ/мм: обычная волна остаётся в своей строке и не доходит до соседней.
/// </summary>
public static class GainFit
{
    public static double Percentile(ReadOnlySpan<double> samples, double fraction, int stride)
    {
        if (stride < 1)
            stride = 1;

        var values = new List<float>();
        for (var i = 0; i < samples.Length; i += stride)
        {
            var sample = samples[i];
            if (double.IsNaN(sample) || double.IsInfinity(sample))
                continue;
            values.Add((float)Math.Abs(sample));
        }

        if (values.Count == 0)
            return 0;

        values.Sort();
        var index = (int)Math.Round((values.Count - 1) * Math.Clamp(fraction, 0, 1), MidpointRounding.AwayFromZero);
        return values[Math.Clamp(index, 0, values.Count - 1)];
    }

    public static double Pick(double reachUv, double halfRowMm, IReadOnlyList<double> steps)
    {
        if (steps.Count == 0)
            return 7;
        if (reachUv <= 0 || halfRowMm <= 0)
            return steps[0];

        var needed = reachUv / (halfRowMm * 0.5);
        foreach (var step in steps)
        {
            if (step + 1e-9 >= needed)
                return step;
        }

        return steps[^1];
    }
}
