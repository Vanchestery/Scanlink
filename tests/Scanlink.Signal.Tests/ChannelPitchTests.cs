namespace Scanlink.Signal.Tests;

public class ChannelPitchTests
{
    [Fact]
    public void Many_channels_shrink_to_fit_the_viewport()
    {
        Assert.Equal(16, ChannelPitch.Fit(640, 40));
    }

    [Fact]
    public void Few_channels_grow_to_fill_the_viewport()
    {
        Assert.Equal(175, ChannelPitch.Fit(700, 4));
    }

    [Fact]
    public void Sixteen_channels_grow_past_the_old_comfortable_pitch()
    {
        Assert.Equal(50, ChannelPitch.Fit(800, 16));
    }

    [Fact]
    public void Sixteen_channels_shrink_when_the_viewport_is_short()
    {
        Assert.Equal(31, ChannelPitch.Fit(500, 16));
    }
}
