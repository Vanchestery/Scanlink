namespace Scanlink.Edf.Tests;

public class ReaderTests
{
    [Fact]
    public void Signature_tells_a_recording_from_a_pdf()
    {
        var edf = new EdfFixture { Records = 1, Signals = { new EdfFixture.SignalSpec { SamplesPerRecord = 1, SamplesByRecord = [[0]] } } }.Build();
        byte[] bdf = [0xFF, .. "BIOSEMI"u8];

        Assert.True(EdfReader.Recognizes(edf));
        Assert.True(EdfReader.Recognizes(bdf));
        Assert.False(EdfReader.Recognizes("%PDF-1.7\n"u8));
        Assert.False(EdfReader.Recognizes([0xFF, .. "NOTSEMI"u8]));
        Assert.False(EdfReader.Recognizes("0"u8));
    }

    [Fact]
    public void Classic_reads_physical_values_and_unknown_record_count()
    {
        var fixture = new EdfFixture
        {
            Records = 2,
            UnknownRecordCount = true,
            Signals =
            {
                new EdfFixture.SignalSpec
                {
                    SamplesPerRecord = 2,
                    SamplesByRecord = [[10, -20], [30, 40]],
                },
            },
        };

        using var recording = EdfReader.Open(new MemoryStream(fixture.Build()));

        Assert.Equal(EdfFileKind.ClassicEdf, recording.Kind);
        Assert.Equal(2, recording.DataRecordCount);
        Assert.Equal(2, recording.Signals[0].SampleRateHz);
        Assert.Equal(new DateTime(2026, 11, 21, 2, 40, 0), recording.Start);
        Assert.Empty(recording.ReadAnnotations());

        var window = recording.ReadPhysical(0, 0, 2);
        Assert.Equal([10d, -20d, 30d, 40d], window.Samples);
        Assert.Equal(2, recording.RecordedSpanSeconds);
    }

    [Fact]
    public void EdfPlus_reads_annotation_text_duration_and_utf8()
    {
        var fixture = new EdfFixture
        {
            Reserved = "EDF+C",
            Records = 2,
            Signals =
            {
                new EdfFixture.SignalSpec
                {
                    SamplesPerRecord = 2,
                    SamplesByRecord = [[0, 0], [0, 0]],
                },
                new EdfFixture.SignalSpec
                {
                    Label = "EDF Annotations",
                    SamplesPerRecord = 32,
                    RawByRecord =
                    [
                        Concat(Tal("+0\u0014\u0014"), Tal("+0.5\u00150.2\u0014spike\u0014")),
                        Tal("+1\u0014спайк\u0014"),
                    ],
                },
            },
        };

        using var recording = EdfReader.Open(new MemoryStream(fixture.Build()));

        Assert.Equal(EdfFileKind.EdfPlusC, recording.Kind);
        Assert.Equal(2, recording.Signals[0].SampleRateHz);
        Assert.True(recording.Signals[1].IsAnnotation);
        Assert.Null(recording.Signals[1].SampleRateHz);

        var annotations = recording.ReadAnnotations();
        Assert.Equal(2, annotations.Count);
        Assert.Equal(0.5, annotations[0].OnsetSeconds);
        Assert.Equal(0.2, annotations[0].DurationSeconds);
        Assert.Equal("spike", annotations[0].Text);
        Assert.Equal("спайк", annotations[1].Text);
    }

    [Fact]
    public void Discontinuous_file_puts_nan_inside_the_gap()
    {
        var fixture = new EdfFixture
        {
            Reserved = "EDF+D",
            Records = 2,
            Signals =
            {
                new EdfFixture.SignalSpec
                {
                    SamplesByRecord = [[5], [7]],
                },
                new EdfFixture.SignalSpec
                {
                    Label = "EDF Annotations",
                    SamplesPerRecord = 16,
                    RawByRecord = [Tal("+0\u0014\u0014"), Tal("+5\u0014resumed\u0014")],
                },
            },
        };

        using var recording = EdfReader.Open(new MemoryStream(fixture.Build()));

        Assert.Equal(EdfFileKind.EdfPlusD, recording.Kind);
        Assert.Equal(6, recording.RecordedSpanSeconds);

        var window = recording.ReadPhysical(0, 0, 6);
        Assert.Equal(5, window.Samples[0]);
        Assert.True(double.IsNaN(window.Samples[1]));
        Assert.True(double.IsNaN(window.Samples[4]));
        Assert.Equal(7, window.Samples[5]);
        Assert.Equal("resumed", Assert.Single(recording.ReadAnnotations()).Text);
        Assert.Equal(1, Assert.Single(recording.Breaks()));

        var second = recording.ByteWindow(5, 1);
        Assert.Equal(recording.AnnotationOrigin + recording.AnnotationStride, second.From);
        Assert.Equal(second.From + recording.AnnotationStride, second.To);
        var hole = recording.ByteWindow(2, 1);
        Assert.Equal(hole.From, hole.To);

        var onsets = new double[recording.DataRecordCount];
        Array.Fill(onsets, double.NaN);
        var bytes = fixture.Build();
        recording.CollectOnsets(0, bytes, onsets);
        Assert.Equal(0, onsets[0]);
        Assert.Equal(5, onsets[1]);
    }

    [Fact]
    public void Discontinuous_bdf_marks_the_gap_and_skips_its_bytes()
    {
        var fixture = new EdfFixture
        {
            Bdf = true,
            Reserved = "BDF+D",
            Records = 2,
            Signals =
            {
                new EdfFixture.SignalSpec
                {
                    SamplesByRecord = [[5], [7]],
                },
                new EdfFixture.SignalSpec
                {
                    Label = "BDF Annotations",
                    SamplesPerRecord = 16,
                    RawByRecord = [Tal("+0\u0014\u0014"), Tal("+5\u0014resumed\u0014")],
                },
            },
        };

        using var recording = EdfReader.Open(new MemoryStream(fixture.Build()));

        Assert.Equal(EdfFileKind.BdfPlusD, recording.Kind);
        Assert.Equal(1, Assert.Single(recording.Breaks()));
        var window = recording.ReadPhysical(0, 0, 6);
        Assert.Equal(5, window.Samples[0]);
        Assert.True(double.IsNaN(window.Samples[2]));
        Assert.Equal(7, window.Samples[5]);

        var hole = recording.ByteWindow(2, 1);
        Assert.Equal(hole.From, hole.To);
        var second = recording.ByteWindow(5, 1);
        Assert.Equal(recording.AnnotationOrigin + recording.AnnotationStride, second.From);
        Assert.True(second.To > second.From);
        var (first, last) = recording.RecordsOverlapping(2, 1);
        Assert.True(last < first);
    }

    [Fact]
    public void Bdf_sign_extends_24_bit_samples()
    {
        var fixture = new EdfFixture
        {
            Bdf = true,
            Reserved = "BDF+C",
            Signals =
            {
                new EdfFixture.SignalSpec
                {
                    PhysicalMin = -8388608,
                    PhysicalMax = 8388607,
                    DigitalMin = -8388608,
                    DigitalMax = 8388607,
                    SamplesPerRecord = 2,
                    SamplesByRecord = [[100, -2]],
                },
            },
        };

        using var recording = EdfReader.Open(new MemoryStream(fixture.Build()));

        Assert.Equal(EdfFileKind.BdfPlusC, recording.Kind);
        Assert.Equal(3, recording.BytesPerSample);
        var window = recording.ReadPhysical(0, 0, 1);
        Assert.Equal(100, window.Samples[0], precision: 3);
        Assert.Equal(-2, window.Samples[1], precision: 3);
    }

    [Fact]
    public void Cp1251_labels_decode_cyrillic()
    {
        var fixture = new EdfFixture
        {
            Reserved = "EDF+C",
            Signals =
            {
                new EdfFixture.SignalSpec
                {
                    LabelBytes = [0xA8, 0x20, 0xDD, 0xDD, 0xC3],
                    SamplesByRecord = [[0]],
                },
                new EdfFixture.SignalSpec
                {
                    Label = "EDF Annotations",
                    SamplesPerRecord = 8,
                    RawByRecord = [Tal("+0\u0014\u0014")],
                },
            },
        };

        using var recording = EdfReader.Open(new MemoryStream(fixture.Build()));

        Assert.Equal("Ё ЭЭГ", recording.Signals[0].Label);
    }

    [Fact]
    public void Zero_record_duration_has_annotations_and_no_waveform()
    {
        var fixture = new EdfFixture
        {
            Reserved = "EDF+C",
            RecordSeconds = 0,
            Signals =
            {
                new EdfFixture.SignalSpec
                {
                    Label = "EDF Annotations",
                    SamplesPerRecord = 24,
                    RawByRecord = [Tal("+12\u0014Sleep stage W\u0014")],
                },
            },
        };

        using var recording = EdfReader.Open(new MemoryStream(fixture.Build()));

        Assert.Equal(0, recording.RecordDurationSeconds);
        Assert.Equal(12, recording.RecordedSpanSeconds);
        var annotation = Assert.Single(recording.ReadAnnotations());
        Assert.Equal("Sleep stage W", annotation.Text);
        Assert.Throws<InvalidOperationException>(() => recording.ReadPhysical(0, 0, 1));
    }

    [Fact]
    public void Rejects_a_file_that_is_not_edf()
    {
        var bytes = new byte[256];
        bytes[0] = (byte)'X';
        var error = Assert.Throws<EdfFormatException>(() => EdfReader.Open(new MemoryStream(bytes)));
        Assert.Contains("не похож на EDF", error.Message);
    }

    private static byte[] Tal(string text)
    {
        var body = System.Text.Encoding.UTF8.GetBytes(text);
        var result = new byte[body.Length + 1];
        body.CopyTo(result, 0);
        return result;
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(part => part.Length)];
        var offset = 0;
        foreach (var part in parts)
        {
            part.CopyTo(result, offset);
            offset += part.Length;
        }

        return result;
    }
}
