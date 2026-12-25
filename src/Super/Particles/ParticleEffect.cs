using System.Globalization;
using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// Emitters on a timeline, drawn together under one key. A tree falling might puff dust
/// at its stump straight away and throw up a line of it where it lands a second later:
/// <code>
/// static readonly ParticleEffect TreeFall = new ParticleEffect()
///     .Add(StumpPuff, offset: new Vector3(-0.5f, 0f, 0f))
///     .Add(LandingDust, delay: 1.1f);
/// </code>
/// Each emitter gets its own pattern from the key, so two emitters that are alike still
/// look different. Adding gives back a new effect, so shared ones never change. An
/// emitter can be drawn on its own too; it turns into an effect of just itself.
/// </summary>
public sealed class ParticleEffect
{
    private readonly Layer[] _layers;

    /// <summary>An effect with nothing in it yet.</summary>
    public ParticleEffect()
        : this([])
    {
    }

    private ParticleEffect(Layer[] layers)
    {
        _layers = layers;
        foreach (var layer in layers)
        {
            float end = layer.Delay + layer.Emitter.Duration;
            Duration = MathF.Max(Duration, end);
            if (layer.IsEndless)
            {
                HasEndless = true;
            }
            else
            {
                EndingDuration = MathF.Max(EndingDuration, end);
            }
        }
    }

    /// <summary>Seconds from the start until the last particle has gone. Past this, drawing adds nothing.</summary>
    public float Duration { get; }

    /// <summary>Like <see cref="Duration"/>, but only for the layers that end.</summary>
    internal float EndingDuration { get; }

    /// <summary>Whether a layer never ends, as a simulated emitter with a rate does.</summary>
    internal bool HasEndless { get; }

    /// <summary>
    /// Adds an emitter that starts this many seconds after the effect does, with its middle
    /// moved by the offset in the effect's own space. A line drawn from and to stretches
    /// the offset's x with the line, so -0.5 is the start and 0.5 the end.
    /// </summary>
    public ParticleEffect Add(ParticleEmitter emitter, float delay = 0f, Vector3 offset = default)
    {
        ArgumentNullException.ThrowIfNull(emitter);
        if (!(delay >= 0f) || !float.IsFinite(delay))
        {
            throw new ArgumentOutOfRangeException(nameof(delay), delay, "An emitter's delay can't be negative.");
        }

        if (!float.IsFinite(offset.X) || !float.IsFinite(offset.Y) || !float.IsFinite(offset.Z))
        {
            throw new ArgumentOutOfRangeException(nameof(offset), offset, "An emitter's offset must be a real number on every axis.");
        }

        return new ParticleEffect([.. _layers, new Layer(emitter, delay, offset)]);
    }

    /// <summary>Lists the emitters with their delays and offsets.</summary>
    public override string ToString() =>
        $"ParticleEffect [{string.Join(", ", _layers.Select(l => string.Create(CultureInfo.InvariantCulture, $"{l.Emitter} at {l.Delay} s, {l.Offset}")))}]";

    /// <summary>
    /// Adds the particles alive at this age, the shapes' x stretched by the given factor. A simulated emitter isn't
    /// worked out here: while it runs, it goes on the list's simulated draws for the renderer, keyed by the draw's key and
    /// its place in the effect.
    /// </summary>
    internal void Emit(int key, float age, in Matrix4x4 transform, float stretch, ParticleDrawList into)
    {
        if (!(age >= 0f) || age >= Duration)
        {
            return;
        }

        uint keySeed = ParticleHash.Mix(unchecked((uint)key));
        for (int i = 0; i < _layers.Length; i++)
        {
            var layer = _layers[i];
            if (!layer.IsIn(into.Layers))
            {
                continue;
            }

            float layerAge = age - layer.Delay;
            uint seed = ParticleHash.Mix(unchecked(keySeed + (uint)i * 0x27D4EB2Fu));
            if (layer.Emitter.IsSimulated)
            {
                if (layerAge >= 0f && layerAge < layer.Emitter.Duration)
                {
                    Simulate(layer, ((long)key << 32) | (uint)i, (layerAge, seed), (transform, stretch), into);
                }

                continue;
            }

            layer.Emitter.Emit(seed, layerAge, new ParticlePlacement(transform, layer.Offset, stretch), into.Stateless);
        }
    }

    // Hands a simulated layer on to run on the GPU under its key, with its model when it draws models.
    private static void Simulate(Layer layer, long key, (float Age, uint Seed) at, (Matrix4x4 Transform, float Stretch) place, ParticleDrawList into)
    {
        var offset = new Vector3(layer.Offset.X * place.Stretch, layer.Offset.Y, layer.Offset.Z);
        var program = ParticleCompiler.ProgramOf(layer.Emitter);
        if (layer.Emitter.Settings.Model is var (model, color))
        {
            into.Models.Add(new SimulatedModel(into.Simulated.Count, model, color));
        }

        into.Simulated.Add(new SimulatedParticleDraw(
            key,
            program,
            Matrix4x4.CreateTranslation(offset) * place.Transform,
            at.Age,
            into.TickSeconds,
            ParticleHash.Mix(at.Seed ^ program.Settings.Seed)));
    }

    private readonly record struct Layer(ParticleEmitter Emitter, float Delay, Vector3 Offset)
    {
        public bool IsEndless => float.IsPositiveInfinity(Emitter.Duration);

        public bool IsIn(ParticleLayers layers) => layers switch
        {
            ParticleLayers.Ending => !IsEndless,
            ParticleLayers.Endless => IsEndless,
            _ => true,
        };
    }
}
