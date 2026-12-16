namespace Rendition.Gpu;

/// <summary>What a compiled shader's name, such as <c>tonemap.frag</c>, says about it.</summary>
internal static class ShaderNames
{
    /// <summary>The stage a shader runs in, from the extension of its name.</summary>
    public static ShaderStages StageOf(string name) => Path.GetExtension(name) switch
    {
        ".vert" => ShaderStages.Vertex,
        ".frag" => ShaderStages.Fragment,
        ".comp" => ShaderStages.Compute,
        _ => throw new ArgumentException($"'{name}' is not a .vert, .frag or .comp shader.", nameof(name)),
    };
}
