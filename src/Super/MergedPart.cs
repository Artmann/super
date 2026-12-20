using System.Numerics;

namespace Super;

/// <summary>
/// One model placed in a merged mesh: see <see cref="ContentModels.Merged"/>.
/// </summary>
/// <param name="Model">A cooked model or a mesh made in code. The built-in shapes can't be merged.</param>
/// <param name="Transform">Where it stands in the merged mesh's own space.</param>
/// <param name="Tint">Multiplies the part's colour, as a draw's tint does. Null for none.</param>
public readonly record struct MergedPart(ModelRef Model, Transform Transform, Vector3? Tint = null);

/// <summary>How <see cref="ContentModels.Merged"/> builds its mesh.</summary>
public sealed record MergeOptions
{
    /// <summary>
    /// How many grid cells span each part's longest side when its vertices are merged, before the parts are joined.
    /// Fewer cells leave fewer triangles and a rougher shape. 0 keeps every triangle.
    /// </summary>
    public int Divisions { get; init; } = 12;

    /// <summary>The merged surface's roughness. The parts' own roughness, metal and textures aren't kept.</summary>
    public float Roughness { get; init; } = 0.8f;
}
