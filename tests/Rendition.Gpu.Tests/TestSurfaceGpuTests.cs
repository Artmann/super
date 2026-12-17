namespace Rendition.Gpu.Tests;

[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
[Trait("Needs", "Vulkan")]
public sealed class TestSurfaceGpuTests
{
    // xunit makes the shared fixture on a pool thread, which .NET ends once it has had nothing to do for a while.
    [Fact]
    public void A_fixture_still_draws_after_the_thread_that_made_it_has_ended()
    {
        GpuFixture? made = null;
        var maker = new Thread(() => made = new GpuFixture());
        maker.Start();
        maker.Join();
        using var fixture = made!;

        fixture.RenderOneFrame([]);

        Assert.Equal(0, fixture.ValidationErrors);
    }
}
