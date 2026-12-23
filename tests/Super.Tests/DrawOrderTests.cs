using Rendition;
using Rendition.Passes;

namespace Super.Tests;

public sealed class DrawOrderTests
{
    [Fact]
    public void Grouping_a_crowd_reuses_scratch_space_and_keeps_every_skin_separate()
    {
        const int count = 2000;
        var draws = new DrawItem[count];
        var order = Enumerable.Range(0, count).ToArray();
        var batches = new List<DrawBatch>(count);
        for (int i = 0; i < count; i++)
        {
            draws[i] = default(DrawItem) with { Bones = new BoneRange(i * 3, 3) };
        }

        DrawOrder.Group(draws, order, batches);
        long before = GC.GetAllocatedBytesForCurrentThread();
        DrawOrder.Group(draws, order, batches);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.Equal(count, batches.Count);
        Assert.Equal(Enumerable.Range(0, count), order.Order());
        for (int i = 0; i < count; i++)
        {
            Assert.Equal(new DrawBatch(i, 1), batches[i]);
        }
    }
}
