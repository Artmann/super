using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// Where the picture is taken from. Keep one in your game so Update can pick with it and
/// Draw can show it. Field of view is the vertical angle in radians. It's a perspective
/// camera unless <see cref="Size"/> is set, which <see cref="Orthographic"/> does for you.
/// </summary>
[SceneComponent]
public readonly record struct Camera(Vector3 Position, Vector3 Target, [DegreesInFiles] float FieldOfView = MathF.PI / 4f)
{
    /// <summary>How far past the camera an orthographic view reaches unless it sets <see cref="Reach"/>.</summary>
    public const float OrthographicReach = 10000f;

    internal const float NearPlane = 0.1f;
    private const float NearlyVertical = 0.9999f;
    private const float EyeScreensBack = 1000f;

    /// <summary>
    /// How many world units the screen shows from bottom to top. Above zero this camera is
    /// orthographic: things keep their size however far away they are.
    /// </summary>
    public float Size { get; init; }

    /// <summary>
    /// Slides the picture without turning the camera, which makes the view asymmetric. It's
    /// in half screens with y up, so (0.5, 0) puts the target a quarter of the screen right
    /// of the middle. Use it to keep a character clear of a side panel.
    /// </summary>
    public Vector2 Shift { get; init; }

    /// <summary>
    /// Keeps the view at least as wide as on a screen of this shape, width over height. On
    /// a narrower screen, such as a phone held upright, the view grows taller instead of
    /// losing its sides. <c>16f / 9f</c> shows a tall screen everything a widescreen one
    /// shows from side to side. Zero, the default, keeps <see cref="FieldOfView"/> or
    /// <see cref="Size"/> as they are on every screen.
    /// </summary>
    public float WideAs { get; init; }

    /// <summary>
    /// How far an orthographic image moves right and up for each world unit beyond the target.
    /// The target stays at the same pixel. Perspective cameras ignore this setting.
    /// </summary>
    public Vector2 Shear { get; init; }

    /// <summary>
    /// How far past the camera's position an orthographic view reaches, in world units, so it
    /// must cover the distance to everything shown. Depth is spread evenly over it, so a
    /// shorter reach tells apart surfaces that lie closer together. Perspective cameras ignore it.
    /// </summary>
    public float Reach
    {
        get => _reach;
        init => _reach = value > NearPlane
            ? value
            : throw new ArgumentOutOfRangeException(nameof(Reach), value, "Reach must reach past the camera's near plane.");
    }

    private readonly float _reach = OrthographicReach;

    /// <summary>
    /// The layers this camera draws: it draws a model when either has no <see cref="Super.Layers"/>, or they share one.
    /// The default, no layers, draws everything. Shadows, probes and reflections still see every layer.
    /// </summary>
    public Layers Layers { get; init; }

    public bool IsOrthographic => Size > 0f;

    /// <summary>A camera with no perspective, showing this many world units from bottom to top.</summary>
    public static Camera Orthographic(Vector3 position, Vector3 target, float size) =>
        new(position, target) { Size = size };

    /// <summary>Which way is up in the picture. Looking straight down, the top of the screen faces -z.</summary>
    public Vector3 Up
    {
        get
        {
            float vertical = Vector3.Normalize(Target - Position).Y;
            if (MathF.Abs(vertical) < NearlyVertical)
            {
                return Vector3.UnitY;
            }

            return vertical < 0f ? -Vector3.UnitZ : Vector3.UnitZ;
        }
    }

    /// <summary>The line through a pixel. The top left of the screen is zero.</summary>
    public Ray Ray(Vector2 pixel, Vector2 screen)
    {
        var forward = Forward;
        var right = Vector3.Normalize(Vector3.Cross(forward, Up));
        var up = Vector3.Cross(right, forward);

        var shown = Fitted(screen.X / screen.Y);
        float height = IsOrthographic ? shown.Size / 2f : MathF.Tan(shown.FieldOfView / 2f);
        float across = (pixel.X / screen.X * 2f - 1f - Shift.X) * height * (screen.X / screen.Y);
        float above = (1f - pixel.Y / screen.Y * 2f - Shift.Y) * height;
        var sideways = right * across + up * above;
        if (!IsOrthographic)
        {
            return new Ray(Position, Vector3.Normalize(forward + sideways));
        }

        var slope = right * Shear.X + up * Shear.Y;
        return new Ray(Position + sideways + slope * Vector3.Distance(Position, Target),
            Vector3.Normalize(forward - slope));
    }

    /// <summary>
    /// Where a point in the world shows on a screen of this size, in pixels with the top left at zero, or null when
    /// it's behind the camera. It's the other way round from <see cref="Ray"/>. A point off the sides still has a
    /// place, outside the screen.
    /// </summary>
    public Vector2? Pixel(Vector3 point, Vector2 screen)
    {
        var seen = Matrix4x4.CreateLookAt(Position, Target, Up) * Matrix(screen.X / screen.Y);
        var clip = Vector4.Transform(new Vector4(point, 1f), seen);
        // With reversed depth, a point nearer than the near plane has a depth past its w.
        if (clip.W <= 0f || clip.Z > clip.W)
        {
            return null;
        }

        // The projection already turns y downwards, as the screen counts it.
        return new Vector2((clip.X / clip.W + 1f) * 0.5f * screen.X, (clip.Y / clip.W + 1f) * 0.5f * screen.Y);
    }

    /// <summary>A camera part way between two others. Between kinds, it's whichever is nearer.</summary>
    public static Camera Lerp(in Camera from, in Camera to, float amount)
    {
        var moved = new Camera(
            Vector3.Lerp(from.Position, to.Position, amount),
            Vector3.Lerp(from.Target, to.Target, amount),
            float.Lerp(from.FieldOfView, to.FieldOfView, amount))
        {
            Shift = Vector2.Lerp(from.Shift, to.Shift, amount),
            WideAs = float.Lerp(from.WideAs, to.WideAs, amount),
            Shear = Vector2.Lerp(from.Shear, to.Shear, amount),
            Reach = float.Lerp(from.Reach, to.Reach, amount),
            Layers = amount < 0.5f ? from.Layers : to.Layers,
        };

        if (from.IsOrthographic != to.IsOrthographic)
        {
            var near = amount < 0.5f ? from : to;
            return moved with { Size = near.Size, Shear = near.Shear, Reach = near.Reach };
        }

        return moved with { Size = float.Lerp(from.Size, to.Size, amount) };
    }

    /// <summary>The renderer's projection for a screen of this shape.</summary>
    internal Matrix4x4 Matrix(float aspect)
    {
        var shown = Fitted(aspect);
        if (!IsOrthographic)
        {
            return Projection.PerspectiveInfiniteReversedZ(shown.FieldOfView, aspect, NearPlane, Shift);
        }

        var projection = Projection.OrthographicReversedZ(shown.Size, aspect, NearPlane, Reach, Shift);
        float depth = Vector3.Distance(Position, Target);
        projection.M31 = -Shear.X * projection.M11;
        projection.M32 = -Shear.Y * projection.M22;
        projection.M41 += projection.M31 * depth;
        projection.M42 += projection.M32 * depth;
        return projection;
    }

    /// <summary>
    /// This camera as it shows on a screen of this shape: taller when the screen is
    /// narrower than <see cref="WideAs"/>, so the view keeps its width.
    /// </summary>
    internal Camera Fitted(float aspect)
    {
        if (WideAs <= 0f || aspect >= WideAs)
        {
            return this;
        }

        float taller = WideAs / aspect;
        return IsOrthographic
            ? this with { Size = Size * taller }
            : this with { FieldOfView = 2f * MathF.Atan(MathF.Tan(FieldOfView / 2f) * taller) };
    }

    /// <summary>
    /// Where shading looks from. An orthographic view has no eye, so this one sits so far
    /// behind that its rays are as good as parallel, and no shader has to know the difference.
    /// </summary>
    internal Vector3 Eye
    {
        get
        {
            if (!IsOrthographic)
            {
                return Position;
            }

            float back = MathF.Max(Size, 1f) * EyeScreensBack;
            if (Shear == Vector2.Zero)
            {
                return Position - Forward * back;
            }

            var centered = this with { Shift = Vector2.Zero };
            var ray = centered.Ray(new Vector2(0.5f, 0.5f), Vector2.One);
            return ray.Origin - ray.Direction * back;
        }
    }

    /// <summary>How far shadows should reach. An orthographic view shows everything at once, so it can't be less than the view.</summary>
    internal float ShadowRadius(float asked, float aspect) => MathF.Max(asked, Fitted(aspect).Size * MathF.Max(aspect, 1f));

    internal Vector3 Forward => Vector3.Normalize(Target - Position);
}

/// <summary>A line starting at a point. Direction must be one unit long, as a camera's rays are.</summary>
public readonly record struct Ray(Vector3 Origin, Vector3 Direction)
{
    /// <summary>Where the line meets level ground at a height, or nothing if it never reaches it.</summary>
    public Vector3? Ground(float height = 0f)
    {
        float along = (height - Origin.Y) / Direction.Y;
        if (Direction.Y == 0f || along < 0f)
        {
            return null;
        }

        return Origin + Direction * along;
    }

    /// <summary>How far along the line a ball starts, or nothing if the line misses it.</summary>
    public float? HitsBall(Vector3 center, float radius)
    {
        var toCenter = center - Origin;
        float closest = Vector3.Dot(toCenter, Direction);
        float missBy = toCenter.LengthSquared() - closest * closest;
        if (missBy > radius * radius)
        {
            return null;
        }

        float inside = MathF.Sqrt(radius * radius - missBy);
        if (closest + inside < 0f)
        {
            return null;
        }

        return MathF.Max(closest - inside, 0f);
    }

    /// <summary>How far along the line a box lined up with the axes starts, or nothing if the line misses it.</summary>
    public float? HitsBox(Vector3 min, Vector3 max)
    {
        var first = (min - Origin) / Direction;
        var second = (max - Origin) / Direction;
        var near = Vector3.Min(first, second);
        var far = Vector3.Max(first, second);
        float enter = MathF.Max(MathF.Max(near.X, near.Y), near.Z);
        float leave = MathF.Min(MathF.Min(far.X, far.Y), far.Z);

        // Written this way round so a line lying exactly in a face, which divides zero by
        // zero, counts as a miss.
        if (!(enter <= leave) || leave < 0f)
        {
            return null;
        }

        return MathF.Max(enter, 0f);
    }
}

/// <summary>Circles a target at a distance, for looking around something. Keep one in your game.</summary>
public sealed class OrbitCamera : CameraRig
{
    /// <summary>The angle around the target, in radians.</summary>
    [DegreesInFiles]
    public float Yaw { get; set; }

    /// <summary>How high above the target, in radians.</summary>
    [DegreesInFiles]
    public float Pitch { get; set; } = 0.6f;

    public float Distance { get; set; } = 10f;

    public float MinDistance { get; set; } = 1f;

    public float MaxDistance { get; set; } = 1000f;

    [DegreesInFiles]
    public float FieldOfView { get; set; } = MathF.PI / 4f;

    /// <summary>Turns by these angles in radians, as in <c>orbit.Turn(input.Mouse.Delta * 0.005f)</c>.</summary>
    public void Turn(Vector2 angles)
    {
        Yaw -= angles.X;
        Pitch = Math.Clamp(Pitch + angles.Y, -CameraTurn.PitchLimit, CameraTurn.PitchLimit);
    }

    /// <summary>Moves in by this many wheel notches, as in <c>orbit.Zoom(input.Mouse.Scroll)</c>.</summary>
    public void Zoom(float notches) => Distance = Math.Clamp(Distance * MathF.Pow(CameraTurn.ZoomStep, notches), MinDistance, MaxDistance);

    /// <summary>Call once a tick, after turning and zooming.</summary>
    public void Update(Vector3 target) =>
        ShowNext(new Camera(target + CameraTurn.Behind(Yaw, Pitch) * Distance, target, FieldOfView));

    protected internal override void Follow(Vector3 target, float seconds, ICameraObstacles? obstacles) => Update(target);
}

/// <summary>Trails behind a target at a fixed offset, for following a character. Keep one in your game.</summary>
public sealed class FollowCamera : CameraRig
{
    private Vector3 _target;

    /// <summary>Where the camera sits, from the target.</summary>
    public Vector3 Offset { get; set; } = new(0f, 5f, 8f);

    /// <summary>Roughly how many seconds the camera trails by. Zero means none.</summary>
    public float Lag { get; set; } = 0.15f;

    [DegreesInFiles]
    public float FieldOfView { get; set; } = MathF.PI / 4f;

    /// <summary>Call once a tick with where the target is now.</summary>
    public void Update(Vector3 target, float seconds)
    {
        _target = IsPlaced ? Vector3.Lerp(target, _target, CameraTurn.Remaining(seconds, Lag)) : target;
        ShowNext(new Camera(_target + Offset, _target, FieldOfView));
    }

    protected internal override void Follow(Vector3 target, float seconds, ICameraObstacles? obstacles) => Update(target, seconds);
}
