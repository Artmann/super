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

    /// <summary>Where the wall stands, just past where the player can walk, and where the box is.</summary>
    public const float X = HouseSize + 0.6f;
    public static readonly Vector3 MusicBox = new(X + 2.4f, 0f, -1f);

    /// <summary>The middle of the doorway, along z, and half its width.</summary>
    public const float DoorZ = -1f;
    public const float DoorHalf = 1.2f;

    private const float Height = 1.6f;
    private const float Thick = 0.3f;

    // How far past the doorway's edge the way to the box is before the wall blocks all of it, in metres.
    private const float Edge = 0.8f;

    private static readonly Vector3 WallColor = new(0.62f, 0.56f, 0.48f);
    private static readonly Vector3 BoxColor = new(0.55f, 0.18f, 0.3f);

    /// <summary>Builds the wall's two halves and the box behind them, on a floor of its own.</summary>
    public static void Build(Scene scene, SoundRef tune, Vector3 floor)
    {
        Half(scene, -HouseSize, DoorZ - DoorHalf);
        Half(scene, DoorZ + DoorHalf, HouseSize);
        scene.Spawn(new Transform(new Vector3(X + 2.4f, -0.6f, DoorZ), Quaternion.Identity, new Vector3(4.8f, 0.2f, 5f)), new Model(ModelRef.Cube, floor));

        // The camera is about 14 m from the player, so the box is at full volume from there.
        scene.Spawn(Transform.At(MusicBox, 0.8f), new Model(ModelRef.Cube, BoxColor), new Sound(tune, Volume: 0.8f, Near: 16f, Far: 40f));
    }

    private static void Half(Scene scene, float from, float to) =>
        scene.Spawn(new Transform(new Vector3(X, Height / 2f - 0.5f, (from + to) / 2f), Quaternion.Identity, new Vector3(Thick, Height, to - from)), new Model(ModelRef.Cube, WallColor));

    public float Occlusion(Vector3 listener, Vector3 source)
    {
        // Where the straight way from the player to the sound crosses the wall.
        var from = player.Position;
        float along = (X - from.X) / (source.X - from.X);
        float z = from.Z + (source.Z - from.Z) * along;
        return Math.Clamp((MathF.Abs(z - DoorZ) - DoorHalf) / Edge, 0f, 1f);
    }
}
