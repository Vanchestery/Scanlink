namespace Scanlink.Signal.Tests;

public class WaveAtTests
{
    [Fact]
    public void Ten_hertz_sine_reports_its_period_and_height()
    {
        const double rate = 200;
        var samples = new double[400];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = 20 * Math.Sin(2 * Math.PI * 10 * i / rate);

        var wave = WaveAt.Measure(samples, rate, 0.025);

        Assert.NotNull(wave);
        Assert.InRange(wave.Value.FrequencyHz, 9.5, 10.5);
        Assert.InRange(wave.Value.AmplitudeUv, 38, 42);
    }

    [Fact]
    public void A_flat_line_has_no_wave()
    {
        var samples = new double[200];
        Assert.Null(WaveAt.Measure(samples, 200, 0.5));
    }

    [Fact]
    public void Crossings_join_the_nearest_zeros_around_a_peak()
    {
        const double rate = 200;
        var samples = new double[400];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = 20 * Math.Sin(2 * Math.PI * 10 * i / rate);

        var span = WaveAt.Crossings(samples, rate, 0.025);

        Assert.NotNull(span);
        Assert.InRange(span.Value.LeftSeconds, 0, 0.002);
        Assert.InRange(span.Value.RightSeconds, 0.048, 0.052);
    }

    [Fact]
    public void A_flat_line_has_no_axis_span()
    {
        var samples = new double[200];
        Assert.Null(WaveAt.Crossings(samples, 200, 0.5));
    }
}
