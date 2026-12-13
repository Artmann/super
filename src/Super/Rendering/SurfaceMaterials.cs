using System.Numerics;
using Rendition;

namespace Super;

/// <summary>A <see cref="Surface"/>'s own values as a Rendition material, which generated meshes and decals both start from.</summary>
internal static class SurfaceMaterials
{
    /// <summary>A surface's own values as a material, before its textures and shader are found. Below full opacity it's glass.</summary>
    internal static Material MaterialOf(Surface surface) => new()
    {
        BaseColor = new Vector4(surface.Color, Math.Clamp(surface.Opacity, 0f, 1f)),
        Roughness = surface.Roughness,
        Metallic = surface.Metallic,
        Emissive = surface.Emissive,
        Flags = FlagsOf(surface),
        Glass = new MaterialGlass { Ior = surface.Ior, SoftEdge = surface.SoftEdge },
        Translucency = (surface.Foliage ?? new Foliage()).Translucency,
        Wind = surface.Wind,
        Fade = surface.FadeDistance,
    };

    /// <summary>A generated surface's material switches: glass below full opacity, foliage drawn from both sides.</summary>
    internal static MaterialFlags FlagsOf(Surface surface) =>
        (surface.Opacity < 1f ? MaterialFlags.Transparent : 0)
        | (surface.Detail is { Mask: true } ? MaterialFlags.DetailMask : 0)
        | (surface.Foliage is not null ? MaterialFlags.Foliage | MaterialFlags.TwoSided : 0)
        | (surface.Occlusion is { OnUv2: true } ? MaterialFlags.OcclusionOnUv2 : 0)
        | (surface.Shader is { CopiesSceneColor: false } ? MaterialFlags.NoSceneColorCopy : 0)
        | FeatureFlags(surface.Features);

    // Each surface feature and the material flag it sets.
    private static readonly (SurfaceFeatures Feature, MaterialFlags Flag)[] FeatureFlagPairs =
    [
        (SurfaceFeatures.WorldVariation, MaterialFlags.WorldVariation),
        (SurfaceFeatures.Dithered, MaterialFlags.Dithered),
        (SurfaceFeatures.Puddles, MaterialFlags.Puddles),
        (SurfaceFeatures.Outline, MaterialFlags.Outline),
        (SurfaceFeatures.NoDecals, MaterialFlags.NoDecals),
        (SurfaceFeatures.ReflectionSource, MaterialFlags.ReflectionSource),
        (SurfaceFeatures.NoLightShadows, MaterialFlags.NoLightShadows),
        (SurfaceFeatures.OverheadSource, MaterialFlags.OverheadSource),
        (SurfaceFeatures.NoShadows, MaterialFlags.NoShadows),
        (SurfaceFeatures.NoOcclusion, MaterialFlags.NoOcclusion),
    ];

    private static MaterialFlags FeatureFlags(SurfaceFeatures features)
    {
        MaterialFlags flags = 0;
        foreach (var (feature, flag) in FeatureFlagPairs)
        {
            if ((features & feature) != 0)
            {
                flags |= flag;
            }
        }

        return flags;
    }
}
