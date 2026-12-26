using System.Numerics;
using JoltPhysicsSharp;

namespace Super.Physics;

/// <summary>
/// Builds a Jolt soft body for each entity with a <see cref="Cloth"/> and a Transform, drops it when either is gone,
/// and builds it again when the cloth or the entity's scale changes. The pinned edges are skinned constraints on one
/// joint that follows the entity: before each step they are skinned to where the entity is along the way, so a pin
/// moved this tick is dragged there over the step rather than jumping. Before each step the air pushes the cloth too,
/// see <see cref="ClothAir"/>. Cloth bodies have no owner in the Owners list, so queries, triggers and contacts skip them.
/// </summary>
internal sealed class ClothSet(World world, PhysicsSystem system)
{
    private readonly Dictionary<Entity, LiveCloth> _live = [];
    private readonly HashSet<Entity> _met = [];
    private readonly List<Entity> _gone = [];
    private double _clock;
    private bool _still;

    /// <summary>Whether there is any cloth that moves, so a step has something to simulate.</summary>
    public bool Any => _live.Count > 0 && !_still;

    /// <summary>
    /// Whether every sheet is held still where it was: its body sleeps and isn't woken, so it costs nothing. For
    /// <see cref="GraphicsSurfaces.Cloth"/> off, which draws cloth at rest instead.
    /// </summary>
    public bool Still
    {
        get => _still;
        set
        {
            if (_still == value)
            {
                return;
            }

            _still = value;
            foreach (var (_, live) in _live)
            {
                Wake(live);
            }
        }
    }

    /// <summary>The entity's points in the world as of the last step, row by row from the top left; empty without cloth.</summary>
    public ReadOnlySpan<Vector3> Points(Entity entity) => _live.TryGetValue(entity, out var live) ? live.Points : [];

    /// <summary>The sheet an entity's live cloth was made from, or null when it has none yet.</summary>
    public Cloth? ClothOf(Entity entity) => _live.TryGetValue(entity, out var live) ? live.Cloth : null;

    /// <summary>The entity's points as of the step before the last, to blend from when drawing; empty without cloth.</summary>
    public ReadOnlySpan<Vector3> PreviousPoints(Entity entity) => _live.TryGetValue(entity, out var live) ? live.Previous : [];

    /// <summary>Builds, rebuilds and drops sheets to match the entities, and notes where each entity is now.</summary>
    public void Sync()
    {
        _met.Clear();
        foreach (var row in world.Query<Cloth, Transform>())
        {
            var entity = row.Entity;
            _met.Add(entity);
            var matrix = WorldFrame.WorldMatrix(world, entity, 1f);
            if (!Matrix4x4.Decompose(matrix, out var scale, out var rotation, out var position))
            {
                throw new InvalidOperationException($"Entity {entity.Id}'s Cloth can't be placed: its Transform, or a parent's, is sheared or flattened. Check their scales.");
            }

            if (_live.TryGetValue(entity, out var live))
            {
                if (live.Cloth == row.First && live.Scale == scale)
                {
                    Move(live, position, rotation);
                    continue;
                }

                Destroy(live);
            }

            _live[entity] = Create(entity, row.First, scale, position, rotation);
        }

        DropGone();
    }

    /// <summary>
    /// Runs the step as <paramref name="steps"/> steps one at a time, skinning the pins part of the way from where the
    /// entities were at the last step to where they are now, and letting the air push the cloth, before each.
    /// </summary>
    public PhysicsUpdateError Update(RagdollSet ragdolls, float seconds, int steps, JobSystem jobs)
    {
        var air = ClothAir.Of(world);
        float step = seconds / steps;
        foreach (var (_, live) in _live)
        {
            live.Points.CopyTo(live.Previous, 0);
            if (air.Blows)
            {
                system.BodyInterface.ActivateBody(in live.Body);
            }
        }

        var error = PhysicsUpdateError.None;
        for (int i = 0; i < steps && error == PhysicsUpdateError.None; i++)
        {
            foreach (var (_, live) in _live)
            {
                Skin(live, (i + 1f) / steps, hard: false);
                air.Push(live, step, (float)_clock);
            }

            error = ragdolls.Update(step, 1, jobs);
            _clock += step;
        }

        foreach (var (_, live) in _live)
        {
            live.FromPosition = live.ToPosition;
            live.FromRotation = live.ToRotation;
            live.Read();
        }

        return error;
    }

    /// <summary>Destroys every sheet's body.</summary>
    public void Clear()
    {
        foreach (var (_, live) in _live)
        {
            Destroy(live);
        }

        _live.Clear();
    }

    private void Move(LiveCloth live, Vector3 position, Quaternion rotation)
    {
        if (live.ToPosition == position && live.ToRotation == rotation)
        {
            return;
        }

        live.ToPosition = position;
        live.ToRotation = rotation;
        Wake(live);
    }

    private void Wake(LiveCloth live)
    {
        if (_still)
        {
            system.BodyInterface.DeactivateBody(in live.Body);
        }
        else
        {
            system.BodyInterface.ActivateBody(in live.Body);
        }
    }

    private LiveCloth Create(Entity entity, in Cloth cloth, Vector3 scale, Vector3 position, Quaternion rotation)
    {
        var fabric = cloth.Fabric ?? Fabric.Cotton;
        List<uint> pinned = [];
        var vertices = ClothGrid.Vertices(cloth, fabric, scale, pinned);
        var faces = ClothGrid.Faces(cloth.Columns, cloth.Rows);
        using var shared = new SoftBodySharedSettings();
        shared.AddVertex(vertices);
        shared.AddFaces(faces);
        Sew(shared.Handle, fabric, pinned, ClothGrid.Bind(cloth));
        shared.Optimize();
        var body = AddBody(shared, fabric, cloth.CollidesWith, position, rotation)
            ?? throw new InvalidOperationException($"Entity {entity.Id}'s Cloth couldn't be added: there are already too many bodies, and {JoltSystem.MaxBodies} is the most.");
        var live = new LiveCloth(cloth, fabric, vertices.Length, faces)
        {
            Scale = scale,
            Body = body.ID,
            Handle = body.Handle,
            Motion = SoftBodies.MotionProperties(body.Handle),
            FromPosition = position,
            ToPosition = position,
            FromRotation = rotation,
            ToRotation = rotation,
        };
        foreach (uint point in pinned)
        {
            live.Pinned[point] = true;
        }

        lock (JoltSystem.Shared)
        {
            Skin(live, 1f, hard: true);
        }

        live.Read();
        live.Points.CopyTo(live.Previous, 0);
        Wake(live);
        return live;
    }

    /// <summary>Adds the sheet's body to Jolt, or null when Jolt has no room for another.</summary>
    private JoltPhysicsSharp.Body? AddBody(SoftBodySharedSettings shared, Fabric fabric, uint collidesWith, Vector3 position, Quaternion rotation)
    {
        using var settings = new SoftBodyCreationSettings(shared, in position, in rotation, JoltSystem.Layer(Collider.DefaultLayer, collidesWith))
        {
            NumIterations = (uint)fabric.Iterations,
            LinearDamping = fabric.LinearDamping,
            MaxLinearVelocity = fabric.MaxSpeed,
            Restitution = fabric.Restitution,
            Friction = fabric.Friction,
            GravityFactor = fabric.GravityFactor,
            VertexRadius = fabric.Thickness,
            AllowSleeping = fabric.AllowSleeping,
            FacesDoubleSided = true,
        };
        var body = system.BodyInterface.CreateSoftBody(settings);
        if (body is null || body.ID.IsInvalid)
        {
            return null;
        }

        var id = body.ID;
        system.BodyInterface.AddBody(in id, Activation.Activate);
        return body;
    }

    /// <summary>Adds the constraints that hold the sheet together, and sews the pinned points to the entity.</summary>
    private static unsafe void Sew(IntPtr shared, Fabric fabric, List<uint> pinned, Matrix4x4 bind)
    {
        var attributes = new SoftBodies.VertexAttributes
        {
            Compliance = fabric.Compliance,
            ShearCompliance = fabric.ShearCompliance,
            BendCompliance = fabric.BendCompliance,
            LraType = (int)fabric.Tethers,
            LraMaxDistanceMultiplier = fabric.TetherSlack,
        };
        SoftBodies.CreateConstraints(shared, &attributes, 1, (int)fabric.Bend, MathF.PI * 8f / 180f);

        // One joint, the entity. Its bind pose takes each pin from where the sheet was built to its place at rest,
        // which for a gathered sheet is further in.
        var joint = new SoftBodies.InvBind { JointIndex = 0, Matrix = bind };
        SoftBodies.AddInvBind(shared, &joint);
        foreach (uint vertex in pinned)
        {
            var skinned = new SoftBodies.Skinned
            {
                Vertex = vertex,
                Weight0 = new SoftBodies.SkinWeight { InvBindIndex = 0, Weight = 1f },
                MaxDistance = 0f,
                BackStopDistance = float.MaxValue,
                BackStopRadius = 40f,
            };
            SoftBodies.AddSkinned(shared, &skinned);
        }
    }

    /// <summary>
    /// Skins the pins to the entity <paramref name="blend"/> of the way from its last place to its new one. Jolt wants the
    /// joint in the body's own space, which moves as the body follows its vertices. Hold <see cref="JoltSystem.Shared"/>.
    /// </summary>
    private unsafe void Skin(LiveCloth live, float blend, bool hard)
    {
        var position = Vector3.Lerp(live.FromPosition, live.ToPosition, blend);
        var rotation = Quaternion.Slerp(live.FromRotation, live.ToRotation, blend);
        var centreOfMass = system.BodyInterface.GetCenterOfMassTransform(in live.Body);
        Matrix4x4.Invert(centreOfMass, out var toBody);
        var joint = Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position) * toBody;
        SoftBodies.SkinVertices(live.Motion, &centreOfMass, &joint, 1, hard ? (byte)1 : (byte)0, IntPtr.Zero);
    }

    private void Destroy(LiveCloth live) => system.BodyInterface.RemoveAndDestroyBody(in live.Body);

    private void DropGone()
    {
        _gone.Clear();
        foreach (var (entity, _) in _live)
        {
            if (!_met.Contains(entity))
            {
                _gone.Add(entity);
            }
        }

        foreach (var entity in _gone)
        {
            Destroy(_live[entity]);
            _live.Remove(entity);
        }
    }
}

/// <summary>One entity's sheet: its body, what it was built from and where its points are.</summary>
internal sealed class LiveCloth(Cloth cloth, Fabric fabric, int points, SoftBodySharedSettings.Face[] faces)
{
    public Cloth Cloth { get; } = cloth;
    public Fabric Fabric { get; } = fabric;
    public SoftBodySharedSettings.Face[] Faces { get; } = faces;
    public Vector3[] Points { get; } = new Vector3[points];
    public Vector3[] Previous { get; } = new Vector3[points];
    public bool[] Pinned { get; } = new bool[points];

    // Scratch for the air's push, a velocity and a sum of pushes a point.
    public Vector3[] Velocities { get; } = new Vector3[points];
    public Vector3[] Pushes { get; } = new Vector3[points];
    public byte[] Shares { get; } = new byte[points];

    public Vector3 Scale;
    public BodyID Body;
    public IntPtr Handle;
    public IntPtr Motion;
    public Vector3 FromPosition;
    public Vector3 ToPosition;
    public Quaternion FromRotation;
    public Quaternion ToRotation;

    /// <summary>Reads where the sheet's points are now into <see cref="Points"/>.</summary>
    public unsafe void Read()
    {
        uint count = 0;
        fixed (Vector3* points = Points)
        {
            SoftBodies.VertexPositions(Handle, points, (uint)Points.Length, &count);
        }
    }
}
