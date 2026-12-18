using System.Numerics;

namespace Rendition;

/// <summary>
/// One simulated emitter drawn this frame, handed to the renderer to run on the GPU instead of being worked out here.
/// The key names its pool from frame to frame, so the same key keeps its particles.
/// </summary>
/// <param name="Key">The draw's key mixed with the emitter's place in its effect.</param>
/// <param name="Program">The emitter, compiled to the ops the GPU runs.</param>
/// <param name="Transform">Where the emitter is in the world, its offset in the effect taken in.</param>
/// <param name="Age">Seconds since the emitter started, its delay in the effect taken off.</param>
/// <param name="TickSeconds">How long one step of the simulation is: the view clock's tick.</param>
/// <param name="Seed">The number each particle's dice number is made from with its own, as the CPU makes it for a stateless emitter.</param>
public readonly record struct SimulatedParticleDraw(
    long Key,
    ParticleProgram Program,
    Matrix4x4 Transform,
    float Age,
    float TickSeconds,
    uint Seed)
{
    /// <summary>
    /// The parts each particle is drawn as, when the program draws models, with their tints: one placed draw each, from
    /// the frame after the particles move. Null draws nothing for a program that draws models.
    /// </summary>
    public DrawItem[]? Model { get; init; }
}
