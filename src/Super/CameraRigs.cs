using System.Numerics;

namespace Super;

/// <summary>
/// The sums every camera that turns around a point shares. The built-in rigs are made from these, so a
/// <see cref="CameraRig"/> of your own can turn, walk and trail the way they do.
/// </summary>
public static class CameraTurn
{
    /// <summary>How far up or down a rig can pitch, in radians: just short of straight up.</summary>
    public const float PitchLimit = 1.5f;

    /// <summary>What one wheel notch multiplies a rig's distance by.</summary>
    public const float ZoomStep = 0.9f;

    /// <summary>The way from a target out to a camera turned by these angles.</summary>
    public static Vector3 Behind(float yaw, float pitch) => new(
        MathF.Sin(yaw) * MathF.Cos(pitch),
        MathF.Sin(pitch),
        MathF.Cos(yaw) * MathF.Cos(pitch));

    /// <summary>Level ground to the right of a camera turned this way.</summary>
    public static Vector3 Right(float yaw) => new(MathF.Cos(yaw), 0f, -MathF.Sin(yaw));

    /// <summary>Level ground ahead of a camera turned this way.</summary>
    public static Vector3 Ahead(float yaw) => new(-MathF.Sin(yaw), 0f, -MathF.Cos(yaw));

    /// <summary>Turns a stick into a direction on the ground, so forward goes where the camera faces.</summary>
    public static Vector3 Walk(float yaw, Vector2 stick) => Right(yaw) * stick.X + Ahead(yaw) * stick.Y;

    /// <summary>What's left of a gap after this many seconds, when lag is about how long it takes.</summary>
    public static float Remaining(float seconds, float lag) => lag > 0f ? MathF.Exp(-seconds / lag) : 0f;
}

/// <summary>
/// What every camera helper shares: the camera on this tick and the one before, and the
/// blend between them for drawing. Each helper makes a new camera once a tick in its Update.
/// </summary>
public abstract class CameraRig
{
    /// <summary>Keeps the view at least as wide as on a screen of this shape. See <see cref="Camera.WideAs"/>.</summary>
    public float WideAs { get; set; }

    /// <summary>The layers its cameras draw. See <see cref="Camera.Layers"/>.</summary>
    public Layers Layers { get; set; }

    /// <summary>
    /// Whether a rig that follows an <see cref="OnRig.Target"/> by itself keeps moving while the game is paused or
    /// slowed, by <see cref="GameTime.TickSeconds"/> and not <see cref="GameTime.DeltaSeconds"/>.
    /// </summary>
    public bool KeepsRealTime { get; set; }

    /// <summary>The camera on the tick before this one.</summary>
    public Camera Previous { get; private set; }

    public Camera Current { get; private set; }

    /// <summary>Whether a camera has been shown since the start or the last <see cref="Jump"/>.</summary>
    protected bool IsPlaced { get; private set; }

    /// <summary>The same as <see cref="IsPlaced"/>, for the world, which shows a rig only once it has a camera.</summary>
    internal bool Placed => IsPlaced;

    /// <summary>Whether the last update put the camera straight in place, so an entity on this rig cuts to it.</summary>
    internal bool Cut { get; private set; }

    /// <summary>Whether a camera was shown this tick, so the world doesn't step a rig the game already has.</summary>
    internal bool Stepped { get; set; }

    /// <summary>
    /// Steps the rig for a target at <paramref name="target"/>, as the world does each tick for an
    /// <see cref="OnRig"/> with a target. Each built-in rig calls its own Update, and one with no target does nothing.
    /// </summary>
    /// <param name="obstacles">What's in the way of the camera, if the game has a service that knows.</param>
    protected internal virtual void Follow(Vector3 target, float seconds, ICameraObstacles? obstacles)
    {
    }

    /// <summary>
    /// Puts the camera straight in place on the next update, with no blend or trailing, for
    /// when the target teleports or you set where it looks and want it there now.
    /// </summary>
    public void Jump() => IsPlaced = false;

    /// <summary>The camera between the last two ticks, as in <c>view.Camera(rig.At(view.Blend))</c>.</summary>
    public Camera At(float blend) => Camera.Lerp(Previous, Current, blend);

    /// <summary>
    /// Makes this tick's camera, kept as wide as <see cref="WideAs"/> asks and on <see cref="Layers"/>. The first one,
    /// and the first after a jump, is also the previous, so there's no blend to it.
    /// </summary>
    protected void ShowNext(Camera next)
    {
        next = next with { WideAs = WideAs, Layers = Layers };
        Cut = !IsPlaced;
        Previous = IsPlaced ? Current : next;
        Current = next;
        IsPlaced = true;
        Stepped = true;
    }
}

/// <summary>
/// A third-person camera on an arm behind its target, which shortens when something is in
/// the way. Super doesn't know your walls, so test <see cref="Arm"/> against them and pass
/// how far along it you hit something to <see cref="Update"/>. Keep one in your game.
/// </summary>
public sealed class BoomCamera : CameraRig
{
    private float _shown;

    /// <summary>The angle around the target, in radians.</summary>
    [DegreesInFiles]
    public float Yaw { get; set; }

    /// <summary>How high above the target, in radians.</summary>
    [DegreesInFiles]
    public float Pitch { get; set; } = 0.35f;

    /// <summary>How long the arm is with nothing in the way.</summary>
    public float Length { get; set; } = 6f;

    public float MinLength { get; set; } = 0.5f;

    public float MaxLength { get; set; } = 20f;

    /// <summary>Where the arm starts, from the target. Around head height keeps a character in view.</summary>
    public Vector3 Pivot { get; set; } = new(0f, 1.5f, 0f);

    /// <summary>How far right of the target the view sits, for an over-the-shoulder look. Negative goes left.</summary>
    public float Shoulder { get; set; }

    /// <summary>How far the camera stays from a wall, so it doesn't see through it.</summary>
    public float Margin { get; set; } = 0.2f;

    /// <summary>Roughly how many seconds the arm takes to grow back.</summary>
    public float ReturnLag { get; set; } = 0.3f;

    [DegreesInFiles]
    public float FieldOfView { get; set; } = MathF.PI / 4f;

    /// <summary>Turns by these angles in radians, as in <c>boom.Turn(input.Mouse.Delta * 0.005f)</c>.</summary>
    public void Turn(Vector2 angles)
    {
        Yaw -= angles.X;
        Pitch = Math.Clamp(Pitch + angles.Y, -CameraTurn.PitchLimit, CameraTurn.PitchLimit);
    }

    /// <summary>Shortens the arm by this many wheel notches, as in <c>boom.Zoom(input.Mouse.Scroll)</c>.</summary>
    public void Zoom(float notches) => Length = Math.Clamp(Length * MathF.Pow(CameraTurn.ZoomStep, notches), MinLength, MaxLength);

    /// <summary>Turns a stick into a direction on the ground, so forward goes where the camera faces.</summary>
    public Vector3 Walk(Vector2 stick) => CameraTurn.Walk(Yaw, stick);

    /// <summary>The line the arm runs along for a target, to test against your walls.</summary>
    public Ray Arm(Vector3 target) => new(target + Pivot + CameraTurn.Right(Yaw) * Shoulder, CameraTurn.Behind(Yaw, Pitch));

    /// <summary>Call once a tick, after turning. Pass how far along the arm something blocks it, if anything does.</summary>
    public void Update(Vector3 target, float seconds, float? blockedAt = null)
    {
        float room = blockedAt is { } wall ? Math.Clamp(wall - Margin, MinLength, Length) : Length;

        // In at once, since slowly would show the inside of the wall. Out gently.
        _shown = !IsPlaced || room < _shown ? room : float.Lerp(room, _shown, CameraTurn.Remaining(seconds, ReturnLag));

        var arm = Arm(target);
        ShowNext(new Camera(arm.Origin + arm.Direction * _shown, arm.Origin, FieldOfView));
    }

    protected internal override void Follow(Vector3 target, float seconds, ICameraObstacles? obstacles) =>
        Update(target, seconds, obstacles?.Distance(Arm(target), Length));
}

/// <summary>
/// Flies freely, for looking round a level while making it or for a spectator. Keep one in your game: turn it, move
/// it, then update it, once a tick.
/// </summary>
public sealed class FlyCamera : CameraRig
{
    /// <summary>Where the camera is.</summary>
    public Vector3 Position { get; set; }

    /// <summary>The angle turned left from facing -z, in radians.</summary>
    [DegreesInFiles]
    public float Yaw { get; set; }

    /// <summary>The angle looked up, in radians.</summary>
    [DegreesInFiles]
    public float Pitch { get; set; }

    [DegreesInFiles]
    public float FieldOfView { get; set; } = MathF.PI / 3f;

    /// <summary>How far ahead the target sits. Shadows centre on the target, so this is where they're sharpest.</summary>
    public float LooksAhead { get; set; } = 4f;

    /// <summary>Turns by these angles in radians, as in <c>fly.Turn(input.Mouse.Delta * 0.003f)</c>.</summary>
    public void Turn(Vector2 angles)
    {
        Yaw -= angles.X;
        Pitch = Math.Clamp(Pitch - angles.Y, -CameraTurn.PitchLimit, CameraTurn.PitchLimit);
    }

    /// <summary>
    /// Flies for this many seconds at <paramref name="move"/> metres a second: x to the right, y up and z ahead.
    /// Right and ahead stay level wherever the camera looks, so looking down doesn't dive.
    /// </summary>
    public void Move(Vector3 move, float seconds) =>
        Position += (CameraTurn.Right(Yaw) * move.X + CameraTurn.Ahead(Yaw) * move.Z + Vector3.UnitY * move.Y) * seconds;

    /// <summary>Call once a tick, after turning and moving. Set <see cref="Position"/> first to keep it out of the ground.</summary>
    public void Update() =>
        ShowNext(new Camera(Position, Position - CameraTurn.Behind(Yaw, -Pitch) * LooksAhead, FieldOfView));
}

/// <summary>Looks out from a character's eyes. Keep one in your game.</summary>
public sealed class FirstPersonCamera : CameraRig
{
    // How far ahead the target sits. Shadows centre on the target, so this keeps the
    // sharpest of them where the player is looking.
    private const float LooksAhead = 4f;

    /// <summary>The angle turned left from facing -z, in radians.</summary>
    [DegreesInFiles]
    public float Yaw { get; set; }

    /// <summary>The angle looked up, in radians.</summary>
    [DegreesInFiles]
    public float Pitch { get; set; }

    /// <summary>How far above the feet the eyes are.</summary>
    public float EyeHeight { get; set; } = 1.7f;

    [DegreesInFiles]
    public float FieldOfView { get; set; } = MathF.PI / 3f;

    /// <summary>Turns by these angles in radians, as in <c>eyes.Turn(input.Mouse.Delta * 0.003f)</c>.</summary>
    public void Turn(Vector2 angles)
    {
        Yaw -= angles.X;
        Pitch = Math.Clamp(Pitch - angles.Y, -CameraTurn.PitchLimit, CameraTurn.PitchLimit);
    }

    /// <summary>Turns a stick into a direction on the ground, which stays level wherever you look.</summary>
    public Vector3 Walk(Vector2 stick) => CameraTurn.Walk(Yaw, stick);

    /// <summary>Call once a tick, after turning, with where the feet are.</summary>
    public void Update(Vector3 feet)
    {
        var eye = feet + Vector3.UnitY * EyeHeight;
        ShowNext(new Camera(eye, eye - CameraTurn.Behind(Yaw, -Pitch) * LooksAhead, FieldOfView));
    }

    protected internal override void Follow(Vector3 target, float seconds, ICameraObstacles? obstacles) => Update(target);
}

/// <summary>
/// An orthographic camera looking down at the ground, which pans and zooms by screen size
/// rather than by moving closer. <see cref="TopDownCamera"/> and <see cref="IsometricCamera"/>
/// are the two angles of it.
/// </summary>
public abstract class OverheadCamera : CameraRig
{
    // Far enough that everything in a game's world sits in front of the camera.
    private const float Standoff = 500f;

    private Vector3 _shownCenter;
    private float _shownSize;
    private float _shownYaw;

    protected OverheadCamera(float yaw, float pitch)
    {
        Angle = yaw;
        Tilt = pitch;
    }

    /// <summary>The spot on the ground in the middle of the screen.</summary>
    public Vector3 Center { get; set; }

    /// <summary>How many world units the screen shows from bottom to top. Larger shows more.</summary>
    public float Size { get; set; } = 20f;

    public float MinSize { get; set; } = 2f;

    public float MaxSize { get; set; } = 500f;

    /// <summary>
    /// Roughly how many seconds the view takes to catch up with a followed center, a zoom or
    /// a turn. Zero means none. <see cref="Pan"/> doesn't wait for it.
    /// </summary>
    public float Lag { get; set; } = 0.15f;

    /// <summary>The turn around the center, in radians, for a subclass to pass on or expose.</summary>
    protected float Angle { get; set; }

    /// <summary>How high above the ground it looks, in radians.</summary>
    protected float Tilt { get; set; }

    /// <summary>
    /// Moves the center over the ground, x to the right of the screen and y up it. The view
    /// moves by the same amount on the next update, with no <see cref="Lag"/>, so a camera
    /// the player steers doesn't trail their keys or drift after they let go.
    /// </summary>
    public void Pan(Vector2 distance)
    {
        var step = CameraTurn.Walk(Angle, distance);
        Center += step;
        _shownCenter += step;
    }

    /// <summary>Shows less by this many wheel notches, as in <c>camera.Zoom(input.Mouse.Scroll)</c>.</summary>
    public void Zoom(float notches) => Size = Math.Clamp(Size * MathF.Pow(CameraTurn.ZoomStep, notches), MinSize, MaxSize);

    /// <summary>Call once a tick to follow something, keeping it in the middle.</summary>
    public void Update(Vector3 center, float seconds)
    {
        Center = center;
        Update(seconds);
    }

    protected internal override void Follow(Vector3 target, float seconds, ICameraObstacles? obstacles) => Update(target, seconds);

    /// <summary>Call once a tick when the player moves the view themselves with <see cref="Pan"/>.</summary>
    public void Update(float seconds)
    {
        float kept = IsPlaced ? CameraTurn.Remaining(seconds, Lag) : 0f;
        _shownCenter = Vector3.Lerp(Center, _shownCenter, kept);
        _shownSize = float.Lerp(Size, _shownSize, kept);
        _shownYaw = float.Lerp(Angle, _shownYaw, kept);
        ShowNext(Build(_shownCenter, _shownSize, _shownYaw));
    }

    /// <summary>
    /// The camera for a center, size and turn, which <see cref="Update(float)"/> calls once a tick. It looks down
    /// at the tilt from far away, orthographic. Override it to look from somewhere else, such as a perspective
    /// camera at a distance of <paramref name="size"/>, and the rig still blends it between ticks.
    /// </summary>
    protected virtual Camera Build(Vector3 center, float size, float yaw) =>
        Camera.Orthographic(center + CameraTurn.Behind(yaw, Tilt) * Standoff, center, size);
}

/// <summary>Looks straight down, with the top of the screen facing -z. Keep one in your game.</summary>
public sealed class TopDownCamera() : OverheadCamera(0f, MathF.PI / 2f);

/// <summary>Looks down at the true isometric angle, where the three axes look equally long. Keep one in your game.</summary>
public sealed class IsometricCamera() : OverheadCamera(MathF.PI / 4f, TrueAngle)
{
    private const float QuarterTurn = MathF.PI / 2f;

    // atan(1 / sqrt 2), which a compile-time constant can't spell.
    private const float TrueAngle = 0.6154797f;

    /// <summary>The angle around the center, in radians.</summary>
    [DegreesInFiles]
    public float Yaw
    {
        get => Angle;
        set => Angle = value;
    }

    /// <summary>How high above the ground, in radians.</summary>
    [DegreesInFiles]
    public float Pitch
    {
        get => Tilt;
        set => Tilt = value;
    }

    /// <summary>Walks the camera around the center by this many quarter turns.</summary>
    public void Turn(int quarters) => Angle += quarters * QuarterTurn;
}
