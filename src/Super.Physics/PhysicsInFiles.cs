using System.ComponentModel;
using System.Numerics;

namespace Super.Physics;

/// <summary>The shapes a scene file can write. The others are made from a model or a terrain, in code.</summary>
internal enum ShapeInFile
{
    Box,
    Ball,
    Capsule,

    Model,
}

/// <summary>How a scene file writes a <see cref="Collider"/>: its shape, and the sizes that shape has.</summary>
[WritesComponent(typeof(Collider))]
internal readonly record struct ColliderInFile(
    ShapeInFile Shape,
    [ShowIf(nameof(ColliderInFile.Shape), ShapeInFile.Box), Unit("m"), Description("A box's full width, height and depth.")] Vector3? Size = null,
    [ShowIf(nameof(ColliderInFile.Shape), ShapeInFile.Ball, ShapeInFile.Capsule), Unit("m")] float? Radius = null,
    [ShowIf(nameof(ColliderInFile.Shape), ShapeInFile.Capsule), Unit("m"), Description("A capsule's height, end to end.")] float? Height = null,
    [ShowIf(nameof(ColliderInFile.Shape), ShapeInFile.Model), Description("The model whose cooked collision is the shape, as content.Models.Collision takes it.")] ModelCollision? Model = null,
    [Unit("m"), Description("Where the shape sits from the entity: a ball's or box's centre, or a capsule's foot.")] Vector3 Offset = default,
    [Description("The layers it's on, one bit each.")] uint Layers = Collider.DefaultLayer)
    : IWrittenComponent
{
    public object ToComponent() => Shape switch
    {
        ShapeInFile.Ball => Collider.Ball(Sized("ball", "radius", Radius), Offset, Layers),
        ShapeInFile.Model => Collider.Model(Model ?? throw new ArgumentException("a model collider needs a model"), Layers),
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

/// <summary>The joints a scene file can write, named as <see cref="Joint"/>'s own makers are.</summary>
internal enum JointInFileKind
{
    Fixed,
    Ball,
    Hinge,
    Rope,
    Rod,
}

/// <summary>A <see cref="Joint"/> as a scene file writes it, since code makes one with <see cref="Joint.Hinge"/> and the like.</summary>
[WritesComponent(typeof(Joint))]
internal readonly record struct JointInFile(
    JointInFileKind Kind,
    [Description("The entity it's joined to, as a path. Left out, it's joined to the world.")] Entity? To = null,
    [Unit("m"), Description("Where the joint sits, from this entity.")] Vector3 Anchor = default,
    [ShowIf(nameof(JointInFile.Kind), JointInFileKind.Rope, JointInFileKind.Rod), Unit("m"), Description("Where a rope or rod holds the other entity, from that one.")] Vector3 OtherAnchor = default,
    [ShowIf(nameof(JointInFile.Kind), JointInFileKind.Hinge), Description("The line a hinge turns round.")] Vector3? Axis = null,
    [ShowIf(nameof(JointInFile.Kind), JointInFileKind.Hinge), Unit("°")] float MinAngle = -180f,
    [ShowIf(nameof(JointInFile.Kind), JointInFileKind.Hinge), Unit("°")] float MaxAngle = 180f,
    [ShowIf(nameof(JointInFile.Kind), JointInFileKind.Rope, JointInFileKind.Rod), Unit("m")] float? Length = null)
    : IWrittenComponent
{
    public object ToComponent() => Kind switch
    {
        JointInFileKind.Ball => Joint.Ball(Anchor, To),
        JointInFileKind.Hinge => Joint.Hinge(Anchor, Axis ?? throw new ArgumentException("a hinge needs an axis"), To, MinAngle, MaxAngle),
        JointInFileKind.Rope => Joint.Rope(Anchor, To, OtherAnchor, Length ?? throw new ArgumentException("a rope needs a length")),
        JointInFileKind.Rod => Joint.Rod(Anchor, To, OtherAnchor, Length ?? throw new ArgumentException("a rod needs a length")),
        _ => Joint.Fixed(To),
    };

    /// <summary>Each kind has only what its maker takes, so the rest stays as a file's silence has it.</summary>
    public IWrittenComponent From(object component)
    {
        var joint = (Joint)component;
        return joint.Kind switch
        {
            JointKind.Ball => new JointInFile(JointInFileKind.Ball, joint.To, joint.Anchor),
            JointKind.Hinge => new JointInFile(JointInFileKind.Hinge, joint.To, joint.Anchor, Axis: joint.Axis, MinAngle: joint.MinAngle, MaxAngle: joint.MaxAngle),
            JointKind.Distance => new JointInFile(
                joint.MinLength == joint.MaxLength ? JointInFileKind.Rod : JointInFileKind.Rope, joint.To, joint.Anchor, joint.OtherAnchor, Length: joint.MaxLength),
            _ => new JointInFile(JointInFileKind.Fixed, joint.To),
        };
    }
}

/// <summary>A <see cref="Ragdoll"/> as a scene file writes it: a humanoid body made for the rig, as <see cref="RagdollBody.Humanoid"/> makes it.</summary>
[WritesComponent(typeof(Ragdoll))]
internal readonly record struct RagdollInFile(
    [Description("The model whose skeleton the body is made for. It must be a humanoid.")] Rig Rig,
    [Unit("kg")] float Mass = 70f,
    RagdollMode Mode = RagdollMode.Off,
    [Description("How hard the body pulls towards the animation while simulated, from 0 for limp.")] float Strength = 0f,
    [Unit("s")] float BlendSeconds = 0.4f)
    : IWrittenComponent
{
    // ponytail: a body for each entity. Share one for each rig and mass if a crowd of ragdolls shows it.
    public object ToComponent() => new Ragdoll(RagdollBody.Humanoid(Rig, Mass)) { Mode = Mode, Strength = Strength, BlendSeconds = BlendSeconds };

    /// <summary>Null for a body with parts of its own or a mask, which only code makes.</summary>
    public IWrittenComponent? From(object component)
    {
        var ragdoll = (Ragdoll)component;
        var body = ragdoll.Body;
        // ponytail: a humanoid body with friction or bounciness of its own is written without them. Add fields when a game sets them.
        return ragdoll.Mask is null && body.Parts.SequenceEqual(RagdollBody.HumanoidParts(body.Rig))
            ? new RagdollInFile(body.Rig, body.Mass, ragdoll.Mode, ragdoll.Strength, ragdoll.BlendSeconds)
            : null;
    }
}

/// <summary>The fabrics a scene file can name. One with numbers of its own is made in code.</summary>
internal enum FabricInFile
{
    Cotton,
    Silk,
    Wool,
    Canvas,
    Leather,
    Rubber,
}

/// <summary>A <see cref="Cloth"/> as a scene file writes it, since code makes one with <see cref="Cloth.Sheet"/>.</summary>
[WritesComponent(typeof(Cloth))]
internal readonly record struct ClothInFile(
    [Unit("m")] float Width,
    [Unit("m")] float Height,
    FabricInFile Fabric = FabricInFile.Cotton,
    [Description("The edges that are sewn on. Left out, it's the top, and an empty list is a loose sheet.")] IReadOnlyList<ClothEdge>? Pinned = null,
    float CellsPerMetre = Cloth.DefaultCellsPerMetre,
    [Unit("m"), Description("How far the bottom edge comes down to a point in the middle, as a pennant's does.")] float Point = 0f,
    [Description("How much wider the sheet is than its pinned edge, as a share, so it hangs in folds.")] float Gather = 0f,
    [Description("The layers it collides with, one bit each.")] uint CollidesWith = LayerBits.All)
    : IWrittenComponent
{
    private static Fabric Named(FabricInFile name) => name switch
    {
        FabricInFile.Silk => Super.Physics.Fabric.Silk,
        FabricInFile.Wool => Super.Physics.Fabric.Wool,
        FabricInFile.Canvas => Super.Physics.Fabric.Canvas,
        FabricInFile.Leather => Super.Physics.Fabric.Leather,
        FabricInFile.Rubber => Super.Physics.Fabric.Rubber,
        _ => Super.Physics.Fabric.Cotton,
    };

    /// <summary>Null for a fabric with numbers of its own, which only code makes.</summary>
    public IWrittenComponent? From(object component)
    {
        var cloth = (Cloth)component;
        var names = Enum.GetValues<FabricInFile>().Where(name => Named(name) == cloth.Fabric).ToArray();
        ClothEdge[] pinned = [.. Enum.GetValues<ClothEdge>().Where(edge => System.Numerics.BitOperations.IsPow2((int)edge) && cloth.Pinned.HasFlag(edge))];
        return names.Length == 0
            ? null
            : new ClothInFile(cloth.Width, cloth.Height, names[0], pinned, cloth.CellsPerMetre, cloth.Point, cloth.Gather, cloth.CollidesWith);
    }

    public object ToComponent()
    {
        var fabric = Named(Fabric);
        try
        {
            var pinned = Pinned?.Aggregate(ClothEdge.None, (all, edge) => all | edge) ?? ClothEdge.Top;
            return Cloth.Sheet(Width, Height, fabric, pinned, CellsPerMetre).Pointed(Point).Gathered(Gather).CollidingWith(CollidesWith);
        }
        catch (ArgumentOutOfRangeException wrong)
        {
            // The sheet's own words, without the parameter's name that .NET adds.
            throw new ArgumentException(wrong.Message.Split('\n')[0].Split(" (Parameter")[0], wrong);
        }
    }
}
