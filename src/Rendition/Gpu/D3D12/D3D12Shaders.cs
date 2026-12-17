namespace Rendition.Gpu.D3D12;

/// <summary>
/// A resource range a shader's DXIL uses, from the container's PSV0 part: its kind as Direct3D 12's runtime numbers it,
/// its register space and the registers it covers. <see cref="Upper"/> is <see cref="uint.MaxValue"/> for an array
/// without a size. <see cref="Dimension"/> is DXIL's resource kind, such as a 2D texture or an array of them, or 0 from a
/// container too old to say.
/// </summary>
internal readonly record struct D3D12Use(int Kind, uint Space, uint Lower, uint Upper, int Dimension = 0)
{
    // DXIL::ResourceKind::Texture2DArray.
    private const int Texture2DArray = 7;

    // PSVResourceType: 6 to 9 are the unordered access views, typed, raw, structured and structured with a counter.
    public bool Writes => Kind is >= 6 and <= 9;

    /// <summary>Whether it reads a 2D texture array, which a plain 2D view's descriptor doesn't match.</summary>
    public bool ReadsArray => Dimension == Texture2DArray && !Writes;

    public bool Covers(uint space, uint register) => Space == space && Lower <= register && register <= Upper;
}

/// <summary>A shader as Direct3D 12 keeps it: its compiled DXIL, the layout its bindings are named by, and the ranges it uses.</summary>
internal sealed record D3D12Shader(string Name, ShaderLayout Layout, ShaderStages Stage, byte[] Code)
{
    public D3D12Use[] Uses { get; } = D3D12Container.Uses(Code);

    /// <summary>Whether the shader writes register <paramref name="register"/> of <paramref name="space"/> as an unordered access view.</summary>
    public bool Writes(uint space, uint register) => Uses.Any(use => use.Writes && use.Covers(space, register));

    /// <summary>Whether the shader reads register <paramref name="register"/> of <paramref name="space"/> as a 2D texture array.</summary>
    public bool ReadsArray(uint space, uint register) => Uses.Any(use => use.ReadsArray && use.Covers(space, register));
}

/// <summary>
/// The backend's shaders, read from a shaders folder. Direct3D 12 has no shader objects, so a shader is its DXIL, which
/// a pipeline takes when it's made. The build writes <c>name.ext.dxil</c> beside each desktop <c>name.ext.spv</c>, and
/// the layout comes from the same <c>name.ext.layout.spv</c> Vulkan reads, so both backends bind by the same names.
/// See "Direct3D 12" in docs/design/gpu-layer.md.
/// </summary>
internal sealed class D3D12Shaders(string folder)
{
    private const uint SpirvMagic = 0x07230203;

    private readonly IdTable<D3D12Shader> _shaders = new();

    /// <summary>The shaders folder beside the game, where the build puts them.</summary>
    public static string GameFolder => Path.Combine(AppContext.BaseDirectory, "shaders");

    public D3D12Shader this[ShaderId id] => _shaders[id.Value];

    /// <summary>
    /// Throws <see cref="GpuStartException"/> naming the first desktop shader in <paramref name="folder"/> without the
    /// <c>.dxil</c> the build writes beside it, so a game built without the Direct3D 12 pass refuses to start on it before
    /// a device is made, and <see cref="GpuBackend.Auto"/> stays on Vulkan, rather than failing once a pass asks for it.
    /// The shaders only Vulkan runs are left out: those each project lists as <c>VulkanOnlyShader</c>, which the build
    /// writes to <c>project.vulkan-only</c> in the folder, one a line.
    /// </summary>
    public static void CheckBuilt(string folder)
    {
        if (!Directory.Exists(folder))
        {
            throw new GpuStartException($"The shaders folder {folder} is missing; rebuild the game.");
        }

        var vulkanOnly = Directory.EnumerateFiles(folder, "*.vulkan-only")
            .SelectMany(File.ReadLines)
            .Select(line => line.Trim())
            .ToHashSet(StringComparer.Ordinal);
        foreach (string path in Directory.EnumerateFiles(folder, "*.spv").Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileNameWithoutExtension(path);
            if (name.EndsWith(".layout", StringComparison.Ordinal) || vulkanOnly.Contains(name))
            {
                continue;
            }

            if (!File.Exists(Path.Combine(folder, name + ".dxil")))
            {
                throw new GpuStartException($"{name}.dxil is missing; rebuild the game with the Vulkan SDK's dxc.");
            }
        }
    }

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
        if (!D3D12Container.IsDxil(code))
        {
            throw new InvalidDataException($"{name}.dxil isn't compiled DXIL; rebuild the game with the Vulkan SDK's dxc.");
        }

        return Add(name, stage, code);
    }

    /// <summary>
    /// A vertex or fragment shader from compiled code, named by <paramref name="name"/>, such as <c>terrain.frag</c>,
    /// whose bindings come from <c>name.layout.spv</c> in the shaders folder. SPIR-V, which Direct3D 12 can't run, stands
    /// for the DXIL the build wrote beside it, <c>name.dxil</c>, so the renderer's loaders that read SPIR-V work on both
    /// backends; without that file it throws <see cref="NotSupportedException"/>.
    /// </summary>
    public ShaderId Create(byte[] code, ShaderStages stage, string? name)
    {
        string shown = ShaderNames.CheckCode(stage, name);

        if (code.Length >= 4 && BitConverter.ToUInt32(code, 0) == SpirvMagic)
        {
            string built = Path.Combine(folder, name + ".dxil");
            if (name is null || !File.Exists(built))
            {
                throw new NotSupportedException(
                    $"'{shown}' is SPIR-V, which Direct3D 12 can't run, and the shaders folder has no DXIL built from it; give it the shader's DXIL.");
            }

            code = File.ReadAllBytes(built);
        }

        if (!D3D12Container.IsDxil(code))
        {
            throw new ArgumentException($"'{shown}' is not compiled DXIL code.", nameof(code));
        }

        if (name is null || !File.Exists(Path.Combine(folder, name + ".layout.spv")))
        {
            throw new NotSupportedException(
                $"Direct3D 12 names a shader's bindings from its .layout.spv in the shaders folder, and '{shown}' has none.");
        }

        return Add(name, stage, code);
    }

    private ShaderId Add(string name, ShaderStages stage, byte[] code)
    {
        var layout = ShaderLayout.FromSpirv(File.ReadAllBytes(Path.Combine(folder, name + ".layout.spv")));
        return new ShaderId(_shaders.Add(new D3D12Shader(name, layout, stage, code)));
    }
}

/// <summary>
/// Reads a DXIL container: a header, then parts, each a four-letter code, a size and its bytes. The PSV0 part lists the
/// resource ranges the shader uses, which tell a storage buffer read through a shader resource view from one written
/// through an unordered access view, as spirv-cross chooses by whether the shader writes it.
/// </summary>
internal static class D3D12Container
{
    private const uint Magic = 0x43425844; // "DXBC", which DXIL containers start with too.
    private const uint Psv0 = 0x30565350; // "PSV0"

    public static bool IsDxil(byte[] code) => code.Length >= 32 && BitConverter.ToUInt32(code, 0) == Magic;

    /// <summary>The resource ranges <paramref name="code"/> uses, or none when it has no PSV0 part.</summary>
    public static D3D12Use[] Uses(byte[] code)
    {
        var bytes = code.AsSpan();
        uint parts = Read(bytes, 28);
        for (int i = 0; i < parts; i++)
        {
            int at = (int)Read(bytes, 32 + i * 4);
            if (Read(bytes, at) == Psv0)
            {
                return Ranges(bytes.Slice(at + 8, (int)Read(bytes, at + 4)));
            }
        }

        return [];
    }

    // PSV0: the runtime info's size and the info, the number of resources, then each resource's entry: its kind, space,
    // and lowest and highest register, then from PSV version 2 on its dimension and flags.
    private static D3D12Use[] Ranges(ReadOnlySpan<byte> part)
    {
        int at = 4 + (int)Read(part, 0);
        int count = (int)Read(part, at);
        if (count == 0)
        {
            return [];
        }

        int size = (int)Read(part, at + 4);
        at += 8;
        var uses = new D3D12Use[count];
        for (int i = 0; i < count; i++, at += size)
        {
            int dimension = size >= 20 ? (int)Read(part, at + 16) : 0;
            uses[i] = new D3D12Use((int)Read(part, at), Read(part, at + 4), Read(part, at + 8), Read(part, at + 12), dimension);
        }

        return uses;
    }

    private static uint Read(ReadOnlySpan<byte> bytes, int at) => BitConverter.ToUInt32(bytes.Slice(at, 4));
}
