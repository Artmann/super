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
        ShapeInFile.Ball => Collider.Ball(Radius ?? throw Missing("ball", "radius"), Offset, Layers),
        ShapeInFile.Capsule => Collider.Capsule(Height ?? throw Missing("capsule", "height"), Radius ?? throw Missing("capsule", "radius"), Offset, Layers),
        _ => Collider.Box(Size ?? throw Missing("box", "size"), Offset, Layers),
    };

    private static ArgumentException Missing(string shape, string size) => new($"a {shape} needs a {size}");
}

/// <summary>How a scene file writes a <see cref="Body"/>. The values are the ones <see cref="Body.Dynamic"/> takes.</summary>
[WritesComponent(typeof(Body))]
internal readonly record struct BodyInFile(
    BodyKind Kind = BodyKind.Kinematic,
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
}
