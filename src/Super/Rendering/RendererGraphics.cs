using Rendition;

namespace Super;

/// <summary>Hands a game's <see cref="Graphics"/> to the renderer that draws it: the window's, or an inner game's.</summary>
internal static class RendererGraphics
{
    /// <summary>
    /// Sets the renderer's settings for the next frame from the graphics settings as they are now. See
    /// <see cref="WindowFrames.RendererSettings"/> for what each becomes.
    /// </summary>
    public static void Apply(SceneRenderer scene, Graphics graphics, bool hidden, bool takingShot = false, DebugView commandLineDebugView = DebugView.None)
    {
        var settings = scene.Renderer.Settings;
        (scene.Off, settings.Vsync, settings.ShadowResolution, settings.MaxShadowCascades, settings.MeshDetailScale, settings.GrassDetail,
            settings.RenderScale, settings.Upscaler, settings.ProbeQuality, settings.ReflectionResolution,
            settings.OcclusionResolution, settings.VolumetricFogCellSize, settings.VolumetricFogSlices, scene.DebugView) =
            WindowFrames.RendererSettings(graphics, hidden, takingShot, commandLineDebugView, scene.Renderer.Gpu.CanTrace,
                scene.Renderer.Gpu.NoWireframeReason is null);
        scene.PictureCameras = graphics.Drawing.PictureCameras;
        scene.Items.LensDirt = graphics.Picture.LensDirt;
        settings.RayReflections = graphics.Lighting.RayReflections;
        scene.Items.FogScattering = graphics.Atmosphere.FogScattering;
        settings.SmallestPixels = graphics.Drawing.SmallestPixels;
        settings.LocalLightResolution = graphics.Lighting.LocalLightResolution;
    }
}
