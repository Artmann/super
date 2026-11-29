namespace Rendition.Gpu;

/// <summary>The shader stages that see one entry of a group layout.</summary>
[Flags]
internal enum ShaderStages
{
    None = 0,
    Vertex = 1,
    Fragment = 2,
    Compute = 4,
}

/// <summary>
/// One entry of a group layout, as WebGPU's <c>GPUBindGroupLayoutEntry</c> is: the <see cref="Binding"/> number in its
/// group, what kind of resource it holds, and the stages that see it. Bind groups made from the layout fill it by
/// <see cref="Name"/>, which is the name the shaders give it, as <see cref="Bind"/> names it.
/// </summary>
internal readonly record struct GroupEntry(string Name, int Binding, ResourceKind Kind, ShaderStages Visibility, int Count = 1);
