using System.Numerics;

namespace Super;

/// <summary>The camera at the last tick, which drawing blends from, like <see cref="LastTick"/> for a transform.</summary>
internal struct LastCamera
{
    internal Camera Previous;
    internal bool HasPrevious;
}

/// <summary>
/// The camera the world's frame is taken from: the newest entity with a <see cref="Camera"/> that doesn't draw into a
/// picture with <see cref="DrawsTo"/>.
/// </summary>
public static class WorldCameras
{
    /// <summary>
    /// The newest camera as it stands on this tick, placed in the world by its entity's <see cref="Transform"/> and
    /// <see cref="Parent"/>, with no blend, so Update can pick with the camera the player sees. A camera that
    /// <see cref="DrawsTo"/> a picture isn't the window's, so it's passed over. Null when no entity has one.
    /// </summary>
    public static Camera? ActiveCamera(this World world) =>
        Newest.Of<Camera, DrawsTo>(world) is { } entity ? Placed(world, entity, blend: 1f) : null;

    /// <summary>
    /// An entity's camera as it stands on this tick, placed in the world by its <see cref="Transform"/> and
    /// <see cref="Parent"/>, whether or not it's the one the frame is taken from. Use it to ask what a guard's or a
    /// security camera sees.
    /// </summary>
    public static Camera CameraOf(this World world, Entity camera) => Placed(world, camera, blend: 1f);

    /// <summary>
    /// Whether an entity is inside a camera entity's picture on a screen of this size, as both stand on this tick.
    /// It tests a ball of this radius round the entity's place in the world, so give the radius of what should count:
    /// zero asks about its origin alone. It doesn't know about walls: for that, cast a physics ray.
    /// </summary>
    public static bool InView(this World world, Entity camera, Entity entity, Vector2 screen, float radius = 0f)
    {
        var center = PlaceOf(world, entity, blend: 1f) is { } place ? place.Translation : Vector3.Zero;
        return world.CameraOf(camera).CanSee(center, radius, screen);
    }

    /// <summary>The newest camera blended between its last two ticks, or null when there's none.</summary>
    internal static Camera? FrameCamera(World world, float blend, float poseAhead) =>
        Newest.Of<Camera, DrawsTo>(world) is { } entity ? Placed(world, entity, blend, poseAhead) : null;

    /// <summary>Copies every camera into its <see cref="LastCamera"/>, before each Update.</summary>
    internal static void Remember(World world)
    {
        var archetypes = world.Archetypes;
        int cameraType = archetypes.TypeIdOrMissing<Camera>();
        int lastType = archetypes.TypeIdOrMissing<LastCamera>();
        if (cameraType < 0 || lastType < 0)
        {
            return;
        }

        int index = -1;
        while (archetypes.NextMatching(ref index, default(ComponentMask).With(cameraType).With(lastType)) is { } archetype)
        {
            var cameras = archetype.Column<Camera>(cameraType).Values;
            var lasts = archetype.Column<LastCamera>(lastType).Values;
            for (int i = 0; i < archetype.Count; i++)
            {
                lasts[i].Previous = cameras[i];
                lasts[i].HasPrevious = true;
            }
        }
    }

    // A blend of 1 is the camera as it is now, which is all a camera with no last tick has.
    internal static Camera Placed(World world, Entity entity, float blend, float? poseAhead = null)
    {
        var camera = world.Get<Camera>(entity);
        if (blend < 1f && world.Has<LastCamera>(entity) && world.Get<LastCamera>(entity) is { HasPrevious: true } last)
        {
            camera = Camera.Lerp(in last.Previous, in camera, blend);
        }

        if (PlaceOf(world, entity, blend, poseAhead) is not { } matrix)
        {
            return camera;
        }

        return camera with
        {
            Position = Vector3.Transform(camera.Position, matrix),
            Target = Vector3.Transform(camera.Target, matrix),
        };
    }

    // Where an entity's own transform and parents put it, or null when it has neither and so sits in the world as is.
    private static Matrix4x4? PlaceOf(World world, Entity entity, float blend, float? poseAhead = null)
    {
        if (world.Has<Transform>(entity))
        {
            return WorldFrame.WorldMatrix(world, entity, blend, poseAhead);
        }

        if (world.Has<Parent>(entity))
        {
            return WorldFrame.ParentMatrix(world, entity, world.ParentOf(entity), blend, poseAhead);
        }

        return null;
    }
}
