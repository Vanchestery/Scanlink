namespace Scanlink.Edf.Tests;

public class SampleWindowTests
{
    [Fact]
    public void A_window_roundtrips_and_reads_only_its_own_samples()
    {
        var series = new SampleSeries[]
        {
            new(0, 2, [1, double.NaN, 3, 4]),
            new(2, 1, [8]),
        };

        var window = SampleWindow.Decode(SampleWindow.Encode(10, 2, series));

        Assert.Equal(10, window.Origin);
        Assert.Equal(2, window.Span);
        Assert.True(window.Contains(0));
        Assert.False(window.Contains(1));
        Assert.True(window.Covers(10, 2));
        Assert.False(window.Covers(9, 2));
        Assert.Equal([double.NaN, 3], window.Read(0, 10.5, 1));
        Assert.Equal([double.NaN, double.NaN], window.Read(0, 12, 1));
        Assert.Empty(window.Read(1, 10, 1));
        Assert.Equal([8], window.Read(2, 10, 1));
    }

    [Fact]
    public void A_window_that_is_not_the_server_reply_is_refused()
    {
        Assert.Throws<InvalidDataException>(() => SampleWindow.Decode("%PDF"u8));
        Assert.Throws<InvalidDataException>(() => SampleWindow.Decode("SLW1"u8));
    }
}
