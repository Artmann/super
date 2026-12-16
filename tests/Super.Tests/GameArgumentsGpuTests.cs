using Rendition;

namespace Super.Tests;

public class GameArgumentsGpuTests
{
    [Theory]
    [InlineData("auto", GpuBackend.Auto)]
    [InlineData("vulkan", GpuBackend.Vulkan)]
    [InlineData("d3d12", GpuBackend.Direct3D12)]
    public void Gpu_flag_picks_the_backend(string text, GpuBackend expected) =>
        Assert.Equal(expected, GameArguments.Parse(["--gpu", text]).Gpu);

    [Fact]
    public void Gpu_flag_explains_an_unknown_backend()
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--gpu", "dx11"]));
        Assert.Equal("--gpu takes auto, vulkan or d3d12, not \"dx11\".", error.Message);
    }

    [Fact]
    public void No_gpu_flag_leaves_the_choice_to_the_profile() => Assert.Null(GameArguments.Parse([]).Gpu);

    [Theory]
    [InlineData(GpuBackend.Auto, "auto")]
    [InlineData(GpuBackend.Vulkan, "vulkan")]
    [InlineData(GpuBackend.Direct3D12, "d3d12")]
    public void Each_backend_is_named_as_the_flag_reads_it(GpuBackend backend, string name) =>
        Assert.Equal(name, GpuBackends.Name(backend));

    [Theory]
    [InlineData(GpuBackend.Vulkan, "Vulkan")]
    [InlineData(GpuBackend.Direct3D12, "Direct3D 12")]
    [InlineData(GpuBackend.WebGpu, "WebGPU")]
    public void Each_backend_has_a_title_for_sentences_and_the_stats_panel(GpuBackend backend, string title) =>
        Assert.Equal(title, GpuBackends.Title(backend));

    [Fact]
    public void The_gpu_flag_cant_ask_for_the_browsers_webgpu()
    {
        var error = Assert.Throws<ArgumentException>(() => GameArguments.Parse(["--gpu", "webgpu"]));
        Assert.Equal("--gpu takes auto, vulkan or d3d12, not \"webgpu\".", error.Message);
    }

    [Fact]
    public void Direct3D12_off_Windows_says_to_pick_another_backend()
    {
        var error = Assert.Throws<PlatformNotSupportedException>(() => GpuChoice.Check(GpuBackend.Direct3D12, isWindows: false));
        Assert.Equal("Direct3D 12 needs Windows; pick --gpu vulkan or auto on this machine.", error.Message);
    }

    [Theory]
    [InlineData(GpuBackend.Auto, false)]
    [InlineData(GpuBackend.Vulkan, false)]
    [InlineData(GpuBackend.Auto, true)]
    [InlineData(GpuBackend.Vulkan, true)]
    [InlineData(GpuBackend.Direct3D12, true)]
    public void Every_other_choice_starts(GpuBackend backend, bool isWindows) => GpuChoice.Check(backend, isWindows);
}
