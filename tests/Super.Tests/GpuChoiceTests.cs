using Rendition;
using Rendition.Gpu;

namespace Super.Tests;

public class GpuChoiceTests
{
    [Fact]
    public void Auto_on_windows_tries_vulkan_then_direct3d12() =>
        Assert.Equal([GpuBackend.Vulkan, GpuBackend.Direct3D12], GpuChoice.Order(GpuBackend.Auto, isWindows: true, record: null, driver: null));

    [Fact]
    public void Auto_off_windows_tries_only_vulkan() =>
        Assert.Equal([GpuBackend.Vulkan], GpuChoice.Order(GpuBackend.Auto, isWindows: false, record: null, driver: null));

    [Theory]
    [InlineData(GpuBackend.Vulkan)]
    [InlineData(GpuBackend.Direct3D12)]
    public void An_explicit_backend_has_no_fallback(GpuBackend backend) =>
        Assert.Equal([backend], GpuChoice.Order(backend, isWindows: true, record: null, driver: null));

    [Fact]
    public void A_missing_vulkan_loader_falls_back_and_says_why()
    {
        var lines = new List<string>();
        var result = GpuStarter.Start(GpuBackend.Auto, isWindows: true, history: null,
            backend => backend == GpuBackend.Vulkan ? throw new DllNotFoundException("vulkan-1.dll") : "direct3d", lines.Add);
        Assert.Equal(GpuBackend.Direct3D12, result.Backend);
        Assert.Equal("direct3d", result.Start);
        Assert.Equal("Vulkan couldn't start (vulkan-1.dll), so this run draws with Direct3D 12.", Assert.Single(lines));
    }

    [Fact]
    public void A_vulkan_that_cant_make_a_device_falls_back_without_its_full_stop()
    {
        var lines = new List<string>();
        var result = GpuStarter.Start(GpuBackend.Auto, isWindows: true, history: null,
            backend => backend == GpuBackend.Vulkan ? throw new GpuStartException("No GPU supports Vulkan 1.3 with presentation.") : "direct3d",
            lines.Add);
        Assert.Equal(GpuBackend.Direct3D12, result.Backend);
        Assert.Equal("Vulkan couldn't start (No GPU supports Vulkan 1.3 with presentation), so this run draws with Direct3D 12.", Assert.Single(lines));
    }

    [Fact]
    public void A_vulkan_that_starts_is_used_and_says_nothing()
    {
        var lines = new List<string>();
        var result = GpuStarter.Start(GpuBackend.Auto, isWindows: true, history: null, backend => backend.ToString(), lines.Add);
        Assert.Equal(GpuBackend.Vulkan, result.Backend);
        Assert.Equal("Vulkan", result.Start);
        Assert.Empty(lines);
    }

    [Fact]
    public void An_explicit_backend_that_fails_throws_its_own_reason()
    {
        var lines = new List<string>();
        var error = Assert.Throws<DllNotFoundException>(() => GpuStarter.Start<string>(GpuBackend.Vulkan,
            isWindows: true, history: null, _ => throw new DllNotFoundException("vulkan-1.dll"), lines.Add));
        Assert.Equal("vulkan-1.dll", error.Message);
        Assert.Empty(lines);
    }

    [Fact]
    public void Auto_off_windows_throws_vulkans_own_reason()
    {
        var error = Assert.Throws<GpuStartException>(() => GpuStarter.Start<string>(GpuBackend.Auto, isWindows: false, history: null,
            _ => throw new GpuStartException("No GPU supports Vulkan 1.3 with presentation."), _ => { }));
        Assert.Equal("No GPU supports Vulkan 1.3 with presentation.", error.Message);
    }

    [Fact]
    public void When_every_backend_fails_the_error_names_each_reason()
    {
        var lines = new List<string>();
        var vulkan = new DllNotFoundException("vulkan-1.dll");
        var error = Assert.Throws<GpuStartException>(() => GpuStarter.Start<string>(GpuBackend.Auto, isWindows: true, history: null,
            backend => backend == GpuBackend.Vulkan ? throw vulkan : throw new GpuStartException("Direct3D 12 isn't built yet."), lines.Add));
        Assert.Equal("Vulkan couldn't start (vulkan-1.dll). Direct3D 12 couldn't start (Direct3D 12 isn't built yet).", error.Message);
        Assert.Same(vulkan, error.InnerException);
        Assert.Empty(lines);
    }

    [Fact]
    public void A_bug_in_vulkan_is_thrown_rather_than_hidden_by_the_fallback()
    {
        var error = Assert.Throws<ArgumentException>(() => GpuStarter.Start<string>(GpuBackend.Auto, isWindows: true, history: null,
            backend => backend == GpuBackend.Vulkan ? throw new ArgumentException("A bug.") : "direct3d", _ => { }));
        Assert.Equal("A bug.", error.Message);
    }
}
