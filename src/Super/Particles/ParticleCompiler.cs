using System.Numerics;
using System.Runtime.CompilerServices;
using Rendition;

namespace Super;

/// <summary>
/// Turns a simulated emitter into the op lists the GPU runs: the shape and start speeds when a particle is born, the
/// forces every tick, and the motions and looks when it is drawn. Each op keeps the salt its node rolls its dice with on
/// the CPU, so a particle gets the same random numbers either way.
/// </summary>
internal static class ParticleCompiler
{
    // Emitters are made once and drawn every frame, so each is compiled once and kept as long as the emitter is.
    private static readonly ConditionalWeakTable<ParticleEmitter, ParticleProgram> Compiled = [];

    /// <summary>What the GPU runs for a simulated emitter, compiled the first time it's asked for.</summary>
    public static ParticleProgram ProgramOf(ParticleEmitter emitter) => Compiled.GetValue(emitter, Compile);

    public static ParticleProgram Compile(ParticleEmitter emitter)
    {
        if (!emitter.IsSimulated)
        {
            throw new InvalidOperationException("Only a simulated emitter runs on the GPU: call .Simulated() on it first.");
        }

        var settings = emitter.Settings;
        if (settings.Fewest > 0)
        {
            throw new NotSupportedException("A count range on a simulated emitter comes in a later version.");
        }

        var tables = new List<Vector4>();
        var spawn = new List<ParticleOp> { Salted(settings.Shape.Op(tables), ParticleEmitter.ShapeSalt) };
        var update = new List<ParticleOp>();
        var write = new List<ParticleOp>();
        var nodes = emitter.Nodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i] is EventNode || Replaced(nodes, i))
            {
                continue;
            }

            var op = Salted(nodes[i].Op(tables), ParticleStages.SaltOf(i));
            (op.Code <= ParticleOpCode.SpeedCone ? spawn : op.Code <= ParticleOpCode.CollideDepth ? update : write).Add(op);
        }

        return new ParticleProgram
        {
            Spawn = [.. spawn],
            Update = WithDrag(update),
            Write = [.. write],
            Tables = [.. tables],
            Children = ChildrenOf(nodes),
            Duration = emitter.Duration,
            Settings = new ParticleProgramSettings(
                settings.Count, settings.Lifetime, settings.LifetimeSpread, ParticleHash.Seed(settings.Seed), settings.Birth.Compiled(), SpriteOf(settings.Sprite, settings)),
        };
    }

    /// <summary>An op with this code and settings, for a node to fill in.</summary>
    public static ParticleOp Op(ParticleOpCode code, Vector4 a = default, Vector4 b = default) => new() { Code = code, A = a, B = b };

    /// <summary>Adds rows to the tables and gives back where they start.</summary>
    public static uint Table(List<Vector4> tables, Vector4[] rows)
    {
        uint start = (uint)tables.Count;
        tables.AddRange(rows);
        return start;
    }

    /// <summary>Whether a later node of the same kind takes this one's place: an emitter has one floor and one collide.</summary>
    private static bool Replaced(ReadOnlySpan<ParticleNode> nodes, int i)
    {
        if (nodes[i] is not (FloorNode or CollideNode))
        {
            return false;
        }

        foreach (var later in nodes[(i + 1)..])
        {
            if (later.GetType() == nodes[i].GetType())
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The last emitter added for each event, compiled.</summary>
    private static (ParticleProgram Program, int PerEvent, ParticleEvent On)[] ChildrenOf(ReadOnlySpan<ParticleNode> nodes) =>
        [.. nodes.ToArray().OfType<EventNode>()
            .GroupBy(node => node.On)
            .Select(group => group.Last())
            .Select(node => (ProgramOf(node.Emitter), node.PerEvent, node.On))];

    private static ParticleOp Salted(ParticleOp op, uint salt)
    {
        op.Salt = salt;
        return op;
    }

    /// <summary>The update ops, with all the emitter's drag in each wind's w: drag is what pulls particles along with the air.</summary>
    private static ParticleOp[] WithDrag(List<ParticleOp> update)
    {
        float drag = update.Where(op => op.Code == ParticleOpCode.ForceDrag).Sum(op => op.A.X);
        var ops = update.ToArray();
        for (int i = 0; i < ops.Length; i++)
        {
            if (ops[i].Code == ParticleOpCode.ForceWind)
            {
                ops[i].A.W = drag;
            }
        }

        return ops;
    }

    // The sprite as the GPU draws it, with the ribbon flag when each particle is a strip back to the one born before it,
    // or the model flag when each is drawn as a model.
    private static ParticleSpriteSettings SpriteOf(ParticleSprite? sprite, in ParticleSettings settings)
    {
        int shape = settings.Ribbon ? Particle.Ribbon : settings.Model is null ? 0 : Particle.Model;
        if (sprite is not { } s)
        {
            return new ParticleSpriteSettings { Flags = shape, Columns = 1, Rows = 1, StartAngle = float.NaN };
        }

        var book = s.Flipbook ?? new ParticleFlipbook(1, 1);
        return new ParticleSpriteSettings
        {
            Texture = checked(s.Texture.Index + 1),
            Generation = s.Texture.Generation,
            Flags = ParticleSprites.Flags(s) | shape,
            Columns = book.Columns,
            Rows = book.Rows,
            FramesPerSecond = book.FramesPerSecond,
            PickOne = book.PickOne,
            StretchSeconds = s.StretchSeconds,
            StartAngle = s.StartAngle ?? float.NaN,
        };
    }
}
