using System.Globalization;
using System.Text;

namespace Scanlink.Edf.Tests;

internal sealed class EdfFixture
{
    public bool Bdf { get; set; }

    public string Reserved { get; set; } = "";

    public int Records { get; set; } = 1;

    public bool UnknownRecordCount { get; set; }

    public double RecordSeconds { get; set; } = 1;

    public List<SignalSpec> Signals { get; } = [];

    public byte[] Build()
    {
        var bytesPerSample = Bdf ? 3 : 2;
        var headerBytes = (Signals.Count + 1) * 256;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);

        if (Bdf)
        {
            writer.Write((byte)0xFF);
            WriteAscii(writer, "BIOSEMI", 7);
        }
        else
        {
            WriteAscii(writer, "0", 8);
        }

        WriteAscii(writer, "X X X synthetic", 80);
        WriteAscii(writer, "Startdate 21-NOV-2026 synthetic Scanlink X", 80);
        WriteAscii(writer, "21.11.26", 8);
        WriteAscii(writer, "02.40.00", 8);
        WriteAscii(writer, headerBytes.ToString(CultureInfo.InvariantCulture), 8);
        WriteAscii(writer, Reserved, 44);
        WriteAscii(writer, UnknownRecordCount ? "-1" : Records.ToString(CultureInfo.InvariantCulture), 8);
        WriteAscii(writer, RecordSeconds.ToString(CultureInfo.InvariantCulture), 8);
        WriteAscii(writer, Signals.Count.ToString(CultureInfo.InvariantCulture), 4);

        foreach (var signal in Signals)
            WriteLabel(writer, signal);
        foreach (var signal in Signals)
            WriteAscii(writer, signal.Transducer, 80);
        foreach (var signal in Signals)
            WriteAscii(writer, signal.Dimension, 8);
        foreach (var signal in Signals)
            WriteAscii(writer, Format(signal.PhysicalMin), 8);
        foreach (var signal in Signals)
            WriteAscii(writer, Format(signal.PhysicalMax), 8);
        foreach (var signal in Signals)
            WriteAscii(writer, signal.DigitalMin.ToString(CultureInfo.InvariantCulture), 8);
        foreach (var signal in Signals)
            WriteAscii(writer, signal.DigitalMax.ToString(CultureInfo.InvariantCulture), 8);
        foreach (var _ in Signals)
            WriteAscii(writer, "", 80);
        foreach (var signal in Signals)
            WriteAscii(writer, signal.SamplesPerRecord.ToString(CultureInfo.InvariantCulture), 8);
        foreach (var _ in Signals)
            WriteAscii(writer, "", 32);

        for (var record = 0; record < Records; record++)
        {
            foreach (var signal in Signals)
            {
                if (signal.RawByRecord is not null)
                {
                    var raw = signal.RawByRecord[record];
                    var width = signal.SamplesPerRecord * bytesPerSample;
                    if (raw.Length > width)
                        throw new InvalidOperationException("Сырые байты аннотации длиннее канала.");
                    writer.Write(raw);
                    for (var i = raw.Length; i < width; i++)
                        writer.Write((byte)0);
                    continue;
                }

                var samples = signal.SamplesByRecord[record];
                for (var i = 0; i < signal.SamplesPerRecord; i++)
                    WriteSample(writer, samples[i], bytesPerSample);
            }
        }

        writer.Flush();
        return stream.ToArray();
    }

    private static void WriteLabel(BinaryWriter writer, SignalSpec signal)
    {
        if (signal.LabelBytes is null)
        {
            WriteAscii(writer, signal.Label, 16);
            return;
        }

        writer.Write(signal.LabelBytes);
        for (var i = signal.LabelBytes.Length; i < 16; i++)
            writer.Write((byte)' ');
    }

    private static void WriteSample(BinaryWriter writer, int value, int bytes)
    {
        if (bytes == 2)
        {
            writer.Write((short)value);
            return;
        }

        writer.Write((byte)value);
        writer.Write((byte)(value >> 8));
        writer.Write((byte)(value >> 16));
    }

    private static void WriteAscii(BinaryWriter writer, string value, int width)
    {
        var bytes = Encoding.ASCII.GetBytes(value);
        if (bytes.Length > width)
            throw new InvalidOperationException($"Поле длиннее {width}: {value}");
        writer.Write(bytes);
        for (var i = bytes.Length; i < width; i++)
            writer.Write((byte)' ');
    }

    private static string Format(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    internal sealed class SignalSpec
    {
        public string Label { get; set; } = "EEG Fp1";

        public byte[]? LabelBytes { get; set; }

        public string Transducer { get; set; } = "generated";

        public string Dimension { get; set; } = "uV";

        public double PhysicalMin { get; set; } = -32768;

        public double PhysicalMax { get; set; } = 32767;

        public int DigitalMin { get; set; } = -32768;

        public int DigitalMax { get; set; } = 32767;

        public int SamplesPerRecord { get; set; } = 1;

        public int[][] SamplesByRecord { get; set; } = [];

        public byte[][]? RawByRecord { get; set; }
    }
}
