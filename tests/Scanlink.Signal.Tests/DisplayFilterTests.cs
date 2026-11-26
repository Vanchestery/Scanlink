namespace Scanlink.Signal.Tests;

public class DisplayFilterTests
{
    [Fact]
    public void Notch_removes_50_hz_and_keeps_10_hz()
    {
        var hum = Sine(50, 25, 500, 4);
        var alpha = Sine(10, 20, 500, 4);
        var humBefore = Rms(hum);
        var alphaBefore = Rms(alpha);

        DisplayFilterEngine.Apply(hum, 500, new DisplayFilter(null, null, 50));
        DisplayFilterEngine.Apply(alpha, 500, new DisplayFilter(null, null, 50));

        Assert.True(Rms(hum) < humBefore * 0.05);
        Assert.InRange(Rms(alpha) / alphaBefore, 0.9, 1.1);
    }

    [Fact]
    public void High_pass_removes_slow_wave_and_keeps_alpha()
    {
        var slow = Sine(0.3, 80, 500, 8);
        var alpha = Sine(10, 20, 500, 4);
        var slowBefore = Rms(slow);
        var alphaBefore = Rms(alpha);

        DisplayFilterEngine.Apply(slow, 500, new DisplayFilter(1, null, null));
        DisplayFilterEngine.Apply(alpha, 500, new DisplayFilter(0.7, null, null));

        Assert.True(Rms(slow) < slowBefore * 0.15);
        Assert.InRange(Rms(alpha) / alphaBefore, 0.9, 1.1);
    }

    [Fact]
    public void Low_pass_removes_fast_wave()
    {
        var fast = Sine(40, 20, 500, 4);
        var before = Rms(fast);

        DisplayFilterEngine.Apply(fast, 500, new DisplayFilter(null, 15, null));

        Assert.True(Rms(fast) < before * 0.1);
    }

    [Fact]
    public void Gap_stays_empty_and_does_not_explode()
    {
        var samples = Sine(10, 20, 500, 2);
        for (var i = 400; i < 600; i++)
            samples[i] = double.NaN;

        DisplayFilterEngine.Apply(samples, 500, DisplayFilter.Clinical);

        for (var i = 400; i < 600; i++)
            Assert.True(double.IsNaN(samples[i]));
        Assert.True(samples.Where(value => !double.IsNaN(value)).All(value => Math.Abs(value) < 200));
    }

    [Fact]
    public void Notch_removes_60_hz_and_keeps_10_hz()
    {
        var hum = Sine(60, 25, 500, 4);
        var alpha = Sine(10, 20, 500, 4);
        var humBefore = Rms(hum);
        var alphaBefore = Rms(alpha);

        DisplayFilterEngine.Apply(hum, 500, new DisplayFilter(null, null, 60));
        DisplayFilterEngine.Apply(alpha, 500, new DisplayFilter(null, null, 60));

        Assert.True(Rms(hum) < humBefore * 0.05);
        Assert.InRange(Rms(alpha) / alphaBefore, 0.9, 1.1);
    }

    [Fact]
    public void Notch_is_skipped_when_50_hz_is_near_nyquist()
    {
        var hum = Sine(40, 20, 100, 4);
        var before = Rms(hum);

        DisplayFilterEngine.Apply(hum, 100, new DisplayFilter(null, null, 50));

        Assert.InRange(Rms(hum) / before, 0.9, 1.1);
    }

    [Fact]
    public void Decimate_keeps_peaks_and_breaks_on_nan()
    {
        var columns = TraceRaster.Decimate([0d, 10d, -5d, 3d], 2);
        Assert.Equal(0, columns.Lower[0]);
        Assert.Equal(10, columns.Upper[0]);
        Assert.Equal(-5, columns.Lower[1]);
        Assert.Equal(3, columns.Upper[1]);

        var gap = TraceRaster.Decimate([double.NaN, double.NaN, 4d, -2d], 2);
        Assert.True(float.IsNaN(gap.Lower[0]));
        Assert.Equal(-2, gap.Lower[1]);
        Assert.Equal(4, gap.Upper[1]);
    }

    private static double[] Sine(double frequencyHz, double amplitude, double sampleRateHz, double seconds)
    {
        var count = (int)(sampleRateHz * seconds);
        var samples = new double[count];
        for (var i = 0; i < count; i++)
            samples[i] = amplitude * Math.Sin(2 * Math.PI * frequencyHz * i / sampleRateHz);
        return samples;
    }

    private static double Rms(double[] samples)
    {
        var from = samples.Length / 4;
        var to = samples.Length * 3 / 4;
        double sum = 0;
        var count = 0;
        for (var i = from; i < to; i++)
        {
            if (double.IsNaN(samples[i]))
                continue;
            sum += samples[i] * samples[i];
            count++;
        }

        return Math.Sqrt(sum / count);
    }
}
