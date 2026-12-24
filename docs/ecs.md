# The world

Everything in a Super game lives in its `World`: the camera, the sun and the sky, every model, every light and every looping sound.
Each is an entity, an ID with components on it, and the world draws them every frame, so most games never draw anything by hand.
Every game has a world, with nothing to add or register: ask for one in a constructor.

```csharp
public sealed class Farm(World world, Content content) : IGame
{
    public void Load()
    {
        world.Spawn(new Camera(new Vector3(0f, 6f, 10f), Vector3.Zero));
        world.Spawn(new Sun(new Vector3(1f, 2f, 1f), new Vector3(3f), CastsShadows: true));
        world.Spawn(Transform.At(new Vector3(3f, 0f, 1f)), new Model(content.Model("farm/sheep.glb")));
    }

    public void Update(GameTime time)
    {
    }
}
```

That's a whole game: a sheep in the sun, seen from a camera.
[Drawing entities](#drawing-entities) lists everything the world draws, and [Drawing by hand](views.md) covers `Draw`, for what isn't an entity.

The world is an entity component system (ECS), so it also suits games with thousands of similar things, like a colony sim's workers, animals and items.
Your own components are plain structs, and a query walks every entity that has them:

```csharp
Game.Run<Farm>(new GameOptions { Title = "Farm" }, services =>
{
    services.AddSingleton<Movement>();
});

public record struct Position(Vector3 Value);
public record struct Velocity(Vector3 Value);

class Movement
{
    private readonly World world;

    public Movement(World world)
    {
        this.world = world;
        world.Spawn(new Position(Vector3.Zero), new Velocity(Vector3.UnitX));
    }

    public void Update(GameTime time)
    {
        foreach (var row in world.Query<Position, Velocity>())
        {
            row.First.Value += row.Second.Value * time.TickSeconds;
        }
    }
}
```

Each row's `First`, `Second` and so on are references into the world, so changing them changes the entity.
A query allocates nothing.
Queries take up to four components, and `row.Entity` is the entity itself.

You can change anything during a query.
Values change at once, but spawning, destroying, and adding or removing a component wait until the loop ends, so the rows being walked never move:

```csharp
foreach (var row in world.Query<Transform, Coin>())
{
    if (Vector3.Distance(row.First.Position, player) < 1f)
    {
        world.Destroy(row.Entity);
    }
}
```

Until the loop ends, a destroyed entity is still alive with its components, and a spawned one is alive but has no components yet.
A component added during the loop isn't there yet either: `Has` says false, and `Get` throws.
The waiting changes are made in the order you asked for them, even if the loop throws.

For a step that does the same work on many entities, [chunks](#whole-arrays-at-a-time) are faster and say more about what the step changes.

## Entities

| Call | What it does |
| --- | --- |
| `world.Spawn(a, b, ...)` | Makes an entity with any number of components. See [Spawning with many components](#spawning-with-many-components) |
| `world.Create()` | Makes an entity with no components |
| `world.Add(entity, component)` | Adds a component, or replaces one of the same type |
| `world.Remove<T>(entity)` | Removes a component |
| `world.Has<T>(entity)` | Whether it has one |
| `world.Get<T>(entity)` | A reference to a component, to read or change |
| `world.Teleport(entity, transform)` | Sets its `Transform` so it's drawn there at once, not sliding there between ticks. See [Drawing entities](#drawing-entities) |
| `world.Changed(entity)` | Says a `Static` entity was changed through `Get`, so it's drawn again. See [Static draws](#static-draws) |
| `world.Destroy(entity)` | Removes the entity and its components, and destroys its children, and theirs |
| `world.Children(entity)` | The entities whose `Parent` is this one, in no particular order |
| `world.Count<T>()` | How many entities have a `T` |
| `world.Single<T>()` | The one entity that has a `T`, such as the player. It throws when there is none or more than one |
| `world.Only<T>()` | The one `T` itself, by reference, so `world.Only<Score>().Points += 10` changes it in place. It throws like `Single` |
| `world.TrySingle<T>(out entity)` | Like `Single`, but gives false when there is none or more than one |
| `world.IsAlive(entity)` | Whether it still exists. A destroyed entity's ID is never mistaken for a new one |
| `world.Count` | How many entities there are |

`Count`, `Single` and `TrySingle` allocate nothing, so they're fine every tick, even inside a query's loop:

```csharp
var player = world.Single<Player>();
ref var health = ref world.Get<Health>(player);

if (world.Count<Gem>() == 0)
{
    Win();
}
```

`Get` gives a reference, so you can change a component in place:

```csharp
var sheep = world.Spawn(new Position(Vector3.Zero), new Velocity(Vector3.UnitX));

ref var position = ref world.Get<Position>(sheep);
position.Value.Y = 1f;
```

A world holds up to 256 component types, counting Super's own.

Spawning is cheap enough to do by the thousand every frame.
Give all the components in one `Spawn` rather than `Create` followed by an `Add` for each: it's about five times faster, because the entity moves once instead of once per component.

To move a child to another parent, `Add` it a new `Parent`.
Writing one through `Get<Parent>` works too, but makes the next `Destroy` slower while the world catches up.

### Spawning with many components

`Spawn` takes as many components as you write.
Up to five, nothing is allocated.
From the sixth on, the same call still works, but each component is boxed on the way in, which allocates a little:

```csharp
var knight = world.Spawn(
    Transform.At(spot), new Model(Knight), new Health(100), new Armor(5),
    new Team(Red), new Speed(3f), new Loot(Gold));
```

That's fine for building a level, and for anything that spawns now and then.
For what spawns by the hundred every tick, keep to five and let [required components](#required-components) bring the rest.
The same overload takes an array or a list, for components gathered at run time:

```csharp
var parts = new List<object> { Transform.At(spot), new Model(Knight) };
if (mounted)
{
    parts.Add(new Mount(Horse));
}

world.Spawn([.. parts]);
```

Every component must be a struct.
Anything else, or `null`, throws.

### Required components

Some components only make sense with another, so the world adds it for you.
A `Model` or an `Animated` entity without a `Transform` gets `Transform.Identity`, at the world's origin.
You can ask for the same with your own components:

```csharp
world.Require<Health, Armor>(new Armor(0));

var guard = world.Spawn(new Health(100));           // gets Armor(0) too
var knight = world.Spawn(new Health(100), new Armor(5)); // keeps its Armor(5)
```

A required component never replaces one the entity was given.
Requirements chain: if `Armor` requires something too, a guard gets that as well.
They apply when the entity gets the component, through `Spawn` or `Add`, so entities that already had it before the `Require` are left alone.
A loop of requirements throws.

### Reacting to components

Some work belongs to the moment a component arrives or goes: setting up a light for a new torch, or dropping loot when a monster loses its `Health`.
Ask the world to run it then:

```csharp
world.OnAdded<Torch>(torch => lights.Add(torch));
world.OnRemoved<Health>(monster =>
{
    var at = world.Get<Transform>(monster).Position;
    world.Spawn(Transform.At(at), new Model(_coinModel));
});
```

`OnAdded` runs when the component lands on an entity that didn't have one.
Replacing the value with `Add` doesn't run it again.
It waits until everything the same `Spawn` or `Add` brings is on the entity, required components too, so the handler can read any of them.

`OnRemoved` runs just before the component goes, through `Remove` or `Destroy`, so the handler can still read it.
`Destroy` runs the handlers for each of the entity's components.

A handler can spawn, destroy, add and remove like any other code.
Those changes wait until the handler returns, the same as inside a query.
Handlers for one type run in the order they were added.

## Drawing entities

Give entities Super's own components and the world draws them itself, every frame, before your `Draw` runs.
The camera, the lights and the sky are entities too:

```csharp
world.Spawn(new Camera(new Vector3(0f, 6f, 10f), Vector3.Zero));
world.Spawn(new Sun(new Vector3(1f, 2f, 1f), new Vector3(3f)), new Shadows(20f, 3));

var sheep = world.Spawn(
    Transform.At(new Vector3(3f, 0f, 1f)),
    new Model(content.Model("farm/sheep.glb")));

var bell = world.Spawn(
    Transform.At(new Vector3(0f, 0.8f, 0.5f), scale: 0.2f),
    new Model(content.Model("farm/bell.glb")),
    new Parent(sheep));
```

| Component | What it does |
| --- | --- |
| `Transform` | Position, rotation and scale. They are fields, so one axis can be set in place: `world.Get<Transform>(entity).Position.Y = 2f`. `Transform.At` and `Transform.Facing` build common ones, and `Transform.From` takes a [spline](splines.md) pose or a matrix |
| `Model` | A `ModelRef`, plus an optional colour that tints the model and keeps its textures, a `Texture` that [takes the place of its colour textures](views.md#swapping-a-texture), a `MeshMask` to show only some meshes, a `DistanceFade` that [fades it out with distance](rendering.md#fading-with-distance), and an `Opacity` from 0 to 1 that fades it by hand |
| `Parent` | Counts the entity's transform from another entity's, so an attached thing follows. Give a bone name to follow a joint of an `Animated` parent, such as a sword in a hand, or the name of one of its [sockets](animation.md#sockets). Destroying the parent destroys the child too |
| `Swim` | Bends the model like a swimming fish |
| `Grass` | Grows [grass](rendering.md#grass) over the model's top surface, all over or where a `GrassMap` says |
| `Animated` | Draws the model in its `Animator`'s pose, which the game loop moves on each tick. Without a `Model`, it draws the rig's own model. See [Animation](animation.md) |
| `Static` | Draws the model static, so its lighting can be baked. See [Static draws](#static-draws) |
| `ScopedTo<T>` | Destroys the entity, and its children, when that game state ends. See [Entities that belong to a state](#entities-that-belong-to-a-state) |
| `Sound` | Plays a looping sound from the entity for as long as it has this. See [Sounds from entities](#sounds-from-entities) |
| `Ambience` | Plays an ambience for as long as the entity has this |
| `AmbienceZone` | Plays the entity's `Ambience` only near a box or sphere round it. See [Ambience zones](audio.md#ambience-zones) |
| `Camera` | The frame is seen from the newest entity with one, following its `Parent`. See [A camera entity](cameras.md#a-camera-entity) |
| `DrawsTo` | Makes the entity's `Camera` draw into a picture, for a screen in the world or the interface, in place of the window. See [Picture cameras](cameras.md#picture-cameras) |
| `OnRig` | The entity's `Camera` follows a camera helper such as `BoomCamera`. See [Camera helpers](cameras.md#camera-helpers) |
| `Sun`, `PointLight`, `SpotLight` | Lights. A point or spot light's position and direction count from the entity's `Transform` and `Parent`; a sun's direction is in world space. See [Lights](rendering.md#lights) |
| `Sky`, `Shadows`, `AmbientOcclusion`, `ScreenBounce`, `LightProbes`, `BakedLighting`, `Underwater`, `Puddles`, `MirrorPlane`, `Wind`, `Finish`, `Outlines` | The frame's [sky](rendering.md#the-sky), [shadows](rendering.md#shadows), [ambient occlusion](rendering.md#ambient-occlusion), [screen bounce](rendering.md#light-bounced-across-the-screen), [light probes](rendering.md#bounced-light), [baked lighting](rendering.md#baked-lighting), [water](rendering.md#water), [puddles](rendering.md#puddles), [mirror plane](rendering.md#planar-reflections), [wind](rendering.md#wind), [finished look](rendering.md#the-look-of-the-picture) and [outlines](rendering.md#toon-shading-and-outlines), taken from the newest entity with one. A sun and its `Shadows` can share an entity |
| `Decal`, `FogVolume`, `ReflectionCapture`, `BakedPiece` | A [decal](rendering.md#decals), [fog volume](rendering.md#fog-volumes), [reflection probe](rendering.md#reflections) or [baked piece](rendering.md#baked-lighting), placed where the entity's `Transform` and `Parent` put it |
| `Emitter` | Plays a particle effect at the entity for as long as it has one, a burst every `Every` seconds. See [Particles that loop](views.md#particles-that-loop) |
| `Burst` | Plays a particle effect once at the entity, then destroys the entity. See [Particles that play once](views.md#particles-that-play-once) |
| `Ghost` | Draws the entity's model as a see-through ghost, such as a building's placement preview |
| `Hidden` | Leaves the entity and everything parented under it out of the picture and the sound: no models, lights or sounds. Remove it to show them again |
| `Layers` | Puts the entity's model on layers, so only cameras on one of them draw it. See [What each camera draws](cameras.md#what-each-camera-draws) |
| `StudioSubject` | Draws the entity's model only in [pictures](cameras.md#picture-cameras), such as a portrait, never in the window |
| `AlwaysDrawn` | Keeps the entity's model drawn by every camera, wherever it is and however small |

Every entity with a `Transform` is drawn moving smoothly between ticks, so you don't keep a previous position yourself.
The world takes a copy before each `Update`, and blends from it when drawing.
A new entity's first frame shows it exactly where it is, so a loaded save doesn't glide into place.

When an entity jumps rather than moves, such as a respawn or a move to another room, place it with `Teleport` so it isn't seen sliding there:

```csharp
world.Teleport(player, Transform.At(spawnPoint));
```

These components are only data.
A system that moves things writes `Transform`, and the world draws what it says.
Entities without a `Model` aren't drawn, so gameplay-only things cost nothing here.

`Draw` is optional.
A game whose whole picture is entities leaves it out.
One that keeps it uses it for what only that frame shows, such as a glow that pulses, next to what the world drew; see [Drawing by hand](views.md).
`view.TransformOf(entity)` gives an entity's matrix as it's drawn this frame, blended between ticks and following its parents, so something drawn by hand can sit on it:

```csharp
public void Draw(View view)
{
    var lantern = view.TransformOf(lanternEntity);
    view.Model(GlowKey, glow, Matrix4x4.CreateScale(pulse) * lantern);
}
```

It throws `InvalidOperationException` for an entity with no `Transform`.

The [Reef example](../examples/Reef) is entities all through, from its camera and sun to thousands of schooling fish.

### Static draws

Give an entity that never moves the `Static` component, and the world draws it static, the same as a [static draw by hand](views.md#static-draws):

```csharp
world.Add(wall, Transform.At(new Vector3(4f, 0f, 0f)));
world.Add(wall, new Model(content.Model("castle/wall.glb")));
world.Add(wall, new Static());
```

The world draws static entities once and keeps the result, so a town of thousands of pieces costs almost nothing a frame.
It draws them again when a static entity is spawned or destroyed, or gains or loses a component.
It can't see a write through `Get`, so call `world.Changed(entity)` after one:

```csharp
world.Get<Transform>(wall).Position.Y = 2f;
world.Changed(wall);
```

The same goes for a static entity whose `Parent` moves: it stays where it was drawn until something changes.

A static entity can't swim or be animated, so one with `Animated`, or with a moving `Swim`, throws `ArgumentException` when it's drawn.

## Sounds from entities

Put a `Sound` on an entity and it plays; take it away, or destroy the entity, and it fades out.
There is nothing to call and no handle to keep:

```csharp
var engine = world.Spawn(
    Transform.At(new Vector3(4f, 0f, 2f)),
    new Sound(content.Sounds.Sound("sounds/engine.ogg"), Volume: 0.8f));
```

With a `Transform` the sound plays from where the entity is and follows it.
Without one it's flat, not placed in the world.
The fields are `Clip`, `Volume` (1), `Channel` (`Effects`), `Near` (2 m), `Far` (50 m), `Doppler` (1), `Pitch` (1) and `PitchVariation` (0); see [Audio](audio.md#sounds-and-ambiences-on-entities).

An `Ambience` does the same for an [ambience](audio.md#ambience-files).
With `ScopedTo<T>` on the same entity it plays for as long as its game state does:

```csharp
screen.OnEnter(Screen.Forest, () =>
{
    world.Spawn(
        new Ambience(content.Sounds.Ambience("ambience/forest.ambience.json")),
        new ScopedTo<Screen>(Screen.Forest));
});
```

Changing the component's volume fades to the new one.
Changing its clip, channel, `Near` or `Far` swaps the sound.

## Entities that belong to a state

Most entities in a [game state](states.md) should go when it ends, so tag them with `ScopedTo`.
They're destroyed when the state ends, after its `OnExit` callbacks, and everything untagged carries through to the next state.

```csharp
screen.OnEnter(Screen.House, () =>
{
    world.Spawn(
        Transform.At(new Vector3(0f, 0f, 4f)),
        new Model(_doorModel),
        new ScopedTo<Screen>(Screen.House));

    // The player isn't tagged, so they walk in with their inventory intact.
    world.Add(_player, Transform.At(new Vector3(0f, 0f, 3f)));
});
```

An entity moved in `OnEnter` appears at its new place, without gliding there.

Destroying an entity destroys its children too, so tag only the entity at the top: a door's handle goes with the door.

## Scenes

A scene is everything in one place of the game: a room, a level, a fight.
Ask for the `Scenes` service and go to one with a method that builds it.
Spawn through the `Scene` it hands you, and those entities belong to the scene.

```csharp
public sealed class Crawler(Scenes scenes) : IGame
{
    public void Load() => scenes.Go(scene => Crypt(scene, room: 1));

    public void Update(GameTime time)
    {
    }

    private static void Crypt(Scene scene, int room)
    {
        scene.Spawn(new Camera(new Vector3(0f, 6f, 8f), Vector3.Zero));
        scene.Spawn(new Sun(new Vector3(-1f, -2f, -1f), Vector3.One));
        scene.Spawn(Transform.At(Vector3.Zero), new Model(Floor), new Static());
    }
}
```

`Go` happens at the end of the tick.
The tick finishes in the old scene, then every entity the old scene spawned is destroyed, with its children, and the build runs.
Asking twice in a tick keeps the last.
The build can't read input, since it runs between ticks.

Entities spawned straight on the world belong to no scene and outlive every `Go`, so keep a party, an inventory or the music there.
`scenes.Current` is the open scene, or null before the first `Go`.
`scenes.Rebuild()` builds it again from the start, for a restart.

What belongs to one level, such as its score or whether the door is open, can live on an entity the scene spawns.
It then starts afresh on every `Go` and `Rebuild`, with no reset method to remember, and `world.Only<T>()` reads and changes it:

```csharp
public record struct Progress(int Gems, bool DoorOpen);

scene.Spawn(new Progress());                 // in the build

world.Only<Progress>().Gems++;               // anywhere
```

Give `Go` a [transition](transitions.md) to cover the swap, such as `scenes.Go(scene => Crypt(scene, room: 2), Transition.Fade(0.6f))`.
A fade swaps once the screen is all colour, so the old scene keeps running while it fades out.
A dissolve, wipe or iris swaps at once and shows the old picture going over the new.
`scenes.IsChanging` is true from `Go` until its transition has finished, which is handy for ignoring input meanwhile.
`Rebuild` takes a transition the same way: `scenes.Rebuild(Transition.Fade(0.6f))`.

Scenes are for where in the world the game is; [states](states.md) are for what the game is doing, such as showing a menu or being paused.
A game can use either or both.
A prefab needs nothing from Super: it's a method that spawns a few entities under a parent it's given.

## Systems

A small game can do all its work in `Update`.
When that grows, split it into systems: classes that each do one part, run in an order you choose.
Ask for `Systems`, add each one, and call `Update` from your game's own `Update`.

```csharp
public sealed class Waves(World world) : ISystem
{
    public void Update(GameTime time)
    {
        if (time.Tick % 300 == 0)
        {
            world.Spawn(new Enemy(), Transform.At(new Vector3(0f, 0f, -20f)));
        }
    }
}

public sealed class Outpost(Systems systems) : IGame
{
    private readonly Systems _systems = systems.Add<Waves>().Add<Towers>().Add<Bullets>();

    public void Update(GameTime time) => _systems.Update(time);
}
```

A system gets what its constructor asks for, such as `World` or `Input`, from the game's services, and doesn't need registering itself.
Register one when other classes need it too, such as a `Shots` system that towers fire through, and `Add` uses that same one.
Each type can be added once; adding it again throws.
Nothing runs on its own: your game decides when `Update` runs, so pausing is skipping the call.

### Systems that return their changes

A system can also leave the world alone, and return what should change.
Make it an `IChangeSystem`: it gets a world it can only read, and `Systems` makes its changes before the next system runs.

```csharp
public sealed class Burning : IChangeSystem
{
    public Changes Update(ReadOnlyWorld world, GameTime time)
    {
        var changes = world.Changes();
        foreach (var row in world.Query<Fire, Enemy>())
        {
            var enemy = changes.Update<Enemy, int>(row.Entity, row.First.Damage, Enemy.Hurt);
            if (enemy.Health <= 0)
            {
                changes.Destroy(row.Entity);
            }
        }

        return changes;
    }
}

public record struct Enemy(int Health)
{
    public static Enemy Hurt(in Enemy enemy, int damage) => enemy with { Health = enemy.Health - damage };
}
```

Writing to anything a `ReadOnlyWorld` gives you doesn't build, so all a system does to the world is in what it returns.
A change system can't ask for `World` in its constructor either: adding one that does throws.
`Hurt` takes values and returns a new one, so a test can call it with no world.
Print the changes to see what a system is about to do.

- `Set` gives a component a new value.
  Setting the same one twice throws, since the first would be lost.
- `Update` changes a component by a rule, on top of the changes already there, so two hits on one enemy both count.
- `Each` runs a rule on every entity with that component, with no loop: `changes.Each<Tower, float>(seconds, Tower.Cool)`.
  `SetAll` gives every one of them the same value.
- `Edit` gives a copy of a whole chunk's values to change, for when every entity changes.
  It's much faster than `Set` for each one.
- `Spawn`, `Add`, `Remove` and `Destroy` work as on the world.
  `Spawn` takes the scene the entity belongs to, or null for none.
- `Go` moves the game to another [state](states.md), such as `changes.Go(Screen.Lost)`.
  Only `Systems` can make that change, so `Apply` throws on changes that go somewhere.

The world stays as it was until the changes are applied, so a system doesn't see its own.
Ask the changes instead.
`changes.Get<Tower>(entity)` gives a component as it will be: its new value, the value it's spawned with, or the world's.
`Update` returns the new value, `changes.IsAlive` is false for an entity they destroy, and `changes.Spawned` and `changes.Destroyed` list those entities.
Outside `Systems`, get changes from `world.ReadOnly.Changes()` and call `Apply` on them once.
Every system in `examples/Outpost` is written this way, and so are the fish in `examples/Reef`.

#### Best offer wins

`Update` with a rule that picks between two values lets many entities each make an offer, and the best one stays.
Outpost's towers aim this way: every enemy in range offers itself, and `Aim.Better` keeps the one furthest along the road.

```csharp
changes.SetAll(new Aim());
foreach (var pair in world.Pairs(new Within(Reach)).Between<Tower, Enemy>())
{
    changes.Update<Aim, Aim>(pair.A, new Aim(pair.B, world.Get<Enemy>(pair.B).Distance), Aim.Better);
}
```

#### Keeping what a system decides from in the world

A change system should give the same changes for the same world.
Then a test can build a world, ask the system once and know the answer, and a bug can be played again.
So keep what it decides from in components, not in fields:

- A [random stream](random.md) has a `State` you can read and set.
  Keep it in a component, set the stream from it before rolling, and write it back with the changes.
  Outpost's `Dice` and Reef's `SchoolDice` do this.
- A sound is a component, so `Spawn` and `Add` already cover [sounds](#sounds-from-entities).
- A screen change goes through `changes.Go`.

Set `systems.Strict = true` in tests to check this.
Each change system is then asked twice about the same world, and `Systems` throws when the two answers differ, naming both.
It costs each system's work twice, so leave it off in the game itself.

#### Saying what a system may change

A change system can say what it does, and `Systems` throws when it does anything else, before any of it lands.

```csharp
public Effects Effects { get; } = new Effects().Sets<Enemy>().Destroys<Enemy>().Spawns<Shot>();
```

- `Sets`, `Adds` and `Removes` name a component type.
- `Spawns` and `Destroys` allow entities that have at least one of the named components.
  A system may always destroy an entity it spawned in the same changes.
- `Goes<Screen>()` allows going to a state of that type.
- A system with no `Effects` is not checked.

Print the effects to read them as a sentence, such as "sets Enemy; spawns Shot; destroys Enemy".
A test can compare that text, so a system that starts changing something new shows up in review.

#### Rules that must always hold

`Always` adds a rule about a component, checked against every change system's changes before they land.

```csharp
systems.Always<Player>("gold never goes below zero", player => player.Gold >= 0);
```

When a system would break one, `Systems` throws with the system, the entity, the value and the rule, and the world is left as it was.
The check looks only at values that change, so it costs nothing for the rest of the world.

### Whole arrays at a time

The world keeps each component type's values side by side in arrays.
`world.Chunks` hands you those arrays as spans, so a step can be a function over a whole collection of entities instead of one at a time:

```csharp
public void Update(GameTime time)
{
    _arrived.Clear();
    foreach (var chunk in world.Chunks<Position, Velocity>())
    {
        Move(chunk.Entities, chunk.First, chunk.Second, time.DeltaSeconds, _arrived);
    }

    foreach (var entity in _arrived)
    {
        world.Destroy(entity);
    }
}

static void Move(
    ReadOnlySpan<Entity> entities, Span<Position> positions, ReadOnlySpan<Velocity> velocities, float seconds, List<Entity> arrived)
{
    for (int i = 0; i < positions.Length; i++)
    {
        positions[i].Value += velocities[i].Value * seconds;
        if (positions[i].Value.X > 100f)
        {
            arrived.Add(entities[i]);
        }
    }
}
```

`Move`'s first lines say everything it does.
It changes positions, only reads velocities, and reports who arrived.
Writing to a velocity doesn't compile, and it can't spawn, destroy or look anything up, because it never gets the world.

- **A signature you can trust.**
  Take a `Span<T>` for what a step changes, a `ReadOnlySpan<T>` for what it reads, and a list for what it finds.
- **Tests with plain arrays.**
  `Move` runs on arrays you write in the test, with no game and no world.
- **Results are collections too.**
  A list of who arrived or what was hit goes to the next step, which handles them all at once.
  The [Reef example](../examples/Reef) turns all its fish, then moves them, then beats their tails.
- **Speed.**
  On an Apple M1, moving 10,000 entities took about half the time it does with a query, and heavier work about two thirds.
  The more a step works out for each entity, the less it matters: Reef's 6,240 fish move only about a tenth faster.

Entities with the same mix of components share a chunk, so a loop usually gets several.
Index `i` of each span belongs to the same entity.
Chunks take up to four components, allocate nothing, and hold spawns and destroys until the loop ends, as a query does.

Some things to know:

- A step sees one chunk at a time, so to find the best of all entities, carry the answer from chunk to chunk.
- Other entities aren't in the chunk.
  Look up what a step needs from them first and pass it in, as Reef does with how hard each fish turns.
- `ReadOnlySpan` protects the component's own fields, not an object one of them points to, and a static method can still reach other static state.
- Keep the spans inside the loop, since the arrays can move once it ends.
- The world can't see a write to a span, so call `world.Changed` after changing a `Static` entity, as after `Get`.

Use a query for small loops and for work that looks all over the world.
Both can be used in the same system.

### Entities that relate to each other

Many rules are about two entities at once: who is near whom, who touches a wall, who is on the same team.
You say what the relation means, and `world.Pairs` finds the entities it holds for:

```csharp
public readonly record struct Near(float Reach) : IRelation<Transform, Transform>
{
    public bool Holds(in Transform first, in Transform second) =>
        Vector3.DistanceSquared(first.Position, second.Position) < Reach * Reach;
}

foreach (var (a, b) in world.Pairs(new Near(2f)))
{
    _greetings.Add(new Greeting(a, b));
}
```

Super has no idea of distance here, so a relation can be about anything two components can tell you.
It can look at a different component on each side, such as `IRelation<Circle, Wall>` for a body against a wall.
`Holds` is a plain function of two values, so a test can call it with no world.

When both sides have what the relation looks at, `Between` says which kinds you mean:

```csharp
foreach (var (tower, enemy) in world.Pairs(new Near(5f)).Between<Tower, Enemy>())
```

Each pair has the entities as `A` and `B`, and the components the relation looked at as `First` and `Second`, to read.
Each pair comes once, never an entity with itself, and all the pairs of one `A` come together.
Spawns and destroys wait until the loop ends, as in a query.

Collect what you find in the loop and change things after it, so nobody reacts to a change halfway through:

```csharp
foreach (var pair in world.Pairs(new Touching()))
{
    var by = Apart(pair.First, pair.Second);
    _pushes.Add(new Push(pair.A, by));
    _pushes.Add(new Push(pair.B, -by));
}

foreach (var pair in world.Pairs(new Blocked()))   // walls: a new rule, and nothing else changes
{
    _pushes.Add(new Push(pair.A, Out(pair.First, pair.Second)));
}

foreach (var push in _pushes)
{
    world.Get<Circle>(push.Body).Center += push.By;
}
```

With many entities, let the relation say where to look, and `world.Pairs` skips the rest.
Make it an `IKeyedRelation`: `KeyOf` files each second entity under a number, and `KeysFor` names the numbers a first one could relate to.
The loops that use it stay the same, and get the same pairs in the same order.

```csharp
public readonly record struct Near(float Reach) : IKeyedRelation<Transform, Transform>
{
    public bool Holds(in Transform first, in Transform second) =>
        Vector3.DistanceSquared(first.Position, second.Position) < Reach * Reach;

    public long KeyOf(in Transform second) => Cells.Key(second.Position, Reach);

    public void KeysFor(in Transform first, List<long> keys) => Cells.Around(first.Position, Reach, Reach, keys);
}
```

`Cells` cuts 2D or 3D space into cells with a key each, for relations about distance.
A key can be anything else too, such as a team's number.

Some things to know:

- Without keys it asks about every possible pair, so twice the entities take four times as long.
- Keys pay off when there are many entities and each relates to few.
  With entities spread out on an Apple M1, 1,000 took 0.3 ms with keys and 1 ms without, and 6,240 took 3 ms and 37 ms.
  With 100 it was faster without.
- `KeysFor` must name every key that could hold a match.
  One it leaves out loses pairs, and nothing warns you, so test the relation with and without keys.
- With keys, `Second` is a copy from when the loop started.
  Without them it's the component itself, so don't change what the relation looks at inside the loop.
- A relation with the same component on both sides must hold both ways round, since each pair is asked about once.
- A relation made in the loop's first line allocates 24 bytes or so.
  Keep it in a field to allocate nothing.
- For bodies that collide and fall, use [Physics](physics.md).
