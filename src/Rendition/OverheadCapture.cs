using System.Numerics;

namespace Rendition;

/// <summary>
/// A picture of the lit scene taken straight down, for <see cref="FrameExtras.OverheadCapture"/>: the opaque surfaces
/// whose material is marked <see cref="MaterialFlags.OverheadSource"/>, inside the rectangle from <see cref="Min"/> to
/// <see cref="Max"/> on the ground, x and z in metres, between the heights <see cref="Top"/> and <see cref="Bottom"/>.
/// Each is drawn through its own shader and lit by the suns and the point and spot lights, with their shadows and the
/// frame's light limit and daylight fade, but not by the sky. The picture is <see cref="Width"/> by <see cref="Height"/>
/// pixels: x runs along its width and z down its height, so its first pixel is the corner at <see cref="Min"/>.
/// A compute shader reads it the frame after as the <c>sampler2D</c> it names <c>overheadCapture</c>: the colour each
/// surface sends up, and in alpha how high it stands over <see cref="Bottom"/>, in metres, 0 where nothing was drawn.
/// Only its first <see cref="Width"/> by <see cref="Height"/> pixels are the picture; what lies past them is left over
/// from larger ones.
/// </summary>
public readonly record struct OverheadCapture(Vector2 Min, Vector2 Max, float Top, float Bottom, int Width, int Height)
{
    /// <summary>The most pixels a capture has along either side.</summary>
    public const int MaxSize = 4096;

    /// <summary>The name a compute shader gives the picture's <c>sampler2D</c>.</summary>
    public const string TextureName = "overheadCapture";

    /// <summary>Throws for a rectangle or a height range that holds nothing, or a picture too small or too large.</summary>
    public void Check()
    {
        // A number that isn't finite leaves a size or a depth that isn't either.
        var size = Max - Min;
        if (!(size.X > 0f && size.Y > 0f && float.IsFinite(size.X + size.Y)))
        {
            throw new ArgumentException("A capture from above needs a rectangle that reaches further than it starts on x and z.");
        }

        float depth = Top - Bottom;
        if (!(depth > 0f && float.IsFinite(depth)))
        {
            throw new ArgumentException("A capture from above looks down from a top height to a lower bottom height.");
        }

        if (Math.Min(Width, Height) < 1 || Math.Max(Width, Height) > MaxSize)
        {
            throw new ArgumentException($"A capture from above is 1 to {MaxSize} pixels along each side.");
        }
    }

    /// <summary>
    /// The view and projection that look straight down on the rectangle: x to the right of the picture and z down it,
    /// with the top height on the near plane and the bottom on the far one.
    /// </summary>
    internal OverheadCamera Camera()
    {
        var centre = (Min + Max) * 0.5f;
        var size = Max - Min;
        var eye = new Vector3(centre.X, Top, centre.Y);

        // Looking down with -z up the picture puts +x to its right and +z down it, and keeps triangles wound as the
        // camera's view winds them.
        var view = Matrix4x4.CreateLookAt(eye, new Vector3(centre.X, Bottom, centre.Y), new Vector3(0f, 0f, -1f));
        var projection = Projection.OrthographicReversedZ(size.Y, size.X / size.Y, 0f, Top - Bottom);
        return new OverheadCamera(view, projection, eye);
    }
}

/// <summary>The camera of an <see cref="OverheadCapture"/>, looking straight down from <paramref name="Eye"/>.</summary>
internal readonly record struct OverheadCamera(Matrix4x4 View, Matrix4x4 Projection, Vector3 Eye)
{
    public Matrix4x4 ViewProjection => View * Projection;
}
