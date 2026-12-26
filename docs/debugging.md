# Debug drawing

Debug drawing puts lines, boxes, spheres and labels into the world so you can see what your game is thinking: where an enemy is heading, what a ray hit, how big a trigger is.
They're drawn over the finished picture in flat colour, at a fixed thickness in pixels, so they stay readable however the scene is lit.
Where the world is in front of them they still show, faintly.

![A stuntman, and the same moment with the ragdoll's bodies drawn as debug wireframes in the bodies channel](media/cannonball-bodies.webp)

There are two places to draw.
`view.Debug` lasts one frame, like everything else in [`Draw`](views.md):

```csharp
public void Draw(View view)
{
    view.Debug.Arrow(guard.Position, guard.Target, Color.Yellow, "ai");
    view.Debug.Text(guard.Position + Vector3.UnitY * 2f, guard.State.ToString(), Color.White, "ai");
}
```

`DebugDraw` is a service for drawing from `Update`, a system or anything else that has no view.
A shape drawn there shows until the next tick, so one you draw every tick stays up.
`For(seconds)` keeps a shape for longer, such as where a shot landed:

```csharp
public sealed class MyGame(Physics physics, DebugDraw debug) : IGame
{
    public void Update(GameTime time)
    {
        if (physics.Queries.Raycast(new Ray(muzzle, aim), reach: 50f) is { } hit)
        {
            debug.For(2f).Sphere(hit.Point, 0.1f, Color.Red, "shots");
        }
    }
}
```

`For` gives back the same canvas for the same time, so calling it every tick doesn't allocate.

## Shapes

Both places have the same calls.
Each takes a colour and a look, and works in world units.

| Call | Draws |
| --- | --- |
| `Line(from, to, color)` | A line between two points |
| `Ray(origin, direction, color)` | A line from a point along a direction, as long as the direction |
| `Arrow(from, to, color)` | A line with a head at `to` |
| `Path(points, color, closed)` | Lines through the points in order, and back to the first when `closed` |
| `Box(center, size, color)` | A box lined up with the axes |
| `Box(transform, color)` | A unit box moved by a transform, for one that's turned or scaled |
| `Circle(center, normal, radius, color)` | A circle facing along the normal |
| `Sphere(center, radius, color)` | Three circles, one round each axis |
| `Capsule(from, to, radius, color)` | A capsule whose middle runs between the two points |
| `Axes(transform, size)` | A transform's x, y and z, in red, green and blue |
| `Text(position, text, color)` | A label centred just above a point |

Colours are written as anywhere else in Super, such as `Color.Red` or `new Color(1f, 0.45f, 0.1f)`.
Labels are 13 points, at the [interface's scale](interfaces.md#scale).

## The look

The last argument is a `DebugLook`:

| Field | What it does |
| --- | --- |
| `Channel` | The group the shape belongs to, such as `"ai"` or `"physics"`. A shape with no channel always shows |
| `Thickness` | Line thickness in window pixels, up to 64. 0, the default, means 2 |
| `OnTop` | Shows the shape in full where the world is in front of it, instead of faintly |

A channel name on its own converts to a look, so `Color.Red, "ai"` is enough for most shapes.
For more, write the look out: `new DebugLook("bodies", Thickness: 3f, OnTop: true)`.

## Channels

Shapes in a named channel are hidden until you show the channel.
That way you can leave debug drawing in your game and turn it on when you need it.
Show channels from the command line:

```
dotnet run --project MyGame -- --debug ai,physics
```

Or from code, through the `DebugDraw` service, such as on a key:

```csharp
if (input.Pressed(Key.F4))
{
    debug.Toggle("ai");
}
```

`Show`, `Hide`, `Toggle` and `Shows` take a channel name, and case doesn't matter.
To list such keys on screen, with each in bold while its channel shows, use [`DemoKeys`](interfaces.md#keys-for-a-demo).
A shape in a hidden channel costs almost nothing, but working out what to draw might not, so check `debug.Shows("ai")` first when that's expensive.
The [Cannonball](../examples/Cannonball) example draws its ragdoll's bodies in the `bodies` channel, shown with D or `--debug bodies`.

`--debug` is not `--debug-view`, which shows the scene another way, such as [unlit or as wireframe](rendering.md#seeing-without-light-and-as-wireframe).
See [the command line](command-line.md).

## In tests

`run.Debug` in a [headless run](testing.md) is the last frame's `view.Debug`, with the shapes from `DebugDraw` copied in.
`Lines` lists every line the shapes broke into, with its ends, colour and look, and `Labels` lists every label.
`Count(channel)` counts the lines in a channel, or those with no channel for `null`.
Shapes in hidden channels aren't there.
Labels also show in `run.ShownText`, since the interface draws them.

## Limits

- Shapes are lines only, so there are no filled shapes.
- Labels are always 13 points in the interface's default font.
- Grids have their own overlays, `Grid`, `GridLabels`, `GridHeat` and `Cells`, described in [grids](grids.md#seeing-a-grid-while-you-work).
