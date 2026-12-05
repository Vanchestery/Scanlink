namespace Scanlink.Signal.Tests;

public class PolyLeadTests
{
    [Theory]
    [InlineData("SpO2")]
    [InlineData("SpO2 ")]
    [InlineData("ECG")]
    [InlineData("ЭКГ")]
    [InlineData("EMG")]
    [InlineData("ЭМГ")]
    [InlineData("D1")]
    [InlineData("D2")]
    [InlineData("R1")]
    [InlineData("r8")]
    public void Auxiliary_names_are_poly(string label)
    {
        Assert.True(PolyLead.IsNamed(label));
    }

    [Theory]
    [InlineData("Fp1-A1")]
    [InlineData("T3-A1")]
    [InlineData("OZ-A2")]
    [InlineData("Fpz")]
    [InlineData("EDF Annotations")]
    public void Eeg_names_stay_eeg(string label)
    {
        Assert.False(PolyLead.IsNamed(label));
    }

    [Fact]
    public void Pulse_is_counted_for_saturation_and_for_ecg()
    {
        Assert.True(PolyLead.CountsPulse("SpO2"));
        Assert.True(PolyLead.CountsPulse("ECG"));
        Assert.True(PolyLead.CountsPulse("ЭКГ"));
        Assert.True(PolyLead.CountsPulse("D1"));
        Assert.False(PolyLead.CountsPulse("EMG"));
        Assert.False(PolyLead.CountsPulse("R1"));
        Assert.True(PolyLead.RoundsForDisplay("SpO2"));
        Assert.False(PolyLead.RoundsForDisplay("D1"));
        Assert.True(PolyLead.IsEcg("D1"));
        Assert.False(PolyLead.IsEcg("SpO2"));
    }

    [Fact]
    public void Ecg_spikes_once_a_second_are_sixty_beats()
    {
        var samples = new double[500 * 10];
        for (var beat = 0; beat < 10; beat++)
        {
            var center = beat * 500 + 40;
            samples[center] = 200;
            samples[center + 1] = 900;
            samples[center + 2] = -150;
        }

        Assert.Equal(60, PulseRate.FromEcg(samples, 500));
    }

    [Fact]
    public void Square_wave_at_one_hertz_is_sixty_beats()
    {
        var samples = new double[500];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (i / 25) % 2 == 0 ? 1_000_000 : -1_000_000;

        Assert.Equal(60, PulseRate.BeatsPerMinute(samples, 50));
    }

    [Fact]
    public void Pulse_display_rounds_the_corner_of_a_square_wave()
    {
        var samples = new double[200];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = i < 100 ? -1 : 1;

        DisplayFilterEngine.Apply(samples, 50, new DisplayFilter(null, PolyLead.PulseDisplayLowPassHz, null));

        int? from = null;
        int? to = null;
        var steepest = 0d;
        for (var i = 1; i < samples.Length; i++)
        {
            steepest = Math.Max(steepest, Math.Abs(samples[i] - samples[i - 1]));
            if (from is null && samples[i] > -0.6)
                from = i;
            if (to is null && samples[i] > 0.6)
                to = i;
        }

        Assert.True(from is int start && to is int end && end - start >= 6);
        Assert.True(steepest < 0.45);
    }

    [Fact]
    public void Flat_line_has_no_pulse()
    {
        var samples = new double[200];
        Array.Fill(samples, 12);
        Assert.Null(PulseRate.BeatsPerMinute(samples, 50));
    }

    [Fact]
    public void Swing_of_a_square_wave_is_its_peak_to_peak()
    {
        var samples = new double[100];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = i % 2 == 0 ? -10 : 10;

        Assert.InRange(PolyScale.Swing(samples), 19, 21);
    }

    [Fact]
    public void For_swing_uses_half_the_row()
    {
        var pixelsPerMm = 96d / 25.4d;
        var units = PolyScale.ForSwing(2_000_000, 40, pixelsPerMm);
        var heightMm = 2_000_000 / units;
        var rowMm = 40 / pixelsPerMm;
        Assert.InRange(heightMm / rowMm, 0.45, 0.55);
    }

    [Theory]
    [InlineData("uV", 1)]
    [InlineData("µV", 1)]
    [InlineData("мкВ", 1)]
    [InlineData("mV", 1000)]
    [InlineData("мВ", 1000)]
    [InlineData("V", 1000000)]
    public void Voltage_becomes_microvolts(string dimension, double factor)
    {
        Assert.Equal(factor, PolyVoltage.MicrovoltsPerUnit(dimension));
    }

    [Fact]
    public void Percent_is_not_a_voltage()
    {
        Assert.Null(PolyVoltage.MicrovoltsPerUnit("%"));
    }

    [Fact]
    public void Scale_step_is_a_whole_microvolt_count()
    {
        var fit = 377_000d;
        var step = PolyScale.AtLeast(fit, PolyScale.Steps(fit));
        Assert.Equal(500_000, step);
        Assert.Equal("500 000", PolyScale.Format(step).Replace('\u00A0', ' '));
    }

    [Fact]
    public void Fit_puts_the_file_range_inside_the_row()
    {
        var fit = PolyScale.Fit(-1_000_000, 1_000_000, 40, 96d / 25.4d);
        var nearest = PolyScale.Nearest(fit, PolyScale.Steps(fit));
        var halfPx = 20d;
        var pixels = 1_000_000 / nearest * (96d / 25.4d);
        Assert.InRange(pixels, halfPx * 0.5, halfPx * 2);
    }
}
