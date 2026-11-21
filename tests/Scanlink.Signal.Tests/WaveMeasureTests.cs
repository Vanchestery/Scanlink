namespace Scanlink.Signal.Tests;

public class WaveMeasureTests
{
    [Fact]
    public void Peak_to_peak_ignores_gaps()
    {
        var span = WaveMeasure.PeakToPeak([1, double.NaN, -2, 4]);

        Assert.Equal(6, span);
    }

    [Fact]
    public void Peak_to_peak_of_a_negative_wave_is_its_height()
    {
        var span = WaveMeasure.PeakToPeak([-5, -1]);

        Assert.Equal(4, span);
    }

    [Fact]
    public void Peak_to_peak_is_empty_without_samples()
    {
        Assert.Null(WaveMeasure.PeakToPeak([double.NaN, double.NaN]));
        Assert.Null(WaveMeasure.PeakToPeak([]));
    }
}
