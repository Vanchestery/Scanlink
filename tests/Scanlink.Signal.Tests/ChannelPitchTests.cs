namespace Scanlink.Signal.Tests;

public class ChannelPitchTests
{
    [Fact]
    public void Many_channels_shrink_to_fit_the_viewport()
    {
        Assert.Equal(16, ChannelPitch.Fit(640, 40));
    }

    [Fact]
    public void Few_channels_stay_at_the_comfortable_pitch()
    {
        Assert.Equal(ChannelPitch.Comfortable, ChannelPitch.Fit(700, 4));
    }

    [Fact]
    public void Sixteen_channels_shrink_when_the_viewport_is_short()
    {
        Assert.Equal(31, ChannelPitch.Fit(500, 16));
    }
}
