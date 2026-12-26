using System.Numerics;
using Super;
using Super.Physics;

namespace SkylarkExample;

/// <summary>Says where the bird means to walk, puts it back home when it falls, and turns the camera.</summary>
public sealed class Bird(World world, Actions<Control> actions, Chase chase, Journey journey, Levels levels) : ISystem
{
    public const float Speed = 6f;

    public void Update(GameTime time)
    {
        float floor = levels.Current.Start.Y - Levels.FallDepth;

        foreach (var row in world.Query<Hero, Transform, Walking>())
        {
            // Walking takes the bird there after Update, and its Jumper does the falling, the jumping and the riding on lifts.
            var walk = chase.Walk(actions.Vector(Control.Move)) * Speed;
            row.Third.Velocity = walk;
            row.Third.Jump = actions.Down(Control.Jump);

            if (walk.LengthSquared() > 0.01f)
            {
                row.Second.Rotation = Transform.Facing(Vector3.Zero, walk).Rotation;
            }

            if (row.Second.Position.Y < floor)
            {
                world.Teleport(row.Entity, row.Second with { Position = row.First.Home });
                world.Get<Jumper>(row.Entity).Rise = 0f;

                // It lands home standing, whatever the stick says this tick.
                row.Third = default;
                journey.Falls++;
                chase.Jump();
            }

            chase.Turn();
        }
    }

    /// <summary>Stands the bird still, for when nobody is playing: it would keep walking the way it last meant to.</summary>
    public void Stand()
    {
        foreach (var row in world.Query<Hero, Walking>())
        {
            row.Second.Velocity = Vector3.Zero;
            row.Second.Jump = false;
        }
    }
}
