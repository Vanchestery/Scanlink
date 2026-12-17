namespace Scanlink.Signal.Tests;

public class RhythmMapTests
{
    [Theory]
    [InlineData(0.49, false, false, false, false, false)]
    [InlineData(0.5, true, false, false, false, true)]
    [InlineData(3, true, false, false, false, true)]
    [InlineData(3.5, false, false, false, false, true)]
    [InlineData(4, false, true, false, false, true)]
    [InlineData(5, false, true, false, false, true)]
    [InlineData(7, false, true, false, false, false)]
    [InlineData(7.5, false, false, false, false, false)]
    [InlineData(8, false, false, true, false, false)]
    [InlineData(14, false, false, true, false, false)]
    [InlineData(14.5, false, false, false, false, false)]
    [InlineData(15, false, false, false, true, false)]
    [InlineData(30, false, false, false, true, false)]
    [InlineData(30.1, false, false, false, false, false)]
    public void Band_edges_are_inclusive(double hz, bool delta, bool theta, bool alpha, bool beta, bool slow)
    {
        Assert.Equal(new RhythmHits(delta, theta, alpha, beta, slow), RhythmBands.At(hz));
    }

    [Theory]
    [InlineData("Fp1", RhythmRegion.Anterior, RhythmSide.Left)]
    [InlineData("Fpz", RhythmRegion.Anterior, RhythmSide.Midline)]
    [InlineData("Fp2", RhythmRegion.Anterior, RhythmSide.Right)]
    [InlineData("F7", RhythmRegion.Anterior, RhythmSide.Left)]
    [InlineData("F3", RhythmRegion.Anterior, RhythmSide.Left)]
    [InlineData("Fz", RhythmRegion.Anterior, RhythmSide.Midline)]
    [InlineData("F4", RhythmRegion.Anterior, RhythmSide.Right)]
    [InlineData("F8", RhythmRegion.Anterior, RhythmSide.Right)]
    [InlineData("T3", RhythmRegion.Central, RhythmSide.Left)]
    [InlineData("C3", RhythmRegion.Central, RhythmSide.Left)]
    [InlineData("Cz", RhythmRegion.Central, RhythmSide.Midline)]
    [InlineData("C4", RhythmRegion.Central, RhythmSide.Right)]
    [InlineData("T4", RhythmRegion.Central, RhythmSide.Right)]
    [InlineData("T5", RhythmRegion.Posterior, RhythmSide.Left)]
    [InlineData("P3", RhythmRegion.Posterior, RhythmSide.Left)]
    [InlineData("Pz", RhythmRegion.Posterior, RhythmSide.Midline)]
    [InlineData("P4", RhythmRegion.Posterior, RhythmSide.Right)]
    [InlineData("T6", RhythmRegion.Posterior, RhythmSide.Right)]
    [InlineData("O1", RhythmRegion.Posterior, RhythmSide.Left)]
    [InlineData("Oz", RhythmRegion.Posterior, RhythmSide.Midline)]
    [InlineData("O2", RhythmRegion.Posterior, RhythmSide.Right)]
    [InlineData("EEG Fp1-A1", RhythmRegion.Anterior, RhythmSide.Left)]
    public void Region_map_places_ten_twenty(string label, RhythmRegion region, RhythmSide side)
    {
        Assert.True(RhythmMap.TryPlace(label, out var gotRegion, out var gotSide));
        Assert.Equal(region, gotRegion);
        Assert.Equal(side, gotSide);
        if (label.Contains('z', StringComparison.OrdinalIgnoreCase) && !label.Contains('-', StringComparison.Ordinal))
            Assert.Equal(RhythmSide.Midline, gotSide);
    }

    [Theory]
    [InlineData("A1")]
    [InlineData("A2")]
    [InlineData("SpO2")]
    [InlineData("RESP")]
    [InlineData("D1")]
    [InlineData("D8")]
    [InlineData("Fp1-F7")]
    public void Region_map_drops_references_poly_and_bipolar(string label)
    {
        Assert.False(RhythmMap.TryPlace(label, out _, out _));
    }

    [Fact]
    public void Asymmetry_uses_the_sides_and_leaves_a_missing_side_empty()
    {
        var both = RhythmTables.Compose("глаза",
        [
            Lead(RhythmRegion.Posterior, RhythmSide.Left, alpha: 30),
            Lead(RhythmRegion.Posterior, RhythmSide.Right, alpha: 20),
            Lead(RhythmRegion.Posterior, RhythmSide.Midline, alpha: 100),
        ]);
        var oneSide = RhythmTables.Compose("глаза",
        [
            Lead(RhythmRegion.Central, RhythmSide.Left, alpha: 12),
            Lead(RhythmRegion.Central, RhythmSide.Midline, alpha: 12),
        ]);

        Assert.Equal("20% (S>D)", both.Asymmetry[2]);
        Assert.Equal(50d, both.Posterior[2]);
        Assert.Null(oneSide.Asymmetry[2]);
        Assert.Equal(12d, oneSide.Central[2]);
        Assert.Null(oneSide.Anterior[2]);
    }

    [Fact]
    public void A_ten_hertz_sine_keeps_its_alpha_amplitude()
    {
        const double rate = 256;
        var samples = new double[(int)rate * 8];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = 20 * Math.Sin(2 * Math.PI * 10 * i / rate);

        var powers = RhythmSpectrum.Measure(samples, rate);

        Assert.NotNull(powers);
        Assert.InRange(powers.Value.AlphaUv, 18, 22);
        Assert.InRange(powers.Value.AlphaHz!.Value, 9.5, 10.5);
        Assert.True(powers.Value.DeltaUv < 1);
    }

    private static RhythmLead Lead(RhythmRegion region, RhythmSide side, double alpha) =>
        new(region, side, new BandPowers(0, 0, alpha, 0, 0, null, 0, null));
}
