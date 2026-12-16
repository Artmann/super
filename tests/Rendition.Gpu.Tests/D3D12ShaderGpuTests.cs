using Rendition.Gpu.D3D12;

namespace Rendition.Gpu.Tests;

// The DXIL the build makes, loaded by a Direct3D 12 device on WARP.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class D3D12ShaderGpuTests : IDisposable
{
    private const int Size = 64;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"super-d3d12-shaders-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [WindowsFact]
    [Trait("Speed", "Slow")]
    public void Every_shader_makes_a_shader_on_direct3d12()
    {
        string[] names = Directory.GetFiles(D3D12Shaders.GameFolder, "*.dxil")
            .Select(Path.GetFileNameWithoutExtension)
            .Order(StringComparer.Ordinal)
            .ToArray()!;
        Assert.Contains("tonemap.frag", names);
        Assert.Contains("gbuffer.vert", names);
        Assert.Contains("grass_scatter.comp", names);

        using var window = new GlfwSurface(Size);
        var options = new RendererOptions { Surface = window.Surface, Width = Size, Height = Size, UseWarp = true };
        using var device = D3D12Start.Make(options, window.Surface.Win32Window).Device;

        var ids = names.Select(device.CreateShader).ToHashSet();

        Assert.Equal(names.Length, ids.Count);
    }

    [WindowsFact]
    public void A_shader_made_from_dxil_code_takes_the_layout_of_its_name()
    {
        var shaders = new D3D12Shaders(D3D12Shaders.GameFolder);
        byte[] dxil = File.ReadAllBytes(Path.Combine(D3D12Shaders.GameFolder, "tonemap.frag.dxil"));

        var first = shaders.Create(dxil, ShaderStages.Fragment, "tonemap.frag");
        var second = shaders.Create(dxil, ShaderStages.Fragment, "tonemap.frag");

        Assert.NotEqual(first, second);
    }

    [WindowsFact]
    public void Shader_code_that_direct3d12_cant_run_explains_itself()
    {
        var shaders = new D3D12Shaders(D3D12Shaders.GameFolder);
        byte[] spirv = File.ReadAllBytes(Path.Combine(D3D12Shaders.GameFolder, "tonemap.frag.spv"));
        byte[] dxil = File.ReadAllBytes(Path.Combine(D3D12Shaders.GameFolder, "tonemap.frag.dxil"));

        var fromSpirv = Assert.Throws<NotSupportedException>(() => shaders.Create(spirv, ShaderStages.Fragment, "tonemap.frag"));
        Assert.Equal("'tonemap.frag' is SPIR-V, which Direct3D 12 can't run; give it the shader's DXIL.", fromSpirv.Message);
        var garbage = Assert.Throws<ArgumentException>(() => shaders.Create(new byte[64], ShaderStages.Fragment, null));
        Assert.StartsWith("'Shader code' is not compiled DXIL code.", garbage.Message);
        var unnamed = Assert.Throws<NotSupportedException>(() => shaders.Create(dxil, ShaderStages.Fragment, null));
        Assert.Equal("Direct3D 12 names a shader's bindings from its .layout.spv in the shaders folder, and 'Shader code' has none.",
            unnamed.Message);
        var compute = Assert.Throws<ArgumentException>(() => shaders.Create(dxil, ShaderStages.Compute, "tonemap.frag"));
        Assert.StartsWith("'tonemap.frag' is a Compute shader, and only vertex and fragment shaders can be made from code.", compute.Message);
    }

    [WindowsFact]
    public void A_missing_dxil_explains_itself()
    {
        Directory.CreateDirectory(_folder);
        foreach (string file in Directory.GetFiles(D3D12Shaders.GameFolder))
        {
            File.Copy(file, Path.Combine(_folder, Path.GetFileName(file)));
        }
        File.Delete(Path.Combine(_folder, "tonemap.frag.dxil"));
        var shaders = new D3D12Shaders(_folder);

        shaders.Create("ao.frag");
        var error = Assert.Throws<GpuStartException>(() => shaders.Create("tonemap.frag"));
        Assert.Equal("tonemap.frag.dxil is missing; rebuild the game with the Vulkan SDK's dxc.", error.Message);
    }
}
