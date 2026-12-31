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

`world.WorldMatrix(entity)` gives where an entity is in the world as of the last tick, following its parents and the bones they name, and `world.WorldPosition(entity)` gives just the place.
`world.JointMatrix(entity, "hand")` gives a joint or socket of an `Animated` or `Posed` entity the same way.
Use them in `Update`, such as to spawn a spark at a sword's tip; in `Draw`, [`view.TransformOf`](views.md) gives the same between ticks.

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
| `ScopedTo<T>`, `ScopedTo` | Destroys the entity, and its children, when that game state ends. See [Entities that belong to a state](#entities-that-belong-to-a-state) |
| `Sound` | Plays a looping sound from the entity for as long as it has this. See [Sounds from entities](#sounds-from-entities) |
| `Ambience` | Plays an ambience for as long as the entity has this |
| `AmbienceZone` | Plays the entity's `Ambience` only near a box or sphere round it. See [Ambience zones](audio.md#ambience-zones) |
| `Camera` | The frame is seen from the newest entity with one, following its `Parent`. See [A camera entity](cameras.md#a-camera-entity) |
| `DrawsTo` | Makes the entity's `Camera` draw into a picture, for a screen in the world or the interface, in place of the window. See [Picture cameras](cameras.md#picture-cameras) |
| `OnRig` | The entity's `Camera` follows a camera helper such as `BoomCamera`. See [Camera helpers](cameras.md#camera-helpers) |
| `Sun`, `PointLight`, `SpotLight` | Lights. A point or spot light's position and direction count from the entity's `Transform` and `Parent`; a sun's direction is in world space. See [Lights](rendering.md#lights) |
| `Flicker` | Sways the brightness of the entity's `PointLight` or `SpotLight`, each entity at its own beat. See [Point and spot lights](rendering.md#point-and-spot-lights) |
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

`ScopedTo` without a type holds the state's name as text, `new ScopedTo("House")`, which is how a [scene file](#scene-files) writes it.
It goes when a state with that name ends, whichever enum the state is in, and a name no state has is never checked, so the entity stays.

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
`scenes.Load` goes to a scene behind a cover that stays until the scene's models and lighting are in; see [Loading a scene](states.md#loading-a-scene).

Scenes are for where in the world the game is; [states](states.md) are for what the game is doing, such as showing a menu or being paused.
A game can use either or both.
A prefab is a thing to place in a scene, such as a torch: a method that spawns a few entities under a parent it's given, or a [prefab file](#prefabs).

### Scenes in files

A scene can be a JSON file instead of a method, so a person or a coding agent can lay out a level without touching the code.
Put it in `content/scenes`, one scene a file, with a name that ends in `.scene`:

```json
// content/scenes/crypt.scene
{
  "$schema": "../.schemas/scenes.schema.json",
  "entities": {
    "view": { "camera": { "position": [0, 6, 8], "target": [0, 0, 0] } },
    "sun": { "sun": { "direction": [-1, -2, -1], "color": [1, 1, 1] } },
    "floor": { "transform": {}, "model": "models/floor.glb", "static": {} },
    "door": {
      "transform": { "position": [2, 0, 0], "rotation": [0, 90, 0] },
      "children": {
        "leaf": { "transform": { "scale": 1.2 }, "model": "models/door.glb" }
      }
    },
    "lever": { "transform": { "position": [-2, 0, 0] }, "opens": "door/leaf" },
    "torch": { "prefab": "props/torch", "transform": { "position": [0, 1.6, -3] } }
  }
}
```

Super 4.5 and older had these end in `.json`, so rename those.

Go to it by its name, which is its path in that folder without `.scene`:

```csharp
scenes.Go("crypt");
```

Everything else about [scenes](#scenes) stays the same: transitions, `Rebuild`, and which entities go when the next scene opens.
The file is read at the first `Go`, and its models start loading then.

An entity has a name, and holds its components by theirs.
`children` holds more entities, whose transforms count from this one's.
A parent that has no `transform` gets one that changes nothing.

A component is called what its struct is called in camelCase, and its fields are written as a [record's](content.md#field-types) are:

- A field with a default can be left out, and `{}` is a component as it starts out.
- A component with a field called `Value`, such as `Model`, can be written as just that value.
- The angles of Super's own components are in degrees, such as a camera's `fieldOfView`.
  A transform's `rotation` is how far it's turned round x, y and z, and turns round z first, then x, then y.
- `scale` is one number, or one for each axis.
- A field that holds an `Entity` is written as a path of names from the top of the file, such as `door/leaf`.
- A `Quaternion` is written as a transform's `rotation` is: `[0, 90, 0]`, in degrees.
- A `Vector4` is four numbers.
- A `Matrix4x4` is written as a transform: `{ "position": [1, 2, 3], "rotation": [0, 90, 0], "scale": 2 }`, each part left out or not.
- A `Surface` is the name of a cooked material, as [`content.Surface`](materials.md) takes it: `"walls/brick.material.cs"`.
- A `ParticleEffect` is the name of an [effect file](views.md#effects-in-a-file), as `content.Effect` takes it: `"effects/step-dust.json"`.
- A sky's `image`, a colour grade's `lut`, a picture such as a screen's `canvas`, and a shader are each the name `content.Sky`, `content.Lut`, `content.Texture` and `content.Shader` take: `"skies/meadow.hdr"`.
- A model is the name of a cooked model, or of a built-in shape in lower case: `cube`, `sphere`, `capsule`, `cylinder`, `cone`, `plane`, `quad` or `torus`.
  With a colour it's written out: `"model": { "value": "cube", "color": [0.2, 0.5, 0.8] }`.
- A model's `meshes` is the list of mesh names to draw, as [`content.Models.Meshes`](content.md#mesh-names) takes them: `["body", "tail"]`.

A few of Super's components are written their own way:

- `ambienceZone` has a `size` for a box or a `radius` for a ball, with a `fade` and a `priority`: `{ "radius": 6, "fade": 2 }`.
- `ghost` has a `color` and an `opacity`.
- `parent` holds only the `bone` to ride on, as the parent is the entity it sits under in `children`: `"parent": { "bone": "mouth" }`.
  On an entity with nothing above it, it's left out.
- `scopedTo` names the [state](#entities-that-belong-to-a-state) as text: `"scopedTo": { "state": "House" }`.
- `animated` names a `rig`, one of its clips and a `speed`, and plays that clip round and round: `"animated": { "rig": "fox/fox.glb", "clip": "Walk" }`.
- `onRig` holds a [camera rig](cameras.md#a-rig-in-a-scene-file) by its `kind`, and the `target` it follows as a path: `"onRig": { "rig": { "kind": "follow", "lag": 0.2 }, "target": "yard/player" }`.
- `drawsTo` makes its own picture from a width and a height: `"drawsTo": { "picture": [256, 256], "quality": "low" }`.
  Code reads it back with `world.Get<DrawsTo>(camera).Picture`.

Mark a component of your own with `[SceneComponent]`, and scene files can use it.
There's nothing to register, as Super finds the marked structs in your game and in the libraries it uses:

```csharp
[SceneComponent]
public record struct Opens(Entity Value);

[SceneComponent]
public record struct SpawnPoint([Range(0, 3)] int Team, float Every = 5f);
```

The [attributes](content.md#say-more-about-a-field) that say more about a record's field work on a component's too.

A game needn't choose between a file and code.
[Rooms](../examples/Rooms) lays each room out in a file and adds its grass and coins in code, [Crypt](../examples/Crypt) builds its stone in code and places its props, torches and lights from a file, and [Showroom](../examples/Showroom) keeps only its lighting in one.

#### Prefabs

A prefab is a thing that's made once and placed many times, such as a torch that hangs on every wall.
Put it in `content/prefabs`, one prefab a file, with a name that ends in `.prefab`.
It's written as a scene is, with exactly one entity at its top:

```json
// content/prefabs/props/torch.prefab
{
  "entities": {
    "torch": {
      "transform": {},
      "model": "models/torch.glb",
      "children": {
        "flame": { "transform": { "position": [0, 0.4, 0] }, "pointLight": { "color": [1, 0.6, 0.2], "range": 6 } }
      }
    }
  }
}
```

`prefab` places it, by its path in that folder without `.prefab`:

```json
"left": { "prefab": "props/torch", "transform": { "position": [-3, 1.6, 0] } },
"right": {
  "prefab": "props/torch",
  "transform": { "position": [3, 1.6, 0] },
  "flame/pointLight": { "range": 9 }
}
```

The entity that places it takes the place of the file's top entity, and what's written beside `prefab` changes only those values of it.
With a path in front, as in `flame/pointLight`, it changes an entity inside.
Values inside an object are changed one by one, and a list, a dictionary, a curve or a spline is replaced as a whole.
A component the torch doesn't have is added.
`children` beside `prefab` adds entities under it.

Set a path to `null` to take something out of the copy:

```json
"lamp": {
  "prefab": "props/torch",
  "moth": null,
  "flame/pointLight": null
}
```

A path that ends in an entity takes it out with its children, and one that ends in a component takes only that off its entity.
When an entity and a component could both be meant, it's the entity.
Taking out something the prefab doesn't have is a mistake, and so is taking out an entity that something left in the copy still names.
The prefab's own file is untouched, so another copy of it has everything.

A prefab can place other prefabs, but no scenes.
A variant is a prefab whose top entity places another one and changes values of it:

```json
// content/prefabs/props/torch-blue.prefab
{ "entities": { "torch-blue": { "prefab": "props/torch", "flame/pointLight": { "color": [0.2, 0.4, 1] } } } }
```

A game can't go to a prefab, as it's no place to be.

Code can place a prefab too, so scenes in code and in files mix:

```csharp
scenes.Go(scene =>
{
    scene.Spawn(new Camera(new Vector3(0f, 6f, 8f), Vector3.Zero));
    for (int i = 0; i < 6; i++)
    {
        scene.SpawnPrefab("props/torch", Transform.At(new Vector3(i * 3f, 1.6f, 0f)));
    }
});
```

It gives the top entity.
Its transform counts from the one you pass, as if it were a child there.
During play, `scenes.Current!.SpawnPrefab("props/torch", ...)` does the same.

`scenes.SpawnPrefab("characters/player")` spawns a prefab that belongs to no scene, so `Go` and `Rebuild` leave it be.
Use it for what should last from one scene to the next, such as the player, and destroy the entity it gives when it should go.
It still changes with its file when you save the file while the game runs.

#### Placing a scene in another

`scene` places another scene file in the same way, which splits a big level into parts: `"hall": { "scene": "rooms/hall" }`.
When that file has more than one entity at its top, the entity that places it is a new one that holds them all.
From code it's `scene.Spawn("rooms/hall", ...)`, or `scenes.Spawn` for one that belongs to no scene, which give the top entity or the one that holds them.

#### Mistakes in scene files

A mistake stops at the `Go` or `Spawn` that asks for the file, with a `ContentException` that lists every one:

```
scenes/crypt.scene:7: floor model models/flor.glb isn't in the cooked content. Check the name, including its case and extension.
scenes/crypt.scene:15: torch flam/pointLight would change flam, but props/torch.prefab has no entity there
scenes/crypt.scene:14: lever opens points at door/lef, but the scene has no entity there
scenes/crypt.scene:21: lamp flame takes out lamp/flame, but lamp/moth circles points at lamp/flame
```

[`--check-content`](command-line.md#checking-content) checks every scene and prefab there is, whether or not the game uses it.
Super also writes a [schema](content.md#your-editor-can-help) for them, with your own components in it.

A running game's world can be written out as a scene file with [`--link`](game-link.md#taking-the-world-away-as-a-scene).

#### Finding an entity by its name

`scene.Find` gives the entity at a path in the file the game went to: the names from the top of the file down.

```csharp
if (scenes.Current!.Find("door/leaf") is { } leaf)
{
    world.Add(leaf, new Glowing());
}
```

It gives null when the file has no entity there, when the game has destroyed it, and in a scene built in code.
Inside a copy that `scene.SpawnPrefab("props/torch")` placed, the path counts from the entity it gave: `scene.Find(torch, "flame")`.

#### Saving a file while the game runs

When you save a scene file while the game runs from source, the open scene changes to match at the end of the tick.
Only what you changed in the file changes in the game:

- A value you changed in a component is set again, and the component's other values stay as the game has them.
  A list is replaced whole.
  A component you added or took out is added or taken off.
- An entity you added is spawned, and one you took out is destroyed with its children.
- Everything else is left as the game has it by now.
  An enemy that has walked stays where it walked to, also when you turn it, unless you changed its `position`.
- An entity the game destroyed stays gone, such as a key that was picked up.
  What you add under it in the file isn't made either.
- An entity you renamed, or moved under another parent, counts as taken out and added, so it starts anew.
- Tidying a file changes nothing: keys in another order and `1.0` for `1` are the same file.

Every copy of a prefab or a placed scene follows its file too, also the ones placed from code.
A copy placed from code stays as it is when its file goes from one entity at the top to several, or back.
A file saved with a mistake changes nothing, and the log says what's wrong.
One mistake in any scene the game has asked for holds all of them back until it's mended, while catalogs still reload.
A component taken out of the file is taken off the entity, but a `transform` goes back to where no `transform` puts it, since other components may need it.
A component that one still in the file [requires](#required-components) isn't taken off either: it goes back to the value that one brings.
Code that read the old values when the scene was built doesn't run again, so use `scenes.Rebuild()` when the game looks out of step.

Not yet:

- A ragdoll with parts of its own or a mask, a fabric with numbers of its own, and a cloth rope on more than one edge. Make those in code.
- An `animated` in a file plays one clip round and round. For states and actions, build the [controller](animation.md) in code:
  a component of your own with a `Rig` field and an [`OnAdded`](#reacting-to-components) handler that adds `Animated` can stand for it in the file.
- An `onRig` with no `target` stands still until code steps its rig, and a file can't say which input turns or zooms one.
- A mesh made in code with `content.Mesh`. Spawn those from code, in the same scene as the file's entities.
- A collider from a height field. [Terrain](physics.md#height-fields) makes those in code, one for each chunk.
- A list of `Quaternion`, `Vector4`, `Matrix4x4` or `Surface` has no description in the schema, though a file can write one.
- A light's cookie, which is made from bytes in code, and a stack of textures (`TextureArrayRef`).
- Showing a `drawsTo` picture on a model or in the interface from the file alone. Code has to hand the picture on.
- Letting go of a `drawsTo` picture when its scene is left or read again. Each read makes a new one.
- A `scopedTo` state that no enum has isn't reported as a mistake.
- A mesh mask on a model's `levels`.
- Components in a library of your own, in a [browser build](web.md). Only those in the game's own project and in Super's libraries are kept there.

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
