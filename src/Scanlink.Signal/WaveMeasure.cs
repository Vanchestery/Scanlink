namespace Scanlink.Signal;

/// <summary>
/// Размах фрагмента: максимум минус минимум конечных отсчётов.
/// NaN — дырка записи, в размах не входит.
/// </summary>
public static class WaveMeasure
{
    public static double? PeakToPeak(ReadOnlySpan<double> samples)
    {
        var min = double.PositiveInfinity;
        var max = double.NegativeInfinity;
        var any = false;
        foreach (var value in samples)
        {
            if (double.IsNaN(value))
                continue;
            any = true;
            if (value < min)
                min = value;
            if (value > max)
                max = value;
        }

        return any ? max - min : null;
    }
}
