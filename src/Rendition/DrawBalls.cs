using System.Numerics;
using System.Runtime.InteropServices;

namespace Rendition;

/// <summary>
/// What every view of a frame needs to know of each draw before it looks at the draw itself, measured once and kept
/// side by side: the ball round it, how much its transform stretches it, and how much of it the frame's fades and ranges keep.
/// None of it depends on the view, and a frame has many: the camera, the sun's cascades and every light's shadow
/// tiles. So a view reads 16 bytes for a draw it can't see, and not the draw.
/// </summary>
internal sealed class DrawBalls
{
    private Vector3[] _halfSizes = [];
    public ReadOnlySpan<Vector3> HalfSizes => _halfSizes.AsSpan(0, _count);

    private Vector4[] _balls = [];
    private Vector4[] _casters = [];
    private float[] _radii = [];
    private float[] _scales = [];
    private int _count;
    private int _casterCount;
    private List<PartDetail> _details = [];

    /// <summary>
    /// Each draw's middle in the world, with its radius in w, grown by as far as the wind can sway it. A draw with no
    /// bounds has its origin and an endless radius, so every view sees it.
    /// </summary>
    public ReadOnlySpan<Vector4> Balls => _balls.AsSpan(0, _count);

    /// <summary>
    /// The balls of the draws that have bounds and cast a shadow, which are the ones the sun's shadows are fitted to.
    /// </summary>
    public ReadOnlySpan<Vector4> Casters => _casters.AsSpan(0, _casterCount);

    /// <summary>Each draw's radius without the wind's sway, which decides how simple a version a view picks.</summary>
    public ReadOnlySpan<float> Radii => _radii.AsSpan(0, _count);

    /// <summary>How much each draw's transform stretches its longest axis.</summary>
    public ReadOnlySpan<float> Scales => _scales.AsSpan(0, _count);

    /// <summary>How much of each draw the frame's fades and ranges keep, for what's seen and for shadows.</summary>
    public DrawKeeps Keeps { get; } = new();

    /// <summary>Whether a draw near swapping to a finer version is drawn as both, cross-fading.</summary>
    public bool Smooth { get; private set; }

    /// <summary>The simpler versions of the draw's part.</summary>
    public DetailLevel[] LevelsOf(in DrawItem draw) => _details[draw.Detail.Index].Levels;

    /// <summary>
    /// Measures a frame's draws. A draw's ball holds all its sway in <paramref name="wind"/>, and with
    /// <paramref name="fades"/> a draw fades out with its distance from the camera. A draw whose material
    /// <paramref name="castsNoShadow"/> names, or that's only for pictures, is left out of <see cref="Casters"/>, and a
    /// draw that's always drawn gets an endless ball.
    /// </summary>
    public void Measure(
        ReadOnlySpan<DrawItem> draws, List<PartDetail> details, WindReach wind = default, FadeRules? fades = null,
        Func<MaterialHandle, bool>? castsNoShadow = null)
    {
        Begin(draws.Length, details);
        Smooth = fades is { Smooth: true };
        var parts = CollectionsMarshal.AsSpan(details);
        int casters = 0;
        for (int i = 0; i < draws.Length; i++)
        {
            ref readonly var draw = ref draws[i];
            if (draw.Detail.Index == 0)
            {
                MeasureUnbounded(i, draw, fades);
                continue;
            }

            ref readonly var part = ref parts[draw.Detail.Index];
            float scale = Scale(draw.Transform);
            var center = Vector3.Transform(part.Center, draw.Transform);
            float radius = (part.Radius + MathF.Abs(draw.Swim.Amplitude)) * scale;

            // The sway is in world metres, so it's added after the scale. Only the test for being seen counts it, so
            // the wind doesn't change which simpler version is picked.
            float sway = wind.Pad(draw.Material);
            var ball = new Vector4(center, radius + sway);

            // A draw that's always drawn gets an endless ball, so every view sees it and none leaves it for being
            // small, but the sun's shadows are still fitted to where it really is.
            _balls[i] = (draw.Marks & DrawMarks.AlwaysDrawn) != 0 ? ball with { W = float.PositiveInfinity } : ball;
            bool shadowed = Keeps.Set(i, draw, fades, center, radius);
            if (shadowed && (draw.Marks & DrawMarks.PicturesOnly) == 0 && (castsNoShadow is null || !castsNoShadow(draw.Material)))
            {
                _casters[casters++] = ball;
            }

            // Project the local box onto each world axis once, shared by every light face.
            // Skinned parts use an expanded sphere because their bind-pose box can be too small.
            var half = part.HalfSize;
            var m = draw.Transform;
            _halfSizes[i] = half == default || draw.Bones != default || !float.IsFinite(_balls[i].W)
                ? default
                : Vector3.Abs(new Vector3(m.M11, m.M12, m.M13)) * half.X
                + Vector3.Abs(new Vector3(m.M21, m.M22, m.M23)) * half.Y
                + Vector3.Abs(new Vector3(m.M31, m.M32, m.M33)) * half.Z
                + new Vector3(MathF.Abs(draw.Swim.Amplitude) * scale + sway + 0.0001f);

            _radii[i] = radius;
            _scales[i] = scale;
        }

        _casterCount = casters;
    }

    // A draw with no bounds: its origin and an endless radius.
    private void MeasureUnbounded(int i, in DrawItem draw, FadeRules? fades)
    {
        var origin = draw.Transform.Translation;
        _balls[i] = new Vector4(origin, float.PositiveInfinity);
        _halfSizes[i] = default;
        _radii[i] = float.PositiveInfinity;
        _scales[i] = 0f;
        Keeps.Set(i, draw, fades, origin, float.PositiveInfinity);
    }

    // Starts a frame of this many draws, with room for each.
    private void Begin(int count, List<PartDetail> details)
    {
        _details = details;
        _count = count;
        Keeps.Begin(count);
        if (_balls.Length >= count)
        {
            return;
        }

        int room = Math.Max(count, _balls.Length * 2);
        _halfSizes = new Vector3[room];
        _balls = new Vector4[room];
        _casters = new Vector4[room];
        _radii = new float[room];
        _scales = new float[room];
    }

    /// <summary>How much a transform stretches its longest axis.</summary>
    public static float Scale(in Matrix4x4 transform) => MathF.Sqrt(MathF.Max(
        new Vector3(transform.M11, transform.M12, transform.M13).LengthSquared(),
        MathF.Max(
            new Vector3(transform.M21, transform.M22, transform.M23).LengthSquared(),
            new Vector3(transform.M31, transform.M32, transform.M33).LengthSquared())));
}
