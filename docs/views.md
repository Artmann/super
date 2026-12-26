# Drawing by hand

Most of a game's picture is [entities in its world](ecs.md#drawing-entities): the camera, the lights, the sky and every model draw themselves, so a game made of entities can leave `Draw` out.
This page is about the rest, drawn by hand in `Draw`: data that isn't an entity, and things only one frame shows, such as a flash, a pulse or a burst of dust.

`Draw` takes a view, and you describe what the frame adds to it.
If you've used SwiftUI or React, this will feel familiar.
Super remembers nothing from one frame to the next except the view memory you ask for by key.

```csharp
struct Box
{
    public int Id;
    public Matrix4x4 Transform;
    public bool IsOpen;
}

class BoxView(Content content)
{
    readonly ModelRef box = content.Model("props/chest.glb");
    readonly ModelRef lid = content.Model("props/chest-lid.glb");

    public void Draw(in Box data, View view)
    {
        float open = view.Animate(data.Id, data.IsOpen ? 1f : 0f, seconds: 0.4f);
        view.Model(data.Id, box, data.Transform);
        view.Model(data.Id + 1, lid, Matrix4x4.CreateRotationX(-open * 1.8f) * data.Transform);
    }
}
```

`IsOpen` is game state.
`open` is view memory, which Super keeps for you under the key you pass.
The first time Super sees a key, the value goes straight to its target.
So when a player loads a save, open boxes are simply open, with no animation.
When `IsOpen` changes during play, the lid swings.

A view only describes how things look, so sounds don't go in `Draw`.
The creak belongs where `IsOpen` changes, in `Update`, which runs every tick whether or not the box is on screen:

```csharp
public void Open(ref Box box, Audio audio)
{
    box.IsOpen = true;
    audio.Play(creak, at: box.Transform.Translation);
}
```

For a sound that plays as long as something exists, such as a humming machine, put a [`Sound`](ecs.md#sounds-from-entities) component on its entity instead.
See [Audio](audio.md).

## What a view can draw

| Call | What it does |
| --- | --- |
| `view.Camera(camera)` | Takes this frame from a different camera than the world's [camera entity](cameras.md#a-camera-entity). Most games only need the entity |
| `view.Model(key, model, transform, color)` | A model. `color`, if given, tints it and keeps its textures. `ModelRef.Cube`, `Sphere`, `Capsule`, `Cylinder`, `Cone`, `Plane`, `Quad` and `Torus` are [built in](rendering.md#built-in-shapes) |
| `view.Model(key, model, transform, new ModelOptions { Meshes = meshes })` | Only the meshes a `MeshMask` shows, such as a body without its helmet. See [Showing some meshes](#showing-some-meshes) |
| `view.Model(key, model, transform, new ModelOptions { Texture = palette })` | A model whose textured materials read another colour texture, such as one palette of several. See [Swapping a texture](#swapping-a-texture) |
| `view.Model(key, model, transform, new ModelOptions { Static = true })` | A model that never moves, whose lighting can be baked. See [Static draws](#static-draws) |
| `view.Model(key, model, transform, new ModelOptions { Fade = new DistanceFade(50, 60) })` | A model that fades out between 50 and 60 metres from the camera, such as grass. See [Fading with distance](rendering.md#fading-with-distance) |
| `view.Model(key, model, transform, new ModelOptions { Opacity = 0.4f })` | A model that shows 40% of its pixels, dithered, wherever it is. See [Fading with distance](rendering.md#fading-with-distance) |
| `view.Model(key, model, transform, new ModelOptions { Range = new VisibilityRange { SmallestPixels = 6 } })` | A model left out once it's under 6 pixels across, such as a pebble. A range can also end its shadow sooner, or swap it for a merged model. See [Visibility ranges](rendering.md#visibility-ranges) |
| `view.Model(key, model, transform, new ModelOptions { Layers = Layers.Of(Layer.Minimap) })` | A model only cameras on one of its layers draw. `StudioSubject` draws it only in pictures, and `AlwaysDrawn` never culls it. See [What each camera draws](cameras.md#what-each-camera-draws) |
| `view.Model(key, model, transform, new Ghost(color, opacity))` | A model in one colour that glows a little, as a [preview of where something will go](rendering.md#ghosts) |
| `view.TransformOf(entity)` | Where an entity is drawn this frame, so something drawn by hand can sit on it |

`ModelOptions` holds everything a model draw can take beyond a colour: `Color`, `Texture`, `Swim` for a `SwimMotion` that bends a fish as it swims, `Meshes`, `Static`, `Fade`, `Opacity`, `Range`, `Levels` for a model's [own simpler models](rendering.md#your-own-simpler-models), `Layers`, `AlwaysDrawn`, `StudioSubject`, and `Grass`, which grows [grass](rendering.md#grass) over it.
Leave out what you don't need.

Lights, the sky, water, wind, fog volumes, decals and the rest of the scene are usually components in the [world](ecs.md#drawing-entities), such as `world.Spawn(new Wind(direction, 0.35f))`.
The calls below set them for one frame when you draw by hand.
For a light that only one frame shows, such as a muzzle flash, use `view.Lights.Point` or `view.Lights.Spot`.

| Call | What it does |
| --- | --- |
| `view.Indirect.ScreenBounce(strength, radius)` | How much light surfaces on screen pass on to the surfaces near them, and how far it reaches. See [Rendering](rendering.md#light-bounced-across-the-screen) |
| `view.Indirect.LightProbes(min, max, spacing)` | A box of light probes of your own, finer than the ones round the camera. See [Rendering](rendering.md#bounced-light) |
| `view.Indirect.BakedLighting(name, min, max, probeSpacing, texelsPerMetre)` | Names the one place this frame whose lighting is baked, with lightmaps of `texelsPerMetre` texels a metre (20 unless given). `--bake` bakes it. See [Baked lighting](rendering.md#baked-lighting) |
| `view.Indirect.BakedChunk(name, transform, min, max, texelsPerMetre, edgeBlend)` | A piece of the world baked once and reused wherever it stands, each copy relit by the frame's sky and suns. Up to 256 a frame. `edgeBlend`, 0.5 metres by default, blends its edges into the live light. See [Baked lighting](rendering.md#baked-lighting) |
| `view.Indirect.ReflectionProbe(key, position, boxMin, boxMax, blend, priority, update, version)` | A picture of the scene from one spot, which shiny surfaces and glass in its box reflect. Up to 64 a frame. `update` says when it's taken again: when the light changes (the default), when `version` changes, or always. See [Rendering](rendering.md#reflections) |
| `view.Surroundings.Water(settings)` | Puts the camera underwater. See [Rendering](rendering.md#water) |
| `view.Surroundings.Puddles(level, band)` | Lets water stand below `level` on materials that ask for puddles, damp for `band` metres above. See [Rendering](rendering.md#puddles) |
| `view.Surroundings.ReflectionPlane(height)` | A level mirror at `height`, for sharp reflections in flat surfaces. Puddles set one by themselves. See [Rendering](rendering.md#planar-reflections) |
| `view.Surroundings.Wind(direction, strength, gustiness)` | A breeze that sways grass and leaves on materials that ask for wind, with gusts from 0 for steady to 1. See [Rendering](rendering.md#wind) |
| `view.Effects.Particles(key, effect, position, age)` | A burst of particles, such as dust or smoke. See [Particles](#particles) |
| `view.Effects.Decal(key, box, material, blend)` | Grime, damp or a stain projected onto whatever is inside a box. Up to 256 a frame. See [Decals](rendering.md#decals) |
| `view.Effects.FogVolume(key, shape, transform, settings)` | A box, ellipsoid, cylinder or cone filled with fog of its own, such as mist in a room or a lamp's beam. Up to 64 a frame. See [Fog volumes](rendering.md#fog-volumes) |

`view.Indirect` holds bounced and baked light, `view.Surroundings` holds water, puddles, the mirror plane and wind, and `view.Effects` holds particles, decals and fog volumes.

What you draw by hand is a flat list, not a tree of nodes.
To attach one thing to another, multiply their transforms.
In the world, a [`Parent`](ecs.md#drawing-entities) does this for you:

```csharp
view.Model(colonist.AxeId, axe, handOffset * colonist.Transform);
```

To hold something on a joint of an animated character, `view.Joint(animator, name)` gives the joint or [socket](animation.md#sockets) where this frame draws it.
Multiply it by the character's transform:

```csharp
view.Model(colonist.AxeId, axe, view.Joint(colonist.Animator, "hand_r") * colonist.Transform);
```

## View memory

| Call | What it gives |
| --- | --- |
| `view.Animate(key, target, seconds)` | Eases from where the value is to the target over that many seconds |
| `view.Changed(key, value)` | True on the one frame a value differs from last frame |
| `view.SecondsSince(tick)` | Seconds since a tick, blended smoothly between ticks |
| `view.Blend` | How far this frame is between the last tick and the next, from 0 to 1 |
| `view.Pointer` | Where the cursor is as the frame starts, ahead of `Input.Mouse.Position`, which changes only on a tick |

`Animate` follows game time, so the frame rate doesn't change it.
Once each key has been seen, a running game allocates nothing for them.

Memory lasts as long as you keep drawing.
If a frame doesn't ask for a key, Super forgets it, so a box that comes back into view appears finished instead of replaying.
That also means you shouldn't call `Animate` only while something is moving, or it will never move.
And since view memory only lasts while you draw, don't tie gameplay or sounds to `Changed`: a box off screen would miss it.

`Animate` is for looks.
A move that's part of the game, such as a building rising before it works, is a [tween](tweens.md) kept in the game's state.
View memory is never part of the simulation, so it can't change how a seed plays out.

## Keys

A key names something across frames, like a `key` in React.
Super uses it for view memory, and particles use it as their seed.
A test can find a model draw by its key in `run.Drawn`.
Use a stable ID from your game, and the same one every frame.

Keys don't need to be unique, and there's no limit on how many you use.
A grid of tiles can pass the tile's index, and a building and its ghost can both pass the building's ID.
One thing to know: the renderer uses a model's key to find where it stood last frame, for [motion vectors](rendering.md#motion-vectors).
A moving model with a key of its own keeps a sharp edge, and models that share a key look a little softer while they move.

View memory also belongs to the line of code asking, like the order of hooks in React.
So a lid and a latch on one box can both use the box's ID, and a box and a tree with the same ID can't get mixed up.
Two calls from one line with one key share their memory, so give each its own key.

Entities in the world are drawn with their entity's id as the key.
Decals, fog volumes and reflection probes must each have a key of their own in a frame, and lights that share a key are left out of the bake (see [Moving lights](rendering.md#moving-lights)).
So give the ones you draw by hand keys no entity has, such as negative ones.

## Smooth motion

Things that move in `Update` advance in steps, so the view blends between the last two ticks to keep motion smooth at any frame rate.
Keep the previous value in your state and let `Smooth` blend them:

```csharp
public void Update(GameTime time)
{
    ball.PreviousTransform = ball.Transform;
    ball.Transform = Step(ball, time.TickSeconds);
}

public void Draw(View view) =>
    view.Model(ball.Id, ballModel, view.Smooth(ball.PreviousTransform, ball.Transform));
```

The world does this for every entity, so only what you draw by hand needs it.
See [Drawing entities](ecs.md#drawing-entities).

## Things that rarely change

Walls that are entities don't need this: the world keeps [static entities](ecs.md#static-draws) drawn for you.
But say you draw a city of 50,000 walls by hand.
Describing them all 60 times a second is wasteful, so wrap them in `Cached`, which runs your function again only when the version changes.
The key says which chunk this is, and your `Update` adds one to the version when a wall moves:

```csharp
view.Cached(chunk.Id, chunk.Version, chunk, static (chunk, view) =>
{
    foreach (ref readonly var wall in chunk.Walls)
    {
        view.Model(wall.Id, wall.Model, wall.Transform);
    }
});
```

`Cached` keeps models and nothing else, so lights, particles, the camera and anything that animates go outside it.
Pass a `static` lambda and the data as an argument, so nothing is captured and nothing allocates.

## State or view?

If gameplay cares, it's state.
If only the eyes care, it's view.

| Example | Where it lives | Why |
| --- | --- | --- |
| Lid of a box | View | Gameplay only needs open or closed |
| Door you can't pass until it's half open | State: an `OpenAmount` your `Update` moves | Gameplay depends on it |
| Ball that can hit things | State: position and velocity | It carries on mid-bounce after a load |
| Dust from a falling tree | View | Nothing depends on it |

Views read state and never write it, so animation can't change how a game turns out, and a seed always replays the same.

## Animated models

A rigged model takes a pose from an `Animator`.
The game sets its state in `Update`, and the game loop moves it on each tick.
Most games put the animator on an entity as an [`Animated`](ecs.md#drawing-entities) component.
To draw one by hand, give the view the animator, and it draws the rig's model in its current pose, smooth between ticks:

```csharp
view.Model(FoxKey, _animator, transform);
```

To draw a pose on a model without an animator, pass the model and the pose.
Both forms take `ModelOptions` too, such as a [mesh mask](#showing-some-meshes):

```csharp
view.Model(FoxKey, foxModel, transform, pose);
view.Model(FoxKey, _animator, transform, new ModelOptions { Meshes = meshes });
view.Model(FoxKey, foxModel, transform, pose, new ModelOptions { Meshes = meshes });
```

[Animation](animation.md) covers importing rigs, states, actions and blends.
A face's smile or blink is a [morph target](animation.md#morph-targets), which `_animator.Morph("smile", 0.8f)` sets, or `ModelOptions.Morphs` for a model without a skeleton.

## Showing some meshes

A model cooked from a file with several meshes can be drawn in part: one body, the helmet off, the sword in the other hand.
Make a `MeshMask` once with `content.Models.Meshes`, naming the meshes to show, and keep it.
A static model only keeps its mesh names with `"keepMeshes": true` in its sidecar; see [Models](rendering.md#showing-some-meshes-of-a-model).

```csharp
MeshMask knight = content.Models.Meshes(armoured, "body", "legs");
view.Model(KnightKey, armoured, transform, new ModelOptions { Meshes = knight });
```

With entities, give the `Model` component the mask, and the world draws with it:

```csharp
world.Add(knight, new Model(armoured, Meshes: knightMeshes));
```

A mask belongs to the model it was made for, and drawing it with another model throws.

- Meshes the mask leaves out aren't drawn and cost nothing.
- A draw with a pose or an animator still skins the whole skeleton, however few meshes it shows.
- A ghost takes a mask too, as `view.Model(key, model, transform, new Ghost(color, opacity), meshes)`.
- `run.Drawn` entries carry the mask as `Meshes`, or null for a draw that shows every mesh. See [Testing](testing.md).

## Swapping a texture

A model can be drawn with another colour texture, so one cooked model can take several looks.
This suits models coloured from a palette atlas, where the UVs pick colour cells: cook each palette as a texture, and pick one when drawing.
`ModelOptions.Texture` takes the place of the colour texture of every material in the model that has one:

```csharp
TextureRef silver = content.Texture("textures/silver-coat.png");
view.Model(FoxKey, fox, transform, new ModelOptions { Texture = silver });
```

With entities, give the `Model` component the texture, and the world draws with it:

```csharp
world.Add(fox, new Model(foxModel, Texture: silver));
```

The Fox example swaps its coat for a silver one this way when you press C.

![The Fox example's fox on the same tick, in its own orange coat on the left and drawn with the silver coat texture on the right](media/fox-coat-swap.webp)

To give an outfit's pieces different palettes, draw the model once for each, with a [mesh mask](#showing-some-meshes) that shows the pieces in that palette.

- Materials that are a plain colour, with no colour texture, keep their own look.
- The texture is laid out by the model's own UVs, so it must be made for them.
- The material's colour and the draw's `Color` still multiply it, as they do the model's own texture.
- Copies drawn with the same texture share one material, so they're drawn together and cost what a tint does.
- Each texture used with a material takes one of the renderer's 1,024 material slots. Up to 256 are kept from frame to frame; past that, the ones a frame didn't use are let go and made again when next drawn.
- [Placed models](rendering.md#placed-models) (`view.Effects.ShaderInputs.Placed`) and ghosts draw the model's own textures.
- A static draw's [bake](#static-draws) is found by its model, tint and place, not its texture, so bake again after you change a static model's texture to see its bounced light change.

## Static draws

A model that never moves, such as a wall, a rock or a house, can be drawn static so its lighting can be baked.
In the world that's a [`Static`](ecs.md#static-draws) component; drawn by hand, set `Static = true`:

```csharp
view.Model(WallKey, wall, transform, new ModelOptions { Static = true });
view.Model(KnightKey, statue, transform, new ModelOptions { Color = color, Meshes = statueMeshes, Static = true });
```

Until its space is baked, a static draw looks the same as any other.
Once the bake is fresh, it takes its soft light from its lightmap.
The bake finds each draw by its model, tint and position, so draw it in the same place every frame.
Moving it means it needs baking again.
Inside a [baked chunk](rendering.md#baked-lighting), positions count from the chunk, so every copy of the chunk shares one bake.

A static draw is held in place by its bake, so it can't swim or take a pose; trying throws `ArgumentException`.
A static model can have at most 4,095 parts.

Built-in shapes and cooked models can be drawn static as they are.
A mesh made in code must be made static too, with `content.Mesh(mesh, isStatic: true)`, which gives it lightmap UVs (see [Content](content.md#code-meshes-drawn-static)).
Drawing one that wasn't made static throws `InvalidOperationException` with a message saying so.

## Particles

Dust, smoke and spray are soft, see-through puffs.
You build them from nodes, the way you would in Unity's or Unreal's particle editors, but in code: start a `ParticleEmitter` with how many particles and how long they live, then chain the steps.
Draw it each frame with how long ago it started.
Your `Update` saves the tick when the tree falls, and the view does the rest:

```csharp
static readonly ParticleEmitter Dust = new ParticleEmitter(count: 40, lifetime: 1.6f)
    .Over(0.15f)                            // born over 0.15 s, not all at once
    .FromLine()                             // along a line one metre long
    .Outward(2.2f)                          // billow out sideways off the line
    .Velocity(new Vector3(0f, 0.6f, 0f))    // and up a little
    .Drag(2.5f)
    .Gravity(new Vector3(0f, 0.25f, 0f))    // warm dust drifts upward
    .Size(0.5f, 1.8f)
    .Color(new Vector3(0.55f, 0.42f, 0.28f), new Vector3(0.5f, 0.45f, 0.38f))
    .Opacity(0.6f)
    .Fade(0.1f, 0.6f);

if (tree.FellAt is { } fellAt)
{
    float age = view.SecondsSince(fellAt);
    view.Effects.Particles(tree.Id, Dust, tree.Foot, tree.Crown, age - FallSeconds);
}
```

Nothing is simulated from frame to frame.
Every particle's place, size and colour are worked out from the age and the key, so pausing, loading, slow motion and `--record` all show exactly the same dust.
Use a different key for each burst, such as the tree's ID, or every tree throws up the same pattern.
Before the age is 0 nothing is drawn, so you can pass a negative age to start a burst later.
Once the age passes `Duration`, the call costs nothing.

There are three ways to place a burst:

| Call | Use it for |
| --- | --- |
| `view.Effects.Particles(key, effect, position, age)` | A puff at one spot |
| `view.Effects.Particles(key, effect, transform, age)` | A burst turned, tilted or stretched |
| `view.Effects.Particles(key, effect, from, to, age)` | Dust along a line, such as where a tree lands. `FromLine()` covers it end to end |

Spawn shapes and speeds follow the transform.
Gravity, wind, sizes and colours stay in the world, so dust still rises and keeps its size however the burst is turned.

### Nodes

A new emitter bursts all its particles at once from a point, a metre wide, white and solid.
Each call adds a node and gives back a new emitter, so a shared one never changes and `Dust.WithCount(12)` is a smaller variation.
The timing, the shape, the count, the lifetime and the seed have one setting each, so calling one again replaces it.
Everything else stacks: speeds and forces add up, motions apply in turn, and sizes, colours and opacities multiply.

| Stage | Call | What it does |
| --- | --- | --- |
| Settings | `WithCount(n)`, `WithLifetime(seconds, spread)`, `Seed(n)` | Particles from 1 to 262,144, though a frame draws at most 32,768 that aren't simulated; how long each lives and how much that varies, from 0 to 0.9; a different pattern for every key |
| | `Simulated()` | Keeps the particles on the GPU from tick to tick instead of working them out from the age. See [Simulated particles](#simulated-particles) |
| | `WithCount(from, to)` | A number of particles of its own for every key, so two bursts aren't the same size |
| Birth | `Burst()` | All born at once. The default |
| | `Over(seconds)` | Births spread evenly over that long |
| | `Pulses(times, every)` | Shared between bursts that far apart, like puffs from a chimney |
| | `Rate(perSecond)` | That many a second, for as long as the effect is drawn, so it never ends. Needs `Simulated()` |
| Shape | `FromPoint()` | All from the middle. The default |
| | `FromLine(length)` | Along the x axis. Outward speed throws them sideways off it |
| | `FromBox(size)`, `FromDisc(radius)`, `FromSphere(radius)` | Anywhere inside, evenly. A disc lies flat, such as round the foot of a tree |
| | `FromTriangles(corners)` | Anywhere on a mesh, evenly over its area, such as the surface of a pond. Three corners for each triangle. Outward speed throws them straight off it |
| Speed | `Velocity(v, spread)` | A speed every particle starts with, in metres per second. A spread of 0.2 gives each 80% to 120% of it |
| | `Outward(speed)` | Out from the middle of the shape, at 50% to 150% of the speed |
| | `Scatter(speed)` | Up to that speed in any direction |
| | `Cone(direction, angle, speed)` | Within a cone that many radians either side of the direction, like a fountain |
| Force | `Drag(perSecond)` | Slows them. At 2, a particle has lost 86% of its speed after a second |
| | `Gravity(pull, spread)` | A pull in the world, in metres per second per second. A positive y rises. A spread of 0.2 gives each particle 80% to 120% of it |
| | `Gravity(down, spread)` | The same with one number, straight down: `Gravity(9.8f)` falls as things do on Earth |
| | `Wind(velocity)` | Moving air. It needs drag to catch them; the more drag, the sooner they go with it |
| | `CurlNoise(strength, size)` | Swirling air that curls particles round each other without bunching them up, like smoke. Needs `Simulated()` |
| | `Attract(point, strength)` | A pull towards a point in the emitter's space, the same at any distance. Negative pushes away. Needs `Simulated()` |
| | `Vortex(turnsPerSecond, axis)` | Carries them round an axis through where the emitter is, like a whirlwind or a portal. Needs `Simulated()` |
| Ground | `Bounce(floor, bounce, friction)` | A level floor that many metres above where the emitter is drawn, which falling particles bounce off. See [Bouncing](#bouncing) |
| | `Collide(bounce, friction, onHit)` | Runs into whatever is on screen, and bounces off, sticks or dies there. Needs `Simulated()`. See [Running into the scene](#running-into-the-scene) |
| Events | `OnHit(emitter, perHit)` | Starts another simulated emitter's particles where each one hits the floor or the scene, such as a splash where rain lands. Needs `Simulated()`. See [Hits and deaths](#hits-and-deaths) |
| | `OnDeath(emitter, perDeath)` | Starts another simulated emitter's particles where each one dies, such as smoke where a spark burns out. Needs `Simulated()` |
| Motion | `Wobble(metres, perSecond)` | A smooth wandering sway, like eddies in the air. Give metres as a `Vector3` for a sway of its own on each world axis, or none on one |
| | `Swirl(turnsPerSecond)` | Turns them round the upright axis through the middle, like a dust devil |
| Look | `Size(start, end, easing, spread)` | Width in metres over the life. The default `Easing.Out` grows fast, then slowly |
| | `Color(color)`, `Color(start, end)` | Linear colour like a model's, lit by the sun, the sky and point and spot lights |
| | `Gradient((0f, a), (0.3f, b), (1f, c))` | Colours at points through the life, blending between them |
| | `GradientBetween([(0f, a), (1f, b)], [(0f, c), (1f, d)])` | Two gradients; each particle keeps its own blend of them all its life |
| | `Opacity(amount)` | How solid the middle is at most, from 0 to 1. Overlapping puffs add up |
| | `Fade(in, out)` | The parts of the life, from 0 to 1, spent fading in and out |
| | `OpacityOver((0f, 0f), (0.1f, 1f), (0.5f, 0f))` | Opacity at points through the life, blending between them, for what `Fade` can't do: clear long before the end, or a brief flash |
| | `Flicker(amount, perSecond)` | Dips the opacity, each particle at its own beat |
| | `Spin(radiansPerSecond)` | Turns each at its own speed, up to that fast either way |
| | `Glow(strength)` | Shines with its own colour times this, like a flame or a spark. Past 1 it blooms |

A setting out of range throws with the reason.
`ToString()` lists the nodes in order, which helps when a puff doesn't look as you expected.

### Bouncing

`Bounce(floor, bounce, friction)` gives an emitter a level floor, so chips and sparks land instead of falling through the ground.
The floor is that many metres above where the emitter is drawn, or below when negative.
In an [effect](#effects) that is where the effect is drawn, whatever the emitter's offset in it, so every emitter lands on the same ground.
A particle that lands keeps `bounce` of its speed upwards and loses `friction` of its speed along the floor, both from 0 to 1.
With no bounce left it slides along the floor, slowed by the friction times the pull down, and then lies still until it dies.

```csharp
static readonly ParticleEmitter Chips = new ParticleEmitter(12, 1.5f)
    .Cone(Vector3.UnitY, 0.4f, 3f)
    .Gravity(9.8f)
    .Bounce(floor: 0f, bounce: 0.5f, friction: 0.3f);
```

- The floor is flat and is all a particle can hit: it isn't the scene, so particles pass through walls and off the edge of a table.
- A particle born under the floor starts on it, so a burst from a sphere half in the ground is flattened along the floor.
- No motion, such as `Wobble`, can move a particle under the floor.
- It's for particles that fall. One pulled upwards that dips under the floor may not be turned back.
- A particle bounces eight times at most and then stays where it last landed.
- Every bounce so far is worked out again each frame, so a bouncing emitter costs more than one in free flight. Keep it for bursts of tens of particles, not thousands.

### Effects

A `ParticleEffect` puts several emitters on a timeline under one key.
Each starts after its delay, moved by its offset, and each gets its own pattern from the key.
The `Dust` example draws a whole tree fall with one call, from the stump to where the crown lands.
On a from/to line the offset's x stretches with the line, so -0.5 is the start and 0.5 the end:

```csharp
static readonly ParticleEffect TreeFall = new ParticleEffect()
    .Add(StumpPuff, offset: new Vector3(-0.5f, 0f, 0f))  // at the stump, straight away
    .Add(GroundDust, delay: FallSeconds);                // along the trunk when it lands

view.Effects.Particles(key, TreeFall, tree.Foot, tree.Foot + direction * TrunkLength, since);
```

An emitter can be drawn on its own wherever an effect can.
The node calls are extension methods, so to share steps between emitters, write one of your own.
The `Dust` example gives its stump puff and its ground dust the same look this way:

```csharp
public static ParticleEmitter Billows(this ParticleEmitter emitter, float opacity) => emitter
    .Drag(2.5f)
    .Gravity(new Vector3(0f, 0.25f, 0f))
    .Color(tan, grey)
    .Opacity(opacity)
    .Fade(0.1f, 0.6f);
```

Build emitters and effects once, in `static readonly` fields, and drawing them allocates nothing.

### Effects in a file

An effect can be a data file instead, so a look can change without building the game, and a [scene file](ecs.md#scene-files) can name it.
`content.Effect` reads one, and naming it again gives the same effect:

```csharp
world.Spawn(Transform.At(landed), new Burst(content.Effect("effects/step-dust.json")));
```

The file lists its emitters.
Each has a `count` and a `lifetime`, and can have a `lifetimeSpread`, and the `delay` and `offset` that `Add` takes.
Every other key is one of the emitter's methods by name, starting with a small letter, and its value is the method's first argument, or a list of its arguments in order:

```json
{
  "emitters": [
    {
      "count": 8,
      "lifetime": 1,
      "fromDisc": 0.05,
      "color": [[0.62, 0.52, 0.38], [0.55, 0.5, 0.42]],
      "fade": [0.1, 0.6],
      "simulated": []
    }
  ]
}
```

A vector is a list of three numbers, an easing or another choice is its name, and a model is its file.
Arguments left off the end keep the method's own defaults, and a method that takes none is written with an empty list.
When a method has several forms, the first one the values fit is used.
A key that isn't a method, or a value none of its forms take, is a `ContentException` that names the file, the emitter and the key.
The `Fox` example keeps its step dust this way.

Not yet:

- Methods that take a list of stops, another emitter, a sprite or a function. Build those emitters in code.
- A schema for effect files, so an editor can't check or complete one yet.
- Hot reload: a changed effect file is read the next time the game starts.

### Textured particles

Give an emitter a `ParticleSprite` with `.Sprite(...)` to draw a texture instead of a soft puff.
A flipbook divides the texture into equal cells, left to right and top to bottom.
Give it a frame rate to loop the cells, or zero to play through them once over each particle's life.
With `PickOne` each particle keeps one cell, picked at random, for its whole life: a sheet of three raindrop shapes gives three kinds of drop.
`StretchSeconds` stretches each particle along the way it's moving on screen, like a spark.
Each particle starts at an angle of its own, which suits smoke and sparks.
`StartAngle` starts them all at one angle instead, in radians counter-clockwise: zero draws a picture with a top and a bottom the right way up.

```csharp
var sparks = new ParticleEmitter(24, 0.6f)
    .Sprite(new ParticleSprite(content.Texture("effects/sparks.png"))
    {
        Flipbook = new ParticleFlipbook(4, 2, FramesPerSecond: 18f),
        Unlit = true,
        Additive = true,
        StretchSeconds = 0.08f,
    });
```

A sprite is lit and blended like a puff unless you make it `Unlit` or `Additive`.

A sprite faces the camera, melts into the surface behind it and sorts with glass by distance, as a puff does.
Four options change that:

| Option | What it does |
| --- | --- |
| `Flat` | Lies flat, facing up, with the texture's top towards -z, such as a ripple on water or a glint on a floor. It's hidden only by what is clearly in front of it. It turns with the transform the emitter is drawn with, so drawn tilted it lies on a slope or a wall. It can't be seen from behind |
| `Sharp` | Stays whole right up to a surface, where it would thin out over half its width. For small, crisp sprites near the ground, such as a splash |
| `OnTop` | Draws over whatever solid is in front of it, such as a mark above a character's head. Glass and other particles still sort with it by distance |
| `OverGlass` | Draws after all glass and the other particles, so glass never covers it, such as glints on a lake. Glass sorts by its middle, so on a pane bigger than they are, sprites further away than its middle would be drawn under it |
In the browser, particles draw as puffs, without their texture.

### Particles that loop

A torch's flames or a chimney's smoke play for as long as the thing is there.
Give its entity an `Emitter` instead of drawing bursts yourself:

```csharp
static readonly ParticleEmitter Flames = new ParticleEmitter(count: 70, lifetime: 0.5f)
    .Over(1f)                               // born all through a second
    .Velocity(new Vector3(0f, 0.45f, 0f))
    .Glow(4f);

world.Spawn(Transform.At(torch), new Emitter(Flames));
```

A new burst starts every `Every` seconds of game time, once a second unless you say otherwise, and each plays its whole `Duration`, so the bursts overlap and the effect never runs out.
An effect born over one second, as these flames are, looks steady at the default.
A torch is already burning on the first frame.
The burst follows the entity's `Transform` and `Parent`, and `Hidden` stops it.
A simulated emitter with a `Rate` never ends, so it doesn't burst: each entity runs one of it for as long as the entity is there, and it's already going on the first frame too.
The other emitters in the same effect still burst every `Every` seconds.

### Particles that play once

A sparkle where a coin was, or dust where something landed, plays once and is over.
Spawn a `Burst` and forget it:

```csharp
world.Spawn(Transform.At(coin), new Burst(Sparkle));
```

In a [scene file](ecs.md#scene-files), a `burst` or an `emitter` names an [effect file](#effects-in-a-file): `"burst": { "effect": "effects/sparkle.json" }`.

It starts on the tick it's spawned in, and when the effect's `Duration` is up the entity is destroyed, so there's no list of bursts to keep.
It follows the entity's `Transform` and `Parent`, and `Hidden` hides it.
The whole entity goes, so for a burst on something that stays, such as sparks on an enemy that was hit, spawn the burst as its child with a `Parent`.
Spawn it through the [scene](ecs.md#scenes) and it's cleared with the scene too.

### Simulated particles

Particles worked out from their age are cheap and always the same, but they can't remember anything, so tens of thousands of them or smoke left behind a moving torch is out of reach.
Call `Simulated()` and the emitter keeps its particles on the GPU from tick to tick instead, as Unreal's Niagara does:

```csharp
static readonly ParticleEmitter Fountain = new ParticleEmitter(count: 100_000, lifetime: 1.5f, lifetimeSpread: 0.1f)
    .Simulated()
    .Rate(65_000f)                          // 65,000 drops a second, for as long as it's there
    .FromDisc(0.08f)
    .Cone(Vector3.UnitY, angle: 0.15f, speed: 7f)
    .Gravity(9.8f)
    .Color(new Vector3(0.7f, 0.85f, 1f), new Vector3(0.45f, 0.6f, 0.8f))
    .Opacity(0.25f)
    .Fade(0.05f, 0.25f)
    .Size(0.025f, 0.05f);

world.Spawn(Transform.At(fountain), new Emitter(Fountain));
```

You draw it the same way as any other emitter, with `view.Effects.Particles`, an `Emitter` or a `Burst`, and the other nodes mean what they always did.
What changes:

- `count` is the most particles alive at once, up to 262,144. A particle born when that many are alive is dropped.
- All simulated emitters on screen share room for 262,144 particles. An emitter that doesn't fit waits for the next frame, and that number doesn't count against the 32,768 others a frame draws.
- `Rate(perSecond)` keeps making particles for as long as the effect is drawn. An emitter with a rate never ends, so its effect's `Duration` is infinite and a `Burst` refuses it.
- New particles are born where the effect is drawn now, then move on their own, so a moving torch leaves its smoke behind it.
- An effect first seen partway through its life is warmed up: it runs from one lifetime before the age you pass, so a fire is already burning. More than 240 ticks at once are crossed in longer steps.
- An age that jumps ahead by more than a lifetime, as a skipped cutscene can, warms it up again the same way, since nothing from before would still be alive.
- Each draw is its own simulation, even when draws share a key. The second draw of a key in a frame keeps the second one's particles next frame, so draw them in the same order every frame, as a loop over your torches does.
- It steps on game ticks, so pausing stops it and slow motion slows it, and it's drawn between its last two ticks, so it moves smoothly at any frame rate.
- Passing a smaller age than last frame, as a rewind does, starts it again and warms it up.
- A replay is exact on the same machine. Another GPU or driver can differ slightly.

#### Forces that follow the particle

Since a simulated particle knows where it is, it can be pushed by forces that change from place to place:

```csharp
static readonly ParticleEmitter Smoke = new ParticleEmitter(count: 4_000, lifetime: 4f, lifetimeSpread: 0.3f)
    .Simulated()
    .Rate(1_000f)
    .Velocity(new Vector3(0f, 0.8f, 0f), 0.3f)
    .CurlNoise(strength: 1.5f, size: 0.8f)  // eddies about 0.8 m across
    .Vortex(turnsPerSecond: 0.2f)           // and a slow turn round the chimney
    .Opacity(0.3f)
    .Size(0.2f, 0.8f);
```

- `CurlNoise` pushes them through swirling air. It's the curl of a noise field, as in Niagara, so particles curl round each other instead of gathering in clumps.
- `Attract` pulls them towards a point in the emitter's space at the same strength however far away they are, and a negative strength pushes them away.
- `Vortex` carries them round an axis through where the emitter is, up unless you give one, speed and all.
- They add to `Gravity`, `Drag` and `Wind`, which keep meaning what they did.

`Bounce` works on a simulated emitter too.
Its floor is measured from where the emitter is, its offset in the effect included.

#### Running into the scene

`Collide` lets simulated particles hit whatever the camera sees: the ground, walls, steps, a character.
It reads the depth and normals the scene drew this frame, as Niagara's and Unity's GPU collisions do, so it costs the same however much is on screen.

```csharp
static readonly ParticleEmitter Sparks = new ParticleEmitter(count: 2_000, lifetime: 2f)
    .Simulated()
    .Rate(400f)
    .Cone(Vector3.UnitY, angle: 0.6f, speed: 5f)
    .Gravity(9.8f)
    .Collide(bounce: 0.4f, friction: 0.3f)  // skitter over the floor and off the walls
    .Glow(6f);
```

- A particle that comes at a surface keeps `bounce` of its speed off it and loses `friction` of its speed along it, both from 0 to 1. Too slow to bounce, it slides along and rests there.
- `onHit` says what happens instead of a bounce: `ParticleHit.Stick` keeps the particle where it hit for the rest of its life, like paint or snow, and `ParticleHit.Die` ends it there, like a raindrop.
- A particle that dies on a hit counts as a death too, so `OnDeath` starts its emitter there.
- `OnHit` works with `Collide` as it does with `Bounce`.
- `Graphics.Surfaces.ParticleCollision` turns it off, and particles fly on through the scene; see [graphics settings](rendering.md#graphics-settings).

#### Hits and deaths

`OnHit` and `OnDeath` start another simulated emitter's particles where one of this emitter's particles hits the floor or the scene, or dies, the way Niagara's events do:

```csharp
static readonly ParticleEmitter Splash = new ParticleEmitter(count: 3_000, lifetime: 0.4f)
    .Simulated()
    .Scatter(1.5f)
    .Gravity(9.8f)
    .Size(0.02f, 0.01f);

static readonly ParticleEmitter Rain = new ParticleEmitter(count: 20_000, lifetime: 2f)
    .Simulated()
    .Rate(10_000f)
    .FromBox(new Vector3(20f, 0f, 20f))
    .Velocity(new Vector3(0f, -9f, 0f))
    .Bounce(floor: -10f, bounce: 0f)
    .OnHit(Splash, perHit: 3);              // three droplets where each drop lands
```

- The started emitter's particles begin at the event, in the same frame, with its own shape, speeds and looks round that place. Its birth settings don't count: it makes particles only when told to.
- Its `count` is the most of its particles alive at once, and the most events it takes in a frame is one less than that. Events past those are dropped.
- `perHit` and `perDeath` go up to 1,024.
- An emitter has one of each at most; a second `OnHit` replaces the first.
- `OnHit` needs a `Bounce` or a `Collide` before it, since that's what particles can hit. A particle resting on something doesn't hit it again.
- A started emitter can start its own, so a firework's sparks can leave smoke that leaves ash.
- Started particles share the effect's transform and draw order, and its `Duration` waits for them, so a burst isn't destroyed while its splashes are still falling.
- When several particles hit in the same tick, which of them gets the started emitter's free slots first isn't fixed, so the started particles can differ from run to run.

#### Ribbons

`Ribbon()` draws each particle as a strip back to the one born before it, like Niagara's ribbon renderer, so an emitter that moves leaves a trail behind it:

```csharp
static readonly ParticleEmitter Trail = new ParticleEmitter(count: 200, lifetime: 0.4f)
    .Simulated()
    .Rate(120f)
    .Size(0.3f, 0f, Easing.Linear, spread: 0f)   // wide at the blade, thin at the tail
    .Fade(0f, 0.3f)
    .Glow(2f)
    .Ribbon();

world.Spawn(Transform.At(swordTip), new Emitter(Trail));   // move it with the blade
```

- The strip is as wide as each particle's `Size` at its own end, and fades from one particle's opacity to the other's, so `Size` tapers the trail and `Fade` fades its tail.
- It always turns its face to the camera.
- Each strip is soft across its width and hard at its ends, so the strips run on into one.
- The first particle born, or one whose older neighbour has died, has nothing to reach back to and isn't drawn.
- Forces, `Bounce` and `Collide` move the particles, and the ribbon follows them.
- An `OnHit` or `OnDeath` emitter can't be a ribbon, since its particles start in different places and a ribbon would join them up.

#### Models

`Model(model, color)` draws each particle as a copy of a model in place of a sprite, like Niagara's mesh renderer, for debris, shell casings or leaves:

```csharp
static readonly ParticleEmitter Debris = new ParticleEmitter(count: 300, lifetime: 3f)
    .Simulated()
    .Burst()
    .Outward(6f)
    .Gravity(9.8f)
    .Collide(bounce: 0.4f)
    .Size(0.15f, 0f, Easing.In, spread: 0.4f)   // shrink away at the end
    .Spin(4f)
    .Model(ModelRef.Cube, color: new Vector3(0.35f, 0.3f, 0.25f));
```

- Each copy stands where its particle is, as big as its `Size` and turned by its `Spin` about an axis of its own, so a burst tumbles.
- Copies are lit and cast shadows like any model, and are drawn as [placed models](rendering.md#placed-models) are, so the GPU culls them and picks a simpler version for far ones.
- `color` tints the model as `Model.Color` does; without one, a built-in model is light grey and a loaded one keeps its own colours.
- A model can't also be a ribbon, and an `OnHit` or `OnDeath` emitter can't draw models.

Not yet:

- `Collide` can't hit what's off screen or behind something nearer the camera, so a particle there flies on through, as in every engine that collides on the GPU this way.
- A stuck particle stays in the air when what it stuck to moves away.
- A ribbon's colour along a strip is its newer particle's only; size and opacity blend from end to end, colour doesn't.
- Ribbon strips meet at their ends without being joined, so a sharp bend can show a small notch.
- A ribbon doesn't break when its emitter jumps, as after a teleport; spawn a new effect there instead.
- Particles drawn as models show where they were a frame ago, since the copies are drawn from what the last frame's particles wrote.
- Their `Color`, `Fade` and `Glow` don't change the model; shrink them away with `Size` instead.
- They're drawn on Vulkan only; on Direct3D 12, in browsers and headless they draw nothing.
- They share the 256 placed parts a frame with placed models, and parts past those, or with a see-through material, are left out.
- They aren't in reflections, probes or picture cameras, as placed models aren't.
- The first emitter drawn as models makes a 21 MB buffer of placings that stays for the renderer's life.
- `WithCount(from, to)` on a simulated emitter, which throws.
- A sprite's `StretchSeconds` on a simulated emitter follows the flight's speed only, so wobbles and orbits don't stretch it.
- Glass behind a simulated emitter copies the whole screen for its refraction, since where the particles are isn't known on the CPU.

The `Dust` example has a 100,000-drop fountain, which takes about 0.9 ms of GPU time at 1920×1080 on an RTX 4060 Ti.

![A fountain of 100,000 simulated drops in the Dust example](media/simulated-fountain.webp)

The `Forge` example puts them all together in a smithy's yard on a rainy night: a trip hammer's sparks bounce on the floor, flipbook flames throw embers, the chimney smokes, 100,000 raindrops splash where they hit the scene and a sword swings with a ribbon trail.
The rain and its splashes take about 1 ms of GPU time at 1280×720 on an RTX 4060 Ti.

![The Forge example: sparks, flames, smoke, rain and a sword's trail, all simulated particles](media/forge.webp)

### How they look

Particles are lit by the sun, the sky and point and spot lights, shaded by the sun's shadows, sit in the fog and melt softly into anything they touch.
A glowing particle doesn't light what's round it, so put a `PointLight` entity at a fire for that.
Particles are sorted with [glass](rendering.md#glass), so a puff in front of a pane covers it and one behind is seen through it.
`OverGlass` sprites are drawn after all of it.
`Graphics.Surfaces.Particles` turns them off; see [graphics settings](rendering.md#graphics-settings).
The `Dust` example drops trees in a clearing.

- Particles cast no shadow.
- Underwater, they miss the shafts of light.
- A frame holds at most 32,768 particles that aren't simulated; more are dropped.
