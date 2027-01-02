using Rendition.Gpu.D3D12;

namespace Rendition.Gpu.Tests;

/// <summary>The upload pages behind writes on Direct3D 12.</summary>
[Collection(Direct3D12DebugLayerCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class D3D12WritesGpuTests
{
    private const int Pages = 6;

    [WindowsFact]
    public void Pages_a_burst_of_writes_left_are_freed_and_later_writes_still_land()
    {
        using var opened = BackendDevice.OpenDirect3D12();
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var writes = ((D3D12Gpu)device).Native.Resources.Writes;
        var big = device.CreateBuffer(new BufferDescription(D3D12Writes.PageSize, BufferUsage.CopyDestination));
        byte[] page = new byte[D3D12Writes.PageSize];
        for (int i = 0; i < Pages; i++)
        {
            device.WriteBuffer(big, 0, page);
        }

        Assert.Equal(Pages * D3D12Writes.PageSize, writes.PageBytes);

        device.Queue.Flush();

        // One page goes at a time, and two stay for the small writes to come.
        long held = writes.PageBytes;
        for (ulong submit = 0; submit <= D3D12Writes.SubmitsKept + Pages; submit++)
        {
            device.WriteBuffer(big, 0, page.AsSpan(0, 16));
            device.Queue.SubmitNow(_ => { });
            Assert.InRange(held - writes.PageBytes, 0, D3D12Writes.PageSize);
            held = writes.PageBytes;
        }

        Assert.Equal(D3D12Writes.PagesKept * D3D12Writes.PageSize, writes.PageBytes);

        // A page made bigger for one write isn't among those that stay.
        var bigger = device.CreateBuffer(new BufferDescription(2 * D3D12Writes.PageSize, BufferUsage.CopyDestination));
        device.WriteBuffer(bigger, 0, new byte[2 * D3D12Writes.PageSize]);
        Assert.Equal((D3D12Writes.PagesKept + 2) * D3D12Writes.PageSize, writes.PageBytes);
        for (ulong submit = 0; submit <= D3D12Writes.SubmitsKept + 2; submit++)
        {
            device.Queue.SubmitNow(_ => { });
        }

        Assert.Equal(D3D12Writes.PagesKept * D3D12Writes.PageSize, writes.PageBytes);
        device.Destroy(bigger);
        device.Destroy(big);
        Assert.Equal(errors, device.Health.ValidationErrors);
    }
}
