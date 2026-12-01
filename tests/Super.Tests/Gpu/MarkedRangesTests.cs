using Rendition.Gpu;

namespace Super.Tests.GpuLayer;

public class MarkedRangesTests
{
    [Fact]
    public void Joins_items_marked_one_after_another_into_one_range()
    {
        var marked = new MarkedRanges();

        for (int i = 0; i < 1000; i++)
        {
            marked.Add(7, i * 80, 80);
        }

        Assert.Equal([(7, 0L, 80_000L)], marked.Ranges);
    }

    [Fact]
    public void Keeps_one_range_per_buffer_when_items_are_marked_in_several_buffers_in_turn()
    {
        var marked = new MarkedRanges();

        for (int i = 0; i < 100; i++)
        {
            marked.Add(1, i * 80, 80);
            marked.Add(2, i * 96, 96);
            marked.Add(3, i * 48, 48);
        }

        Assert.Equal([(1, 0L, 8_000L), (2, 0L, 9_600L), (3, 0L, 4_800L)], marked.Ranges);
    }

    [Fact]
    public void Joins_a_range_that_overlaps_the_last_one_without_shrinking_it()
    {
        var marked = new MarkedRanges();

        marked.Add(1, 0, 64);
        marked.Add(1, 16, 16);
        marked.Add(1, 48, 64);

        Assert.Equal([(1, 0L, 112L)], marked.Ranges);
    }

    [Fact]
    public void Keeps_ranges_with_a_gap_between_them_apart()
    {
        var marked = new MarkedRanges();

        marked.Add(1, 0, 16);
        marked.Add(1, 32, 16);

        Assert.Equal([(1, 0L, 16L), (1, 32L, 16L)], marked.Ranges);
    }

    [Fact]
    public void Keeps_nothing_for_no_bytes()
    {
        var marked = new MarkedRanges();

        marked.Add(1, 64, 0);

        Assert.Empty(marked.Ranges);
    }

    [Fact]
    public void Remove_forgets_only_that_buffers_ranges()
    {
        var marked = new MarkedRanges();
        marked.Add(1, 0, 16);
        marked.Add(2, 0, 16);
        marked.Add(1, 64, 16);

        marked.Remove(1);

        Assert.Equal([(2, 0L, 16L)], marked.Ranges);
    }
}
