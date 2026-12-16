namespace Rendition.Gpu.D3D12;

/// <summary>A shader as Direct3D 12 keeps it: its compiled DXIL, and the layout its bindings are named by.</summary>
internal sealed record D3D12Shader(string Name, ShaderLayout Layout, ShaderStages Stage, byte[] Code);

/// <summary>
/// The backend's shaders, read from a shaders folder. Direct3D 12 has no shader objects, so a shader is its DXIL, which
/// a pipeline takes when it's made. The build writes <c>name.ext.dxil</c> beside each desktop <c>name.ext.spv</c>, and
/// the layout comes from the same <c>name.ext.layout.spv</c> Vulkan reads, so both backends bind by the same names.
/// See "Direct3D 12" in docs/design/gpu-layer.md.
/// </summary>
internal sealed class D3D12Shaders(string folder)
{
    private const uint ContainerMagic = 0x43425844; // "DXBC", which DXIL containers start with too.

    private readonly IdTable<D3D12Shader> _shaders = new();

    /// <summary>The shaders folder beside the game, where the build puts them.</summary>
    public static string GameFolder => Path.Combine(AppContext.BaseDirectory, "shaders");

    /// <summary>
    /// The shader <paramref name="name"/>, such as <c>tonemap.frag</c>. A missing <c>.dxil</c> throws
    /// <see cref="GpuStartException"/>, as the game was built without the Direct3D 12 pass.
    /// </summary>
    public ShaderId Create(string name)
    {
        var stage = ShaderNames.StageOf(name);
        string path = Path.Combine(folder, name + ".dxil");
        if (!File.Exists(path))
        {
            throw new GpuStartException($"{name}.dxil is missing; rebuild the game with the Vulkan SDK's dxc.");
        }

        byte[] code = File.ReadAllBytes(path);
        if (code.Length < 32 || BitConverter.ToUInt32(code, 0) != ContainerMagic)
        {
            throw new InvalidDataException($"{name}.dxil isn't compiled DXIL; rebuild the game with the Vulkan SDK's dxc.");
        }

        var layout = ShaderLayout.FromSpirv(File.ReadAllBytes(Path.Combine(folder, name + ".layout.spv")));
        return new ShaderId(_shaders.Add(new D3D12Shader(name, layout, stage, code)));
    }
}
