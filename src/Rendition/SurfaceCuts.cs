namespace Rendition;

/// <summary>
/// The parts of the surface shaders, which a pipeline keeps or leaves out. Each is a specialization constant in
/// Shaders/surface_cuts.glsl, whose ids follow the bits here.
/// </summary>
[Flags]
internal enum SurfaceParts : uint
{
    None = 0,
    CutOuts = 1u << 0,
    HeightMaps = 1u << 1,
    WearAndDirt = 1u << 2,
    Puddles = 1u << 3,
    All = (1u << 4) - 1,
}

/// <summary>
/// Which parts the surface shaders are built with for a frame. Cut-outs aren't the frame's: every mix has pipelines
/// with them and without, for materials with holes and without. The rest go where a switched-off effect leaves them
/// nothing to do, so a surface draws the same with them or without.
/// </summary>
internal static class SurfaceCuts
{
    /// <summary>How many parts there are, one specialization constant each.</summary>
    public const int Count = 4;

    /// <summary>The parts a frame that leaves out <paramref name="off"/> needs, cut-outs always among them.</summary>
    public static SurfaceParts Kept(RenderEffects off)
    {
        var kept = SurfaceParts.All;
        ShaderParts.Cut(ref kept, SurfaceParts.HeightMaps, off.HasFlag(RenderEffects.HeightMaps));
        ShaderParts.Cut(ref kept, SurfaceParts.WearAndDirt, off.HasFlag(RenderEffects.WearAndDirt));
        ShaderParts.Cut(ref kept, SurfaceParts.Puddles, off.HasFlag(RenderEffects.Puddles));
        return kept;
    }

    /// <summary>The specialization constants for <paramref name="kept"/>: 1 for a part kept and 0 for one left out, by id.</summary>
    public static uint[] Constants(SurfaceParts kept) => ShaderParts.Constants((uint)kept, Count);
}
