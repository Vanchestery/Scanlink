namespace Scanlink.Signal.Tests;

public class TapeTilesTests
{
    [Fact]
    public void Tiles_meet_without_a_shared_column_or_a_gap()
    {
        const double px = 96d / 25.4d * 30d;
        const double span = 95;
        var count = TapeTiles.Count(span);
        var cursor = 0;
        for (var i = 0; i < count; i++)
        {
            var (origin, seconds) = TapeTiles.Bounds(i, span);
            Assert.Equal(cursor, TapeTiles.ColumnAt(origin, px));
            cursor = TapeTiles.ColumnAt(origin + seconds, px);
            if (i < count - 1)
                Assert.Equal(TapeTiles.Seconds, seconds);
        }

        Assert.Equal(TapeTiles.ColumnAt(span, px), cursor);
    }

    [Fact]
    public void Samples_at_the_join_belong_to_the_next_tile_only()
    {
        const double rate = 256;
        const double span = 25;
        var length = TapeTiles.AtSample(span, rate);
        var count = TapeTiles.Count(span);
        var cursor = 0;
        for (var i = 0; i < count; i++)
        {
            var (origin, seconds) = TapeTiles.Bounds(i, span);
            var slice = TapeTiles.Slice(0, origin, seconds, rate, length);
            Assert.Equal(cursor, slice.From);
            Assert.True(slice.Count > 0);
            cursor = slice.From + slice.Count;
        }

        Assert.Equal(length, cursor);
    }

    [Fact]
    public void Forward_scroll_fills_ahead_then_holes_behind()
    {
        var ready = new bool[6];
        ready[0] = true;
        ready[1] = true;

        Assert.Equal(2, TapeTiles.NextMissing(ready, viewIndex: 1));

        ready[2] = true;
        ready[3] = true;
        ready[4] = true;
        ready[5] = true;
        ready[0] = false;
        Assert.Equal(0, TapeTiles.NextMissing(ready, viewIndex: 4));

        ready[0] = true;
        Assert.Equal(-1, TapeTiles.NextMissing(ready, viewIndex: 3));
    }

    [Fact]
    public void Jump_to_the_middle_loads_from_there_toward_the_end()
    {
        var ready = new bool[8];
        ready[0] = true;
        ready[1] = true;
        Assert.Equal(3, TapeTiles.NextMissing(ready, viewIndex: 3));
        ready[3] = true;
        Assert.Equal(4, TapeTiles.NextMissing(ready, viewIndex: 3));
    }
}
