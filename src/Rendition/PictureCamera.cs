using System.Numerics;

namespace Rendition;

/// <summary>
/// A camera that draws the frame's scene into a picture instead of the window, for <see cref="FrameExtras.Pictures"/>:
/// a screen in the world, a portrait in the interface. The picture is drawn before the window's, so a surface showing
/// it shows this frame's. It draws lit surfaces, decals, glass, particles, the sky, shadows, ambient occlusion, screen-space reflections and
/// anti-aliasing as <see cref="Off"/> and the frame's own switches allow, then its <see cref="Finish"/>. Volumetric
/// fog, fog volumes, volumetric clouds, planar reflections, the lens and the underwater look belong to the
/// window's camera and are never drawn.
/// </summary>
/// <param name="Picture">The picture drawn into, from <see cref="RendererPictures.CreatePicture"/>.</param>
/// <param name="View">World to the camera's own space, where it looks down -z.</param>
/// <param name="Projection">
/// The camera's projection, with reversed depth as <see cref="FrameView.Projection"/> has it, for the picture's shape.
/// </param>
/// <param name="CameraPosition">Where the camera is in the world.</param>
public readonly record struct PictureCamera(TextureHandle Picture, Matrix4x4 View, Matrix4x4 Projection, Vector3 CameraPosition)
{
    /// <summary>
    /// What the picture leaves out besides what the frame's <see cref="FrameView.Off"/> does. Anti-aliasing, the
    /// averaged ambient occlusion and screen-space reflections read the picture's last frame, so they only help a
    /// picture drawn every frame. The default leaves nothing more out.
    /// </summary>
    public RenderEffects Off { get; init; }

    /// <summary>
    /// The picture's own grade, retro pixels and paint. Without one it takes the frame's finish with no vignette, grain
    /// or screen effects, which belong to the window's lens.
    /// </summary>
    public PictureFinish? Finish { get; init; }

    /// <summary>
    /// The layers this camera draws, one bit each: it draws a draw when either has no layers, or they share one. See
    /// <see cref="DrawItem.Layers"/>. Zero, the default, draws every layer.
    /// </summary>
    public uint Layers { get; init; }
}

/// <summary>A picture camera's own finish, for <see cref="PictureCamera.Finish"/>.</summary>
public struct PictureFinish
{
    /// <summary>The grade, exposure, tonemapper, vignette, grain and screen effects.</summary>
    public PostSettings Post;

    /// <summary>Big pixels, fewer shades and a pattern of dots. The default changes nothing.</summary>
    public RetroSettings Retro;

    /// <summary>The oil-paint look. The default paints nothing.</summary>
    public PaintSettings Paint;
}
