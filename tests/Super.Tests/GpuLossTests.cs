using Rendition;

namespace Super.Tests;

public class GpuLossTests
{
    private static readonly GpuInfo Info = new("Test GPU", GpuKind.Discrete, 1L << 33, CanTrace: false, GpuBackend.Direct3D12) { DriverVersion = "32.0.15.6094" };

    [Fact]
    public void Reads_as_one_line_with_the_code_reason_gpu_and_driver()
    {
        var loss = new GpuLoss(Info, new GpuLostException("Direct3D 12", "DXGI_ERROR_DEVICE_REMOVED"), "DXGI_ERROR_DEVICE_HUNG");

        Assert.Equal(
            "The GPU stopped responding on Direct3D 12. (DXGI_ERROR_DEVICE_REMOVED, reason DXGI_ERROR_DEVICE_HUNG; Test GPU, driver 32.0.15.6094)",
            loss.ToString());
    }

    [Fact]
    public void Leaves_out_a_reason_and_a_driver_it_does_not_know()
    {
        var loss = new GpuLoss(Info with { DriverVersion = "" }, new GpuLostException(), DriverReason: null);

        Assert.Equal("The GPU stopped responding on Vulkan. (VK_ERROR_DEVICE_LOST; Test GPU)", loss.ToString());
    }

    [Fact]
    public void The_gpu_service_says_all_the_window_told_it()
    {
        var gpu = new Gpu();
        Assert.Equal("", gpu.Info.DriverVersion);
        var info = Info with { NoWireframeReason = "no fillModeNonSolid" };

        gpu.Fill(info);

        Assert.Equal(info, gpu.Info);
    }

    [Fact]
    public void Hands_itself_to_the_game()
    {
        var loss = new GpuLoss(Info, new GpuLostException(), DriverReason: null);
        GpuLoss? told = null;
        var errors = new StringWriter();

        loss.Tell(heard => told = heard, errors);

        Assert.Same(loss, told);
        Assert.Equal("", errors.ToString());
    }

    [Fact]
    public void An_error_from_the_game_is_written_rather_than_thrown()
    {
        var loss = new GpuLoss(Info, new GpuLostException(), DriverReason: null);
        var errors = new StringWriter();

        loss.Tell(_ => throw new IOException("the disk is full"), errors);

        Assert.StartsWith("OnGpuLost failed: System.IO.IOException: the disk is full", errors.ToString(), StringComparison.Ordinal);
    }
}
