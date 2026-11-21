namespace Scanlink.Edf.Tests;

public class CorpusTests
{
    private static readonly string Samples = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        "eeg-samples");

    private static readonly string ClinicFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        "211126021856689.edf");

    [Fact]
    public void Synthetic_hour_has_known_waves_spikes_and_utf8_marker()
    {
        using var recording = Open("synthetic", "clinic-16ch-500hz-60min-edfplus.edf");

        Assert.Equal(EdfFileKind.EdfPlusC, recording.Kind);
        Assert.Equal(3600, recording.DataRecordCount);
        Assert.Equal(3600, recording.RecordedSpanSeconds);
        Assert.Equal(17, recording.Signals.Count);
        Assert.All(recording.Signals.Take(16), signal => Assert.Equal(500, signal.SampleRateHz));
        Assert.True(recording.Signals[16].IsAnnotation);

        var fp1 = recording.ReadPhysical(0, 0, 1);
        var fp2 = recording.ReadPhysical(1, 0, 1);
        var o1 = recording.ReadPhysical(14, 0, 2);
        Assert.True(fp1.Samples.Max(Math.Abs) > 30);
        Assert.True(fp2.Samples.Max(Math.Abs) < 20);
        Assert.True(o1.Samples.Max(Math.Abs) > 70);

        var spike = recording.ReadPhysical(2, 120, 1);
        var neighbor = recording.ReadPhysical(0, 120, 1);
        Assert.True(spike.Samples[250] > 400);
        Assert.True(Math.Abs(neighbor.Samples[250]) < 30);

        var annotations = recording.ReadAnnotations();
        Assert.Contains(annotations, item => item.OnsetSeconds == 120.5 && item.Text == "spike F3");
        Assert.Contains(annotations, item => item.OnsetSeconds == 600 && item.DurationSeconds == 30 && item.Text == "alpha burst");
        Assert.Contains(annotations, item => item.OnsetSeconds == 1800 && item.Text == "спайк F3");
    }

    [Fact]
    public void Synthetic_gap_is_ninety_seconds_and_not_four_minutes()
    {
        using var recording = Open("synthetic", "clinic-16ch-500hz-edfplus-gap.edf");

        Assert.Equal(EdfFileKind.EdfPlusD, recording.Kind);
        Assert.Equal(240, recording.DataRecordCount);
        Assert.Equal(330, recording.RecordedSpanSeconds);

        var across = recording.ReadPhysical(0, 115, 10);
        Assert.All(across.Samples.Take(2500), sample => Assert.True(double.IsFinite(sample)));
        Assert.All(across.Samples.Skip(2500), sample => Assert.True(double.IsNaN(sample)));
        Assert.All(recording.ReadPhysical(0, 210, 1).Samples, sample => Assert.True(double.IsFinite(sample)));
        Assert.Contains(recording.ReadAnnotations(), item => item.Text == "recording resumed");
    }

    [Fact]
    public void Synthetic_mixed_rates_keep_each_signal_unit()
    {
        using var recording = Open("synthetic", "mixed-rates-eeg-ecg-eog-edfplus.edf");

        Assert.Equal(500, recording.Signals[0].SampleRateHz);
        Assert.Equal("uV", recording.Signals[0].Dimension);
        var ecg = recording.Signals.Single(signal => signal.Label == "ECG");
        var eog = recording.Signals.Single(signal => signal.Label == "EOG horizontal");
        Assert.Equal(1000, ecg.SampleRateHz);
        Assert.Equal("mV", ecg.Dimension);
        Assert.Equal(250, eog.SampleRateHz);
        Assert.Contains(recording.ReadAnnotations(), item => item.Text == "eye movement");
    }

    [Fact]
    public void Synthetic_bdf_and_cp1251_open()
    {
        using (var bdf = Open("synthetic", "clinic-16ch-500hz-2min-bdfplus.bdf"))
        {
            Assert.Equal(EdfFileKind.BdfPlusC, bdf.Kind);
            Assert.Equal(3, bdf.BytesPerSample);
            Assert.Equal(500, bdf.Signals[0].SampleRateHz);
            Assert.True(bdf.ReadPhysical(0, 0, 1).Samples.Max(Math.Abs) > 30);
        }

        using var labels = Open("synthetic", "labels-cp1251-edfplus.edf");
        Assert.Equal("ЭЭГ Fp1", labels.Signals[0].Label);
        Assert.Equal(250, labels.Signals[0].SampleRateHz);
    }

    [Fact]
    public void Official_generator_files_cover_classic_edfplus_and_bdf()
    {
        using (var classic = Open("official", "test_generator", "test_generator.edf"))
        {
            Assert.Equal(EdfFileKind.ClassicEdf, classic.Kind);
            Assert.Equal(16, classic.Signals.Count);
            Assert.Equal(900, classic.RecordedSpanSeconds);
            Assert.Equal(200, classic.Signals[0].SampleRateHz);
            Assert.Equal(100, classic.Signals[1].SampleRateHz);
            Assert.Contains(classic.Signals, signal => signal.Dimension == "mV");
            Assert.Contains(classic.Signals, signal => signal.Dimension == "V");
            Assert.DoesNotContain(classic.Signals, signal => signal.IsAnnotation);
            Assert.All(classic.ReadPhysical(0, 0, 1).Samples, sample => Assert.True(double.IsFinite(sample)));
        }

        using (var plus = Open("official", "test_generator_2_edfplus", "test_generator_2.edf"))
        {
            Assert.Equal(EdfFileKind.EdfPlusC, plus.Kind);
            var sine = plus.Signals.Single(signal => signal.Label == "sine 50 Hz");
            var window = plus.ReadPhysical(sine.Index, 0, 1);
            Assert.True(window.Samples.Max() > 50);
            Assert.True(window.Samples.Min() < -50);
            Assert.NotEmpty(plus.ReadAnnotations());
        }

        using var bdf = Open("official", "test_generator_2_bdfplus", "test_generator_2.bdf");
        Assert.Equal(EdfFileKind.BdfPlusC, bdf.Kind);
        Assert.Equal(3, bdf.BytesPerSample);
        var bdfSine = bdf.Signals.Single(signal => signal.Label == "sine 50 Hz");
        var bdfWindow = bdf.ReadPhysical(bdfSine.Index, 0, 1);
        Assert.True(bdfWindow.Samples.Max() > 50);
        Assert.True(bdfWindow.Samples.Min() < -50);
    }

    [Fact]
    public void Open_physionet_recordings_differ_by_more_than_size()
    {
        using (var night = Open("open", "SC4001E0-PSG.edf"))
        {
            Assert.Equal(EdfFileKind.ClassicEdf, night.Kind);
            Assert.Equal(30, night.RecordDurationSeconds);
            Assert.Equal(2650, night.DataRecordCount);
            Assert.Equal(79500, night.RecordedSpanSeconds);
            Assert.Equal(7, night.Signals.Count);
            Assert.Equal(100, night.Signals[0].SampleRateHz);
            Assert.Contains("Fpz-Cz", night.Signals[0].Label);
            Assert.Equal(1, night.Signals.Single(signal => signal.Label == "EMG submental").SampleRateHz);
            Assert.All(night.ReadPhysical(0, 0, 1).Samples, sample => Assert.True(double.IsFinite(sample)));
        }

        using (var hypnogram = Open("open", "SC4001EC-Hypnogram.edf"))
        {
            Assert.Equal(0, hypnogram.RecordDurationSeconds);
            Assert.True(Assert.Single(hypnogram.Signals).IsAnnotation);
            Assert.NotEmpty(hypnogram.ReadAnnotations());
            Assert.Throws<InvalidOperationException>(() => hypnogram.ReadPhysical(0, 0, 1));
        }

        using var dense = Open("open", "S001R04.edf");
        Assert.Equal(EdfFileKind.EdfPlusC, dense.Kind);
        Assert.Equal(65, dense.Signals.Count);
        Assert.Equal(64, dense.Signals.Count(signal => signal.SampleRateHz == 160));
        Assert.Contains(dense.Signals, signal => signal.Label == "Fc5.");
        Assert.Equal(125, dense.RecordedSpanSeconds);
    }

    [Fact]
    public void Clinic_file_matches_the_header_we_already_saw()
    {
        if (!File.Exists(ClinicFile))
            return;

        using var recording = EdfReader.Open(ClinicFile);
        Assert.Equal(EdfFileKind.EdfPlusC, recording.Kind);
        Assert.Equal(new DateTime(2026, 11, 13, 15, 2, 5), recording.Start);
        Assert.Equal(422, recording.DataRecordCount);
        Assert.Equal(422, recording.RecordedSpanSeconds);
        Assert.Equal(17, recording.Signals.Count);
        Assert.All(recording.Signals.Take(16), signal =>
        {
            Assert.StartsWith("EEG ", signal.Label);
            Assert.Equal(500, signal.SampleRateHz);
            Assert.Equal("uV", signal.Dimension);
        });
        Assert.True(recording.Signals[16].IsAnnotation);
        Assert.Equal(500, recording.ReadPhysical(0, 0, 1).Samples.Length);
    }

    private static EdfRecording Open(params string[] parts)
    {
        var path = Path.Combine(parts.Prepend(Samples).ToArray());
        Assert.True(File.Exists(path), $"Нет файла {path}");
        return EdfReader.Open(path);
    }
}
