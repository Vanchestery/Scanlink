namespace Scanlink.Signal.Tests;

public class GainFitTests
{
    private static readonly double[] Steps = [1, 2, 3, 5, 7, 10, 15, 20, 30, 50, 70, 100, 150, 200];

    [Fact]
    public void Percentile_takes_the_high_end_of_the_absolute_wave()
    {
        var samples = new double[100];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = i - 50;

        var reach = GainFit.Percentile(samples, 0.95, 1);
        Assert.InRange(reach, 45, 50);
    }

    [Fact]
    public void Quiet_wave_picks_a_finer_scale_than_a_tall_one()
    {
        var quiet = GainFit.Pick(20, 5, Steps);
        var tall = GainFit.Pick(200, 5, Steps);
        Assert.True(quiet < tall);
        Assert.Equal(10, quiet);
        Assert.Equal(100, tall);
    }

    [Fact]
    public void Tall_wave_stops_at_the_coarsest_step()
    {
        Assert.Equal(200, GainFit.Pick(50_000, 5, Steps));
    }
}
