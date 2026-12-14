using System.Numerics;
using JoltPhysicsSharp;

namespace Super.Physics;

/// <summary>
/// Builds a Jolt soft body for each entity with a <see cref="Cloth"/> and a Transform, drops it when either is gone,
/// and builds it again when the cloth or the entity's scale changes. The pinned edges are skinned constraints on one
/// joint that follows the entity: before each step they are skinned to where the entity is along the way, so a pin
/// moved this tick is dragged there over the step rather than jumping. Cloth bodies have no owner in the Owners list,
/// so queries, triggers and contacts skip them.
/// </summary>
internal sealed class ClothSet(World world, PhysicsSystem system)
{
    // Light cotton, until fabrics come.
    private const float MassPerSquareMetre = 0.3f;
    private const float BendCompliance = 1e-3f;
    private const uint Iterations = 8;

    private readonly Dictionary<Entity, LiveCloth> _live = [];
    private readonly HashSet<Entity> _met = [];
    private readonly List<Entity> _gone = [];

    /// <summary>Whether there is any cloth, so a step has something to simulate.</summary>
    public bool Any => _live.Count > 0;

    /// <summary>The entity's points in the world as of the last step, row by row from the top left; empty without cloth.</summary>
    public ReadOnlySpan<Vector3> Points(Entity entity) => _live.TryGetValue(entity, out var live) ? live.Points : [];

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
    /// entities were at the last step to where they are now before each.
    /// </summary>
    public PhysicsUpdateError Update(RagdollSet ragdolls, float seconds, int steps, JobSystem jobs)
    {
        var error = PhysicsUpdateError.None;
        for (int i = 0; i < steps && error == PhysicsUpdateError.None; i++)
        {
            foreach (var (_, live) in _live)
            {
                Skin(live, (i + 1f) / steps, hard: false);
            }

            error = ragdolls.Update(seconds / steps, 1, jobs);
        }

        foreach (var (_, live) in _live)
        {
            live.FromPosition = live.ToPosition;
            live.FromRotation = live.ToRotation;
            Read(live);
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
        system.BodyInterface.ActivateBody(in live.Body);
    }

    private LiveCloth Create(Entity entity, in Cloth cloth, Vector3 scale, Vector3 position, Quaternion rotation)
    {
        List<uint> pinned = [];
        var vertices = Vertices(cloth, scale, pinned);
        using var shared = new SoftBodySharedSettings();
        shared.AddVertex(vertices);
        shared.AddFaces(Faces(cloth.Columns, cloth.Rows));
        Sew(shared.Handle, pinned);
        shared.Optimize();
        var body = AddBody(entity, shared, position, rotation);
        var live = new LiveCloth
        {
            Cloth = cloth,
            Scale = scale,
            Body = body.ID,
            Handle = body.Handle,
            Motion = SoftBodies.MotionProperties(body.Handle),
            Points = new Vector3[vertices.Length],
            FromPosition = position,
            ToPosition = position,
            FromRotation = rotation,
            ToRotation = rotation,
        };
        lock (JoltSystem.Shared)
        {
            Skin(live, 1f, hard: true);
        }

        Read(live);
        return live;
    }

    private JoltPhysicsSharp.Body AddBody(Entity entity, SoftBodySharedSettings shared, Vector3 position, Quaternion rotation)
    {
        using var settings = new SoftBodyCreationSettings(shared, in position, in rotation, JoltSystem.Layer(Collider.DefaultLayer, LayerBits.All))
        {
            NumIterations = Iterations,
            FacesDoubleSided = true,
        };
        var body = system.BodyInterface.CreateSoftBody(settings);
        if (body is null || body.ID.IsInvalid)
        {
            throw new InvalidOperationException($"Entity {entity.Id}'s Cloth couldn't be added: there are already too many bodies, and {JoltSystem.MaxBodies} is the most.");
        }

        var id = body.ID;
        system.BodyInterface.AddBody(in id, Activation.Activate);
        return body;
    }

    /// <summary>The sheet's points at rest in the entity's space, scaled, adding the sewn-on ones to <paramref name="pinned"/>.</summary>
    private static SoftBodySharedSettings.Vertex[] Vertices(in Cloth cloth, Vector3 scale, List<uint> pinned)
    {
        int columns = cloth.Columns;
        int rows = cloth.Rows;
        int across = columns + 1;
        int count = across * (rows + 1);
        float area = cloth.Width * scale.X * cloth.Height * scale.Y;
        float invMass = count / (MassPerSquareMetre * area);
        var vertices = new SoftBodySharedSettings.Vertex[count];
        for (int r = 0; r <= rows; r++)
        {
            for (int c = 0; c <= columns; c++)
            {
                var rest = new Vector3((-0.5f + ((float)c / columns)) * cloth.Width, -(float)r / rows * cloth.Height, 0f) * scale;
                bool pin = IsPinned(cloth.Pinned, c, r, columns, rows);
                vertices[(r * across) + c] = new SoftBodySharedSettings.Vertex(rest, Vector3.Zero, pin ? 0f : invMass);
                if (pin)
                {
                    pinned.Add((uint)((r * across) + c));
                }
            }
        }

        return vertices;
    }

    /// <summary>Adds the constraints that hold the sheet together, and sews the pinned points to the entity.</summary>
    private static unsafe void Sew(IntPtr shared, List<uint> pinned)
    {
        // Stiff along the weave and across it, a little give when bending, and tethers so long sheets don't stretch.
        var attributes = new SoftBodies.VertexAttributes
        {
            Compliance = 0f,
            ShearCompliance = 0f,
            BendCompliance = BendCompliance,
            LraType = SoftBodies.GeodesicTethers,
            LraMaxDistanceMultiplier = 1f,
        };
        SoftBodies.CreateConstraints(shared, &attributes, 1, SoftBodies.DihedralBend, MathF.PI * 8f / 180f);

        // One joint, the entity, with the sheet's rest pose as its bind pose.
        var bind = new SoftBodies.InvBind { JointIndex = 0, Matrix = Matrix4x4.Identity };
        SoftBodies.AddInvBind(shared, &bind);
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

    private static bool IsPinned(ClothEdge pinned, int column, int row, int columns, int rows) =>
        (pinned.HasFlag(ClothEdge.Top) && row == 0)
        || (pinned.HasFlag(ClothEdge.Bottom) && row == rows)
        || (pinned.HasFlag(ClothEdge.Left) && column == 0)
        || (pinned.HasFlag(ClothEdge.Right) && column == columns);

    /// <summary>Two triangles a cell, wound to face +Z.</summary>
    private static SoftBodySharedSettings.Face[] Faces(int columns, int rows)
    {
        int across = columns + 1;
        var faces = new SoftBodySharedSettings.Face[columns * rows * 2];
        int f = 0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < columns; c++)
            {
                uint topLeft = (uint)((r * across) + c);
                uint topRight = topLeft + 1;
                uint bottomLeft = topLeft + (uint)across;
                uint bottomRight = bottomLeft + 1;
                faces[f++] = new SoftBodySharedSettings.Face(topLeft, bottomLeft, topRight, 0);
                faces[f++] = new SoftBodySharedSettings.Face(topRight, bottomLeft, bottomRight, 0);
            }
        }

        return faces;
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

    private static unsafe void Read(LiveCloth live)
    {
        uint count = 0;
        fixed (Vector3* points = live.Points)
        {
            SoftBodies.VertexPositions(live.Handle, points, (uint)live.Points.Length, &count);
        }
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

    private sealed class LiveCloth
    {
        public Cloth Cloth;
        public Vector3 Scale;
        public BodyID Body;
        public IntPtr Handle;
        public IntPtr Motion;
        public Vector3[] Points = [];
        public Vector3 FromPosition;
        public Vector3 ToPosition;
        public Quaternion FromRotation;
        public Quaternion ToRotation;
    }
}
