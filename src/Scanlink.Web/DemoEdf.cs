using System.Globalization;
using System.Text;

namespace Scanlink.Web;

/// <summary>Короткая синтетическая запись, чтобы ленту можно было посмотреть без файла с диска.</summary>
internal static class DemoEdf
{
    public static byte[] Create()
    {
        const int channels = 4;
        const int seconds = 8;
        const int rate = 500;
        var names = new[] { "EEG Fp1", "EEG Fp2", "EEG O1", "EEG F3" };
        var headerBytes = (channels + 1) * 256;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);

        Write(writer, "0", 8);
        Write(writer, "X X X synthetic", 80);
        Write(writer, "Startdate 21-NOV-2026 Scanlink demo X", 80);
        Write(writer, "21.11.26", 8);
        Write(writer, "02.40.00", 8);
        Write(writer, headerBytes.ToString(CultureInfo.InvariantCulture), 8);
        Write(writer, "", 44);
        Write(writer, seconds.ToString(CultureInfo.InvariantCulture), 8);
        Write(writer, "1", 8);
        Write(writer, channels.ToString(CultureInfo.InvariantCulture), 4);

        foreach (var name in names)
            Write(writer, name, 16);
        foreach (var _ in names)
            Write(writer, "generated", 80);
        foreach (var _ in names)
            Write(writer, "uV", 8);
        foreach (var _ in names)
            Write(writer, "-1000", 8);
        foreach (var _ in names)
            Write(writer, "1000", 8);
        foreach (var _ in names)
            Write(writer, "-16383", 8);
        foreach (var _ in names)
            Write(writer, "16383", 8);
        foreach (var _ in names)
            Write(writer, "", 80);
        foreach (var _ in names)
            Write(writer, rate.ToString(CultureInfo.InvariantCulture), 8);
        foreach (var _ in names)
            Write(writer, "", 32);

        for (var record = 0; record < seconds; record++)
        {
            for (var channel = 0; channel < channels; channel++)
            {
                for (var sample = 0; sample < rate; sample++)
                {
                    var t = record + sample / (double)rate;
                    var uv = channel switch
                    {
                        0 => 20 * Math.Sin(2 * Math.PI * 10 * t) + 25 * Math.Sin(2 * Math.PI * 50 * t),
                        1 => 15 * Math.Sin(2 * Math.PI * 10 * t),
                        2 => 12 * Math.Sin(2 * Math.PI * 10 * t) + 80 * Math.Sin(2 * Math.PI * 0.3 * t),
                        _ => 12 * Math.Sin(2 * Math.PI * 10 * t) + (Math.Abs(t - 3) < 0.002 ? 450 : 0),
                    };
                    writer.Write((short)ToDigital(uv));
                }
            }
        }

        writer.Flush();
        return stream.ToArray();
    }

    private static int ToDigital(double microvolts)
    {
        var ratio = (microvolts + 1000) / 2000;
        var digital = ratio * (16383 - (-16383)) + (-16383);
        return (int)Math.Clamp(Math.Round(digital), -16383, 16383);
    }

    private static void Write(BinaryWriter writer, string value, int width)
    {
        var bytes = Encoding.ASCII.GetBytes(value);
        writer.Write(bytes);
        for (var i = bytes.Length; i < width; i++)
            writer.Write((byte)' ');
    }
}
