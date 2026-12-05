namespace Scanlink.Signal.Tests;

public class AmplitudeIntegratedTests
{
    [Fact]
    public void Scale_is_linear_to_ten_and_logarithmic_to_the_ceiling()
    {
        var linear = 1 / (1 + Math.Log10(25));
        Assert.Equal(0, AmplitudeIntegrated.Place(0), 6);
        Assert.Equal(0, AmplitudeIntegrated.Place(-4), 6);
        Assert.Equal(linear, AmplitudeIntegrated.Place(10), 6);
        Assert.Equal(linear + (1 - linear) * 0.5, AmplitudeIntegrated.Place(50), 6);
        Assert.Equal(1, AmplitudeIntegrated.Place(250), 6);
        Assert.Equal(1, AmplitudeIntegrated.Place(400), 6);
        Assert.True(AmplitudeIntegrated.Place(5) < AmplitudeIntegrated.Place(10));
        Assert.True(AmplitudeIntegrated.Place(10) < AmplitudeIntegrated.Place(25));
        Assert.True(AmplitudeIntegrated.Place(25) < AmplitudeIntegrated.Place(50));
        Assert.True(AmplitudeIntegrated.Place(50) < AmplitudeIntegrated.Place(100));
        Assert.True(AmplitudeIntegrated.Place(100) < AmplitudeIntegrated.Place(250));
    }

    [Fact]
    public void Fitted_scale_drops_the_empty_microvolts()
    {
        var bins = Enumerable.Range(0, 400)
            .Select(i => new BandSample(15 + i % 7, 60 + i % 30))
            .ToArray();
        var scale = AmplitudeIntegrated.Fit(bins);
        Assert.Equal(10, scale.Floor);
        Assert.Equal(100, scale.Ceiling);
        Assert.Equal(0, AmplitudeIntegrated.Place(10, scale), 6);
        Assert.Equal(1, AmplitudeIntegrated.Place(100, scale), 6);
        Assert.Equal(0.5, AmplitudeIntegrated.Place(Math.Sqrt(1000), scale), 6);
    }

    [Fact]
    public void Quiet_record_keeps_the_linear_part()
    {
        BandSample[] bins = [new(3, 8), new(4, 9)];
        var scale = AmplitudeIntegrated.Fit(bins);
        Assert.Equal(2, scale.Floor);
        Assert.Equal(10, scale.Ceiling);
        Assert.Equal(0.5, AmplitudeIntegrated.Place(6, scale), 6);
    }

    [Fact]
    public void Empty_record_falls_back_to_the_full_scale()
    {
        Assert.Equal(AmplitudeIntegrated.Full, AmplitudeIntegrated.Fit([BandSample.Empty]));
    }

    [Theory]
    [InlineData(500, true)]
    [InlineData(100, true)]
    [InlineData(40, true)]
    [InlineData(30, false)]
    [InlineData(1, false)]
    public void Band_needs_room_above_fifteen_hertz(double sampleRateHz, bool fits)
    {
        Assert.Equal(fits, AmplitudeIntegrated.BandFits(sampleRateHz));
    }

    [Fact]
    public void Steady_sine_keeps_its_peak_to_peak_after_the_band()
    {
        var samples = Sine(10, 25, 200, 4, offset: 1000);
        var bins = AmplitudeIntegrated.Measure(samples, 200, 4);
        var middle = bins[bins.Length / 2];
        Assert.InRange(middle.Lower, 38, 48);
        Assert.InRange(middle.Upper, 38, 48);
    }

    [Fact]
    public void Quiet_half_and_loud_half_open_the_band()
    {
        const int rate = 200;
        var samples = new double[rate];
        for (var i = 0; i < samples.Length; i++)
        {
            var amplitude = i < rate / 2 ? 10 : 40;
            samples[i] = amplitude * Math.Sin(2 * Math.PI * 10 * i / rate);
        }

        var bins = new BandSample[1];
        AmplitudeIntegrated.WriteBins(samples, rate, 0, bins, 0, 10);
        Assert.InRange(bins[0].Lower, 15, 28);
        Assert.InRange(bins[0].Upper, 70, 90);
    }

    [Fact]
    public void Common_band_takes_the_middle_of_the_channels()
    {
        BandSample[] quiet = [new(10, 30)];
        BandSample[] loud = [new(40, 100), new(12, 20)];
        var common = AmplitudeIntegrated.Common([quiet, loud]);
        Assert.Equal(2, common.Length);
        Assert.Equal(25, common[0].Lower);
        Assert.Equal(65, common[0].Upper);
        Assert.Equal(12, common[1].Lower);
        Assert.Equal(20, common[1].Upper);
    }

    [Fact]
    public void Column_takes_the_smallest_and_largest_swing()
    {
        BandSample[] bins = [new(10, 40), new(12, 80), new(15, 30), new(20, 25)];
        var lower = new double[2];
        var upper = new double[2];
        AmplitudeIntegrated.Columns(bins, lower, upper);
        Assert.Equal(10, lower[0]);
        Assert.Equal(80, upper[0]);
        Assert.Equal(15, lower[1]);
        Assert.Equal(30, upper[1]);
    }

    [Fact]
    public void Chunks_agree_with_one_pass_through_the_middle()
    {
        var whole = Sine(10, 25, 200, 30, offset: 0);
        var direct = AmplitudeIntegrated.Measure((double[])whole.Clone(), 200, 30);
        var chunked = AmplitudeIntegrated.MeasureChunks(30, 200, (start, seconds) =>
        {
            var from = (int)Math.Round(start * 200);
            var count = (int)Math.Round(seconds * 200);
            count = Math.Min(count, whole.Length - from);
            var slice = new double[count];
            Array.Copy(whole, from, slice, 0, count);
            return slice;
        }, chunkSeconds: 10);

        Assert.Equal(direct.Length, chunked.Length);
        for (var i = 8; i < direct.Length - 8; i++)
        {
            Assert.InRange(Math.Abs(direct[i].Lower - chunked[i].Lower), 0, 8);
            Assert.InRange(Math.Abs(direct[i].Upper - chunked[i].Upper), 0, 8);
        }
    }

    private static double[] Sine(double hz, double amplitude, double rate, double seconds, double offset)
    {
        var count = (int)(rate * seconds);
        var samples = new double[count];
        for (var i = 0; i < count; i++)
            samples[i] = offset + amplitude * Math.Sin(2 * Math.PI * hz * i / rate);
        return samples;
    }
}
