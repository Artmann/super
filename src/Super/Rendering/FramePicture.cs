using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// The picture a view asks for as Rendition takes it: the finish, the transition, the split, the look's glints, paint and
/// retro pixels, and the light's response.
/// </summary>
internal static class FramePicture
{
    /// <summary>The picture for a view whose finish is <paramref name="post"/>, drawn for a picture this wide over its height.</summary>
    public static PictureSettings Of(View view, PostSettings post, DebugView debugView, float aspect)
    {
        var look = view.Effects.Look.Style;
        return new PictureSettings
        {
            DebugView = debugView,
            Post = post,
            Transition = view.Effects.Transition,
            LensFlare = LookLayer.Flare(view.Lights.LensFlareSettings, look.Light),
            Paint = LookLayer.Paint(view.Effects.Look.Paint, look),
            Retro = look.Retro,
            LightResponse = view.Lights.Response.Value,
            Split = view.Effects.Look.Split is { } split ? Second(split, aspect) : null,
        };
    }

    /// <summary>
    /// The view's matrices for a picture this wide over its height: the camera as the screen shows it, shifted left of
    /// the middle while a split shows, which picking and the world-anchored interface project through too.
    /// </summary>
    public static (Matrix4x4 View, Matrix4x4 Projection) Matrices(View view, float aspect)
    {
        var shot = SplitSums.Shown(view);
        return (Matrix4x4.CreateLookAt(shot.Position, shot.Target, shot.Up), shot.Matrix(aspect));
    }

    /// <summary>The second camera of a split, made for the whole picture's shape, and where the line between the two stands.</summary>
    private static SplitSettings Second(ViewSplit split, float aspect)
    {
        var shot = split.Camera;
        return new SplitSettings
        {
            View = Matrix4x4.CreateLookAt(shot.Position, shot.Target, shot.Up),
            Projection = shot.Matrix(aspect),
            CameraPosition = shot.Eye,
            Edge = split.Edge,
            DividerWidth = split.DividerWidth,
            DividerColor = split.DividerColor.Linear,
        };
    }
}
