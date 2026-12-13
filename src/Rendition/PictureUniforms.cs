using System.Numerics;
using Rendition.Gpu;
using Rendition.Passes;

namespace Rendition;

/// <summary>
/// A picture camera's frame uniforms: the frame's, once those are whole, with the picture's camera, size and light
/// clusters, no history, and only the effects a picture is drawn with.
/// </summary>
internal static class PictureUniforms
{
    /// <summary>
    /// What a picture leaves out besides what the frame does: everything that needs last frame's picture, a pass of
    /// its own or the window's depth. What is left is lit surfaces, the sky, the sun's shadow, bloom and the tonemap.
    /// </summary>
    public const RenderEffects Light =
        RenderEffects.AmbientOcclusion | RenderEffects.ScreenBounce | RenderEffects.OcclusionHistory | RenderEffects.Reflections
        | RenderEffects.AntiAliasing | RenderEffects.DepthOfField | RenderEffects.VolumetricFog | RenderEffects.FogVolumes
        | RenderEffects.VolumetricClouds | RenderEffects.PlanarReflections | RenderEffects.LensFlare | RenderEffects.Paint
        | RenderEffects.Decals | RenderEffects.Underwater;

    /// <summary>
    /// Turns <paramref name="uniforms"/>, a copy of the frame's, into the picture's, for a <paramref name="picture"/>
    /// of a size that leaves some effects out. <paramref name="lights"/> is how many
    /// point and spot lights the frame's list holds and the depths the picture's clusters span.
    /// </summary>
    public static void Write(
        ref FrameUniforms uniforms, in PictureCamera camera, in FrameView view, (GpuExtent Extent, RenderEffects Off) picture,
        (int Count, float Near, float Far, bool Parallel) lights)
    {
        var (extent, off) = picture;
        var viewProjection = camera.View * camera.Projection;
        Matrix4x4.Invert(viewProjection, out var inverse);
        uniforms.CameraBlock.ViewProjection = viewProjection;
        uniforms.CameraBlock.View = camera.View;
        uniforms.CameraBlock.InverseViewProjection = inverse;
        // The picture keeps no history: nothing moved, and nothing is read from last frame.
        uniforms.CameraBlock.PreviousViewProjection = viewProjection;
        uniforms.CameraBlock.CameraPosition = new Vector4(camera.CameraPosition, 1f);
        uniforms.CountBlock.HistoryValid = 0;
        uniforms.CountBlock.PreviousTime = uniforms.CountBlock.Time;
        uniforms.CountBlock.MipBias = 0f;
        uniforms.CountBlock.Off = FrameUniformWriter.OffBits(off);
        uniforms.GradeBlock.Finish = uniforms.GradeBlock.Finish with { Z = 0f, W = 0f };

        (uniforms.GradeBlock.HazeOrigin, uniforms.GradeBlock.HazeColor) =
            Haze.Pack(camera.CameraPosition, view.Background.FadeOrigin, view.Background.FadeColor);
        uniforms.Occlusion = Occlusion.Pack(view.ScreenSpace.Occlusion, view.ScreenSpace.Bounce, off, historyValid: false);
        uniforms.SkyBlock.Fog = Fog.Pack(view.Weather.Fog, off, underwater: false);
        (uniforms.OutlineBlock.Outline, uniforms.OutlineBlock.OutlineFade) = Outlines.Pack(view.ScreenSpace.Outlines, 1f);
        // The lens belongs to the window's camera.
        uniforms.ScreenBlock.ScreenLens = default;
        uniforms.SurfaceBlock.Overhead = default;

        // The sun's cascades are fitted round the window's camera. Where they reach, they shadow the picture too,
        // however far from its own camera that is.
        uniforms.ShadowBlock.ShadowFade.X = float.MaxValue;
        uniforms.ShadowBlock.ShadowFade.Y = float.MaxValue;

        // Every light of the frame's list lights the picture, sorted into clusters of its own.
        uniforms.CountBlock.LocalLightCount = lights.Count;
        uniforms.ClusterBlock.Clusters = new Vector4(lights.Near, lights.Far, lights.Parallel ? 1f : 0f, 0f);
        uniforms.ClusterBlock.Screen = new Vector4(extent.Width, extent.Height, 1f / extent.Width, 1f / extent.Height);
    }
}
