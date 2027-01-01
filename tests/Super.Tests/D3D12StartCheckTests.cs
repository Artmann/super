using Rendition;
using Rendition.Gpu;
using Rendition.Gpu.D3D12;

namespace Super.Tests;

public sealed class D3D12StartCheckTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("super-dxil-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void A_shader_without_its_dxil_stops_direct3d12_starting()
    {
        Touch("tonemap.frag.spv", "tonemap.frag.dxil", "sky.frag.spv");

        var error = Assert.Throws<GpuStartException>(() => D3D12Shaders.CheckBuilt(_folder));

        Assert.Equal("sky.frag.dxil is missing; rebuild the game with the Vulkan SDK's dxc.", error.Message);
    }

    [Fact]
    public void Shaders_a_project_lists_as_vulkan_only_and_layouts_need_no_dxil()
    {
        Touch("tonemap.frag.spv", "tonemap.frag.dxil", "tonemap.frag.layout.spv", "bake_direct.comp.spv",
            "probe_capture.vert.spv", "rain_trace.comp.spv");
        // Rendition's list, and a game's own, as the build writes them.
        File.WriteAllLines(Path.Combine(_folder, "Rendition.vulkan-only"), ["bake_direct.comp", "probe_capture.vert"]);
        File.WriteAllLines(Path.Combine(_folder, "Rain.vulkan-only"), ["rain_trace.comp"]);

        D3D12Shaders.CheckBuilt(_folder);
    }

    [Fact]
    public void A_shader_no_list_names_still_needs_its_dxil()
    {
        Touch("bake_direct.comp.spv", "bake_sky.comp.spv");
        File.WriteAllLines(Path.Combine(_folder, "Rendition.vulkan-only"), ["bake_direct.comp"]);

        var error = Assert.Throws<GpuStartException>(() => D3D12Shaders.CheckBuilt(_folder));

        Assert.Equal("bake_sky.comp.dxil is missing; rebuild the game with the Vulkan SDK's dxc.", error.Message);
    }

    [Fact]
    public void A_missing_shaders_folder_stops_direct3d12_starting()
    {
        string missing = Path.Combine(_folder, "shaders");

        var error = Assert.Throws<GpuStartException>(() => D3D12Shaders.CheckBuilt(missing));

        Assert.Equal($"The shaders folder {missing} is missing; rebuild the game.", error.Message);
    }

    [Theory]
    [InlineData(unchecked((int)0x887A0005), "DXGI_ERROR_DEVICE_REMOVED")]
    [InlineData(unchecked((int)0x887A0006), "DXGI_ERROR_DEVICE_HUNG")]
    [InlineData(unchecked((int)0x887A0007), "DXGI_ERROR_DEVICE_RESET")]
    public void A_lost_device_exits_as_a_lost_gpu(int result, string code)
    {
        var error = Assert.Throws<GpuLostException>(() => D3D12Errors.Check(result, "present"));

        Assert.Equal("The GPU stopped responding on Direct3D 12.", error.Message);
        Assert.Equal(code, error.Code);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(unchecked((int)0x887A0020), "DXGI_ERROR_DRIVER_INTERNAL_ERROR")]
    [InlineData(unchecked((int)0x8007000E), "E_OUTOFMEMORY")]
    [InlineData(unchecked((int)0x80004005), "0x80004005")]
    public void The_reason_a_device_was_lost_has_a_name(int result, string? reason) =>
        Assert.Equal(reason, D3D12Errors.LostReason(result));

    [Fact]
    public void Another_failure_says_what_failed()
    {
        var error = Assert.Throws<InvalidOperationException>(() => D3D12Errors.Check(unchecked((int)0x80070057), "make a buffer"));

        Assert.Equal("Direct3D 12 couldn't make a buffer (0x80070057).", error.Message);
    }

    private void Touch(params string[] names)
    {
        foreach (string name in names)
        {
            File.WriteAllBytes(Path.Combine(_folder, name), []);
        }
    }
}
