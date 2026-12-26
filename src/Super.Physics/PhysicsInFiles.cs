using System.ComponentModel;
using System.Numerics;

namespace Super.Physics;

/// <summary>The shapes a scene file can write. The others are made from a model or a terrain, in code.</summary>
internal enum ShapeInFile
{
    Box,
    Ball,
    Capsule,
}

/// <summary>How a scene file writes a <see cref="Collider"/>: its shape, and the sizes that shape has.</summary>
[WritesComponent(typeof(Collider))]
internal readonly record struct ColliderInFile(
    ShapeInFile Shape,
    [ShowIf(nameof(ColliderInFile.Shape), ShapeInFile.Box), Unit("m"), Description("A box's full width, height and depth.")] Vector3? Size = null,
    [ShowIf(nameof(ColliderInFile.Shape), ShapeInFile.Ball, ShapeInFile.Capsule), Unit("m")] float? Radius = null,
    [ShowIf(nameof(ColliderInFile.Shape), ShapeInFile.Capsule), Unit("m"), Description("A capsule's height, end to end.")] float? Height = null,
    [Unit("m"), Description("Where the shape sits from the entity: a ball's or box's centre, or a capsule's foot.")] Vector3 Offset = default,
    [Description("The layers it's on, one bit each.")] uint Layers = Collider.DefaultLayer)
    : IWrittenComponent
{
    public object ToComponent() => Shape switch
    {
        ShapeInFile.Ball => Collider.Ball(Sized("ball", "radius", Radius), Offset, Layers),
        ShapeInFile.Capsule => Collider.Capsule(Sized("capsule", "height", Height), Sized("capsule", "radius", Radius), Offset, Layers),
        _ => Collider.Box(Sized(Size), Offset, Layers),
    };

    public IWrittenComponent? From(object component)
    {
        var collider = (Collider)component;
        return collider.Shape switch
        {
            ColliderShape.Box => new ColliderInFile(ShapeInFile.Box, Size: collider.Size, Offset: collider.Offset, Layers: collider.Layers),
            ColliderShape.Ball => new ColliderInFile(ShapeInFile.Ball, Radius: collider.Radius, Offset: collider.Offset, Layers: collider.Layers),
            ColliderShape.Capsule => new ColliderInFile(ShapeInFile.Capsule, Radius: collider.Radius, Height: collider.Size.Y, Offset: collider.Offset, Layers: collider.Layers),
            _ => null,
        };
    }

    /// <summary>A size the shape needs, which is there and above 0. The simulation would only refuse it once it steps.</summary>
    private static float Sized(string shape, string name, float? size)
    {
        if (size is not { } given)
        {
            throw new ArgumentException($"a {shape} needs a {name}");
        }

        return given > 0f ? given : throw new ArgumentException($"a {shape}'s {name} must be above 0");
    }

    private static Vector3 Sized(Vector3? size)
    {
        if (size is not { } given)
        {
            throw new ArgumentException("a box needs a size");
        }

        return given is { X: > 0f, Y: > 0f, Z: > 0f } ? given : throw new ArgumentException("a box's size must be above 0 each way");
    }
}

/// <summary>
/// How a scene file writes a <see cref="Body"/>. The values are the ones <see cref="Body.Dynamic"/> takes. The kind is
/// always written, so a body with a mass and no kind isn't quietly one that never falls.
/// </summary>
[WritesComponent(typeof(Body))]
internal readonly record struct BodyInFile(
    BodyKind Kind,
    [ShowIf(nameof(BodyInFile.Kind), BodyKind.Dynamic), Unit("kg")] float Mass = 1f,
    float Friction = 0.5f,
    float Bounciness = 0f,
    [ShowIf(nameof(BodyInFile.Kind), BodyKind.Dynamic)] float Drag = 0.05f,
    [ShowIf(nameof(BodyInFile.Kind), BodyKind.Dynamic)] float AngularDrag = 0.05f,
    [ShowIf(nameof(BodyInFile.Kind), BodyKind.Dynamic)] float GravityScale = 1f,
    [ShowIf(nameof(BodyInFile.Kind), BodyKind.Dynamic)] bool LockRotation = false,
    [ShowIf(nameof(BodyInFile.Kind), BodyKind.Dynamic)] bool Continuous = false,
    [Description("The layers it collides with, one bit each.")] uint CollidesWith = LayerBits.All)
    : IWrittenComponent
{
    public object ToComponent()
    {
        if (Kind == BodyKind.Dynamic)
        {
            return Body.Dynamic(Mass, Friction, Bounciness, Drag, AngularDrag, GravityScale, LockRotation, Continuous, CollidesWith);
        }

        var still = Kind == BodyKind.Static ? Body.Static : Body.Kinematic;
        return still.WithSurface(Friction, Bounciness).CollidingWith(CollidesWith);
    }

    /// <summary>One that isn't dynamic has none of what only those have, which then stays as a file's silence has it.</summary>
    public IWrittenComponent From(object component)
    {
        var body = (Body)component;
        return body.Kind == BodyKind.Dynamic
            ? new BodyInFile(
                body.Kind, body.Mass, body.Friction, body.Bounciness, body.Drag, body.AngularDrag, body.GravityScale, body.LockRotation, body.Continuous, body.CollidesWith)
            : new BodyInFile(body.Kind, Friction: body.Friction, Bounciness: body.Bounciness, CollidesWith: body.CollidesWith);
    }
}
