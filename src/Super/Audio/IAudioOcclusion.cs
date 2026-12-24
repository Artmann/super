using System.Numerics;

namespace Super;

/// <summary>
/// Says how much stands between the listener and a sound, so walls muffle it. A grid game can answer from its own
/// walls, and <c>PhysicsOcclusion</c> in Super.Physics answers with rays. Hand it to <see cref="Audio.Occlude"/>.
/// </summary>
public interface IAudioOcclusion
{
    /// <summary>
    /// How blocked the way from <paramref name="listener"/> to <paramref name="source"/> is, from 0 (clear) to 1 (fully
    /// blocked). Asked on the game thread, about ten times a second for each placed sound within its reach.
    /// </summary>
    float Occlusion(Vector3 listener, Vector3 source);
}
