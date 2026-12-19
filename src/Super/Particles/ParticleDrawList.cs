using System.Numerics;
using Rendition;

namespace Super;

/// <summary>
/// The particles a frame draws: the ones worked out here, and the simulated emitters handed on to run on the GPU
/// with steps of the view clock's tick.
/// </summary>
internal sealed class ParticleDrawList
{
    public List<Particle> Stateless { get; } = [];

    public List<SimulatedParticleDraw> Simulated { get; } = [];

    /// <summary>The simulated draws drawn as models, each with its place in <see cref="Simulated"/>.</summary>
    public List<SimulatedModel> Models { get; } = [];

    /// <summary>How long one tick of the view's clock is: the step a simulated emitter takes.</summary>
    public float TickSeconds { get; private set; } = 1f / 60f;

    /// <summary>Which layers of an effect drawing adds. An emitter entity draws its endless layers apart from the rest.</summary>
    public ParticleLayers Layers { get; set; } = ParticleLayers.All;

    /// <summary>Empties both lists for a new frame with this tick length, or 1/60 s when the clock has none, as in a test.</summary>
    public void Clear(float tickSeconds)
    {
        Stateless.Clear();
        Simulated.Clear();
        Models.Clear();
        TickSeconds = tickSeconds > 0f ? tickSeconds : 1f / 60f;
    }
}

/// <summary>A simulated draw drawn as a model: its place in the frame's simulated draws, the model and its tint.</summary>
internal readonly record struct SimulatedModel(int Draw, ModelRef Model, Vector3? Color);

/// <summary>Which layers of an effect to draw: all of them, only the ones that end, or only the endless ones.</summary>
internal enum ParticleLayers
{
    All,
    Ending,
    Endless,
}
