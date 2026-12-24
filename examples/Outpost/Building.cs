using System.Numerics;
using Super;

namespace OutpostExample;

/// <summary>Builds a tower on the tile the player clicks.</summary>
public sealed class Building(Actions<Control> actions, Input input, Scenery scenery, Scenes scenes, Field field, Look look) : IChangeSystem
{
    public const int Price = 50;

    private static readonly Vector3 Wall = new(0.92f, 0.88f, 0.8f);
    private static readonly Vector3 Roof = new(0.38f, 0.52f, 0.75f);

    // A tower, and the models that are its wall and roof.
    public Effects Effects { get; } = new Effects().Sets<Player>().Spawns<Tower>().Spawns<Model>();

    public Changes Update(ReadOnlyWorld world, GameTime time)
    {
        var changes = world.Changes();

        // Follow the line from the camera through the cursor down to the ground, and build on that tile.
        if (actions.Pressed(Control.Build) && input.Mouse.Ray(scenery.Camera).Ground() is { } spot && field.TileAt(spot) is { } tile)
        {
            TryBuild(world, changes, tile.X, tile.Z);
        }

        return changes;
    }

    /// <summary>Builds a tower on a tile, if it's grass, it's free, and the player can pay. Says whether it did.</summary>
    public bool TryBuild(ReadOnlyWorld world, Changes changes, int x, int z)
    {
        bool onField = x >= 0 && x < Field.Width && z >= 0 && z < Field.Depth;
        if (!onField || field.IsRoad(x, z) || IsBuilt(world, x, z) || world.Only<Player>().Gold < Price)
        {
            return false;
        }

        changes.Update<Player, int>(world.Single<Player>(), Price, Player.Pay);

        // The tower stands on its tile, and its wall and roof are parts that follow it.
        var scene = scenes.Current;
        var tower = changes.Spawn(scene, Transform.At(field.Center(x, z)), new Tower(x, z, Reload: 0f), new Aim());
        changes.Spawn(
            scene,
            new Transform(new Vector3(0, 0.6f, 0), Quaternion.Identity, new Vector3(0.8f, 1.2f, 0.8f)),
            new Model(look.Cylinder, Wall),
            new Parent(tower));
        changes.Spawn(
            scene,
            new Transform(new Vector3(0, 1.6f, 0), Quaternion.Identity, new Vector3(1.1f, 0.8f, 1.1f)),
            new Model(look.Cone, Roof),
            new Parent(tower));
        return true;
    }

    private static bool IsBuilt(ReadOnlyWorld world, int x, int z)
    {
        foreach (var row in world.Query<Tower>())
        {
            if (row.First.X == x && row.First.Z == z)
            {
                return true;
            }
        }

        return false;
    }
}
