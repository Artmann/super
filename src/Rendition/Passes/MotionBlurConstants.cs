using System.Runtime.InteropServices;

namespace Rendition.Passes;

/// <summary>What the motion blur shaders are told for a frame. Must match Blur in Shaders/motion_blur.glsl.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MotionBlurConstants
{
    /// <summary>The share of a frame the shutter is open: the shutter angle over 360.</summary>
    public float Shutter;

    /// <summary>The longest streak, in the scene's pixels: two tiles, so half a streak either side of a pixel never reaches past the tiles round its own.</summary>
    public float MaxLength;

    /// <summary>A tile's side, in the scene's pixels: a whole number of the 8-pixel blocks the first pass reduces to.</summary>
    public float TileSize;

    /// <summary>1 to leave the camera's own motion out, so only what moves by itself streaks; 0 otherwise.</summary>
    public float ObjectsOnly;

    public static unsafe uint Size => (uint)sizeof(MotionBlurConstants);

    /// <summary>
    /// The side of a tile for a scene <paramref name="sceneWidth"/> pixels wide: as many 8-pixel blocks as fit in 4% of
    /// the width, and at least one. The longest streak is two tiles, so the blur's reach grows with the picture.
    /// </summary>
    public static int TileFor(int sceneWidth) => Math.Max((int)(sceneWidth * 0.04f / 8f), 1) * 8;

    /// <summary>
    /// The constants for a frame whose scene is <paramref name="sceneWidth"/> by <paramref name="sceneHeight"/> pixels,
    /// or null when no motion blur is drawn: the switch is off, the view turned it off, or its shutter angle is one a
    /// view would refuse, which Rendition used alone takes as no motion blur rather than throwing.
    /// </summary>
    public static MotionBlurConstants? For(in PostSettings post, RenderEffects off, int sceneWidth, int sceneHeight)
    {
        var blur = post.Lens.MotionBlur;
        if (off.HasFlag(RenderEffects.MotionBlur) || blur.Off || !blur.IsValid || sceneWidth <= 0 || sceneHeight <= 0)
        {
            return null;
        }

        float tile = TileFor(sceneWidth);
        return new MotionBlurConstants
        {
            Shutter = SettingsMix.Or(blur.ShutterAngle, MotionBlurSettings.DefaultShutterAngle) / 360f,
            MaxLength = 2f * tile,
            TileSize = tile,
            ObjectsOnly = blur.ObjectsOnly ? 1f : 0f,
        };
    }
}
