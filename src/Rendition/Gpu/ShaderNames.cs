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

    /// <summary>
    /// The name a shader made from code is shown by, <paramref name="name"/> or "Shader code", once its stage is
    /// checked: only vertex and fragment shaders are made from code.
    /// </summary>
    public static string CheckCode(ShaderStages stage, string? name)
    {
        string shown = name ?? "Shader code";
        if (stage is not (ShaderStages.Fragment or ShaderStages.Vertex))
        {
            throw new ArgumentException($"'{shown}' is a {stage} shader, and only vertex and fragment shaders can be made from code.", nameof(stage));
        }

        return shown;
    }
}
