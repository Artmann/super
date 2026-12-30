using System.Numerics;
using Super;

namespace Rooms;

/// <summary>
/// The wall along the right side of the house, with one doorway, and the music box playing behind it. It answers how
/// much the wall muffles the box: the camera hangs high above, so it goes by where the player stands instead.
/// </summary>
internal sealed class HouseWall(PlayerMover player) : IAudioOcclusion
{
    /// <summary>How far the house goes each way from its middle, which is half as long as the wall.</summary>
    public const float HouseSize = 5f;

    /// <summary>Where the wall stands, just past where the player can walk, and where the box is, as <c>content/scenes/house.scene</c> places them.</summary>
    public const float X = HouseSize + 0.6f;
    public static readonly Vector3 MusicBox = new(X + 2.4f, 0f, -1f);

    /// <summary>The middle of the doorway, along z, and half its width.</summary>
    public const float DoorZ = -1f;
    public const float DoorHalf = 1.2f;

    // How far past the doorway's edge the way to the box is before the wall blocks all of it, in metres.
    private const float Edge = 0.8f;

    public float Occlusion(Vector3 listener, Vector3 source)
    {
        // Where the straight way from the player to the sound crosses the wall.
        var from = player.Position;
        float along = (X - from.X) / (source.X - from.X);
        float z = from.Z + (source.Z - from.Z) * along;
        return Math.Clamp((MathF.Abs(z - DoorZ) - DoorHalf) / Edge, 0f, 1f);
    }
}
