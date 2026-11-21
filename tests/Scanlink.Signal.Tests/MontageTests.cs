namespace Scanlink.Signal.Tests;

public class MontageTests
{
    [Fact]
    public void Electrode_matches_plain_name_and_ear_reference()
    {
        Assert.True(Montage.TryReadElectrode("EEG Fp1", out var plain, out var plainRef));
        Assert.Equal("Fp1", plain);
        Assert.Null(plainRef);

        Assert.True(Montage.TryReadElectrode("Fp1-A1", out var ear, out var earRef));
        Assert.Equal("Fp1", ear);
        Assert.Equal("A1", earRef);
    }

    [Fact]
    public void Stored_bipolar_is_not_an_electrode()
    {
        Assert.False(Montage.TryReadElectrode("Fp1-F7", out _, out _));
        Assert.True(Montage.TryReadElectrode("Fpz", out var fpz, out _));
        Assert.Equal("Fpz", fpz);
    }

    [Fact]
    public void Resolve_skips_a_pair_when_one_electrode_is_missing()
    {
        var channels = new NamedChannel[]
        {
            new(0, "EEG Fp1", 500),
            new(1, "EEG F3", 500),
            new(2, "EEG O1", 500),
        };

        var leads = Montage.Resolve(Montage.Longitudinal, channels);

        Assert.Equal(["Fp1-F3"], leads.Select(lead => lead.Label).ToArray());
        Assert.Equal(0, leads[0].Grid1);
        Assert.Equal(1, leads[0].Grid2);
    }

    [Fact]
    public void Resolve_prefers_the_same_ear()
    {
        var channels = new NamedChannel[]
        {
            new(0, "Fp1-A1", 500),
            new(1, "Fp1-A2", 500),
            new(2, "F3-A1", 500),
        };

        var leads = Montage.Resolve(Montage.Longitudinal, channels);

        var pair = Assert.Single(leads);
        Assert.Equal("Fp1-F3", pair.Label);
        Assert.Equal(0, pair.Grid1);
        Assert.Equal(2, pair.Grid2);
    }

    [Fact]
    public void Subtract_keeps_a_gap()
    {
        var left = new[] { 4d, double.NaN, 3d, 8d };
        Montage.Subtract(left, [1d, 2d, 1d]);

        Assert.Equal(3d, left[0]);
        Assert.True(double.IsNaN(left[1]));
        Assert.Equal(2d, left[2]);
        Assert.True(double.IsNaN(left[3]));
    }
}
