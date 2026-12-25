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
A [`Collider`](physics.md#colliders) from `Super.Physics` makes an entity solid.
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

`Without` leaves out the entities that have a component, and you can chain it to leave out more.
It passes over whole groups of entities at once, so it's cheaper than asking `world.Has` for each row:

```csharp
foreach (var row in world.Query<Enemy, Transform>().Without<Stunned>().Without<Hidden>())
{
    Walk(ref row.First, ref row.Second);
}
```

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

## Entities

| Call | What it does |
| --- | --- |
| `world.Spawn(a, b, ...)` | Makes an entity with any number of components. See [Spawning with many components](#spawning-with-many-components) |
| `world.Create()` | Makes an entity with no components |
| `world.Add(entity, component)` | Adds a component, or replaces one of the same type |
| `world.Remove<T>(entity)` | Removes a component |
| `world.Has<T>(entity)` | Whether it has one |
| `world.Get<T>(entity)` | A reference to a component, to read or change |
| `world.TryGet<T>(entity, out found)` | Like `Get`, for an entity that may be gone or have no `T`. See below |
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

`Get` throws when the entity is dead or has no such component.
When you hold on to an entity that may be gone, such as a shot's target, use `TryGet`:

```csharp
ref var enemy = ref world.TryGet<Enemy>(target, out bool found);
if (found)
{
    enemy.Health -= damage;
}
```

Check `found` before you touch the reference: when it's false there's nothing behind it, and using it throws `NullReferenceException`.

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
The fields are `Clip`, `Volume` (1), `Channel` (`Effects`), `Near` (2 m), `Far` (50 m), `Doppler` (1), `Pitch` (1), `PitchVariation` (0), `Occlusion` (1) and `Reverb` (1); see [Audio](audio.md#sounds-and-ambiences-on-entities).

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
