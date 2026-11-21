namespace Scanlink.Signal;

/// <summary>
/// Столбцы экрана: на каждый пиксель минимум и максимум отсчётов, которые в него попали.
/// Так лента не алиасится, когда отсчётов больше, чем пикселей.
/// NaN в обоих концах столбца значит дырку, линию в этом месте разрывают.
/// </summary>
public readonly record struct TraceColumns(float[] Lower, float[] Upper)
{
    public int Count => Lower.Length;
}

public static class TraceRaster
{
    public static TraceColumns Decimate(ReadOnlySpan<double> samples, int columns)
    {
        if (columns <= 0)
            throw new ArgumentOutOfRangeException(nameof(columns));

        var lower = new float[columns];
        var upper = new float[columns];
        if (samples.Length == 0)
        {
            Array.Fill(lower, float.NaN);
            Array.Fill(upper, float.NaN);
            return new TraceColumns(lower, upper);
        }

        for (var column = 0; column < columns; column++)
        {
            var from = (int)((long)column * samples.Length / columns);
            var to = (int)((long)(column + 1) * samples.Length / columns);
            if (to <= from)
                to = Math.Min(samples.Length, from + 1);

            var min = double.PositiveInfinity;
            var max = double.NegativeInfinity;
            var any = false;
            for (var i = from; i < to; i++)
            {
                var value = samples[i];
                if (double.IsNaN(value))
                    continue;
                any = true;
                if (value < min)
                    min = value;
                if (value > max)
                    max = value;
            }

            if (!any)
            {
                lower[column] = float.NaN;
                upper[column] = float.NaN;
            }
            else
            {
                lower[column] = (float)min;
                upper[column] = (float)max;
            }
        }

        return new TraceColumns(lower, upper);
    }
}
