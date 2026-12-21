using System.Globalization;
using Rendition;

namespace Super;

/// <summary>How models are drawn: their detail with distance, how far grass reaches, culling, size culling, the depth-first pass and fading.</summary>
public sealed class GraphicsDrawing
{
    /// <summary>
    /// How long models keep their finer versions as they move away, from 0.5 to 2. At 1 a model switches to a simpler
    /// version once that would stray by a pixel on screen. At 0.5 it may stray by two pixels, so it switches
    /// sooner and fewer triangles are drawn; at 2 it keeps the finer one longer. Shadows follow in step.
    /// </summary>
    public float MeshDetail
    {
        get;
        set => field = value is >= RenderSettings.MinMeshDetail and <= RenderSettings.MaxMeshDetail
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, string.Create(CultureInfo.InvariantCulture,
                $"Mesh detail can be from {RenderSettings.MinMeshDetail} to {RenderSettings.MaxMeshDetail}."));
    } = 1f;

    /// <summary>
    /// How far <see cref="Super.Grass"/> grows from the camera, from 0.25 to 2. At 1 its densest blades reach 16 metres
    /// and its sparsest 120. The blades drawn go as its square, so 0.5 draws about a quarter as many.
    /// <see cref="GraphicsQuality.Low"/> sets 0.5, <see cref="GraphicsQuality.Medium"/> 0.75 and
    /// <see cref="GraphicsQuality.Ultra"/> 1.25.
    /// </summary>
    public float GrassDetail
    {
        get;
        set => field = value is >= RenderSettings.MinGrassDetail and <= RenderSettings.MaxGrassDetail
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, string.Create(CultureInfo.InvariantCulture,
                $"Grass detail can be from {RenderSettings.MinGrassDetail} to {RenderSettings.MaxGrassDetail}."));
    } = 1f;

    /// <summary>
    /// Leaving out models the camera, the sun's cascades and the lights' shadow tiles can't see. Off, every model is drawn
    /// into each of them, which only costs time: it's there to check that culling hides nothing it shouldn't. Every
    /// preset leaves it on.
    /// </summary>
    public bool Culling { get; set; } = true;

    /// <summary>
    /// Leaving out models too small to see: those whose bounds cover fewer than <see cref="SmallestPixels"/> pixels
    /// across in a view, or as many texels in a shadow map. Off, a far pebble is still drawn as a speck, which only
    /// costs time. Things marked <see cref="AlwaysDrawn"/> are never left out. Every preset leaves it on.
    /// </summary>
    public bool SizeCulling { get; set; } = true;

    /// <summary>
    /// The fewest pixels across a model's bounds must cover for a view to draw it, from 0 to 16, with
    /// <see cref="SizeCulling"/>. At 1, the default, only models smaller than a pixel are left out, which nobody sees go.
    /// Larger leaves out more, and small things start to blink out at a distance.
    /// </summary>
    public float SmallestPixels
    {
        get;
        set => field = value is >= 0f and <= RenderSettings.MaxSmallestPixels
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, string.Create(CultureInfo.InvariantCulture,
                $"The smallest pixels can be from 0 to {RenderSettings.MaxSmallestPixels}."));
    } = 1f;

    /// <summary>
    /// Models' own <see cref="VisibilityRange"/>s: a model's own smallest size, which leaves it out sooner than
    /// <see cref="SmallestPixels"/> does, and its shadow range, which ends its shadow before the model itself. Off,
    /// every model goes by <see cref="SmallestPixels"/> alone and casts a shadow wherever it's drawn, which only costs
    /// time. Every preset leaves it on.
    /// </summary>
    public bool VisibilityRanges { get; set; } = true;

    /// <summary>
    /// Far-off places drawn as the one merged model that stands in for their parts, by
    /// <see cref="VisibilityRange.GivesWay"/> and <see cref="VisibilityRange.StandsIn"/>. Off, the parts are drawn at
    /// any distance and the stand-ins never, which only costs time: it's there to see what the merging saves. Every
    /// preset leaves it on.
    /// </summary>
    public bool MergedModels { get; set; } = true;

    /// <summary>
    /// Leaving out what the camera can't see for the things in front of it, such as the rooms behind a wall or the
    /// houses round a corner. Off, everything inside the camera's view is drawn, hidden or not, which only costs time:
    /// it's there to see what it saves. Every preset leaves it on.
    /// </summary>
    public bool OcclusionCulling { get; set; } = true;

    /// <summary>
    /// Models switching to their simpler versions as they move away, as <see cref="MeshDetail"/> tunes. Off, every model
    /// is drawn at full detail at any distance, which only costs time: it's there to check what the simpler versions
    /// change. Every preset leaves it on.
    /// </summary>
    public bool SimplerModels { get; set; } = true;

    /// <summary>
    /// Drawing the depth of large solid surfaces before shading anything, so each pixel is shaded once, by the surface
    /// that shows. Off, surfaces drawn before the ones that hide them are shaded too, which only costs time: it's
    /// there to measure what the extra pass saves. The picture is the same either way, but where two surfaces lie in
    /// the very same plane, where the other of the two may show. Every preset leaves it on.
    /// </summary>
    public bool DepthFirst { get; set; } = true;

    /// <summary>
    /// Things fading out smoothly with distance, from <see cref="Surface.FadeDistance"/> and a model's own fade, models
    /// cross-fading into their simpler versions instead of popping, and glass fading where it meets the ground, from
    /// <see cref="Surface.SoftEdge"/>. Off, a fade is a hard cut halfway through it, a simpler version swaps in at once
    /// and glass ends in a hard line. It costs little: fading things skip the early depth test, and a model near a swap
    /// is drawn twice. Every preset leaves it on.
    /// </summary>
    public bool Fades { get; set; } = true;

    /// <summary>
    /// The most cameras that draw into pictures in one frame, from 0 to 64, with <see cref="DrawsTo"/>. When more are
    /// due, the ones that have waited longest draw and the rest keep what their pictures show until a later frame.
    /// 0 turns picture cameras off, and every picture keeps what it showed last. <see cref="Graphics.Fastest"/> and
    /// <see cref="GraphicsQuality.Low"/> set 2.
    /// </summary>
    public int PictureCameras
    {
        get;
        set => field = value is >= 0 and <= MaxPictureCameras
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, $"Picture cameras can be from 0 to {MaxPictureCameras} a frame.");
    } = DefaultPictureCameras;

    /// <summary>How many cameras draw into pictures in one frame unless the settings say otherwise.</summary>
    internal const int DefaultPictureCameras = 4;

    private const int MaxPictureCameras = 64;

    /// <summary>Takes every setting from <paramref name="other"/>.</summary>
    internal void CopyFrom(GraphicsDrawing other)
    {
        MeshDetail = other.MeshDetail;
        GrassDetail = other.GrassDetail;
        Culling = other.Culling;
        SizeCulling = other.SizeCulling;
        SmallestPixels = other.SmallestPixels;
        VisibilityRanges = other.VisibilityRanges;
        MergedModels = other.MergedModels;
        OcclusionCulling = other.OcclusionCulling;
        SimplerModels = other.SimplerModels;
        DepthFirst = other.DepthFirst;
        Fades = other.Fades;
        PictureCameras = other.PictureCameras;
    }
}
