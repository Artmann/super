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
    public void Vulkan_only_shaders_and_layouts_need_no_dxil()
    {
        Touch("tonemap.frag.spv", "tonemap.frag.dxil", "tonemap.frag.layout.spv", "bake_direct.comp.spv",
            "probe_trace.comp.spv", "trace_debug.comp.spv", "probe_capture.vert.spv");

        D3D12Shaders.CheckBuilt(_folder);
    }

    [Fact]
    public void A_missing_shaders_folder_stops_direct3d12_starting()
    {
        string missing = Path.Combine(_folder, "shaders");

        var error = Assert.Throws<GpuStartException>(() => D3D12Shaders.CheckBuilt(missing));

        Assert.Equal($"The shaders folder {missing} is missing; rebuild the game.", error.Message);
    }

    [Theory]
    [InlineData(unchecked((int)0x887A0005))]
    [InlineData(unchecked((int)0x887A0006))]
    [InlineData(unchecked((int)0x887A0007))]
    public void A_lost_device_exits_as_a_lost_gpu(int result)
    {
        var error = Assert.Throws<GpuLostException>(() => D3D12Errors.Check(result, "present"));

        Assert.Equal("The GPU stopped responding on Direct3D 12.", error.Message);
    }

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
