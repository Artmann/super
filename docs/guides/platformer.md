# Build a 3D platformer

In this guide you'll build Skylark, a small 3D platformer, from an empty folder to a game with two levels, a title screen and a best time.
You play a round yellow bird on a string of islands in the sky.
Hop between them, ride the lifts, push a crate to reach a high ledge, and find every gem to light the beacon that takes you to the next level.

You'll need to know C#, but nothing about games or Super.
Each chapter adds one piece and ends with a game you can run, so you can stop at any point and still have something that works.
The whole thing takes an hour or two.

If you've done the [tower defense guide](tower-defense.md), the first chapter will feel familiar.
After that, this one goes somewhere else: physics, a character you steer, a camera that follows, and levels that follow each other.
You don't need to have read it.

Everything is drawn with simple shapes that Super makes for you, so there's nothing to download: no models, no textures, no sounds.
The finished game is in [examples/Skylark](../../examples/Skylark) if you'd like to peek ahead.

![Skylark, drawn as a cartoon: a round yellow bird standing on a wooden crate beside a tall grey rock, on a bright green island with pointed trees, with blue gems hovering over more islands and a wooden lift in the blue sky behind](../media/skylark-hero.webp)

What you'll need:

- The .NET 10 SDK
- Windows with a GPU that supports Vulkan 1.3 or Direct3D 12, or a Mac with Apple silicon

## 1. An island in the sky

Start with a new console app and add Super:

```
dotnet new console -n Skylark
cd Skylark
dotnet add package Super
```

Super is one NuGet package.
It holds the engine, the renderer, the physics and the test helpers, and it sets up the build for you, so there's nothing to add to the project file.

### The game

A Super game is a class that implements `IGame`.
Its heart is `Update(GameTime time)`, which runs a fixed number of times a second, 30 by default.
Each run is called a tick.
This is where the game happens: the bird walks, lifts glide, gems get found.

What you see comes from the world.
The world holds entities, and an entity is a handful of small values called components: where it is, what model it is, what colour.
Put an entity with a `Transform` and a `Model` in the world and it's drawn every frame until you take it out again.
You never draw anything by hand.

That split matters more than anything else in Super.
The game changes the world in `Update`, and drawing only ever looks at it, so the game can run with no window at all, which is how you'll test it later.

### A level is data

A platformer is mostly its levels, so write a level down as plain data, and have one method that builds whatever level it's given.
The data first.
Make a file called `Levels.cs`:

```csharp
using System.Numerics;

namespace SkylarkExample;

/// <summary>An island to stand on, given by the middle of its top.</summary>
public readonly record struct Island(Vector3 Top, float Width, float Depth, float Height = 0.5f);

/// <summary>Everything in one level.</summary>
public sealed record Level(string Name, Vector3 Start, Island[] Islands);

/// <summary>The levels, and which one is being played.</summary>
public sealed class Levels
{
    private static readonly Level FirstHops = new(
        "First hops",
        Start: new Vector3(0, 0, 1),
        Islands:
        [
            new Island(new Vector3(0, 0, 0), 8, 8),
            new Island(new Vector3(0, 0.6f, -8), 4, 4),
            new Island(new Vector3(0, 1.2f, -14), 4, 4),
            new Island(new Vector3(17, 1.2f, -14), 6, 6),
        ]);

    /// <summary>Every level, in the order they're played.</summary>
    public static IReadOnlyList<Level> All { get; } = [FirstHops];

    /// <summary>The level being played.</summary>
    public Level Current => All[0];
}
```

Super measures the world in metres, with y pointing up, so the ground is the x and z plane.
An `Island` is given by the middle of its top, because that's the part you stand on, and the number you'll care about when you decide how high a jump has to be.
The first island is 8 metres square at height 0.
The next is 0.6 metres higher and its near edge is 2 metres away, and so on.

The colours get a file of their own, so they're easy to find and change.
Colours in the 3D world are `Vector3`s of red, green and blue.
Make `Palette.cs`:

```csharp
using System.Numerics;

namespace SkylarkExample;

/// <summary>The colours Skylark is painted with, as red, green and blue.</summary>
public static class Palette
{
    public static readonly Vector3 Grass = new(0.3f, 0.62f, 0.18f);
}
```

### Building the scene

Now the method that turns a level into things you can see.
Make `Scenery.cs`:

```csharp
using System.Numerics;
using Super;

namespace SkylarkExample;

/// <summary>Builds the level being played into a scene: the light, the islands and everything on them.</summary>
public sealed class Scenery(Levels levels)
{
    /// <summary>Spawns the level into a scene. Hand it to <c>scenes.Go</c>.</summary>
    public void Build(Scene scene)
    {
        var level = levels.Current;
        Light(scene);

        foreach (var island in level.Islands)
        {
            Island(scene, island);
        }

        scene.Spawn(new Camera(new Vector3(0, 8, 13), new Vector3(0, 0, -5)));
    }

    /// <summary>A warm sun with crisp shadows, and a blue sky all around.</summary>
    private static void Light(Scene scene)
    {
        scene.Spawn(
            new Sun(Direction: new Vector3(0.7f, 1.6f, 1.1f), Color: new Vector3(2.6f, 2.4f, 2.1f)),
            new Shadows(Radius: 40f, SunSize: 0.03f),
            new Sky(new SkySettings
            {
                Zenith = new Vector3(0.16f, 0.42f, 0.9f),
                Horizon = new Vector3(0.6f, 0.8f, 1f),
                Ground = new Vector3(0.3f, 0.55f, 0.95f),
                Brightness = 0.55f,
            }));
    }

    /// <summary>A slab of grass.</summary>
    private static void Island(Scene scene, Island island)
    {
        var slab = new Transform(
            island.Top - new Vector3(0f, island.Height / 2f, 0f),
            Quaternion.Identity,
            new Vector3(island.Width, island.Height, island.Depth));
        scene.Spawn(slab, new Model(ModelRef.Cube, Palette.Grass));
    }
}
```

There's a lot packed in here, so let's go through it.

`Scenery` asks for `Levels` in its constructor, so it can find the level being played.
You'll see how it gets one in a moment.

`Build` takes a `Scene`.
A scene is a group of entities that come and go together: when the game goes to another scene, or builds this one again, everything spawned into it is taken away first.
That's exactly what a level is, and chapter 7 uses it to move to the next level.

The sun gives the light, `Shadows` says how far around the camera shadows are drawn, and the sky gives a soft blue light from all around.
They share one entity, since each component only says one thing.
The sun's colour is light, not paint, so it can go past 1 to be bright.
The sky's `Ground` colour is what you see when you look down.
It's blue here, because there's only more sky down there.

Each island is an entity with two components.
Its `Transform` says where it is and stretches it into a slab, and its `Model` says it's a `ModelRef.Cube`, coloured green.
`ModelRef.Cube` is one of Super's [built-in shapes](../rendering.md#built-in-shapes), a 1 metre cube, so a scale of 8 by 0.5 by 8 makes a slab that size.
A `Transform` is the middle of the thing, which is why the slab sits half its height below its top.

The camera is an entity too.
It sits 8 metres up and 13 back, looking at a spot a little past the first island.
It'll do until chapter 3.

See [The world](../ecs.md) for more on entities and components.

Now the game itself.
Make `SkylarkGame.cs`:

```csharp
using Super;

namespace SkylarkExample;

public sealed class SkylarkGame(Scenery scenery, Scenes scenes) : IGame
{
    public void Load()
    {
        scenes.Go(scenery.Build);
    }

    public void Update(GameTime time)
    {
    }
}
```

`Load` runs once, before the first tick.
It asks `Scenes` to go to a scene built by `scenery.Build`.

### Asking for what you need

`SkylarkGame` takes `Scenery` and `Scenes` in its constructor, and `Scenery` takes `Levels`.
Super makes the game for you and gives each class whatever its constructor asks for, using the same dependency injection as ASP.NET.
`Scenes` is Super's own, but `Levels` and `Scenery` are yours, so you tell Super about your classes once.
Make `SkylarkServices.cs`:

```csharp
using Microsoft.Extensions.DependencyInjection;

namespace SkylarkExample;

public static class SkylarkServices
{
    /// <summary>Everything the game asks for. Program.cs and the tests both call this.</summary>
    public static IServiceCollection AddSkylark(this IServiceCollection services) => services
        .AddSingleton<Levels>()
        .AddSingleton<Scenery>();
}
```

Keeping the list in one method means the tests in chapter 9 can use it too.
Each new class in this guide gets one more `AddSingleton` line here.

### Starting it

Last, replace everything in `Program.cs` with:

```csharp
using SkylarkExample;
using Super;

Game.Run<SkylarkGame>(
    new GameOptions { Title = "Skylark", Id = "skylark", Width = 1280, Height = 720 },
    services => services.AddSkylark());
```

`Game.Run` opens a window and runs the game until you close it.
The `Id` names the folder the game keeps its saved files in, which you'll use in chapter 7.
Run it:

```
dotnet run -c Release
```

![Four flat green islands floating in a blue sky, seen from above and behind](../media/skylark-island.webp)

Four islands in the sky, and nobody on them yet.

The game in the repository references the engine's projects instead of the NuGet package, so it builds against the latest code.
That's the only difference from yours.

## 2. A bird that walks

A platformer needs solid ground and something that can stand on it.
Both come from physics.

### Turning physics on

Physics is a set of services you add next to your own.
In `SkylarkServices.cs`:

```csharp
using Microsoft.Extensions.DependencyInjection;
using Super.Physics;

namespace SkylarkExample;

public static class SkylarkServices
{
    public static IServiceCollection AddSkylark(this IServiceCollection services) => services
        .AddSuperPhysics()
        .AddSingleton<Levels>()
        .AddSingleton<Scenery>()
        .AddSingleton<Bird>();
}
```

You'll write `Bird` in a moment.

### Solid ground

So far an island is only a picture.
To make it solid, give it a `Collider`, which is its shape as far as physics cares, and a `Body`, which says how it moves.
Add `using Super.Physics;` to the top of `Scenery.cs` and change the last line of `Island`:

```csharp
scene.Spawn(slab, new Model(ModelRef.Cube, Palette.Grass), Collider.Box(Vector3.One), Body.Static);
```

`Body.Static` means it never moves.
The box is 1 metre each way, and like the model it's stretched by the transform's scale, so the solid part is the same slab you see.

### What the bird is

Facts about an entity that belong to your game go in components of your own.
A component is a struct, and a `record struct` keeps it short.
Make `Components.cs`:

```csharp
using System.Numerics;

namespace SkylarkExample;

/// <summary>The bird the player hops around as.</summary>
/// <param name="Home">Where it goes back to after a fall.</param>
public record struct Hero(Vector3 Home);
```

`Home` is where the bird starts.
You'll use it in chapter 4, when it can fall off.

Now spawn the bird.
In `Palette.cs`, add two colours under `Grass`:

```csharp
public static readonly Vector3 Feathers = new(1f, 0.72f, 0.15f);
public static readonly Vector3 Beak = new(0.95f, 0.5f, 0.2f);
```

Then add these two methods at the bottom of `Scenery`, and a call to `Bird(scene, level.Start);` in `Build`, after the islands:

```csharp
/// <summary>The bird: a capsule that walks, with its body and beak riding along as children.</summary>
private static void Bird(Scene scene, Vector3 start)
{
    var bird = scene.Spawn(
        Transform.Facing(start, -Vector3.UnitZ),
        Collider.Capsule(height: 1.1f, radius: 0.4f),
        new Character(),
        new Jumper(JumpSpeed: 9.5f, Gravity: 24f),
        new Walking(),
        new Hero(start));

    // A cone points up, so tip it forward for the beak. The bird faces +z.
    var straight = Quaternion.Identity;
    var forward = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f);
    Part(scene, bird, new Transform(new Vector3(0, 0.55f, 0), straight, new Vector3(0.9f, 0.9f, 1f)), ModelRef.Sphere, Palette.Feathers);
    Part(scene, bird, new Transform(new Vector3(0, 0.6f, 0.55f), forward, new Vector3(0.25f, 0.3f, 0.25f)), ModelRef.Cone, Palette.Beak);
}

/// <summary>One piece of the bird. Its place is measured from the bird's feet.</summary>
private static void Part(Scene scene, Entity bird, Transform place, ModelRef shape, Vector3 color) =>
    scene.Spawn(new Parent(bird), place, new Model(shape, color));
```

The bird itself has no model at all.
It's a capsule, a pill shape 1.1 metres tall, with a `Character` component.
A character is a body you move yourself: you say which way it wants to go, and physics slides it along the ground and stops it at walls.
Its `Transform` is at its feet, so starting it at the island's top stands it on the island.

A character has no gravity of its own.
The `Jumper` next to it adds what a platformer's hero needs: it falls, and in chapter 4 it will jump.
Its gravity is 24 metres a second each second, a good deal stronger than the real 9.8.
Platformers nearly always do this, because real gravity makes a jump feel like floating.

What you see are two more entities, a sphere and a cone, each with a `Parent`.
A child's `Transform` is measured from its parent, so the body sits 0.55 metres above the feet and the beak sticks out in front, and both follow wherever the capsule goes.
Keeping the look in children means you can add a tail and wings later without touching how the bird moves.

`Transform.Facing(start, -Vector3.UnitZ)` puts the bird at the start, looking away from the camera.

### What the player can do

Super doesn't want your game to ask "is W down?".
Name the things a player can do, and bind keys to them in one place.
Make `Controls.cs`:

```csharp
namespace SkylarkExample;

/// <summary>Everything the player can do. Which key, button or stick does it is set in SkylarkGame.Load.</summary>
public enum Control
{
    Move,
}
```

### Walking

Something that runs every tick over a kind of entity is a system.
Make `Bird.cs`:

```csharp
using System.Numerics;
using Super;
using Super.Physics;

namespace SkylarkExample;

/// <summary>Says where the bird means to walk.</summary>
public sealed class Bird(World world, Actions<Control> actions) : ISystem
{
    public const float Speed = 6f;

    public void Update(GameTime time)
    {
        foreach (var row in world.Query<Hero, Transform, Walking>())
        {
            var stick = actions.Vector(Control.Move);
            var walk = new Vector3(stick.X, 0f, -stick.Y) * Speed;
            row.Third.Velocity = walk;

            if (walk.LengthSquared() > 0.01f)
            {
                row.Second.Rotation = Transform.Facing(Vector3.Zero, walk).Rotation;
            }
        }
    }
}
```

`world.Query<Hero, Transform, Walking>()` gives every entity that has all three components.
There's only one bird, but writing it as a loop costs nothing, and it'd work for two.
`row.First` is the `Hero`, `row.Second` the `Transform` and `row.Third` the `Walking`, and each is the real thing, not a copy, so changing them changes the entity.

`actions.Vector(Control.Move)` is the move stick, from -1 to 1 each way.
Up on the stick is away from the camera, which for now means towards -z.

Then comes the one line that does the work.
`Walking` is what the bird means to do, and its `Velocity` is the speed you'd like over the ground.
After your `Update`, physics moves the character as far as it can go this tick, sliding along walls and climbing small steps.
The bird's `Jumper` does the falling.

You can also walk a character yourself, with `physics.Characters.Walk`, which is what `Walking` calls for you.
That is built on a plainer method again, `physics.Characters.Move`, which moves a character at exactly the velocity you give it and adds nothing.
Reach for that one when you want to write the falling yourself, for a swimmer or a ghost.
See [Characters](../physics.md#characters).

The last part turns the bird to face the way it walks.

### Wiring it up

Change `SkylarkGame.cs` to bind the keys and run the system:

```csharp
using Super;

namespace SkylarkExample;

public sealed class SkylarkGame(Scenery scenery, Scenes scenes, Systems systems, Actions<Control> actions) : IGame
{
    private readonly Systems _systems = systems.Add<Bird>();

    public void Load()
    {
        actions.Bind(Control.Move, Keys.WASD, Keys.Arrows, GamepadStick.Left);
        scenes.Go(scenery.Build);
    }

    public void Update(GameTime time)
    {
        _systems.Update(time);
    }
}
```

`Systems` runs your systems in the order you add them.
One `Bind` line gives the player WASD, the arrow keys and a gamepad's left stick.
Run it and walk around:

![A small yellow ball of a bird standing in the middle of the nearest green island, with a soft shadow under it](../media/skylark-bird.webp)

Walk off the edge and the bird falls for ever.
Chapter 4 catches it.
First, the camera.
See [Physics](../physics.md) and [Input](../input.md) for more.

## 3. A camera that follows

The camera stays put while the bird walks away from it.
A platformer wants a camera that stays behind the player and that the player can turn.
Super has one ready, the `BoomCamera`: a camera on the end of an arm, with the other end fixed to what you follow.

### The camera rig

Make `Chase.cs`:

```csharp
using System.Numerics;
using Super;

namespace SkylarkExample;

/// <summary>The camera, on an arm behind the bird, turned with the mouse or the right stick.</summary>
public sealed class Chase(Actions<Control> actions)
{
    // It keeps real time, so the arm still eases out while the game is paused or slowed.
    private readonly BoomCamera _boom = new() { Length = 10f, Pitch = 0.45f, Pivot = new Vector3(0f, 1f, 0f), KeepsRealTime = true };

    /// <summary>Spawns the camera into a scene, behind <paramref name="bird"/>.</summary>
    public void Build(Scene scene, Entity bird, Vector3 start)
    {
        _boom.Yaw = 0f;
        _boom.Pitch = 0.45f;
        _boom.Jump();
        _boom.Update(start, 0f);

        // With a target, the arm follows the bird by itself each tick, after the bird and the lifts have moved,
        // and shortens at the islands, which physics knows.
        scene.Spawn(new OnRig(_boom) { Target = bird });
    }

    /// <summary>Turns the move stick into a direction on the ground, so up on the stick is away from the camera.</summary>
    public Vector3 Walk(Vector2 stick) => _boom.Walk(stick);

    /// <summary>Stops the camera sliding after the bird when it's put back home.</summary>
    public void Jump() => _boom.Jump();

    /// <summary>Turns the arm by the look stick. Call it once a tick.</summary>
    public void Turn() => _boom.Turn(actions.Vector(Control.Look));
}
```

The arm is 10 metres long and tipped up by 0.45 radians, about 25 degrees, and it's fixed 1 metre above the bird's feet.
`Yaw` is how far round the bird it has swung.

A `BoomCamera` isn't an entity.
It works out where the camera should be, and it's one of several camera rigs that do.
To see through one, spawn an entity with an `OnRig`.
It gets a `Camera` without asking, and after every tick Super writes the rig's newest answer into it.
The `Target` is what the arm is fixed to: each tick, once everything has moved, Super tells the rig where the bird is.
All your code has to do is turn the arm.
With `Super.Physics` in the game, the arm also shortens when an island is in the way, so the camera never looks through one.

The rig's answer is also there to read, as `_boom.Current`.
If you'd like to change it before it's shown, to shake it say, leave `OnRig` out, spawn a `Camera` yourself and write to it each tick.

The camera eases after the bird, which looks good while walking and wrong when the bird is suddenly somewhere else.
`Jump` tells it to go straight there next time.

`Walk` is the handy part.
It turns the stick into a direction on the ground as the camera sees it, so pushing up always walks away from the camera, however it's turned.

### Using it

Add the control to `Controls.cs`:

```csharp
public enum Control
{
    Move,
    Look,
}
```

`Scenery` needs the rig to put the camera in the scene, so ask for it in the constructor:

```csharp
public sealed class Scenery(Levels levels, Chase chase)
```

In `Build`, replace the line that spawned the camera, and make `Bird` return the entity it spawns:

```csharp
chase.Build(scene, Bird(scene, level.Start), level.Start);
```

`Bird` asks for it too, walks the way the camera says, and turns the arm:

```csharp
public sealed class Bird(World world, Actions<Control> actions, Chase chase) : ISystem
```

```csharp
var walk = chase.Walk(actions.Vector(Control.Move)) * Speed;
```

And at the end of the loop:

```csharp
chase.Turn();
```

In `SkylarkGame.cs`, ask for `Input input` in the constructor, and add two lines to `Load`:

```csharp
actions.Bind(Control.Look, Binding.MouseDelta.Scaled(0.005f), GamepadStick.Right);
input.Mouse.Locked = true;
```

`Binding.MouseDelta` is how far the mouse moved, in pixels, so you scale it down to a gentle turn.
Locking the mouse hides the pointer and keeps it in the window, the way every third-person game does.
Add `.AddSingleton<Chase>()` to `AddSkylark` and run it:

![The bird seen from behind and a little to the side, with the camera swung round so the islands ahead run off towards the top right](../media/skylark-camera.webp)

Move the mouse and the camera swings round the bird.
Hold W and the bird walks wherever the camera is looking.
See [Cameras](../cameras.md) for the other rigs.

## 4. Jumping and falling

The second island is 2 metres away and a little higher.
Time to jump.

### A jump

Add `Jump` to the `Control` enum, and bind it in `Load`:

```csharp
actions.Bind(Control.Jump, Key.Space, GamepadButton.South);
```

The bird's `Jumper` already knows how to jump.
It only needs to hear about the button.
In `Bird.cs`, add a line under the one that sets the velocity:

```csharp
row.Third.Jump = actions.Down(Control.Jump);
```

`actions.Down` is true for as long as the button is held.
The jumper works out for itself when it was pressed and when it was let go.

A jump is only an upward speed.
Gravity pulls it back down each tick, so it rises, slows, and falls on its own.
You gave the jumper its two numbers when you spawned the bird: `new Jumper(JumpSpeed: 9.5f, Gravity: 24f)`.
At 9.5 metres a second against a gravity of 24, the bird rises about 2 metres.
That number decides your whole level: a ledge 1.5 metres up is easy, and one 3 metres up can't be reached.

A jumper has a few small kindnesses built in, and nearly every platformer you've enjoyed has them.

The first is forgiveness.
Players press jump a moment after they've run off the edge all the time, and a game that says "too late" feels broken.
So the jumper doesn't ask "is the bird on the ground?".
It asks "was it on the ground in the last 0.12 seconds?".

The second is the short hop.
Letting go of the button early halves the upward speed, so a tap is a small hop and a hold is a full jump.

The third is the buffer.
Press jump just before landing, within 0.1 seconds, and the bird jumps the moment it touches down instead of ignoring the press.

These are settings on the `Jumper`, `Forgiveness`, `ShortHop` and `Buffer`, next to the two you set.
What it keeps track of is there to read and change as well: `AirTime` is how long it has been off the ground, and `Rise` is how fast it's going up.
Setting `Rise` to 15 when the bird lands on a spring makes a bounce pad.
`Rearm` lets it jump once more in the air, which is all a double jump is.
Skylark's islands are placed for a single jump, so the bird doesn't have one.
See [Jumping](../physics.md#jumping).

### Falling off

When the bird drops far enough below where the level starts, put it back.
Count the falls too, in a small class that will hold everything about how the player is doing.
Make `Journey.cs`:

```csharp
namespace SkylarkExample;

/// <summary>How the player is doing.</summary>
public sealed class Journey
{
    /// <summary>How many times the bird fell off.</summary>
    public int Falls { get; set; }
}
```

Add `.AddSingleton<Journey>()` to `AddSkylark`.
In `Levels.cs`, say how far is too far:

```csharp
/// <summary>Fall this far below where a level starts and the bird goes back home.</summary>
public const float FallDepth = 8f;
```

`Bird` now asks for `Journey journey` and `Levels levels` as well.
Work out the floor at the top of `Update`:

```csharp
float floor = levels.Current.Start.Y - Levels.FallDepth;
```

and check it in the loop, before the camera turns:

```csharp
if (row.Second.Position.Y < floor)
{
    world.Teleport(row.Entity, row.Second with { Position = row.First.Home });
    world.Get<Jumper>(row.Entity).Rise = 0f;

    // It lands home standing, whatever the stick says this tick.
    row.Third = default;
    journey.Falls++;
    chase.Jump();
}
```

`world.Teleport` is how you move something that physics owns.
Writing a new position into a body's `Transform` would push whatever is in the way, as if it had flown there.
`Teleport` says "it's simply here now".

The bird was falling fast when it was caught, and a teleport doesn't change that, so you set its `Rise` back to zero.
`world.Get<Jumper>(entity)` hands back the component itself, not a copy, so you can change one part of it in place.

### A script for screenshots

It'd be good to see a jump without playing.
A game can carry input scripts, small recorded bits of play that you can run from the command line.
Add this to `SkylarkGame`:

```csharp
public IReadOnlyDictionary<string, InputScript> Scripts => new Dictionary<string, InputScript>
{
    // Walks to the edge and hops to the next island: --script hop
    ["hop"] = new InputScript()
        .Hold(Control.Move, new Vector2(0f, 1f))
        .Wait(22)
        .Hold(Control.Jump)
        .Wait(20)
        .Release(Control.Jump)
        .Release(Control.Move),
};
```

A script holds controls, not keys, so it keeps working when you change what's bound to them.
Holding `Control.Move` at `(0, 1)` is the stick pushed all the way up.
It needs `using System.Numerics;` at the top of the file.

This plays 38 ticks of it and saves a picture, with no window:

```
dotnet run -c Release -- --screenshot hop.png --script hop --ticks 38 --size 1280x720
```

![The bird in the air between the first island and the second, its shadow on the island ahead](../media/skylark-jump.webp)

Now run the game properly and hop your way up the three islands.
The fourth is 13 metres off to the right, far too far to jump.
You'll build a way across in chapter 6.

## 5. Gems

A level needs something to find.
Hang gems over the islands and collect them by walking into them.

### Areas that notice

A gem shouldn't be solid, or the bird would bump into it.
What you want is an area that notices when something enters it.
In Super that's a collider with a `Trigger` component: it blocks nothing, and physics tells you who walked in.

Add the component to `Components.cs`:

```csharp
/// <summary>A gem to collect, hovering around a height.</summary>
public record struct Gem(float Height);
```

Give `Level` a list of where the gems are, by the spot on the ground under each:

```csharp
public sealed record Level(string Name, Vector3 Start, Island[] Islands, Vector3[] Gems);
```

and add them to the level, after the islands:

```csharp
Gems: [new Vector3(-2.5f, 0, -2.5f), new Vector3(0, 0.6f, -8), new Vector3(0, 1.2f, -14)],
```

Give them a colour in `Palette.cs`:

```csharp
public static readonly Vector3 Jewel = new(0.35f, 0.85f, 0.95f);
```

Then a method in `Scenery` that spawns one:

```csharp
/// <summary>A gem hovering a metre over a spot on the ground.</summary>
private static void Gem(Scene scene, Vector3 spot)
{
    // Gems need a Trigger, and the game says so once with Require, so it isn't listed here.
    float height = spot.Y + 1f;
    scene.Spawn(Transform.At(spot with { Y = height }, 0.6f), new Model(ModelRef.Sphere, Palette.Jewel), Collider.Ball(1f), new Gem(height));
}
```

and a loop in `Build` that calls it, after the islands:

```csharp
foreach (var spot in level.Gems)
{
    Gem(scene, spot);
}
```

Each gem hovers a metre off the ground.
`Transform.At(position, 0.6f)` is a place and a scale, with no turn.
The ball collider is bigger than the gem you see, so the player doesn't have to be exact.

The comment mentions `Require`.
You could list a `Trigger` in the spawn with the rest, but a gem without a trigger is always a mistake, and one day you'd forget.
So say it once, in `SkylarkGame.Load`, before the scene is built:

```csharp
// A gem is an area that notices who walks in, so every gem gets a Trigger without asking.
world.Require<Gem, Trigger>(new Trigger());
```

That needs `World world` in the constructor and `using Super.Physics;` at the top.
From now on, anything spawned with a `Gem` gets a `Trigger` too.

### Collecting them

Now a system for the gems.
Make `Gems.cs`:

```csharp
using System.Numerics;
using Super;
using Super.Physics;

namespace SkylarkExample;

/// <summary>Spins the gems and collects the ones the bird touches.</summary>
public sealed class Gems(World world, Physics physics) : ISystem
{
    public void Update(GameTime time)
    {
        Spin(time);
        Collect();
    }

    /// <summary>Turns each gem and bobs it up and down.</summary>
    private void Spin(GameTime time)
    {
        float turn = (float)time.TotalSeconds;
        foreach (var row in world.Query<Gem, Transform>())
        {
            row.Second.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turn * 2f);
            row.Second.Position.Y = row.First.Height + MathF.Sin(turn * 3f + row.Second.Position.X) * 0.12f;
        }
    }

    /// <summary>Takes the gems the bird walked into.</summary>
    private void Collect()
    {
        foreach (var touch in physics.Triggers.Entered<Gem, Hero>())
        {
            world.Destroy(touch.Trigger);
        }
    }
}
```

`Spin` turns each gem and bobs it up and down.
Adding the gem's x position inside the sine puts them out of step with each other, which looks livelier than a row of gems moving as one.

`physics.Triggers.Entered<Gem, Hero>()` lists every gem that the bird walked into this tick: `touch.Trigger` is the area, and `touch.Other` is what walked in.
Without the two types, `physics.Triggers.Entered` is every pair that met, whatever they are.
Destroying the gem takes away its model and its area in one go.

There's no count of the gems found.
The world already knows how many are left: `world.Count<Gem>()`.
Chapter 7 uses that.

Add `.AddSingleton<Gems>()` to `AddSkylark`, and run the system after the bird in `SkylarkGame`:

```csharp
private readonly Systems _systems = systems.Add<Bird>().Add<Gems>();
```

![The bird close up on the first island beside a pale blue ball hovering at head height, with two more over the islands behind](../media/skylark-gems.webp)

Walk into a gem and it's gone.
They're plain balls for now.
They become cut gems in chapter 8, and chapter 7 puts the count on screen.

## 6. Lifts and a crate

Two classic platformer toys: a platform that carries you over a gap, and a crate you push to reach somewhere too high to jump to.
They show the two other ways a body can move.

### A lift

A lift goes where it's told and can't be pushed.
That's a kinematic body, and in Super you get one by giving an entity a collider and no `Body` at all: it sits wherever its `Transform` says, and things bump into it.

To glide it there and back, use a tween, a value that moves from one thing to another over time.
An entity with a `Tweened` component follows its tweens by itself, so a lift needs no component and no system of its own.

In `Levels.cs`, describe a lift's path, and give `Level` a list of them.
Add the crates now too:

```csharp
/// <summary>A platform's two ends, by the middle of its top, and the seconds it takes one way.</summary>
public readonly record struct LiftPath(Vector3 From, Vector3 To, float Seconds);

public sealed record Level(string Name, Vector3 Start, Island[] Islands, LiftPath[] Lifts, Vector3[] Gems, Vector3[] Crates);
```

One lift crosses the gap to the far island, and there's a gem in the air over its path:

```csharp
Lifts: [new LiftPath(new Vector3(4.5f, 1.2f, -14), new Vector3(11.5f, 1.2f, -14), 3f)],
Gems:
[
    new Vector3(-2.5f, 0, -2.5f), new Vector3(0, 0.6f, -8), new Vector3(0, 1.2f, -14),
    new Vector3(8, 1.4f, -14),
],
```

A colour for the planks goes in `Palette.cs`:

```csharp
public static readonly Vector3 Plank = new(0.8f, 0.62f, 0.4f);
```

and `Scenery` gets a method that spawns a lift:

```csharp
/// <summary>A wooden platform that glides between the two ends of its path.</summary>
private static void Lift(Scene scene, LiftPath path)
{
    // No Body makes it kinematic: it goes where its Transform says, and Tweened says where that is.
    var size = new Vector3(3f, 0.4f, 3f);
    var middle = new Vector3(0f, size.Y / 2f, 0f);
    var glide = Tween.Between(path.From - middle, path.To - middle, path.Seconds, Easing.SineInOut).Yoyo();
    scene.Spawn(new Transform(path.From - middle, Quaternion.Identity, size), new Model(ModelRef.Cube, Palette.Plank), Collider.Box(Vector3.One), new Tweened { Position = glide });
}
```

Call it from `Build`, the same way as the gems:

```csharp
foreach (var path in level.Lifts)
{
    Lift(scene, path);
}
```

`Tween.Between` goes from one place to the other in 3 seconds.
`Easing.SineInOut` starts and stops it gently, and `Yoyo` sends it back again, for ever.

`Tweened` moves the lift each tick, straight after your `Update`.
See [Tweens](../tweens.md#with-the-ecs) for what else it can do.

### Riding it

A character only goes where you move it, so you might expect the lift to slide out from under the bird.
It doesn't, because the bird's `Jumper` rides what it stands on.
Physics knows how fast the ground under a character is moving, and each tick the jumper adds that to the walk.

If you ever move a character with the plainer `Characters.Move`, that speed is yours to add.
It comes back from each move as `GroundVelocity`.

### A crate and a rock

Now the third kind of body.
A crate should fall, slide and be pushed, so physics moves it: that's `Body.Dynamic`.
Give it a reason to exist, too: a gem on a rock too tall to jump onto.

The rock is only a tall island.
Add it to the level's islands, with a gem on top, and a crate standing nearby:

```csharp
new Island(new Vector3(2.5f, 2.9f, -2.5f), 2, 2, Height: 2.9f),
```

```csharp
Gems:
[
    new Vector3(-2.5f, 0, -2.5f), new Vector3(2.5f, 2.9f, -2.5f), new Vector3(0, 0.6f, -8),
    new Vector3(0, 1.2f, -14), new Vector3(8, 1.4f, -14),
],
Crates: [new Vector3(2.5f, 0, 0.5f)],
```

The rock's top is 2.9 metres up.
The bird's jump is about 2 metres, and a character steps up small ledges by itself, which adds a little.
From the ground that isn't enough.
From on top of a 1 metre crate, it is.

Two more colours for `Palette.cs`, one for rock and one for the crate:

```csharp
public static readonly Vector3 Rock = new(0.5f, 0.47f, 0.55f);
public static readonly Vector3 Wood = new(0.62f, 0.44f, 0.28f);
```

Tall islands get the rock colour.
In `Island`:

```csharp
bool rock = island.Height > 0.5f;
scene.Spawn(slab, new Model(ModelRef.Cube, rock ? Palette.Rock : Palette.Grass), Collider.Box(Vector3.One), Body.Static);
```

A crate remembers where it started, so it can go back when it's pushed off the edge:

```csharp
/// <summary>A crate to push about, and where it goes back to after falling off.</summary>
public record struct Crate(Vector3 Home);
```

And in `Scenery`, with a loop over `level.Crates` in `Build` like the others:

```csharp
/// <summary>A crate to push, standing on a spot on the ground.</summary>
private static void Crate(Scene scene, Vector3 spot)
{
    var home = spot + new Vector3(0f, 0.5f, 0f);
    scene.Spawn(Transform.At(home), new Model(ModelRef.Cube, Palette.Wood), Collider.Box(Vector3.One), Body.Dynamic(mass: 15f, friction: 0.8f), new Crate(home));
}
```

That's five components in one `Spawn`.
It takes as many as you write, so an entity that needs a sixth just gets one more argument.

There's no code for pushing.
The character walks into the crate, and physics shoves it.
A mass of 15 kilograms makes it move without flying off, and the friction stops it sliding like ice.

One more small system brings a lost crate home.
Make `Crates.cs`:

```csharp
using System.Numerics;
using Super;
using Super.Physics;

namespace SkylarkExample;

/// <summary>Puts a crate that fell off back where it started, standing still.</summary>
public sealed class Crates(World world, Physics physics, Levels levels) : ISystem
{
    public void Update(GameTime time)
    {
        float floor = levels.Current.Start.Y - Levels.FallDepth;
        foreach (var row in world.Query<Crate, Transform>())
        {
            if (row.Second.Position.Y < floor)
            {
                world.Teleport(row.Entity, Transform.At(row.First.Home));
                physics.Bodies.SetVelocity(row.Entity, Vector3.Zero);
                physics.Bodies.SetAngularVelocity(row.Entity, Vector3.Zero);
            }
        }
    }
}
```

A dynamic body keeps its speed and its spin when it's teleported, so you stop both, or the crate would arrive home still tumbling.
Add the system last, and to `AddSkylark`:

```csharp
private readonly Systems _systems = systems.Add<Bird>().Add<Gems>().Add<Crates>();
```

![The bird riding a flat wooden lift across open sky, with the far island ahead on the right](../media/skylark-lift.webp)

Push the crate against the rock, hop on it, and jump to the gem on top.
Then ride the lift across and grab the gem in the air on the way.

## 7. The beacon and the next level

The game has everything except a point.
Give each level a beacon that lights when every gem is found, a second level to go to, and a title, a clock and a best time around it all.

### The beacon

The beacon is a stone bowl on a post, with a fire that's there from the start but hidden.
Add its component:

```csharp
/// <summary>The beacon that ends a level, and the flame that lights once every gem is found.</summary>
/// <param name="Reached">The bird got to the lit beacon, so the game should move on.</param>
public record struct Goal(Entity Flame, bool Reached = false);
```

Give `Level` a `Vector3 Goal` at the end, and the first level a place for it on the far island:

```csharp
Goal: new Vector3(18, 1.2f, -14)),
```

In `Scenery.cs`, add `using Rendition;` at the top for the particles.
Then add the fire, and the beacon itself, called from `Build` with `Beacon(scene, level.Goal);`:

```csharp
/// <summary>The beacon's fire: small flames that rise and fade.</summary>
private static readonly ParticleEmitter Fire = new ParticleEmitter(count: 60, lifetime: 0.6f)
    .Over(1f)
    .FromSphere(0.15f)
    .Velocity(new Vector3(0f, 1.2f, 0f))
    .Scatter(0.2f)
    .Size(0.35f, 0.05f)
    .Color(new Vector3(1f, 0.8f, 0.4f), new Vector3(0.95f, 0.3f, 0.08f))
    .Glow(4f)
    .Fade(0.1f, 0.5f);
```

```csharp
/// <summary>A stone bowl on a post, an area round it that notices the bird, and a flame hidden until the gems are found.</summary>
private static void Beacon(Scene scene, Vector3 foot)
{
    scene.Spawn(new Transform(foot + new Vector3(0, 0.7f, 0), Quaternion.Identity, new Vector3(0.4f, 1.4f, 0.4f)), new Model(ModelRef.Cylinder, Palette.Rock));
    scene.Spawn(new Transform(foot + new Vector3(0, 1.5f, 0), Quaternion.Identity, new Vector3(1.1f, 0.3f, 1.1f)), new Model(ModelRef.Cylinder, Palette.Rock));

    var flame = scene.Spawn(
        Transform.At(foot + new Vector3(0, 1.8f, 0)),
        new Emitter(Fire),
        new PointLight(default, new Vector3(6f, 3.5f, 1.2f), Range: 9f),
        default(Hidden));
    scene.Spawn(Transform.At(foot + new Vector3(0, 1f, 0)), Collider.Box(new Vector3(2.4f, 2f, 2.4f)), new Trigger(), new Goal(flame));
}
```

The flame is one entity that is two things.
Its `Emitter` keeps playing a particle effect where it stands, and its `PointLight` lights the island around it orange.
The light's own position is left at `default`, because the entity's `Transform` places it.

`Hidden` is a component with nothing in it.
An entity that has it isn't drawn, and that goes for its particles and its light too.
So lighting the beacon is one line: take `Hidden` off.

The last entity is the area round the beacon, a trigger like a gem's, with a `Goal` that remembers which flame is its own and whether the bird has reached it.

### Finishing a level

`Journey` grows into the whole story of a run.
Here it is in full, with a second small class for what's kept between runs:

```csharp
namespace SkylarkExample;

/// <summary>
/// How the whole run is going: which level the player is on and how long they've taken. What belongs to one level,
/// such as the gems still to find, lives in the world, so it starts afresh whenever a level is built.
/// </summary>
public sealed class Journey
{
    /// <summary>The level being played, counted from 0.</summary>
    public int Level { get; set; }

    /// <summary>Seconds played since the run began.</summary>
    public float Seconds { get; set; }

    /// <summary>How many times the bird fell off.</summary>
    public int Falls { get; set; }

    /// <summary>Back to the start of a run.</summary>
    public void Reset()
    {
        Level = 0;
        Seconds = 0f;
        Falls = 0;
    }
}

/// <summary>What's kept between runs, in the player's own folder.</summary>
public sealed class Records
{
    /// <summary>The fastest finished run in seconds, or 0 before the first.</summary>
    public float BestSeconds { get; set; }
}
```

The level being played is whichever one the journey is on.
In `Levels.cs`, ask for the journey and change `Current`:

```csharp
public sealed class Levels(Journey journey)
```

```csharp
public Level Current => All[journey.Level];
```

Notice what isn't in `Journey`: the gems found on this level, and whether the beacon has been reached.
Those belong to one level, and a level is a scene.
Facts kept on a scene's entities go when the scene does, so the next level starts clean and there's nothing to remember to reset.
The gems are counted by looking at the world, and "reached" is on the `Goal`.

`Gems` gets the beacon's rules.
It asks for `Levels levels` too, and gains two properties and a third method, called from `Update` after `Collect`:

```csharp
public sealed class Gems(World world, Physics physics, Levels levels) : ISystem
```

```csharp
/// <summary>How many gems the level has.</summary>
public int Total => levels.Current.Gems.Length;

/// <summary>How many of them the bird has found: the ones no longer in the world.</summary>
public int Found => Total - world.Count<Gem>();
```

```csharp
/// <summary>Lights the beacon once every gem is found, and notices the bird reaching it.</summary>
private void Beacon()
{
    if (world.Count<Gem>() > 0)
    {
        return;
    }

    var flame = world.Only<Goal>().Flame;
    if (world.Has<Hidden>(flame))
    {
        world.Remove<Hidden>(flame);
    }

    foreach (var _ in physics.Triggers.Inside<Goal, Hero>())
    {
        world.Only<Goal>().Reached = true;
    }
}
```

`world.Count<Gem>()` is how many gems are left.
`world.Only<Goal>()` is the one `Goal` in the world, the component itself, so you can read its flame and set `Reached` on it.
It throws if there are none or several, which is what you want: a level with two beacons would be a mistake worth hearing about.

Gems used `Entered`, which fires once when something walks in.
The beacon uses `Triggers.Inside`, which is everything in the area right now.
That matters, because the player might already be standing by the beacon when the last gem is found, and `Entered` would have come and gone.

The system only raises a flag.
Deciding what happens next is the game's job, which comes in a moment.

### A second level

Add a second level under `FirstHops`, and put it in `All`.
It climbs: one lift goes straight up, and another crosses to the beacon.

```csharp
private static readonly Level TheClimb = new(
    "The climb",
    Start: new Vector3(0, 0, 2),
    Islands:
    [
        new Island(new Vector3(0, 0, 0), 8, 8),
        new Island(new Vector3(0, 1, -9), 4, 4),
        new Island(new Vector3(0, 5, -19), 5, 5),
        new Island(new Vector3(-17, 5.6f, -19), 6, 6),
    ],
    Lifts:
    [
        new LiftPath(new Vector3(0, 1, -13.5f), new Vector3(0, 5, -13.5f), 3f),
        new LiftPath(new Vector3(-5, 5, -19), new Vector3(-12, 5, -19), 3f),
    ],
    Gems: [new Vector3(0, 0, -2), new Vector3(0, 1, -9), new Vector3(1.5f, 5, -20.5f), new Vector3(-8.5f, 5.2f, -19)],
    Crates: [],
    Goal: new Vector3(-18, 5.6f, -19));

/// <summary>Every level, in the order they're played.</summary>
public static IReadOnlyList<Level> All { get; } = [FirstHops, TheClimb];
```

Nothing else changes.
The lift that goes up is the same lift with a different path, and riding it works because the jumper follows the ground's whole velocity, up as well as along.

### Naming the screens

The game is in one of three places: on the title, playing, or finished.
Add them and two more controls to `Controls.cs`:

```csharp
public enum Control
{
    Move,
    Look,
    Jump,
    Start,
    Restart,
}

/// <summary>Where the game is: on the title, playing, or finished.</summary>
public enum Screen
{
    Title,
    Playing,
    Won,
}
```

Ask for `States<Screen>` and Super keeps track of which one you're in.
It starts in the first, and it can run code when you enter or leave one.

### A HUD

The interface is made of small records that describe what to show.
Make `Hud.cs`:

```csharp
using Super;
using Super.Ui;

namespace SkylarkExample;

/// <summary>The level, the gems and the clock in the top-left corner, and a hint along the bottom.</summary>
public sealed record Hud(string Level, int Gems, int Total, float Seconds) : UiView
{
    private static readonly Color Panel = Color.Hex("#10141C", 0.7f);

    public override UiView Body => new VStack(HorizontalAlignment.Leading)
    {
        new VStack(HorizontalAlignment.Leading, Spacing: 4f)
        {
            new Text(Level).Bold(),
            new Text($"Gems {Gems}/{Total}"),
            new Text(Clock.Show(Seconds)),
        }
        .Padding(12f)
        .Background(Panel)
        .FixedSize()
        .Id("hud"),
        new Spacer(),
        new Text(Gems < Total ? "Find every gem to light the beacon" : "The beacon is lit. Go to it!")
            .Padding(8f)
            .Background(Panel)
            .IgnoresPointer(),
    }
    .Padding(16f)
    .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading);
}

/// <summary>A big line and a small one in the middle of the screen, for the title and the end of a run.</summary>
public sealed record Banner(string Title, string Hint) : UiView
{
    public override UiView Body => new VStack(Spacing: 8f)
    {
        new Text(Title).Bold().FontSize(40f),
        new Text(Hint),
    }
    .Padding(24f)
    .Background(Color.Hex("#10141C", 0.7f))
    .FixedSize()
    .IgnoresPointer()
    .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity);
}

/// <summary>Seconds as minutes and seconds, such as 1:07.</summary>
public static class Clock
{
    public static string Show(float seconds)
    {
        int whole = (int)seconds;
        return $"{whole / 60}:{whole % 60:00}";
    }
}
```

A `VStack` puts things one above the other, and each `.Padding` or `.Background` wraps what came before it.
You describe the whole interface from scratch every frame, from the game's state, and Super works out what changed.
See [Interfaces](../interfaces.md).

### Putting it together

Here's the whole of `SkylarkGame.cs` now:

```csharp
using System.Numerics;
using Super;
using Super.Physics;
using Super.Ui;

namespace SkylarkExample;

public sealed class SkylarkGame(Levels levels, Scenery scenery, Journey journey, Gems gems, Scenes scenes, Systems systems, States<Screen> screen, Actions<Control> actions, Input input, UserData saved, World world, Bird bird) : IGame
{
    // Each tick the bird says where it means to go, the gems are collected and fallen crates go home, in that order.
    // The lifts glide and the bird walks by themselves, after Update.
    private readonly Systems _systems = systems.Add<Bird>().Add<Gems>().Add<Crates>();

    public UiView? Ui => screen.Current switch
    {
        Screen.Title => saved.Get<Records>().BestSeconds > 0f
            ? new Banner("Skylark", $"Best {Clock.Show(saved.Get<Records>().BestSeconds)}. Press Space to start")
            : new Banner("Skylark", "Press Space to start"),
        Screen.Won => new Banner(
            $"You made it in {Clock.Show(journey.Seconds)}",
            $"Best {Clock.Show(saved.Get<Records>().BestSeconds)}. Press R to play again"),
        _ => new Hud(levels.Current.Name, gems.Found, gems.Total, journey.Seconds),
    };

    public IReadOnlyDictionary<string, InputScript> Scripts => new Dictionary<string, InputScript>
    {
        // Starts the game, for screenshots: --script start
        ["start"] = new InputScript().Press(Control.Start),
        // Starts, walks to the edge and hops to the next island: --script hop
        ["hop"] = new InputScript()
            .Press(Control.Start)
            .Wait(2)
            .Hold(Control.Move, new Vector2(0f, 1f))
            .Wait(22)
            .Hold(Control.Jump)
            .Wait(20)
            .Release(Control.Jump)
            .Release(Control.Move),
    };

    public void Load()
    {
        actions.Bind(Control.Move, Keys.WASD, Keys.Arrows, GamepadStick.Left);
        actions.Bind(Control.Look, Binding.MouseDelta.Scaled(0.005f), GamepadStick.Right);
        actions.Bind(Control.Jump, Key.Space, GamepadButton.South);
        actions.Bind(Control.Start, Key.Space, GamepadButton.South);
        actions.Bind(Control.Restart, Key.R, GamepadButton.North);

        // A gem is an area that notices who walks in, so every gem gets a Trigger without asking.
        world.Require<Gem, Trigger>(new Trigger());

        scenes.Go(scenery.Build);
        screen.OnEnter(Screen.Playing, NewRun);
        screen.OnExit(Screen.Playing, () => input.Mouse.Locked = false);
    }

    public void Update(GameTime time)
    {
        switch (screen.Current)
        {
            case Screen.Title when actions.Pressed(Control.Start):
            case Screen.Won when actions.Pressed(Control.Restart):
                screen.Set(Screen.Playing);
                break;
            case Screen.Playing when actions.Pressed(Control.Restart):
                screen.Reenter();
                break;
            case Screen.Playing when !scenes.IsChanging:
                Play(time);
                break;
            default:
                // Nobody is playing, so the bird stops meaning to go anywhere. It still stands, falls and rides.
                bird.Stand();
                break;
        }
    }

    private void Play(GameTime time)
    {
        journey.Seconds += time.DeltaSeconds;
        _systems.Update(time);

        if (!world.Only<Goal>().Reached)
        {
            return;
        }

        if (journey.Level + 1 < Levels.All.Count)
        {
            // The same build, for the next level, behind a fade. Nobody plays until it's in.
            journey.Level++;
            scenes.Rebuild(Transition.Fade(0.6f));
            return;
        }

        var records = saved.Get<Records>();
        if (records.BestSeconds <= 0f || journey.Seconds < records.BestSeconds)
        {
            records.BestSeconds = journey.Seconds;
            saved.Save<Records>();
        }

        screen.Set(Screen.Won);
    }

    /// <summary>A fresh run from the first level. Runs each time the game enters Playing.</summary>
    private void NewRun()
    {
        journey.Reset();
        scenes.Rebuild();
        input.Mouse.Locked = true;
    }
}
```

Let's go through the new parts.

`Ui` is what's on screen this frame.
On the title and at the end it's a banner, and while playing it's the HUD.

`Update` only runs the systems while the game is on the `Playing` screen, so on the title the level is there behind the banner and nobody steers the bird.
The bird's `Walking` keeps what it was last told, though, so a bird that won mid-stride would stroll off the island.
The `default` case stands it still.
Ask for `Bird bird` in the constructor, and add this to `Bird.cs`:

```csharp
/// <summary>Stands the bird still, for when nobody is playing: it would keep walking the way it last meant to.</summary>
public void Stand()
{
    foreach (var row in world.Query<Hero, Walking>())
    {
        row.Second.Velocity = Vector3.Zero;
        row.Second.Jump = false;
    }
}
```

Starting a run is `screen.Set(Screen.Playing)`.
Everything a new run needs is in `NewRun`, hooked up with `OnEnter`: reset the journey, build the scene again, lock the mouse.
Pressing R in the middle of a run calls `Reenter`, which leaves and enters the same screen, so the same code runs.
`OnExit` gives the mouse back whenever the game stops playing.

When the bird reaches the lit beacon, `Play` moves on.
If there's another level, it raises the level number and builds the scene again, behind a fade of 0.6 seconds.
`Rebuild` runs the same `scenery.Build` as before, which reads the next level.
Everything from the old level goes with the old scene, the `Goal` and its `Reached` included.
Nothing had to keep a list of what to clean up.

While a fade is under way, `scenes.IsChanging` is true, and `Update` leaves the systems alone.
Without that, the bird would walk about on a level that's fading out.

After the last level, the time is compared with the best.
`UserData` keeps small classes in the player's own folder, the one named by `Id` in `Program.cs`.
`saved.Get<Records>()` loads it the first time and hands back the same object after that, and `Save<Records>()` writes it.
The title shows the best time too, once there is one, so a player who comes back tomorrow sees the time to beat.

Both scripts press `Control.Start` first, to get past the title.
Start and jump are both on Space, and that's safe: a jumper ignores a button that was already down the first time it walks, so the press that starts the game isn't also a jump.

![The bird on the far island next to a stone beacon with a bright orange flame in its bowl, the HUD reading First hops, Gems 5/5, and "The beacon is lit. Go to it!" along the bottom](../media/skylark-beacon.webp)

That's a whole game.
Find the five gems, walk up to the beacon, and climb the second level.

## 8. Giving it some style

It plays well and looks like a diagram.
Let's make it a cartoon: flat shading in two tones, an ink line round everything, soil under the islands, trees, and a bird with a bit more bird to it.

![Before and after, side by side: on the left, plain grey-green slabs with a yellow ball and blue balls for gems; on the right the same view with bright grass, ink outlines, pointed trees, cut gems, soil under the island and a bird with wings and a tail](../media/skylark-style.webp)

### Cartoon shapes

The built-in shapes all share one plain surface.
To change how a shape is shaded, make your own with a `Surface`.
Make `Look.cs`:

```csharp
using System.Numerics;
using Super;

namespace SkylarkExample;

/// <summary>
/// The shapes Skylark draws with, toon shaded with an ink outline. Each is white, so each part tints it with its
/// own color.
/// </summary>
public sealed class Look(Content content)
{
    public ModelRef Cube { get; private set; }

    public ModelRef Sphere { get; private set; }

    public ModelRef Cone { get; private set; }

    public ModelRef Cylinder { get; private set; }

    /// <summary>Eight flat faces coming to a point at the top and bottom.</summary>
    public ModelRef Gem { get; private set; }

    /// <summary>Makes the shapes. Call it once, from the game's Load.</summary>
    public void Load()
    {
        var cartoon = new Surface
        {
            Color = Vector3.One,
            Roughness = 0.9f,
            Toon = new Toon(Steps: 2, Rim: new Vector3(0.15f)),
            Features = SurfaceFeatures.Outline,
        };

        Cube = content.Mesh(Shapes.Box(Vector3.One, surface: cartoon));
        Sphere = content.Mesh(Shapes.Sphere(surface: cartoon));
        Cone = content.Mesh(Shapes.Cone(surface: cartoon));
        Cylinder = content.Mesh(Shapes.Cylinder(surface: cartoon));

        // A sphere with four sides and two rings is a gem. Flat gives each face its own shade.
        Gem = content.Mesh(Shapes.Flat(Shapes.Sphere(segments: 4, rings: 2, surface: cartoon with { Roughness = 0.3f })));
    }
}
```

`Toon` with two steps shades each shape in just a light tone and a dark one, and `SurfaceFeatures.Outline` marks it to get an ink line.
The gem is a nice trick.
A sphere made with only four sides is a diamond shape, and `Shapes.Flat` gives every face its own flat shade, so it catches the light as it spins.

Add `.AddSingleton<Look>()` to `AddSkylark`.
Ask for `Look look` in `SkylarkGame` and call `look.Load();` as the first line of `Load`.
Then ask for it in `Scenery`:

```csharp
public sealed class Scenery(Look look, Levels levels, Chase chase)
```

Replace every `ModelRef.Cube`, `ModelRef.Sphere`, `ModelRef.Cone` and `ModelRef.Cylinder` in `Scenery.cs` with `look.Cube`, `look.Sphere`, `look.Cone` and `look.Cylinder`.
The gems get `look.Gem`.
The methods that use them can't be static any more, so take `static` off `Island`, `Lift`, `Gem`, `Crate`, `Beacon` and `Bird`.

The outline needs a colour and a width, and while you're in `Light`, a `Finish` gives the whole picture a little more punch.
Add the `Outlines` to the sun's entity and spawn the finish after it:

```csharp
scene.Spawn(
    new Sun(Direction: new Vector3(0.7f, 1.6f, 1.1f), Color: new Vector3(2.6f, 2.4f, 2.1f)),
    new Shadows(Radius: 40f, SunSize: 0.03f),
    new Sky(new SkySettings
    {
        Zenith = new Vector3(0.16f, 0.42f, 0.9f),
        Horizon = new Vector3(0.6f, 0.8f, 1f),
        Ground = new Vector3(0.3f, 0.55f, 0.95f),
        Brightness = 0.55f,
    }),
    new Outlines(Color: new Vector3(0.12f, 0.09f, 0.07f), Thickness: 1.5f));
scene.Spawn(new Finish(new PostSettings { Contrast = 0.15f, Saturation = 0.25f, Vignette = 0.2f }));
```

### Soil, trees and a better bird

An island that's a thin green slab looks like a tile.
Two smaller blocks of soil hanging under it make it look like a piece of land.
Add a colour to `Palette.cs`, and finish `Island` like this:

```csharp
public static readonly Vector3 Soil = new(0.52f, 0.37f, 0.27f);
```

```csharp
if (rock)
{
    return;
}

var upper = new Transform(island.Top - new Vector3(0f, 0.95f, 0f), Quaternion.Identity, new Vector3(island.Width * 0.8f, 0.9f, island.Depth * 0.8f));
var lower = new Transform(island.Top - new Vector3(0f, 1.75f, 0f), Quaternion.Identity, new Vector3(island.Width * 0.5f, 0.7f, island.Depth * 0.5f));
scene.Spawn(upper, new Model(look.Cube, Palette.Soil));
scene.Spawn(lower, new Model(look.Cube, Palette.Soil));
```

The soil has no collider.
It's only there to be looked at, and that's fine: not everything in a scene has to be solid.

Trees are a cylinder with a cone on top.
Give `Level` a `Vector3[] Trees` just before `Goal`:

```csharp
public sealed record Level(string Name, Vector3 Start, Island[] Islands, LiftPath[] Lifts, Vector3[] Gems, Vector3[] Crates, Vector3[] Trees, Vector3 Goal);
```

Add a few trees to each level, the first and then the second:

```csharp
Trees: [new Vector3(3, 0, 2.8f), new Vector3(-3, 0, 2.5f), new Vector3(19.2f, 1.2f, -16.2f)],
```

```csharp
Trees: [new Vector3(3, 0, 3), new Vector3(-1.6f, 5, -20.6f), new Vector3(-19, 5.6f, -21)],
```

And a colour for the leaves in `Palette.cs`:

```csharp
public static readonly Vector3 Leaves = new(0.16f, 0.45f, 0.24f);
```

Then a method in `Scenery`, with a loop over `level.Trees` in `Build`:

```csharp
/// <summary>A trunk with a cone of leaves on top.</summary>
private void Tree(Scene scene, Vector3 spot)
{
    scene.Spawn(new Transform(spot + new Vector3(0, 0.4f, 0), Quaternion.Identity, new Vector3(0.3f, 0.8f, 0.3f)), new Model(look.Cylinder, Palette.Wood));
    scene.Spawn(new Transform(spot + new Vector3(0, 1.7f, 0), Quaternion.Identity, new Vector3(1.5f, 2f, 1.5f)), new Model(look.Cone, Palette.Leaves));
}
```

And the bird gets a tail, wings and eyes.
Two more colours for `Palette.cs`:

```csharp
public static readonly Vector3 Wing = new(0.95f, 0.55f, 0.12f);
public static readonly Vector3 Ink = new(0.1f, 0.08f, 0.08f);
```

and five more children, added after the beak in `Bird`:

```csharp
var back = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI * 0.7f);
Part(scene, bird, new Transform(new Vector3(0, 0.7f, -0.5f), back, new Vector3(0.3f, 0.5f, 0.12f)), look.Cone, Palette.Feathers);
Part(scene, bird, new Transform(new Vector3(0.45f, 0.5f, -0.05f), straight, new Vector3(0.15f, 0.5f, 0.7f)), look.Sphere, Palette.Wing);
Part(scene, bird, new Transform(new Vector3(-0.45f, 0.5f, -0.05f), straight, new Vector3(0.15f, 0.5f, 0.7f)), look.Sphere, Palette.Wing);
Part(scene, bird, new Transform(new Vector3(0.2f, 0.78f, 0.38f), straight, new Vector3(0.12f)), look.Sphere, Palette.Ink);
Part(scene, bird, new Transform(new Vector3(-0.2f, 0.78f, 0.38f), straight, new Vector3(0.12f)), look.Sphere, Palette.Ink);
```

This is where the children pay off.
The bird's movement code didn't change by a line.

### A sparkle

Last, a little reward: a burst of sparkles where a gem was.
The beacon's fire is an `Emitter`, an entity that plays for as long as it's there.
For an effect that plays once and is gone, there's `Burst`: an entity with one plays its effect from the start, and is destroyed when the last particle fades.

In `Gems.cs`, add `using Rendition;` and the effect:

```csharp
/// <summary>The sparkle where a gem was: a quick ring of bright bits.</summary>
private static readonly ParticleEmitter Sparkle = new ParticleEmitter(count: 24, lifetime: 0.5f)
    .FromSphere(0.2f)
    .Outward(3f)
    .Gravity(new Vector3(0f, -4f, 0f))
    .Size(0.18f, 0.02f)
    .Color(new Vector3(0.7f, 1f, 1f), new Vector3(0.3f, 0.8f, 1f))
    .Glow(3f)
    .Fade(0f, 0.3f);
```

Then spawn one in `Collect`, where the gem was, just before destroying it:

```csharp
foreach (var touch in physics.Triggers.Entered<Gem, Hero>())
{
    // A Burst plays once and then clears itself away. It belongs to no scene, so it outlives a level change.
    world.Spawn(Transform.At(world.Get<Transform>(touch.Trigger).Position), new Burst(Sparkle));
    world.Destroy(touch.Trigger);
}
```

That's all of it.
There's no list of sparkles to keep and nothing to tidy up afterwards.
It's spawned into the world and not into the scene, so a sparkle from the last gem isn't cut off if the level changes while it plays.

Skylark never needed a `Draw` method, because everything you see is an entity.
`Draw` is there for when you'd like to say exactly what's drawn each frame, such as an effect whose age you work out yourself.
See [Drawing by hand](../views.md).

Run it, and there's your cartoon.
See [Toon shading and outlines](../rendering.md#toon-shading-and-outlines) for the look, and [Particles](../views.md#particles) for effects.

## 9. Testing your game

You've been hopping around to check that things work.
That's fine for a quick look, but it gets old, and it misses things.
Super can run your game with no window at all, as fast as your machine goes, so a test can play Skylark in a blink and then check what happened.

### A test project

Make an ordinary xUnit project next to the game, not inside its folder, and point it at the game.
From inside the `Skylark` folder, step up one first:

```
cd ..
dotnet new xunit -o Skylark.Tests
dotnet add Skylark.Tests reference Skylark
```

The test helpers live in `Super.Testing`, which comes with the Super package, so the test project gets them through the game and needs nothing else.

### Starting a game in a test

`HeadlessGame.Create` builds the game the same way the window does.
It takes a seed and the same `AddSkylark` that `Program.cs` uses, so the test plays exactly the game you ship:

```csharp
using System.Numerics;
using SkylarkExample;
using Super;
using Super.Testing;

public class SkylarkTests
{
    /// <summary>A game past the title screen, with the bird standing on the first island.</summary>
    private static HeadlessRun<SkylarkGame> Start()
    {
        var run = HeadlessGame.Create<SkylarkGame>(1, services => services.AddSkylark());
        run.States<Screen>().Set(Screen.Playing);
        run.Ticks(11);
        return run;
    }

    private static Entity Bird(HeadlessRun<SkylarkGame> run) => run.World.Single<Hero>();

    // The game's own services, so the game needs no property only its tests read.
    private static Journey Journey(HeadlessRun<SkylarkGame> run) => run.Service<Journey>();

    private static int Found(HeadlessRun<SkylarkGame> run) => run.Service<Gems>().Found;

    private static Vector3 Position(HeadlessRun<SkylarkGame> run, Entity entity) => run.World.Get<Transform>(entity).Position;
}
```

`run.Ticks(n)` plays that many ticks.
`Start` jumps straight past the title and plays a third of a second, so the bird has settled on the ground.
`run.World` is the game's world, so a test can find the bird and ask where it is.
`world.Single<Hero>()` is the one entity with a `Hero`, and like `Only` it throws if there are none or several.

`run.Service<T>()` hands the test anything the game's classes can ask for in their constructors: here the `Journey` and the `Gems` system.
The game doesn't need extra properties for its tests to peek through.

### Pressing buttons

`run.Input` plays input the way a player would.
You hold or press one of your own controls, so the test keeps working if you change which key it's bound to.
Here's a whole test:

```csharp
[Fact]
public void Holding_forward_walks_away_from_the_camera()
{
    using var run = Start();
    var before = Position(run, Bird(run));

    run.Input.Hold(Control.Move, new Vector2(0f, 1f));
    run.Ticks(15);

    // Half a second at 6 metres a second, away from a camera that looks down -z.
    var after = Position(run, Bird(run));
    Assert.InRange(before.Z - after.Z, 2.8f, 3.2f);
    Assert.InRange(after.X - before.X, -0.05f, 0.05f);
}
```

The expected number is worked out by hand, 6 metres a second for half a second, not copied from the code.
If someone changes `Speed` by accident, this test says so.

A jump is a good thing to pin down, because your levels depend on its height:

```csharp
[Fact]
public void A_jump_rises_nearly_two_metres_and_lands_again()
{
    using var run = Start();
    var bird = Bird(run);

    run.Input.Hold(Control.Jump);
    float highest = 0f;
    for (int tick = 0; tick < 40; tick++)
    {
        run.Ticks(1);
        highest = MathF.Max(highest, Position(run, bird).Y);
    }

    Assert.InRange(highest, 1.9f, 2.1f);
    Assert.InRange(Position(run, bird).Y, -0.05f, 0.05f);
}
```

### Moving things into place

A test doesn't have to play the whole level to check one thing.
It can put the bird where the interesting part is, with the same `Teleport` the game uses.
This one stands the bird on the lift, holds nothing, and checks that it's carried:

```csharp
[Fact]
public void A_lift_carries_the_bird_across()
{
    using var run = Start();
    var bird = Bird(run);
    var lift = run.World.Single<Tweened>();

    run.World.Teleport(bird, Transform.At(Position(run, lift) + new Vector3(0f, 0.2f, 0f)));
    run.Ticks(5);
    float startX = Position(run, bird).X;
    run.Ticks(60);

    // Nothing is held, so only the lift moved the bird. In two seconds it's well on its way.
    var riding = Position(run, bird);
    Assert.True(riding.X - startX > 3f, $"the bird moved {riding.X - startX} m");
    Assert.InRange(riding.X - Position(run, lift).X, -0.3f, 0.3f);
    Assert.Equal(0, Journey(run).Falls);
}
```

And this one walks into a gem and reads the HUD:

```csharp
[Fact]
public void Walking_into_a_gem_collects_it()
{
    using var run = Start();

    // The first gem is 2.5 m left and 3.5 m forward of the start.
    run.Input.Hold(Control.Move, Vector2.Normalize(new Vector2(-2.5f, 3.5f)));
    run.Ticks(26);

    Assert.Equal(1, Found(run));
    Assert.Equal(4, run.World.Count<Gem>());
    Assert.Contains(run.ShownText, shown => shown.Text == "Gems 1/5");
}
```

`run.ShownText` is every piece of text the interface is showing, so you can check the screen the player sees without looking at a picture.

A good habit: when you write a test, break the code it checks on purpose and watch the test fail.
Change `Speed` to 5 in `Bird.cs` and the walking test fails, with the bird 2.5 metres along where it expected about 3.
A test that passes either way isn't checking anything.

Run them all with:

```
dotnet test Skylark.Tests
```

The tests in the repository go further: the rock can't be climbed without the crate, the beacon does nothing until every gem is found, and a slower run keeps the old best.
There's much more in [Testing](../testing.md).

### Seeing it

Tests tell you the rules work.
To see what it looks like, the game itself can save a picture or a video without you touching the window.
Every screenshot in this guide was made this way:

```
dotnet run -c Release -- --screenshot start.png --script start --seed 1 --ticks 20 --size 1280x720
dotnet run -c Release -- --record hop.mp4 --seconds 3 --script hop --seed 1
```

`--ticks` plays that many ticks first, as fast as it can, and `--script` plays one of the input scripts from `Scripts`.
With the same options you get the same picture, which makes it easy to compare before and after a change.
[The command line](../command-line.md) lists every option.

## 10. Where to go next

That's a whole platformer: a bird that walks and jumps, a camera that follows, gems, lifts, a crate, two levels, a title and a best time, with tests that play it for you.
Skylark is yours now, so change it.
Here are a few places to start, each with a page that explains the part of Super it needs.

More levels are the obvious one, and they're only data.
Add a `Level` to `Levels.All` and the game plays it after the second.
Try a lift you have to jump onto from another lift, or two crates stacked.

[JSON content](../content.md) loads records from files in a `content` folder.
Move the levels into JSON and you can edit one while the game runs and see it reload.

[Audio](../audio.md) plays sounds from a file.
A chime where a gem is collected, a soft thud on landing and wind in the background would do a lot for very little code.

[Animation](../animation.md) plays skinned models.
Swap the bird's parts for an animated character and switch between idle, run and jump clips from the `Jumper`'s `Rise` and `AirTime`.

[Physics](../physics.md) has more than Skylark uses.
Rays can tell you what's under the bird, to draw a blob shadow or to keep the camera's arm out of walls, and joints can hang a platform from a rope.

[Hot reload](../hot-reload.md) lets you change code while the game runs.
Run it with `dotnet watch`, change the jumper's `JumpSpeed` or `Gravity`, save, and feel the difference at once.
Tuning a jump is mostly this.

[The world](../ecs.md) has more than Skylark uses, such as reacting when a component is added or removed, which would be a tidy way to play a sound whenever a gem goes.

The finished game is in [examples/Skylark](../../examples/Skylark), with its tests in [tests/Skylark.Tests](../../tests/Skylark.Tests).
Have fun with it.
