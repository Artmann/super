# Build a tower defense

In this guide you'll build Outpost, a small tower defense game, from an empty folder to a game you can win or lose.
Enemies walk a winding road towards your base.
You spend gold on towers beside the road, the towers shoot, and every enemy that gets through costs you a life.

You'll need to know C#, but nothing about games or Super.
Each chapter adds one piece and ends with a game you can run, so you can stop at any point and still have something that works.
The whole thing takes an hour or two.

Everything is drawn with simple shapes that Super makes for you, so there's nothing to download: no models, no textures, no sounds.
The finished game is in [examples/Outpost](../../examples/Outpost) if you'd like to peek ahead.

![Outpost in its second wave, drawn as a cartoon: small red walkers on a sandy road winding across a soft green field on an island of soil ringed by trees, two blue-roofed towers beside the road and a red-roofed base at the end](../media/outpost.webp)

What you'll need:

- The .NET 10 SDK
- Windows with a GPU that supports Vulkan 1.3 or Direct3D 12, or a Mac with Apple silicon

## 1. A field to stand on

Start with a new console app and add Super:

```
dotnet new console -n Outpost
cd Outpost
dotnet add package Super
```

Super is one NuGet package.
It holds the engine, the renderer and the test helpers, and it sets up the build for you, so there's nothing to add to the project file.

### The game

A Super game is a class that implements `IGame`.
Its heart is `Update(GameTime time)`, which runs a fixed number of times a second, 30 by default.
Each run is called a tick.
This is where the game happens: things move, towers shoot, gold changes.

What you see comes from the world.
The world holds entities, and an entity is a handful of small values called components: where it is, what model it is, what colour.
Put an entity with a `Transform` and a `Model` in the world and it's drawn every frame until you take it out again.
You never draw anything by hand.

That split matters more than anything else in Super.
The game changes the world in `Update`, and drawing only ever looks at it.
So the game can run with no window at all, which is how you'll test it later, and the screen can draw faster or slower than the game ticks without changing how it plays.

The game's world is a grid of square tiles.
Give that its own class in a file called `Field.cs`:

```csharp
using System.Numerics;

namespace OutpostExample;

/// <summary>The playing field: a grid of square tiles, with tile (0, 0) in one corner.</summary>
public sealed class Field
{
    public const int Width = 15;
    public const int Depth = 9;
    public const float TileSize = 2f;

    /// <summary>The middle of a tile, on the ground. The middle tile, (7, 4), is at the origin.</summary>
    public Vector3 Center(int x, int z) =>
        new((x - Width / 2) * TileSize, 0f, (z - Depth / 2) * TileSize);

    /// <summary>The tile a point on the ground is in, or null when it's off the field.</summary>
    public (int X, int Z)? TileAt(Vector3 point)
    {
        int x = (int)MathF.Floor(point.X / TileSize + 0.5f) + Width / 2;
        int z = (int)MathF.Floor(point.Z / TileSize + 0.5f) + Depth / 2;
        if (x < 0 || x >= Width || z < 0 || z >= Depth)
        {
            return null;
        }

        return (x, z);
    }
}
```

The field is 15 tiles wide and 9 deep, and each tile is 2 metres across.
Super measures the world in metres, with y pointing up, so the ground is the x and z plane.
`Center` turns a tile into a place in the world, and `TileAt` goes the other way.
You'll need `TileAt` when the player clicks on the ground.

Now the game itself.
Make `OutpostGame.cs`:

```csharp
using System.Numerics;
using Super;

namespace OutpostExample;

public sealed class OutpostGame(Field field, Scenes scenes) : IGame
{
    private static readonly Vector3 Grass = new(0.25f, 0.55f, 0.18f);

    public Camera Camera { get; } = new(new Vector3(0, 22, 16), Vector3.Zero) { WideAs = 16f / 9f };

    public void Load()
    {
        scenes.Go(Build);
    }

    public void Update(GameTime time)
    {
    }

    /// <summary>Spawns the camera, the light and the field into a scene.</summary>
    private void Build(Scene scene)
    {
        scene.Spawn(Camera);
        scene.Spawn(
            new Sun(Direction: new Vector3(1, 2, 1), Color: new Vector3(3f)),
            new Sky(new SkySettings
            {
                Zenith = new Vector3(0.25f, 0.45f, 0.85f),
                Horizon = new Vector3(0.75f, 0.85f, 0.95f),
                Ground = new Vector3(0.08f, 0.12f, 0.06f),
            }));

        for (int z = 0; z < Field.Depth; z++)
        {
            for (int x = 0; x < Field.Width; x++)
            {
                var tile = new Transform(field.Center(x, z) - new Vector3(0, 0.1f, 0), Quaternion.Identity, new Vector3(1.96f, 0.2f, 1.96f));
                scene.Spawn(tile, new Model(ModelRef.Cube, Grass));
            }
        }
    }
}
```

There's a lot packed in here, so let's go through it.

`Load` runs once, before the first tick.
It asks `Scenes` to go to a scene built by the `Build` method.
A scene is a group of entities that come and go together: when the game goes to another scene, or builds this one again, everything spawned into it is taken away first.
Chapter 7 uses that to start a new game.
For now there's only the one scene, and `Build` fills it.

The camera is an entity too, so spawning it is what points the picture.
It sits 22 metres up and 16 back, looking at the middle of the field.
It's kept in a property so other code, such as a test, can ask the game where it's looking from.
`WideAs` keeps the whole field in view on a screen narrower than 16:9.

The sun gives the light, and the sky gives a soft blue light from all around.
They can share one entity, since each component only says one thing.
Colours in the 3D world are `Vector3`s of red, green and blue.
They're light, not paint, so the sun can go past 1 to be bright.

Each tile is an entity with two components.
Its `Transform` says where it is and squashes it into a flat slab, and its `Model` says it's a `ModelRef.Cube`, coloured green.
`ModelRef.Cube` is one of Super's [built-in shapes](../rendering.md#built-in-shapes), a 1 metre cube.
Making each tile a little smaller than 2 metres leaves a thin gap, so you can see the grid.

Notice that nothing here draws.
You spawn the tiles once, and they stay until the scene goes.
See [The world](../ecs.md) for more on entities and components.

### Asking for what you need

`OutpostGame` takes a `Field` and `Scenes` in its constructor.
Super makes the game for you and gives it whatever its constructor asks for, using the same dependency injection as ASP.NET.
`Scenes` is Super's own, but `Field` is yours, so you tell Super about your classes once.
Make `OutpostServices.cs`:

```csharp
using Microsoft.Extensions.DependencyInjection;

namespace OutpostExample;

public static class OutpostServices
{
    /// <summary>Everything the game asks for. Program.cs and the tests both call this.</summary>
    public static IServiceCollection AddOutpost(this IServiceCollection services) => services
        .AddSingleton<Field>();
}
```

Keeping the list in one method means the tests in chapter 9 can use it too.
Each new class in this guide gets one more `AddSingleton` line here.

Super has services of its own ready to ask for, such as `Scenes`, `World`, `Input` and `GameRandom`.
You'll meet them as you go.

### Starting it

Last, replace everything in `Program.cs` with:

```csharp
using OutpostExample;
using Super;

Game.Run<OutpostGame>(
    new GameOptions { Title = "Outpost", Width = 1280, Height = 720 },
    services => services.AddOutpost());
```

`Game.Run` opens a window and runs the game until you close it.
Run it:

```
dotnet run -c Release
```

![A green grid of tiles seen from above at an angle](../media/outpost-1-field.webp)

A green field.
It's not much of a game yet, but everything from here on adds to it.

The game in the repository references the engine's project instead of the NuGet package, so it builds against the latest code.
That's the only difference from yours.

## 2. A road to walk

Enemies need a road.
It comes in on the left edge, winds across the field, and ends at your base on the right.

The road has two jobs.
When the player builds, the game needs to know which tiles are road, so towers can't go on it.
When enemies walk, they need a smooth path to follow.
So you describe the road once, as the tiles where it turns, and make both from that.

Add this to `Field`, above `Center`:

```csharp
/// <summary>The tiles where the road turns, from where enemies come in to the base.</summary>
private static readonly (int X, int Z)[] Corners = [(0, 1), (4, 1), (4, 6), (10, 6), (10, 2), (14, 2)];

private readonly HashSet<(int X, int Z)> _road = [];

public Field()
{
    // Walk from each corner to the next, one tile at a time, marking every tile on the way.
    for (int i = 0; i < Corners.Length - 1; i++)
    {
        var (x, z) = Corners[i];
        var to = Corners[i + 1];
        _road.Add((x, z));
        while ((x, z) != to)
        {
            x += Math.Sign(to.X - x);
            z += Math.Sign(to.Z - z);
            _road.Add((x, z));
        }
    }

    Road = Spline.Bezier(Knots());
}

/// <summary>The path enemies walk, through the middle of the road tiles.</summary>
public Spline Road { get; }

/// <summary>Where the base stands: the last tile of the road.</summary>
public Vector3 BaseCenter => Center(Corners[^1].X, Corners[^1].Z);

/// <summary>Whether a tile is part of the road.</summary>
public bool IsRoad(int x, int z) => _road.Contains((x, z));

/// <summary>
/// The road's knots: straight lines between the corners, and a tight quarter circle at each
/// corner that stays inside the corner's tile. A smooth curve through the corners themselves
/// would swing wide of the road.
/// </summary>
private List<SplineKnot> Knots()
{
    const float Radius = 1f;
    // Handles this long make a Bézier curve close to a quarter circle.
    const float Handle = Radius * 0.55f;

    var points = Corners.Select(corner => Center(corner.X, corner.Z)).ToArray();
    var first = Vector3.Normalize(points[1] - points[0]);
    var knots = new List<SplineKnot> { new(points[0], Out: first * Handle) };
    for (int i = 1; i < points.Length - 1; i++)
    {
        var coming = Vector3.Normalize(points[i] - points[i - 1]);
        var going = Vector3.Normalize(points[i + 1] - points[i]);
        // Start turning half a tile before the corner and finish half a tile after it.
        knots.Add(new SplineKnot(points[i] - coming * Radius, In: -coming * Handle, Out: coming * Handle));
        knots.Add(new SplineKnot(points[i] + going * Radius, In: -going * Handle, Out: going * Handle));
    }

    var last = Vector3.Normalize(points[^1] - points[^2]);
    knots.Add(new SplineKnot(points[^1], In: -last * Handle));
    return knots;
}
```

`Field.cs` now needs `using Super;` at the top, for `Spline`.

The set of road tiles is what building will check.
`Road` is a [spline](../splines.md), a curve through the middle of the road tiles.
A spline knows its own length, and it can tell you the point any distance along it.
That's exactly what an enemy needs: it only has to remember how far it has walked, and the spline says where that is.

`Knots` takes a little explaining.
The easy way to make a spline is `Spline.Through`, which draws a smooth curve through the points you give it.
Give it the corners, though, and it swings wide round each one, so enemies cut across the grass.
Instead, you make a Bézier spline, where each knot also has handles that pull the curve towards them.
Each corner gets two knots, half a tile before it and half a tile after, with short handles pointing along the road.
Between them the road bends in a tight quarter circle that stays inside the corner tile, and everywhere else it runs dead straight.

Now show it.
In `OutpostGame`, add two more colours next to `Grass`:

```csharp
private static readonly Vector3 Sand = new(0.8f, 0.6f, 0.3f);
private static readonly Vector3 Stone = new(0.3f, 0.3f, 0.32f);
```

In the tile loop, pick the colour by asking the field:

```csharp
scene.Spawn(tile, new Model(ModelRef.Cube, field.IsRoad(x, z) ? Sand : Grass));
```

After the loop, spawn the base as a stone block at the end of the road:

```csharp
scene.Spawn(Transform.At(field.BaseCenter + new Vector3(0, 0.8f, 0), 1.6f), new Model(ModelRef.Cube, Stone));
```

The cube is centred on its middle, so you lift it by half its height to stand it on the ground.
`Transform.At` is a short way to write a transform with a place, one size for every side, and no turn.

![A sand road winding across the green field to a grey block on the right](../media/outpost-2-road.webp)

## 3. Here they come

Time for some enemies.
First, the player needs something to lose.
Make `Player.cs`:

```csharp
namespace OutpostExample;

/// <summary>What the player has: gold to build with, lives to lose, and the enemies their towers have killed.</summary>
public record struct Player(int Gold, int Lives, int Killed)
{
    /// <summary>How a new game starts.</summary>
    public static readonly Player Start = new(Gold: 100, Lives: 10, Killed: 0);

    /// <summary>The player after killing one of these, which pays its reward.</summary>
    public static Player Kill(in Player player, EnemyKind kind) =>
        player with { Gold = player.Gold + Enemies.Stats(kind).Reward, Killed = player.Killed + 1 };

    public static Player LoseLife(in Player player, int lives) => player with { Lives = player.Lives - lives };
}
```

`Kill` and `LoseLife` change nothing.
Each takes a player and gives the player as they are afterwards, which makes the rule easy to read and to test.
You'll see who calls them in a moment.

There are three kinds of enemy.
Walkers are the plain ones, runners are quick but weak, and brutes are slow and take a lot of hitting:

| Kind | Health | Speed | Reward | Looks like |
| --- | --- | --- | --- | --- |
| Walker | 3 | 2 m/s | 10 gold | a red capsule |
| Runner | 2 | 4 m/s | 6 gold | a small yellow capsule |
| Brute | 10 | 1.2 m/s | 25 gold | a big purple capsule |

### What an enemy is

Each enemy is an entity in the world, so what makes it an enemy is a component.
A component is a plain struct, and a `record struct` saves writing one out by hand.
Make `Components.cs`:

```csharp
using Super;

namespace OutpostExample;

/// <summary>An enemy on the road: what kind, how much health it has left, and how far it has walked.</summary>
/// <param name="Offset">How far to the side of the road's middle it walks, so a line of enemies doesn't look like a train.</param>
public record struct Enemy(EnemyKind Kind, int Health, float Distance, float Offset)
{
    /// <summary>The enemy after walking for this long.</summary>
    public readonly Enemy Walk(float seconds) => this with { Distance = Distance + Enemies.Stats(Kind).Speed * seconds };

    public static Enemy Hurt(in Enemy enemy, int damage) => enemy with { Health = enemy.Health - damage };
}

/// <summary>Where the random numbers that place enemies have got to. In the world, so the same world always spawns the same enemy.</summary>
public record struct Dice(RandomState State)
{
    public static Dice Rolled(in Dice dice, RandomState state) => new(state);
}
```

That's all an enemy needs to remember.
Where it stands is its `Transform`, and how it looks is its `Model`, the same two components the tiles have.
`Walk` and `Hurt` are rules like the player's: each gives a new enemy and leaves the old one as it was.
`Dice` is for the random numbers, and it's explained below.

### Moving them

Now the class that spawns enemies, walks them and hits them.
Make `Enemies.cs`.
It's the longest file so far, so we'll go through it in pieces after:

```csharp
using System.Numerics;
using Super;

namespace OutpostExample;

public enum EnemyKind
{
    Walker,
    Runner,
    Brute,
}

/// <summary>How tough, fast and valuable a kind of enemy is, and how it looks.</summary>
public readonly record struct EnemyStats(int Health, float Speed, int Reward, float Size, Vector3 Color);

/// <summary>Every enemy on the road: spawning them, walking them to the base, and hitting them.</summary>
public sealed class Enemies(Scenes scenes, Field field, GameRandom random) : IChangeSystem
{
    // Set to where the world's dice have got to before each roll, so it keeps nothing of its own.
    private readonly RandomStream _offsets = random.Stream("enemies");

    public Effects Effects { get; } = new Effects().Sets<Enemy>().Sets<Transform>().Sets<Player>().Destroys<Enemy>();

    public static EnemyStats Stats(EnemyKind kind) => kind switch
    {
        EnemyKind.Walker => new(Health: 3, Speed: 2f, Reward: 10, Size: 0.6f, Color: new Vector3(0.8f, 0.15f, 0.1f)),
        EnemyKind.Runner => new(Health: 2, Speed: 4f, Reward: 6, Size: 0.45f, Color: new Vector3(0.95f, 0.8f, 0.1f)),
        EnemyKind.Brute => new(Health: 10, Speed: 1.2f, Reward: 25, Size: 1f, Color: new Vector3(0.45f, 0.15f, 0.6f)),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "There's no such enemy."),
    };

    /// <summary>Puts a new enemy at the start of the road, as part of this game, so a new game takes it away.</summary>
    public Entity Spawn(ReadOnlyWorld world, Changes changes, EnemyKind kind)
    {
        var dice = world.Single<Dice>();
        _offsets.State = changes.Get<Dice>(dice).State;
        var stats = Stats(kind);
        var enemy = new Enemy(kind, stats.Health, Distance: 0f, Offset: _offsets.Between(-0.3f, 0.3f));
        changes.Update<Dice, RandomState>(dice, _offsets.State, Dice.Rolled);

        // The capsule is 2 metres tall and its size scales it, so it's drawn as a capsule standing on the road.
        return changes.Spawn(
            scenes.Current,
            Transform.At(PositionAt(enemy, field.Road), stats.Size),
            new Model(ModelRef.Capsule, stats.Color),
            enemy);
    }

    /// <summary>Walks every enemy along the road. One that reaches the base costs a life and is gone.</summary>
    public Changes Update(ReadOnlyWorld world, GameTime time)
    {
        var changes = world.Changes();
        foreach (var row in world.Query<Enemy, Transform>())
        {
            var enemy = row.First.Walk(time.DeltaSeconds);
            if (enemy.Distance >= field.Road.Length)
            {
                changes.Destroy(row.Entity);
                changes.Update<Player, int>(world.Single<Player>(), 1, Player.LoseLife);
                continue;
            }

            changes.Set(row.Entity, enemy);
            changes.Set(row.Entity, row.Second with { Position = PositionAt(enemy, field.Road) });
        }

        return changes;
    }

    /// <summary>Takes health off an enemy. At zero it dies, and the player gets its reward. One dying already can't be hit.</summary>
    public static void Hit(ReadOnlyWorld world, Changes changes, Entity target, int damage)
    {
        if (!changes.IsAlive(target))
        {
            return;
        }

        var enemy = changes.Update<Enemy, int>(target, damage, Enemy.Hurt);
        if (enemy.Health <= 0)
        {
            changes.Destroy(target);
            changes.Update<Player, EnemyKind>(world.Single<Player>(), enemy.Kind, Player.Kill);
        }
    }

    /// <summary>The middle of the enemy's body: its spot on the road, lifted by its size.</summary>
    private static Vector3 PositionAt(in Enemy enemy, Spline road)
    {
        var pose = road.FrameAtDistance(enemy.Distance);
        return pose.Position + pose.Right * enemy.Offset + new Vector3(0, Stats(enemy.Kind).Size, 0);
    }
}
```

`Enemies` is a system: a class that does one part of the game's work each tick.
Look at what its `Update` gets and what it gives back.
It gets a `ReadOnlyWorld`, which is the world to look at but not to change.
It returns `Changes`, which is a list of what should be different after this tick.
Super makes those changes once the system is done.
A system written this way is an `IChangeSystem`.

Why not write straight to the world?
Because this way everything a system does is in one value.
A test can ask a system what it would do, and check the answer before any of it has happened.
Nothing changes under a loop while it's still running.
And Super can check the changes against rules before they land, which you'll use in chapter 9.
[Systems that return their changes](../ecs.md#systems-that-return-their-changes) lists everything changes can hold.

`Update` starts with `world.Changes()`, an empty set of changes, and fills it as it looks through the enemies.
`world.Query<Enemy, Transform>()` gives every entity that has both components, one row each, to read.

- `changes.Set` gives a component a new value.
  A walking enemy gets its new `Enemy` and a `Transform` at its new spot.
- `changes.Destroy` takes an entity out of the world.
- `changes.Update` changes a component by a rule, on top of the changes already there.
  `Player.LoseLife` takes a life, so two enemies that arrive on the same tick cost two.

`world.Only<Player>()` is the one `Player` in the world, and `world.Single<Player>()` is the entity that has it.

`Effects` says what the system may change: it sets enemies, transforms and the player, and it destroys enemies.
If `Update` ever returns anything else, Super throws before any of it lands.
It's one line to write, and it tells the next reader what the system does without reading the rest.
See [Saying what a system may change](../ecs.md#saying-what-a-system-may-change).

`Enemies` asks for `Scenes`, the `Field` and a `GameRandom` in its constructor, just like the game did in chapter 1.
It doesn't ask for the `World`.
A system that returns its changes is handed the world to read each tick, and Super won't add one that asks for the whole world.
Add `Enemies` to `AddOutpost` so Super can make it:

```csharp
public static IServiceCollection AddOutpost(this IServiceCollection services) => services
    .AddSingleton<Field>()
    .AddSingleton<Enemies>();
```

You don't add `GameRandom`.
It's one of Super's own services, set up with the game's seed.
Rather than one big random number generator, it gives out [named streams](../random.md), and this one is called `"enemies"`.
Each stream has its own sequence, so if you later add some other randomness, the enemies still get the same offsets as before.
Running the game with the same seed always plays out the same, which is great for tests and bug reports.

A stream remembers where it is in its sequence, and a system shouldn't keep that to itself.
What a system returns should depend only on the world, so the same world always gives the same changes.
So the stream's place lives in the world, in the `Dice` component.
`Spawn` sets the stream to where the dice have got to, rolls, and writes the new place back with the changes.
It reads the dice with `changes.Get<Dice>`, which gives a component as it will be, so two enemies spawned in one tick don't get the same roll.
See [Keeping a stream's place](../random.md#keeping-a-streams-place).

`Spawn` adds an entity with three components to the changes: a `Transform` to put it on the road, a `Model` to show it as a capsule, and the `Enemy`.
It names `scenes.Current`, the scene `Build` filled, so the enemy belongs to this game and goes when the scene does.
`Spawn` isn't called by `Update`.
Whoever wants an enemy calls it with their own changes: the game for now, and the waves in chapter 6.

Walking is where the road's spline pays off.
Each tick, `Walk` grows an enemy's `Distance` by its speed times `seconds`, the length of a tick from `time.DeltaSeconds`.
Then `FrameAtDistance` gives the spot on the road and which way is right, so the enemy can step to the side by its offset.

Always move things by `DeltaSeconds`.
If you later slow the game down for a slow-motion moment, everything moved by it slows down too.

`Hit` is for the towers' shots in chapter 5.
Like `Spawn`, it adds to the changes of whoever calls it.
`changes.Update` gives back the enemy as it will be, so `Hit` can see whether that was the last of its health.
Two shots might land on the same enemy in the same tick.
`changes.IsAlive` is false for an entity the changes already destroy, so the second shot doesn't pay out the reward again.

### Watching them walk

Ask for `Systems` in the game and list the systems once, in the order they run.
Hand the game the `World`, its `Enemies` and the `GameRandom` too, and give it three walkers to start with, so there's something to watch.
Chapter 6 replaces those with proper waves.

```csharp
public sealed class OutpostGame(Field field, World world, Enemies enemies, Scenes scenes, Systems systems, GameRandom random) : IGame
{
    private readonly Systems _systems = systems.Add<Enemies>();

    // ...the colours and camera from before...

    public void Load()
    {
        scenes.Go(Build);
    }

    public void Update(GameTime time)
    {
        // Three walkers, a second and a half apart, so there's something to watch. Waves replace these in chapter 6.
        if (time.Tick is 15 or 60 or 105)
        {
            var changes = world.ReadOnly.Changes();
            enemies.Spawn(world.ReadOnly, changes, EnemyKind.Walker);
            changes.Apply();
        }

        _systems.Update(time);
    }
```

`Systems.Add` hands back the same `Enemies` that Super made for the game, so `enemies` and the system are one object.
`_systems.Update` asks each system for its changes and makes them before the next system runs.

The three walkers are spawned outside any system, so the game makes those changes itself.
`world.ReadOnly.Changes()` is an empty set of changes, and `Apply` makes them happen.

The player and the dice are components too, so they need entities.
Add these lines to the end of `Build`:

```csharp
scene.Spawn(Player.Start);
scene.Spawn(new Dice(random.Stream("enemies").State));
```

The dice start where the `"enemies"` stream starts, which the game's seed decides.
Nothing shows the gold or the lives until the HUD in chapter 6.

The walkers can't spawn in `Load`, because `Go` builds the scene at the end of the first tick, and `scenes.Current` only exists once it's built.
Half a second in is plenty.

There's no drawing code for the enemies at all.
Each one has a `Model`, so it's drawn where its `Transform` says.
The game ticks 30 times a second, but your screen probably shows 60 frames or more.
If each enemy were drawn exactly where it is, it would sit still for a frame or two and then jump.
Instead, the world remembers where every entity was last tick and draws it blended between the two, so it glides.
There's more on this in [Drawing entities](../ecs.md#drawing-entities).

![Three red capsules walking down the sand road](../media/outpost-3-enemies.webp)

Run it, and three walkers wander down the road to your base.
You lose three lives, but nothing shows that yet.
We'll get there.

## 4. Building towers

Now let's fight back.
The player clicks a grass tile, pays 50 gold, and a tower goes up.

### What the player can do

In Super, you don't ask "is the left mouse button down?" in your game code.
You name the things the player can do with an enum, and bind keys and buttons to them in one place.
Make `Controls.cs`:

```csharp
namespace OutpostExample;

/// <summary>Everything the player can do. Which key or button does it is set in OutpostGame.Load.</summary>
public enum Control
{
    Build,
}
```

The rest of the game only ever asks about `Control.Build`.
If you later want building on a gamepad button too, that's one more binding, and nothing else changes.
See [Input](../input.md) for everything a binding can be.

### The towers

A tower is an entity too.
Add its component to `Components.cs`:

```csharp
/// <summary>A tower on a tile.</summary>
public record struct Tower(int X, int Z);
```

Building costs gold, so `Player` gets one more rule:

```csharp
public static Player Pay(in Player player, int gold) => player with { Gold = player.Gold - gold };
```

Building is a system of its own.
Make `Building.cs`:

```csharp
using System.Numerics;
using Super;

namespace OutpostExample;

/// <summary>Builds a tower on the tile the player clicks.</summary>
public sealed class Building(Actions<Control> actions, Input input, Scenes scenes, Field field) : IChangeSystem
{
    public const int Price = 50;

    private static readonly Vector3 Wall = new(0.9f, 0.85f, 0.75f);
    private static readonly Vector3 Roof = new(0.2f, 0.4f, 0.9f);

    // A tower, and the models that are its wall and roof.
    public Effects Effects { get; } = new Effects().Sets<Player>().Spawns<Tower>().Spawns<Model>();

    public Changes Update(ReadOnlyWorld world, GameTime time)
    {
        var changes = world.Changes();

        // Follow the line from the camera through the cursor down to the ground, and build on that tile.
        if (actions.Pressed(Control.Build) && input.Mouse.Ray(world.Only<Camera>()).Ground() is { } spot && field.TileAt(spot) is { } tile)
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
        var tower = changes.Spawn(scene, Transform.At(field.Center(x, z)), new Tower(x, z));
        changes.Spawn(
            scene,
            new Transform(new Vector3(0, 0.6f, 0), Quaternion.Identity, new Vector3(0.8f, 1.2f, 0.8f)),
            new Model(ModelRef.Cylinder, Wall),
            new Parent(tower));
        changes.Spawn(
            scene,
            new Transform(new Vector3(0, 1.6f, 0), Quaternion.Identity, new Vector3(1.1f, 0.8f, 1.1f)),
            new Model(ModelRef.Cone, Roof),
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
```

All the rules for building live in `TryBuild`: on the field, not on the road, not on another tower, and only if you can pay.
Keeping them in one method makes them easy to test, which you'll do in chapter 9.
`IsBuilt` asks the world, with a query, whether a tower already stands on the tile.

Each tower is a cylinder with a cone for a roof, but it's three entities.
The tower itself stands on its tile and has no model.
The wall and the roof each have a `Parent`, which makes their `Transform` count from the tower's instead of from the middle of the world.
So the roof is 1.6 metres above the tower wherever the tower is, and if the tower ever moved, its parts would go with it.
Destroying a parent destroys its children too.
See [Drawing entities](../ecs.md#drawing-entities) for more.

`changes.Spawn` hands back the new tower's `Entity` straight away, before the tower is in the world, so the wall and the roof can name it as their parent.
In `Effects`, `Spawns` names a component the new entity has.
The tower has a `Tower`, and the wall and the roof each have a `Model`.

### Clicking on the ground

`Update` builds when the player clicks.
`Building` asks for the player's `Actions<Control>` and for `Input`, which has the mouse.
Both come from Super, so there's nothing to register.

`Pressed` is true only on the tick the button goes down, so holding it builds once.

The cursor is a point on the screen, but tiles are in the world.
The camera is an entity, so `world.Only<Camera>()` is the camera you spawned in chapter 1.
`Mouse.Ray` is the line from that camera through the cursor, out into the world.
`Ground()` finds where that line meets the ground, or gives null if it never does, such as when you point at the sky.
Then `TileAt` from chapter 1 turns that point into a tile.
There's more on this in [Clicking on things](../cameras.md#clicking-on-things).

Input is only read in ticks, like everything else that changes the game, which keeps it repeatable.

Add `.AddSingleton<Building>()` to `AddOutpost`.
The game needs `Actions<Control>` in its constructor too, to say which button builds:

```csharp
public sealed class OutpostGame(Field field, World world, Enemies enemies, Scenes scenes, Systems systems, Actions<Control> actions, GameRandom random) : IGame
```

Bind the left mouse button at the top of `Load`:

```csharp
actions.Bind(Control.Build, MouseButton.Left);
```

And add `Building` to the systems, before the enemies walk:

```csharp
private readonly Systems _systems = systems.Add<Building>().Add<Enemies>();
```

### A script for screenshots

You can try it by running the game and clicking, but it's handy to have the game do it for you.
A game can have named input scripts, which the `--script` option plays.
Add this to `OutpostGame`:

```csharp
public IReadOnlyDictionary<string, InputScript> Scripts => new Dictionary<string, InputScript>
{
    // Builds a tower on the middle tile, for screenshots: --script towers
    ["towers"] = new InputScript().Wait(1).Click(new Vector2(640, 360)).Wait(5),
};
```

This runs the game for two seconds with no window, clicking the middle of the screen, and saves what it looks like:

```
dotnet run -c Release -- --screenshot towers.png --script towers --ticks 60 --size 1280x720
```

![A tower with a blue roof on the middle tile, with walkers on the road](../media/outpost-4-towers.webp)

This is also how this guide's pictures were made.
See [The command line](../command-line.md) for more.

## 5. Shooting back

Towers that just stand there aren't much use.
In this chapter each tower shoots at enemies that come close, and a shot that lands takes a point of health.

### Shots in the air

A shot is a small ball that flies at one enemy and hits it when it gets there.
All it needs to remember is which enemy, so add its component to `Components.cs`:

```csharp
/// <summary>A shot in the air, chasing the enemy it was fired at.</summary>
public record struct Shot(Entity Target);
```

An `Entity` is a handle to something in the world, so a shot can keep hold of its enemy and ask the world about it later.
Now make `Shots.cs`:

```csharp
using System.Numerics;
using Super;

namespace OutpostExample;

/// <summary>Every shot in the air. A shot flies at its target and hits it when it gets there.</summary>
public sealed class Shots(Scenes scenes) : IChangeSystem
{
    public const float Speed = 14f;
    public const int Damage = 1;

    private static readonly Vector3 Glow = new(1f, 0.8f, 0.1f);

    public Effects Effects { get; } =
        new Effects().Sets<Transform>().Sets<Enemy>().Sets<Player>().Destroys<Shot>().Destroys<Enemy>();

    /// <summary>Puts a small yellow ball in the air at <paramref name="from"/>, flying at the target.</summary>
    public void Fire(Changes changes, Vector3 from, Entity target) =>
        changes.Spawn(scenes.Current, Transform.At(from, 0.4f), new Model(ModelRef.Sphere, Glow), new Shot(target));

    /// <summary>Flies every shot, and hits what it reaches. One whose target has died or reached the base is gone.</summary>
    public Changes Update(ReadOnlyWorld world, GameTime time)
    {
        var changes = world.Changes();
        foreach (var row in world.Query<Shot, Transform>())
        {
            var target = row.First.Target;
            if (!world.IsAlive(target))
            {
                changes.Destroy(row.Entity);
                continue;
            }

            // An enemy's transform is the middle of its body, which is where a shot aims.
            if (Fly(row.Second, world.Get<Transform>(target).Position, Speed * time.DeltaSeconds) is { } flown)
            {
                changes.Set(row.Entity, flown);
                continue;
            }

            changes.Destroy(row.Entity);
            Enemies.Hit(world, changes, target, Damage);
        }

        return changes;
    }

    /// <summary>The shot one step nearer to the spot it aims at, or null when it gets there.</summary>
    public static Transform? Fly(in Transform shot, Vector3 aim, float step)
    {
        var toTarget = aim - shot.Position;
        float distance = toTarget.Length();
        return distance <= step ? null : shot with { Position = shot.Position + toTarget / distance * step };
    }
}
```

`Update` looks at each shot in turn.
It finds where the shot's target is right now, so the shots follow their enemies down the road.
`Fly` moves the shot towards that spot at 14 metres a second, and gives null when the shot is closer than one step.
Such a shot has landed: it goes, and `Enemies.Hit` from chapter 3 takes a point of health off its target.

`Fly` takes values and gives a value, like the rules on the components, so a test can call it with no world.

A shot takes a while to fly, and in that time its enemy can die from another tower's shot or walk into the base.
Once an entity is destroyed, `IsAlive` says so, and the handle never points at anything else, even when the world reuses the space for a new enemy.
Such a shot has nothing left to hit, so `Update` destroys it.

`Hit` adds to the shots' changes, so `Effects` names what it does as well: it sets enemies and the player, and destroys enemies.

Like the enemies, a shot draws itself, glides between ticks, and goes when it's destroyed.

Add `.AddSingleton<Shots>()` to `AddOutpost`.

### Towers that shoot

A tower needs to know how long until it can shoot again.
Give the `Tower` component one more value, and two rules that change it:

```csharp
/// <summary>A tower on a tile, and the seconds until it can shoot again.</summary>
public record struct Tower(int X, int Z, float Reload)
{
    /// <summary>The tower this much later, nearer to its next shot.</summary>
    public static Tower Cool(in Tower tower, float seconds) => tower with { Reload = MathF.Max(0f, tower.Reload - seconds) };

    /// <summary>The tower after a shot, which it reloads for this long.</summary>
    public static Tower Fired(in Tower tower, float reload) => tower with { Reload = reload };
}
```

A tower also needs to know what it's aiming at.
That's a component of its own, next to `Tower` in `Components.cs`:

```csharp
/// <summary>The enemy a tower would shoot now, and how far along the road it is. No enemy when none is in range.</summary>
public record struct Aim(Entity? Enemy, float Distance)
{
    /// <summary>Keeps the enemy that's nearest the base.</summary>
    public static Aim Better(in Aim best, Aim offer) => best.Enemy is null || offer.Distance > best.Distance ? offer : best;
}
```

In `Building`, `TryBuild` now spawns the tower with both, ready to shoot and aiming at nothing:

```csharp
var tower = changes.Spawn(scene, Transform.At(field.Center(x, z)), new Tower(x, z, Reload: 0f), new Aim());
```

The shooting is a system called `Towers`.
Make `Towers.cs`:

```csharp
using System.Numerics;
using Super;

namespace OutpostExample;

/// <summary>The towers' shooting.</summary>
public sealed class Towers(Shots shots) : IChangeSystem
{
    public const float Range = 5f;
    public const float ReloadSeconds = 0.75f;

    /// <summary>How high above its tile a tower's shots start, at the top of its wall.</summary>
    private static readonly Vector3 Muzzle = new(0, 1.2f, 0);

    // Kept as the interface, so asking for pairs allocates nothing.
    private static readonly IRelation<Transform, Transform> InRange = new Within(Range);

    public Effects Effects { get; } = new Effects().Sets<Tower>().Sets<Aim>().Spawns<Shot>();

    /// <summary>Each tower that has reloaded shoots at the enemy in range that's nearest the base.</summary>
    public Changes Update(ReadOnlyWorld world, GameTime time)
    {
        var changes = world.Changes();
        changes.Each<Tower, float>(time.DeltaSeconds, Tower.Cool);
        changes.SetAll(new Aim());

        // Every enemy in range is an offer, and each tower keeps the best.
        foreach (var pair in world.Pairs(InRange).Between<Tower, Enemy>())
        {
            changes.Update<Aim, Aim>(pair.A, new Aim(pair.B, world.Get<Enemy>(pair.B).Distance), Aim.Better);
        }

        foreach (var row in world.Query<Tower, Transform>())
        {
            if (changes.Get<Tower>(row.Entity).Reload <= 0f && changes.Get<Aim>(row.Entity).Enemy is { } enemy)
            {
                shots.Fire(changes, row.Second.Position + Muzzle, enemy);
                changes.Update<Tower, float>(row.Entity, ReloadSeconds, Tower.Fired);
            }
        }

        return changes;
    }
}

/// <summary>Two things no further apart than a reach.</summary>
public readonly record struct Within(float Reach) : IRelation<Transform, Transform>
{
    public bool Holds(in Transform first, in Transform second) => Vector3.Distance(first.Position, second.Position) <= Reach;
}
```

`Update` has three steps.

First, every tower cools down and forgets what it aimed at.
`changes.Each` runs a rule on every entity with that component, with no loop, and `changes.SetAll` gives every one of them the same value.

Second, every tower picks an enemy.
`Within` is a relation: it says what it means for two things to be in range of each other, as a plain function of two transforms.
`world.Pairs(InRange).Between<Tower, Enemy>()` then gives every tower and enemy it holds for, with the tower as `A` and the enemy as `B`.
See [Entities that relate to each other](../ecs.md#entities-that-relate-to-each-other).

Which enemy should a tower pick?
The one that's furthest along the road, because that's the one about to cost you a life, and `Distance` from chapter 3 tells you exactly that.
So each enemy in range makes the tower an offer, and `Aim.Better` keeps the better of two.
Since `changes.Update` works on top of the changes already there, the best offer is the one left at the end.
[Best offer wins](../ecs.md#best-offer-wins) has more on this.

Third, every tower that has reloaded and has an enemy to aim at shoots.
The world still holds the towers as they were before this tick, so `Update` reads them with `changes.Get`, which gives a component as it will be.
`shots.Fire` adds the new shot to the towers' changes, which is why `Effects` says the towers spawn shots.

Add `.AddSingleton<Towers>()` to `AddOutpost`.

### Who goes first

Add the towers and shots to the systems the game runs:

```csharp
private readonly Systems _systems = systems.Add<Building>().Add<Enemies>().Add<Towers>().Add<Shots>();
```

That's the order they run in each tick.
Enemies move first, then towers aim at where the enemies are now, then shots fly.
If you want something to happen before something else, put it first in the list.

The middle tile is too far from the road to reach anything, so add a second tower to the script, next to the road's first bend:

```csharp
// Builds a tower on the middle tile and one by the first bend, for screenshots: --script towers
["towers"] = new InputScript().Wait(1).Click(new Vector2(640, 360)).Wait(1).Click(new Vector2(411, 261)).Wait(5),
```

Run the game, and the tower by the bend picks off the walkers one by one.

![A tower by the road's first bend firing a yellow shot at a walker](../media/outpost-5-shooting.webp)

## 6. Waves and a HUD

So far three walkers stroll in and that's it.
A real tower defense sends wave after wave, each a bit harder than the last.
And the player needs to see their gold and lives without guessing.

### The waves

There are 10 waves.
Wave 1 is five walkers, and each wave after it has one more.
Runners join from wave 3, and brutes from wave 5.

How far the attack has got is a component, like the player and the dice.
Add it to `Components.cs`:

```csharp
/// <summary>How far the attack has got: which wave, how many of it are on the road, and the seconds until the next.</summary>
public record struct Wave(int Number, int Sent, float Wait)
{
    /// <summary>True once the last enemy of the last wave is on the road.</summary>
    public readonly bool AllSent => Number == Waves.Count && Sent == Waves.Size(Number);
}
```

Then make `Waves.cs`:

```csharp
using Super;

namespace OutpostExample;

/// <summary>Sends the enemies out, one wave after another.</summary>
public sealed class Waves(Enemies enemies) : IChangeSystem
{
    public const int Count = 10;

    public Effects Effects { get; } = new Effects().Sets<Wave>().Sets<Dice>().Spawns<Enemy>();

    /// <summary>Seconds before the first enemy of the first wave, so the player can look around.</summary>
    public float FirstDelay { get; set; } = 3f;

    /// <summary>Seconds between two enemies of the same wave.</summary>
    public float Gap { get; set; } = 0.8f;

    /// <summary>Seconds between the last enemy of a wave and the first of the next.</summary>
    public float Pause { get; set; } = 5f;

    /// <summary>How a new game starts, before the first wave.</summary>
    public Wave Start => new(Number: 1, Sent: 0, Wait: FirstDelay);

    /// <summary>How many walk in a wave.</summary>
    public static int Size(int wave) => Walkers(wave) + Runners(wave) + Brutes(wave);

    /// <summary>Who walks in a wave: more walkers each time, runners from wave 3, brutes from wave 5.</summary>
    public static IReadOnlyList<EnemyKind> Makeup(int wave) => [.. Enumerable.Range(0, Size(wave)).Select(place => KindAt(wave, place))];

    /// <summary>Sends the next enemy out when its time comes.</summary>
    public Changes Update(ReadOnlyWorld world, GameTime time)
    {
        var changes = world.Changes();
        var (wave, sent) = Next(world.Only<Wave>(), time.DeltaSeconds);
        changes.Set(world.Single<Wave>(), wave);
        if (sent is { } kind)
        {
            enemies.Spawn(world, changes, kind);
        }

        return changes;
    }

    /// <summary>The wave this much later, and who sets out now, if anyone does.</summary>
    public (Wave Wave, EnemyKind? Sent) Next(in Wave wave, float seconds)
    {
        if (wave.AllSent)
        {
            return (wave, null);
        }

        float wait = wave.Wait - seconds;
        if (wait > 0f)
        {
            return (wave with { Wait = wait }, null);
        }

        var (number, place) = wave.Sent < Size(wave.Number) ? (wave.Number, wave.Sent) : (wave.Number + 1, 0);
        bool last = place + 1 == Size(number);
        return (new Wave(number, place + 1, last ? Pause : Gap), KindAt(number, place));
    }

    private static int Walkers(int wave) => 4 + wave;

    private static int Runners(int wave) => Math.Max(0, wave - 2);

    private static int Brutes(int wave) => Math.Max(0, (wave - 3) / 2);

    private static EnemyKind KindAt(int wave, int place) =>
        place < Walkers(wave) ? EnemyKind.Walker
        : place < Walkers(wave) + Runners(wave) ? EnemyKind.Runner
        : EnemyKind.Brute;
}
```

A `Wave` is three numbers: which wave it is, how many of its enemies have set out, and the seconds until the next one does.
`Next` counts the wait down, and each time it runs out, the next enemy steps onto the road.
After the last enemy of a wave, the wait is a little longer before the next wave starts.
The timings are properties rather than constants so a test can change them, to speed the waves up or hold them back.

The system keeps no count of its own.
Everything that changes is in the `Wave` component, so `Update` only has to ask `Next` what comes now, set the new `Wave`, and spawn the enemy if there is one.
`Next` takes a wave and gives a wave, so a test can ask it about any moment of the attack with no world.

`enemies.Spawn` adds the new enemy to the waves' changes, and rolls the dice for it.
That's why `Effects` says the waves set the `Dice` and spawn enemies.

`Makeup` is `static` and only does arithmetic, so it's easy to check on its own.
If you'd rather write the waves out by hand, `Walkers`, `Runners` and `Brutes` are the place to change.

Add `.AddSingleton<Waves>()` to `AddOutpost`.
In the game's constructor, `Waves waves` takes the place of `Enemies enemies`:

```csharp
public sealed class OutpostGame(Field field, World world, Waves waves, Scenes scenes, Systems systems, Actions<Control> actions, GameRandom random) : IGame
```

The `Wave` needs an entity, so add one more line to the end of `Build`:

```csharp
scene.Spawn(waves.Start);
```

Put `Waves` before `Enemies` in the systems, so a new enemy walks and can be shot on the tick it appears:

```csharp
private readonly Systems _systems = systems.Add<Building>().Add<Waves>().Add<Enemies>().Add<Towers>().Add<Shots>();
```

The waves bring the enemies now, so take the three walkers from chapter 3 out of the top of `Update`.
The waves read the `Wave` on every tick, and the scene that holds it is built at the end of the first one.
So `Update` waits for the scene:

```csharp
public void Update(GameTime time)
{
    // The scene is built at the end of the first tick, and the waves need what's in it.
    if (scenes.Current is null)
    {
        return;
    }

    _systems.Update(time);
}
```

The title screen in chapter 7 takes this check away again.

### A HUD

The interface in Super works a lot like SwiftUI.
You don't create labels and then update them.
Instead, your game has a `Ui` property that describes what the interface should look like right now, and Super calls it every frame.
Gold changed?
The next frame simply shows the new number.

A piece of interface is a `record` that inherits `UiView` and has a `Body`.
Its fields are the data it shows.
Make `Hud.cs`:

```csharp
using Super;
using Super.Ui;

namespace OutpostExample;

/// <summary>Gold, lives and the wave in the top-left corner, and a hint along the bottom.</summary>
public sealed record Hud(Player Player, int Wave, int Waves) : UiView
{
    private static readonly Color Panel = Color.Hex("#10141C", 0.7f);

    public override UiView Body => new VStack(HorizontalAlignment.Leading)
    {
        new VStack(HorizontalAlignment.Leading, Spacing: 4f)
        {
            new Text($"Gold {Player.Gold}").Bold(),
            new Text($"Lives {Player.Lives}"),
            new Text($"Wave {Wave}/{Waves}"),
        }
        .Padding(12f)
        .Background(Panel)
        .FixedSize()
        .Id("hud"),
        new Spacer(),
        new Text($"Click grass to build a tower ({Building.Price} gold)")
            .Padding(8f)
            .Background(Panel)
            .IgnoresPointer(),
    }
    .Padding(16f)
    .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading);
}
```

From the outside in: the outer `VStack` fills the screen, with the stats panel at the top, a `Spacer` that pushes everything after it down, and the hint at the bottom.
The panel is three lines of text on a see-through dark background.
`.Id("hud")` gives it a name so a test can find it.

Then give the game its `Ui`.
It needs `using Super.Ui;` at the top.
The gold, the lives and the wave all come from the world, and there's nothing to show until the scene is built:

```csharp
public UiView? Ui => scenes.Current is null ? null : new Hud(world.Only<Player>(), world.Only<Wave>().Number, Waves.Count);
```

Because `Hud` is a record, two HUDs with the same numbers are equal, and Super uses that to skip work when nothing changed.
You can make a new one every frame without worrying.

The stats panel takes the mouse.
A click that lands on the interface never reaches `actions.Pressed`, so clicking the panel won't also build a tower on the grass behind it.
The hint uses `.IgnoresPointer()` to do the opposite: it's only words, so clicks go straight through to the ground.
[Interfaces](../interfaces.md) has every view and modifier.

![Gold, lives and wave in the top-left corner, a hint along the bottom, and the first wave on the road](../media/outpost-6-waves.webp)

### Health bars

It helps to see which enemies your towers have hurt.
A view can sit over a point in the world and follow it on screen, so each wounded enemy can carry a small bar over its head.

First, `Enemies` says where each wounded enemy's bar goes and how much health it has left.
Add this to `Enemies`:

```csharp
/// <summary>Where each enemy that has been hit shows its health bar, just over its head, and the share of its health it has left.</summary>
public static List<(Entity Enemy, Vector3 Head, float Left)> Wounded(ReadOnlyWorld world)
{
    var wounded = new List<(Entity, Vector3, float)>();
    foreach (var row in world.Query<Enemy, Transform>())
    {
        var stats = Stats(row.First.Kind);
        if (row.First.Health < stats.Health)
        {
            wounded.Add((row.Entity, row.Second.Position + new Vector3(0f, stats.Size + 0.25f, 0f), row.First.Health / (float)stats.Health));
        }
    }

    return wounded;
}
```

It only looks, so a `ReadOnlyWorld` is all it takes.

Then add the bars to `Hud.cs`, which now needs `using System.Numerics;` too:

```csharp
/// <summary>A bar over each enemy that has been hit, green when healthy and red when nearly dead.</summary>
public sealed record HealthBars(List<(Entity Enemy, Vector3 Head, float Left)> Bars) : UiView
{
    private const float Width = 36f;
    private static readonly Color Healthy = Color.Hex("#6CCB5F");
    private static readonly Color Dying = Color.Hex("#E2513C");

    public override UiView Body
    {
        get
        {
            var bars = new ZStack();
            foreach (var (enemy, head, left) in Bars)
            {
                bars.Add(new ZStack(Alignment.Leading)
                {
                    new Capsule().Fill(Color.Hex("#10141C", 0.8f)).Frame(width: Width + 4f, height: 8f),
                    new Capsule().Fill(Dying.Mix(Healthy, left)).Frame(width: Width * left, height: 4f).Padding(2f),
                }
                // Each enemy's own id, so a bar stays with its enemy when another dies ahead of it in the list.
                .Id(enemy)
                .AtWorld(head));
            }

            return bars.IgnoresPointer();
        }
    }
}
```

Each bar is a dark capsule with a coloured one inside it, as wide as the share of health left, and blended from red to green.
`.AtWorld(head)` pins it over the enemy's head, and `.Id(enemy)` keeps each bar matched to its own enemy as others die.
The bars ignore the mouse, so clicks pass through them to the ground.
[Over the world](../interfaces.md#over-the-world) has more on views that follow the world.

A `ZStack` lays views on top of each other, so the game's `Ui` shows the bars under the HUD.
`world.ReadOnly` is the game's world as a `ReadOnlyWorld`:

```csharp
public UiView? Ui => scenes.Current is null
    ? null
    : new ZStack { new HealthBars(Enemies.Wounded(world.ReadOnly)), new Hud(world.Only<Player>(), world.Only<Wave>().Number, Waves.Count) };
```

## 7. A start and an end

Right now the game starts the moment the window opens, and never ends.
Let's add a title screen, a way to win, a way to lose, and a key to play again.

### Naming the screens

Like the controls, the screens are an enum.
Add it to `Controls.cs`, along with two more controls:

```csharp
public enum Control
{
    Build,
    Start,
    Restart,
}

/// <summary>Where the game is: on the title, playing, or over.</summary>
public enum Screen
{
    Title,
    Playing,
    Won,
    Lost,
}
```

Ask for `States<Screen>` in the game's constructor.
Like `Actions<Control>`, Super makes it for you, so there's nothing to register:

```csharp
public sealed class OutpostGame(Field field, World world, Waves waves, Scenes scenes, Systems systems, States<Screen> screen, Actions<Control> actions, GameRandom random) : IGame
```

The game starts in the enum's first value, so it opens on `Title`.

### Starting a new game

`Load` binds the new controls and says what happens when a game begins:

```csharp
public void Load()
{
    actions.Bind(Control.Build, MouseButton.Left);
    actions.Bind(Control.Start, Key.Space, MouseButton.Left);
    actions.Bind(Control.Restart, Key.R);

    scenes.Go(Build);
    screen.OnEnter(Screen.Playing, NewGame);
}
```

`OnEnter` runs `NewGame` every time the game enters `Playing`, whether that's from the title or from the end of the last game:

```csharp
/// <summary>
/// Everything back to how a game starts. Runs each time the game enters Playing. Building the scene again takes
/// away every enemy, tower and shot and starts the player and the waves afresh, since they were all spawned into it.
/// </summary>
private void NewGame() => scenes.Rebuild();
```

Playing again is just entering `Playing` again, and starting fresh is one line.
Everything in the world, the player, the waves, the dice, the enemies on the road, the towers and the shots in the air, was spawned into the scene.
So `Rebuild` takes it all away and runs `Build` again for a clean field.
Like `Go`, it happens at the end of the tick.
This is what keeping the game's numbers in components buys you: no system has anything of its own to reset.

### Only playing while playing

`Update` now looks at the screen first.
The systems only run while playing:

```csharp
public void Update(GameTime time)
{
    switch (screen.Current)
    {
        case Screen.Title when actions.Pressed(Control.Start):
        case Screen.Won or Screen.Lost when actions.Pressed(Control.Restart):
            screen.Set(Screen.Playing);
            break;
        case Screen.Playing:
            _systems.Update(time);
            break;
    }
}
```

The check for the scene from chapter 6 can go.
The game spends its first tick on the title, and the scene is built by the end of it.

### Winning and losing

Ending the game is one more system.
Make `Outcome.cs`:

```csharp
using Super;

namespace OutpostExample;

/// <summary>Ends the game: lost when the lives run out, won when every wave is out and no enemy is left.</summary>
public sealed class Outcome : IChangeSystem
{
    public Effects Effects { get; } = new Effects().Goes<Screen>();

    public Changes Update(ReadOnlyWorld world, GameTime time)
    {
        var changes = world.Changes();
        if (world.Only<Player>().Lives <= 0)
        {
            changes.Go(Screen.Lost);
        }
        else if (world.Only<Wave>().AllSent && world.Count<Enemy>() == 0)
        {
            changes.Go(Screen.Won);
        }

        return changes;
    }
}
```

Add it last, so it sees what every other system did this tick:

```csharp
private readonly Systems _systems = systems
    .Add<Building>().Add<Waves>().Add<Enemies>().Add<Towers>().Add<Shots>().Add<Outcome>();
```

Nothing else asks for an `Outcome`, so it needs no line in `AddOutpost`.
`Systems` makes it on its own.

You win when every wave has come out and every enemy is gone.
`world.Count<Enemy>()` asks the world how many entities have an `Enemy`.
Checking only "no enemies left" isn't enough, because that's also true in the gaps between waves, and right at the start.

Going to another screen is a change like any other, so the system returns it with `changes.Go` instead of asking for `States<Screen>`.
`Effects` names it with `Goes<Screen>()`.

Neither `changes.Go` nor `screen.Set` switches screens on the spot.
Each asks for the change, the rest of the tick finishes on the old screen, and then the switch happens.
That matters here, because left click is both `Start` and `Build`.
The click that leaves the title happens in a tick that's still on `Title`, so the systems don't run and no tower appears under the cursor.
On the next tick you're playing, and clicks build as usual.
[Game states](../states.md) has the details.

### Showing the screens

Each screen gets its own interface.
Add a `Banner` to `Hud.cs`, for a big line of text and a small one in the middle of the screen:

```csharp
/// <summary>A big line and a small one in the middle of the screen, for the title and the end of a game.</summary>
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
```

It ignores the mouse so a click anywhere starts the game, even on the banner itself.
Then `Ui` picks one for each screen.
The HUD only shows while playing, when the scene is there, so its check from chapter 6 goes too:

```csharp
public UiView? Ui => screen.Current switch
{
    Screen.Title => new Banner("Outpost", "Click or press Space to start"),
    Screen.Won => new Banner("You held the outpost!", "Press R to play again"),
    Screen.Lost => new Banner("The outpost fell", "Press R to play again"),
    _ => new ZStack { new HealthBars(Enemies.Wounded(world.ReadOnly)), new Hud(world.Only<Player>(), world.Only<Wave>().Number, Waves.Count) },
};
```

The world doesn't care which screen is showing.
The field, towers and enemies are drawn on every screen, so the title has the field behind it, and when you lose, you can see the enemies that got through.

![The title screen, with "Outpost" over the empty field](../media/outpost-7-title.webp)

### Scripts that start the game

The `towers` script now has to get past the title first, so it presses Start before it clicks.
A script can press one of your controls instead of a key, so it keeps working if you bind Start to something else.
A `start` script that only starts the game is handy for screenshots too:

```csharp
public IReadOnlyDictionary<string, InputScript> Scripts => new Dictionary<string, InputScript>
{
    // Starts the game, for screenshots: --script start
    ["start"] = new InputScript().Press(Control.Start),
    // Starts, then builds a tower on the middle tile and one by the first bend: --script towers
    ["towers"] = new InputScript().Press(Control.Start).Wait(1).Click(new Vector2(640, 360)).Wait(1).Click(new Vector2(411, 261)).Wait(5),
};
```

Start a game, build nothing, and wait.
With no towers, ten walkers reach the base in under a minute:

```
dotnet run -c Release -- --screenshot lost.png --script start --ticks 1500 --size 1280x720
```

![The game over screen, "The outpost fell", with walkers all along the road](../media/outpost-7-lost.webp)

## 8. Giving it some style

The game works, but it looks like a test level: bright plain shapes floating in the sky.
Let's give it the soft, chunky look of a mobile game, with calmer colours, cartoon shading with an ink line round each shape, and an island of soil with trees for the field to sit on.

### Cartoon shapes

The built-in shapes are drawn the physically based way, like real materials under real light.
A cartoon wants something simpler: light that falls in a couple of flat bands, and a dark outline.
That's a setting on a mesh's `Surface`, so you make your own copies of the shapes with it.
Make `Look.cs`:

```csharp
using System.Numerics;
using Super;

namespace OutpostExample;

/// <summary>
/// The shapes Outpost draws with, made toon shaded with an ink outline. Each is white and the same size as the
/// built-in shape it stands in for, so each part tints it with its own color and places it the same way.
/// </summary>
public sealed class Look(Content content)
{
    public ModelRef Cube { get; private set; }

    /// <summary>A cube with no outline, for the tiles.</summary>
    public ModelRef Tile { get; private set; }

    public ModelRef Sphere { get; private set; }

    public ModelRef Capsule { get; private set; }

    public ModelRef Cylinder { get; private set; }

    public ModelRef Cone { get; private set; }

    /// <summary>Makes the shapes. Call it once, from the game's Load.</summary>
    public void Load()
    {
        // Two flat bands of light, a soft rim where a shape turns away, and an ink line round it.
        var cartoon = new Surface
        {
            Color = Vector3.One,
            Roughness = 0.9f,
            Toon = new Toon(Steps: 2, Rim: new Vector3(0.15f)),
            Features = SurfaceFeatures.Outline,
        };

        Cube = content.Mesh(Shapes.Box(Vector3.One, surface: cartoon));
        // Tiles sit side by side, so an outline on each would draw a heavy grid. They go without.
        Tile = content.Mesh(Shapes.Box(Vector3.One, surface: cartoon with { Features = SurfaceFeatures.None }));
        Sphere = content.Mesh(Shapes.Sphere(surface: cartoon));
        Capsule = content.Mesh(Shapes.Capsule(surface: cartoon));
        Cylinder = content.Mesh(Shapes.Cylinder(surface: cartoon));
        Cone = content.Mesh(Shapes.Cone(surface: cartoon));
    }
}
```

`Content` is another of Super's own services.
`content.Mesh` hands a mesh to the renderer and gives back a `ModelRef`, the same kind of thing as `ModelRef.Cube`, so it drops in wherever a built-in shape went.
`Shapes` builds the meshes, and its sizes match the built-in shapes, so nothing has to move.

Each shape is white.
The colour in a `Model` tints the model's own colour, so white takes on whatever colour each part asks for.
`Toon` sets the bands, and a rim adds a little light along the edge of each shape, which keeps the dark side from looking flat.
[Toon shading and outlines](../rendering.md#toon-shading-and-outlines) has the rest.

Add `Look` to `AddOutpost`, and ask for it in `OutpostGame`.
Meshes are made once, so call `look.Load()` at the top of the game's `Load`.
Then swap the shapes: the enemies take `look.Capsule`, the towers `look.Cylinder` and `look.Cone`, and the shots `look.Sphere`.
`Enemies`, `Building` and `Shots` each ask for a `Look` in their constructors, the same way they ask for the `Field`.
The tiles and the base get theirs in a moment, when they move.

### The scene around the field

Next, the light and what's around the field.
The game's `Build` is about to grow a lot, so give the scene a class of its own, which takes the camera, the light and the tiles with it.
Make `Scenery.cs`:

```csharp
using System.Numerics;
using Rendition;
using Super;

namespace OutpostExample;

/// <summary>
/// Everything that stays put: the camera and the light, the field's tiles, the base, the island of soil the field
/// stands on, and trees along its back and sides.
/// </summary>
public sealed class Scenery(Field field, Look look)
{
    /// <summary>How far the island reaches past the field at the back and sides, in metres.</summary>
    private const float Margin = 2.5f;

    private static readonly Vector3 Grass = new(0.42f, 0.66f, 0.34f);
    private static readonly Vector3 Sand = new(0.9f, 0.76f, 0.52f);
    private static readonly Vector3 Stone = new(0.55f, 0.53f, 0.58f);
    private static readonly Vector3 BaseRoof = new(0.85f, 0.42f, 0.36f);
    private static readonly Vector3 Soil = new(0.52f, 0.37f, 0.27f);
    private static readonly Vector3 Bark = new(0.45f, 0.32f, 0.24f);
    private static readonly Vector3 Leaves = new(0.3f, 0.5f, 0.32f);

    /// <summary>Where the picture is taken from, looking down at the middle tile.</summary>
    public Camera Camera { get; } = new(new Vector3(0, 22, 16), Vector3.Zero) { WideAs = 16f / 9f };

    /// <summary>Spawns the scenery into a scene. Everything a game spawns while it's open goes with it.</summary>
    public void Build(Scene scene)
    {
        scene.Spawn(Camera);
        Light(scene);
        Ground(scene);
        Island(scene);
    }

    /// <summary>
    /// A warm sun with crisp shadows, a dim sky so the sun does most of the lighting, and brown ink lines. A little
    /// more contrast clears the haze, and darker corners draw the eye to the field.
    /// </summary>
    private static void Light(Scene scene)
    {
        scene.Spawn(
            new Sun(Direction: new Vector3(0.8f, 1.6f, 1.2f), Color: new Vector3(3.4f, 3.1f, 2.7f)),
            new Shadows(Radius: 30f, SunSize: 0.03f),
            new Sky(new SkySettings
            {
                Zenith = new Vector3(0.45f, 0.6f, 0.8f),
                Horizon = new Vector3(0.85f, 0.88f, 0.9f),
                Ground = new Vector3(0.45f, 0.62f, 0.72f),
                Brightness = 0.5f,
            }),
            new Outlines(Color: new Vector3(0.12f, 0.09f, 0.07f), Thickness: 1.5f));
        scene.Spawn(new Finish(new PostSettings { Contrast = 0.15f, Vignette = 0.25f }));
    }

    /// <summary>The tiles of the field, grass or sand, and the base at the end of the road.</summary>
    private void Ground(Scene scene)
    {
        for (int z = 0; z < Field.Depth; z++)
        {
            for (int x = 0; x < Field.Width; x++)
            {
                var tile = new Transform(field.Center(x, z) - new Vector3(0, 0.1f, 0), Quaternion.Identity, new Vector3(1.96f, 0.2f, 1.96f));
                scene.Spawn(tile, new Model(look.Tile, field.IsRoad(x, z) ? Sand : Grass));
            }
        }

        scene.Spawn(Transform.At(field.BaseCenter + new Vector3(0, 0.8f, 0), 1.6f), new Model(look.Cube, Stone));
        scene.Spawn(
            new Transform(field.BaseCenter + new Vector3(0, 2.2f, 0), Quaternion.Identity, new Vector3(2.1f, 1.2f, 2.1f)),
            new Model(look.Cone, BaseRoof));
    }

    /// <summary>The island of soil under the field, and the trees on it.</summary>
    private void Island(Scene scene)
    {
        // The island runs out past the back and sides of the field, but stops at the front, which is near the camera.
        float halfWidth = Field.Width * Field.TileSize / 2;
        float halfDepth = Field.Depth * Field.TileSize / 2;
        float back = -halfDepth - Margin;
        float front = halfDepth + 0.2f;
        var island = new Transform(new Vector3(0, -0.9f, (back + front) / 2), Quaternion.Identity, new Vector3(2 * (halfWidth + Margin), 1.4f, front - back));
        scene.Spawn(island, new Model(look.Cube, Soil));

        foreach (var (spot, size) in Trees())
        {
            var trunk = new Transform(spot + new Vector3(0, 0.3f * size, 0), Quaternion.Identity, new Vector3(0.3f * size, 0.6f * size, 0.3f * size));
            var crown = new Transform(spot + new Vector3(0, 1.5f * size, 0), Quaternion.Identity, new Vector3(1.4f * size, 2f * size, 1.4f * size));
            scene.Spawn(trunk, new Model(look.Cylinder, Bark));
            scene.Spawn(crown, new Model(look.Cone, Leaves));
        }
    }

    /// <summary>A row of trees behind the field and down each side, not quite in line, so they look planted by hand.</summary>
    private static List<(Vector3 Spot, float Size)> Trees()
    {
        float edgeX = Field.Width * Field.TileSize / 2 + Margin / 2;
        float edgeZ = Field.Depth * Field.TileSize / 2 + Margin / 2;
        var trees = new List<(Vector3, float)>();
        for (int i = 0; i < 10; i++)
        {
            trees.Add((new Vector3(-14f + i * 3.1f, 0, -edgeZ + i % 2 * 0.5f), 0.8f + i % 3 * 0.2f));
        }

        for (int i = 0; i < 5; i++)
        {
            float z = -6f + i * 3.4f;
            trees.Add((new Vector3(-edgeX - i % 2 * 0.3f, 0, z), 0.9f + i % 2 * 0.2f));
            trees.Add((new Vector3(edgeX + (i + 1) % 2 * 0.3f, 0, z + 1f), 0.8f + i % 3 * 0.2f));
        }

        return trees;
    }
}
```

`PostSettings` lives in the renderer's own namespace, `Rendition`, which is why this file has one more `using`.

`Light` puts the sun, shadows, sky and outlines on one entity, and the finish on another.
A cartoon looks best with one strong light, so the sun is warm and bright and the sky is dimmed to half.
Super evens out how bright the picture is on its own, the way your eyes do, so making everything darker wouldn't change much.
What matters is how strong the sun is next to the sky, because that sets how deep the shade is.
A small `SunSize` gives the shadows crisp edges, which suits the flat bands.
The outlines are dark brown rather than black, which is softer on the eye.
The finish adds a little contrast and darkens the corners of the picture.
[The look of the picture](../rendering.md#the-look-of-the-picture) lists everything else it can do.

`Ground` is the tiles and the base from chapters 1 and 2, with the cartoon shapes and a red roof on the base.
`Island` is one big cube of soil under the field, and each tree is a cylinder with a cone on top.
All of it is spawned once, when the scene is built, and stays put.

Add `Scenery` to `AddOutpost` next to `Look`, and ask for it in `OutpostGame`.
The game's colours and camera go, since `Scenery` has them now, and its own `Build` shrinks to the scenery and what a new game starts with.
The camera property hands on the scenery's:

```csharp
public sealed class OutpostGame(Scenery scenery, Field field, World world, Waves waves, Scenes scenes, Systems systems, States<Screen> screen, Actions<Control> actions, GameRandom random, Look look) : IGame
```

```csharp
public Camera Camera => scenery.Camera;

public void Load()
{
    look.Load();

    actions.Bind(Control.Build, MouseButton.Left);
    actions.Bind(Control.Start, Key.Space, MouseButton.Left);
    actions.Bind(Control.Restart, Key.R);

    scenes.Go(Build);
    screen.OnEnter(Screen.Playing, NewGame);
}

/// <summary>The scenery, and what a new game starts with.</summary>
private void Build(Scene scene)
{
    scenery.Build(scene);
    scene.Spawn(Player.Start);
    scene.Spawn(waves.Start);
    scene.Spawn(new Dice(random.Stream("enemies").State));
}
```

`Rebuild` in `NewGame` builds whatever scene is open, so it needs no change.

`Building` asks for the `Scenery` too, and takes the camera from it instead of from the world.
Its constructor now reads:

```csharp
public sealed class Building(Actions<Control> actions, Input input, Scenery scenery, Scenes scenes, Field field, Look look) : IChangeSystem
```

And the click in its `Update`:

```csharp
if (actions.Pressed(Control.Build) && input.Mouse.Ray(scenery.Camera).Ground() is { } spot && field.TileAt(spot) is { } tile)
```

### Calmer colours

Bright, pure colours look like plastic.
Pull each one a little towards grey and warm it up.
The field's colours in `Scenery` already are.
The towers get a cream wall and a slate blue roof in `Building`, and the shots a warm yellow in `Shots`:

```csharp
private static readonly Vector3 Wall = new(0.92f, 0.88f, 0.8f);
private static readonly Vector3 Roof = new(0.38f, 0.52f, 0.75f);
```

```csharp
private static readonly Vector3 Glow = new(1f, 0.88f, 0.5f);
```

The enemies looked a little big next to the towers, so they shrink too.
Here are their new stats in `Enemies`:

```csharp
EnemyKind.Walker => new(Health: 3, Speed: 2f, Reward: 10, Size: 0.4f, Color: new Vector3(0.88f, 0.38f, 0.32f)),
EnemyKind.Runner => new(Health: 2, Speed: 4f, Reward: 6, Size: 0.3f, Color: new Vector3(0.92f, 0.78f, 0.42f)),
EnemyKind.Brute => new(Health: 10, Speed: 1.2f, Reward: 25, Size: 0.65f, Color: new Vector3(0.58f, 0.46f, 0.7f)),
```

How far a tower reaches doesn't depend on size, and shots aim for the middle of whatever size the enemy is, so the game plays the same.

![Outpost as a cartoon: soft green tiles with a sandy road on a brown island, a ring of cone-shaped trees, cream towers with blue roofs, a stone base with a red roof, and small red walkers, all with dark brown outlines](../media/outpost-8-style.webp)

## 9. Testing your game

You've been clicking around to check that things work.
That's fine for a quick look, but it gets old, and it misses things.
Super can run your game with no window at all, as fast as your machine goes, so a test can play a whole minute of Outpost in a blink and then check what happened.

### A test project

Make an ordinary xUnit project next to the game, not inside its folder, and point it at the game.
From inside the `Outpost` folder, step up one first:

```
cd ..
dotnet new xunit -o Outpost.Tests
dotnet add Outpost.Tests reference Outpost
```

The test helpers live in `Super.Testing`, which comes with the Super package, so the test project gets them through the game and needs nothing else.

### Starting a game in a test

`HeadlessGame.Create` builds the game the same way the window does.
It takes a seed and the same `AddOutpost` that `Program.cs` uses, so the test plays exactly the game you ship:

```csharp
using System.Numerics;
using OutpostExample;
using Super;
using Super.Testing;
using Shot = OutpostExample.Shot;

public class OutpostTests
{
    /// <summary>A game on its title screen.</summary>
    private static HeadlessRun<OutpostGame> Open(int seed = 1) => HeadlessGame.Create<OutpostGame>(seed, services => services.AddOutpost());

    /// <summary>A game past the title screen, playing.</summary>
    private static HeadlessRun<OutpostGame> Start(int seed = 1)
    {
        var run = Open(seed);

        // Every system is asked twice a tick, so one that decides from anything but the world fails the test.
        run.Service<Systems>().Strict = true;
        run.States<Screen>().Set(Screen.Playing);
        run.Ticks(1);
        return run;
    }
}
```

`run.Ticks(n)` plays that many ticks.
At 30 ticks a second, `run.Ticks(30 * 40)` is forty seconds of play.
`run.Service<T>()` hands the test anything the game's classes can ask for in their constructors, such as `run.Service<Waves>()` or `run.Service<Building>()`.
It's the same object the game has, so the game needs no properties that only tests read.

`run.World` is the game's world, and `run.World.Count<Shot>()` counts the entities with a component, such as how many shots are in the air.
`run.World.Only<Player>()` is the player, to read or change.
The `using Shot` line is there because Super has a `Shot` of its own, for cutscene shots, and this says which one the tests mean.

`Start` jumps straight past the title, because most tests don't care about it.

It also sets `Strict` on the game's `Systems`.
Each system is then asked twice about the same world, and Super throws when the two answers differ.
That catches a system that decides from something outside the world, such as a field of its own or a random stream it didn't set from the `Dice`.
It takes each system's work twice, so it's for tests and stays off in the game.
See [Keeping what a system decides from in the world](../ecs.md#keeping-what-a-system-decides-from-in-the-world).

Here's a whole test.
With one life left and no towers, the first walker to reach the base should end the game:

```csharp
[Fact]
public void Losing_every_life_ends_the_game()
{
    using var run = Start();

    run.World.Only<Player>().Lives = 1;
    run.Ticks(30 * 40);

    Assert.Equal(Screen.Lost, run.States<Screen>().Current);
    Assert.Contains(run.ShownText, text => text.Text == "The outpost fell");
}
```

`run.ShownText` is every piece of text the interface is showing, so you can check the screen the player sees without looking at a picture.

### Rules with no world

The rules on the components and the static functions take values and give values, so the quickest tests need no game at all:

```csharp
[Fact]
public void A_kill_pays_its_reward_and_leaves_the_lives_alone() =>
    Assert.Equal(new Player(Gold: 30, Lives: 3, Killed: 2), Player.Kill(new Player(Gold: 5, Lives: 3, Killed: 1), EnemyKind.Brute));

[Fact]
public void A_shot_flies_a_step_or_lands()
{
    var shot = Transform.At(Vector3.Zero);

    Assert.Equal(new Vector3(2f, 0f, 0f), Shots.Fly(shot, new Vector3(5f, 0f, 0f), step: 2f)?.Position);
    Assert.Null(Shots.Fly(shot, new Vector3(0f, 0f, 1f), step: 2f));
}
```

### Making changes in a test

A test often wants to build a tower or spawn an enemy without clicking or waiting for a wave.
`TryBuild` and `Spawn` add to a set of changes, so the test makes one, hands it over and applies it, the way the game did for its three walkers in chapter 3.
Add these helpers to the test class:

```csharp
/// <summary>Makes the changes a test asks for at once.</summary>
private static T Now<T>(HeadlessRun<OutpostGame> run, Func<Changes, T> change)
{
    var changes = run.World.ReadOnly.Changes();
    var result = change(changes);
    changes.Apply();
    return result;
}

private static Entity Spawn(HeadlessRun<OutpostGame> run, EnemyKind kind) =>
    Now(run, changes => run.Service<Enemies>().Spawn(run.World.ReadOnly, changes, kind));

private static bool TryBuild(HeadlessRun<OutpostGame> run, int x, int z) =>
    Now(run, changes => run.Service<Building>().TryBuild(run.World.ReadOnly, changes, x, z));
```

With them, the rules for building are a few lines.
The player starts with 100 gold, which pays for two towers:

```csharp
[Fact]
public void Building_needs_grass_and_gold()
{
    using var run = Start();

    Assert.False(TryBuild(run, 4, 3));
    Assert.True(TryBuild(run, 7, 4));
    Assert.False(TryBuild(run, 7, 4));
    Assert.False(TryBuild(run, -1, 0));
    Assert.True(TryBuild(run, 3, 2));
    Assert.False(TryBuild(run, 8, 4));

    Assert.Equal(0, run.World.Only<Player>().Gold);
    Assert.Equal(2, run.World.Count<Tower>());
}
```

Each system's `Effects` print as a sentence.
A test that compares that text makes a system that starts changing something new show up in review:

```csharp
[Fact]
public void Each_system_says_what_it_may_change()
{
    using var run = Start();

    Assert.Equal("sets Player; spawns Tower, Model", run.Service<Building>().Effects.ToString());
    Assert.Equal("sets Wave, Dice; spawns Enemy", run.Service<Waves>().Effects.ToString());
    Assert.Equal("sets Enemy, Transform, Player; destroys Enemy", run.Service<Enemies>().Effects.ToString());
    Assert.Equal("sets Tower, Aim; spawns Shot", run.Service<Towers>().Effects.ToString());
    Assert.Equal("sets Transform, Enemy, Player; destroys Shot, Enemy", run.Service<Shots>().Effects.ToString());
}
```

### Pressing buttons

`run.Input` plays input the way a player would.
You can click at a spot on the screen, or press one of your own controls directly, so the test keeps working if you change which key it's bound to later.
This test loses a game in the middle of a wave, presses Restart, and checks that nothing from the old game is left:

```csharp
[Fact]
public void Restarting_mid_wave_starts_clean()
{
    using var run = Start();
    Assert.True(TryBuild(run, 3, 2));
    run.Ticks(30 * 20);
    Assert.NotEqual(0, run.World.Count<Enemy>());
    Assert.NotEqual(0, run.World.Count<Shot>());

    run.World.Only<Player>().Lives = 0;
    run.Ticks(1);
    Assert.Equal(Screen.Lost, run.States<Screen>().Current);

    run.Input.Press(Control.Restart);
    run.Ticks(1);

    Assert.Equal(Screen.Playing, run.States<Screen>().Current);
    Assert.Equal(Player.Start, run.World.Only<Player>());
    Assert.Equal(0, run.World.Count<Tower>());
    Assert.Equal(0, run.World.Count<Enemy>());
    Assert.Equal(0, run.World.Count<Shot>());
    Assert.Equal(1, run.World.Only<Wave>().Number);
}
```

The two `NotEqual` checks near the top matter.
Without them, the test would pass even if the wave never got going, and then it wouldn't prove the restart cleared anything.

### Rules that always hold

Some things should be true on every single tick, like "gold never goes below zero".
Since every system returns its changes, the game can check such a rule before a change lands.
Add two rules to the systems in `OutpostGame`:

```csharp
private readonly Systems _systems = systems
    .Add<Building>().Add<Waves>().Add<Enemies>().Add<Towers>().Add<Shots>().Add<Outcome>()
    .Always<Player>("gold never goes below zero", player => player.Gold >= 0)
    .Always<Tower>("a tower stands on grass", tower => !field.IsRoad(tower.X, tower.Z));
```

`Always` adds a rule about a component, and it's asked about every system's changes.
When a system would break one, Super throws and names the system, the entity, the value and the rule, and the world is left as it was.
It only looks at values that change, so it's cheap enough to leave on in the game.
See [Rules that must always hold](../ecs.md#rules-that-must-always-hold).

A test can have rules of its own as well.
An invariant checks a rule after every tick and fails the test on the tick it breaks, so you find out when it went wrong, not just that it did:

```csharp
[Theory, Seeds(10)]
public void Gold_never_goes_negative(int seed)
{
    using var run = Start(seed);
    run.Invariant("gold never goes below zero", _ => run.World.Only<Player>().Gold >= 0);

    // Click somewhere new on the field every second, far more often than the player can pay.
    for (int second = 0; second < 120; second++)
    {
        var spot = new Vector2(250 + second % 9 * 100, 250 + second / 9 % 4 * 100);
        run.Input.Click(MouseButton.Left, at: spot);
        run.Ticks(30);
    }

    Assert.NotEqual(0, run.World.Count<Tower>());
}
```

`Seeds(10)` runs the test with ten different seeds.
The seed changes where each enemy walks on the road, so each run plays a slightly different game.
Two minutes of clicking all over the field tries to build far more towers than the gold allows.

A good habit: when you write a test, break the code it checks on purpose and watch the test fail.
If `TryBuild` forgets to check the gold, this test fails on its first seed, and the message names `Building` as the system that broke the rule.
A test that passes either way isn't checking anything.

Run them all with:

```
dotnet test Outpost.Tests
```

There's much more in [Testing](../testing.md), such as moving the mouse, reading where a view landed on screen and checking the camera.

### Seeing it

Tests tell you the rules work.
To see what it looks like, the game itself can save a picture or a video without you touching the window.
Every screenshot in this guide was made this way:

```
dotnet run -c Release -- --screenshot towers.png --script towers --seed 1 --ticks 300 --size 1280x720
dotnet run -c Release -- --record towers.mp4 --seconds 10 --script towers --seed 1 --ticks 300
```

`--ticks` plays that many ticks first, as fast as it can, and `--seed` makes it the same game every time.
`--script` plays one of the input scripts from `Scripts`, so the game gets past the title and builds its towers.
With the same options you get the same picture, which makes it easy to compare before and after a change.
[The command line](../command-line.md) lists every option.

## 10. Where to go next

That's a whole game: a title, ten waves, towers, gold, lives, and a way to win or lose, with tests that play it for you.
Outpost is yours now, so change it.
Here are a few places to start, each with a page that explains the part of Super it needs.

[Audio](../audio.md) plays sounds from a file.
Load a sound with `content.Sounds.Sound("sounds/pop.wav")` and call `audio.Play(pop, at: spot)` where a tower fires, so each shot pops from the tower that fired it.
Play a low thud when an enemy reaches the base.

[JSON content](../content.md) loads records from files in a `content` folder.
Move the wave table and the enemy stats into JSON, and you can balance the game without touching the code.
Edit a file while the game runs and it reloads on its own.

[Hot reload](../hot-reload.md) does the same for code.
Run the game with `dotnet watch`, make the shots bigger in `Shots.Fire` or change how a tower picks its target, save, and see the change in the window without starting over.
The towers you built stay where they are.

[Interfaces](../interfaces.md) has buttons, so the HUD could get one per kind of tower, or an Upgrade button that shows when you click a tower and spends gold to make it shoot faster.

[Physics](../physics.md) gives you falling, bouncing bodies.
Make a cannon tower whose balls fly in an arc and roll along the road, or have a brute knocked flying when it dies.

[The world](../ecs.md) has more than Outpost uses.
Required components fill in the parts an entity always needs, and you can react when a component is added or removed, say to play a sound when an enemy dies.
The world is built to keep thousands of entities fast, so waves of hundreds are fine.

The finished game is in [examples/Outpost](../../examples/Outpost), with its tests in [tests/Outpost.Tests](../../tests/Outpost.Tests).
Have fun with it.
