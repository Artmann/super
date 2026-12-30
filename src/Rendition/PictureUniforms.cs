using System.Numerics;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// A picture camera's frame uniforms: the frame's, once those are whole, with the picture's camera and its history,
/// size, light clusters, finish and only the effects the picture is drawn with.
/// </summary>
internal static class PictureUniforms
{
    /// <summary>
    /// What a picture never draws, whatever its camera asks: what needs a pass the window's camera owns, the window's
    /// depth or its lens.
    /// </summary>
    public const RenderEffects Never =
        RenderEffects.DepthOfField | RenderEffects.MotionBlur | RenderEffects.VolumetricFog | RenderEffects.FogVolumes | RenderEffects.VolumetricClouds
        | RenderEffects.PlanarReflections | RenderEffects.LensFlare | RenderEffects.Underwater;

    /// <summary>
    /// The picture's own settings from the frame's: its camera's finish, or the frame's with no vignette, grain, lens
    /// dirt or screen effects, which belong to the window's lens. No transition, debug view or flare.
    /// </summary>
    public static PictureSettings Settings(in PictureSettings frame, PictureFinish? finish)
    {
        var own = finish ?? new PictureFinish { Post = frame.Post with { Vignette = 0f, Grain = 0f, Lens = frame.Post.Lens with { Dirt = default }, Screen = default } };
        return new PictureSettings { Post = own.Post, Paint = own.Paint, Retro = own.Retro, LightResponse = frame.LightResponse };
    }

    /// <summary>
    /// Turns <paramref name="uniforms"/>, a copy of the frame's, into the picture's, seen by <paramref name="camera"/>
    /// from the picture's targets, its finish's paper read from the renderer's textures. <paramref name="lights"/> is how many point and spot lights the frame's
    /// list holds and the depths the picture's clusters span.
    /// </summary>
    public static void Write(
        ref FrameUniforms uniforms, in FrameView view, in FrameCamera camera, (PictureCameraState State, ResourceTable Textures) from,
        (int Count, float Near, float Far, bool Parallel) lights)
    {
        var picture = from.State;
        var (gBuffer, off, position) = (picture.View.GBuffer, picture.Off, picture.Camera.CameraPosition);
        var extent = gBuffer.Extent;
        var viewProjection = camera.ViewProjection * Matrix4x4.CreateTranslation(camera.Shift.X, camera.Shift.Y, 0f);
        Matrix4x4.Invert(viewProjection, out var inverse);
        bool historyValid = gBuffer.Picture.HistoryReady;
        uniforms.CameraBlock.ViewProjection = viewProjection;
        uniforms.CameraBlock.View = picture.Camera.View;
        uniforms.CameraBlock.InverseViewProjection = inverse;
        uniforms.CameraBlock.PreviousViewProjection = camera.Previous;
        uniforms.CameraBlock.CameraPosition = new Vector4(position, 1f);
        uniforms.CountBlock.FrameNumber = picture.View.Cameras.FrameNumber;
        uniforms.CountBlock.HistoryValid = historyValid ? 1 : 0;
        uniforms.CountBlock.PreviousTime = historyValid ? picture.View.Cameras.PreviousTime : view.Time;
        uniforms.CountBlock.MipBias = off.HasFlag(RenderEffects.AntiAliasing) ? 0f : FrameUniformWriter.TemporalMipBias;
        uniforms.CountBlock.Off = FrameUniformWriter.OffBits(off);
        GradeUniforms.Write(ref uniforms, picture.Settings, off, camera.Shift, from.Textures);

        (uniforms.GradeBlock.HazeOrigin, uniforms.GradeBlock.HazeColor) =
            Haze.Pack(position, view.Background.FadeOrigin, view.Background.FadeColor);
        uniforms.Occlusion = Occlusion.Pack(view.ScreenSpace.Occlusion, view.ScreenSpace.Bounce, off, gBuffer.Occlusion.HistoryReady);
        uniforms.SkyBlock.Fog = Fog.Pack(view.Weather.Fog, off, underwater: false);
        (uniforms.OutlineBlock.Outline, uniforms.OutlineBlock.OutlineFade) = Outlines.Pack(view.ScreenSpace.Outlines, 1f);
        LeaveOutTheWindows(ref uniforms);

        // The sun's cascades are fitted round the window's camera. Where they reach, they shadow the picture too,
        // however far from its own camera that is.
        uniforms.ShadowBlock.ShadowFade.X = float.MaxValue;
        uniforms.ShadowBlock.ShadowFade.Y = float.MaxValue;

        // Every light of the frame's list lights the picture, sorted into clusters of its own.
        uniforms.CountBlock.LocalLightCount = lights.Count;
        uniforms.ClusterBlock.Clusters = new Vector4(lights.Near, lights.Far, lights.Parallel ? 1f : 0f, 0f);
        uniforms.ClusterBlock.Screen = new Vector4(extent.Width, extent.Height, 1f / extent.Width, 1f / extent.Height);
    }

    // The fog's volume, the mirror's picture and the lens are the window camera's, and only that camera is under water.
    // The shaders tell by these fields that there is none, so the window's must not be left in them.
    private static void LeaveOutTheWindows(ref FrameUniforms uniforms)
    {
        uniforms.WeatherBlock.Volumetric = default;
        uniforms.WaterBlock.WaterAbsorption = default;
        uniforms.SurfaceBlock.Mirror = default;
        uniforms.SurfaceBlock.Overhead = default;
        uniforms.ScreenBlock.ScreenLens = default;
    }
}
