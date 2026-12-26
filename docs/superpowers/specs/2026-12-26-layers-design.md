# Layers: a top level that does most of the work, and a public step under every piece

Design for the layers project, drafted on 2026-12-26.
Delete this file once the work has shipped; the lasting description goes in the user guides and `docs/design/`.

## Why

Super should be a stack.
At the bottom is a small set of primitives that don't overlap.
Above them are higher-level pieces made from those primitives.
A game programmer starts at the top, where about 80% of a game should be written, and steps down one level at a time when the top can't do what they want, all the way to the primitives.
The aim is beautiful, ambitious games built quickly and predictably.

The examples are the measure.
They should lean on Super as much as they can and show off every system it has.

An audit of the examples and of each engine area on 2026-12-26 found:

- The top level is good, but the step under it is often `internal`, so stepping down means falling two levels and rewriting what the top was doing.
  `ShapeBuilder`, an entity's world matrix in `Update`, the handle to a playing sound, the camera rigs' maths and interface layout are all private.
- Examples write by hand what Super already has.
  Fox walks a circle without `SplineFollower`, Outpost redoes `SquareGrid` and `GridMap`, and Reef redoes `Heightfield`.
- Small helpers every game needs are missing and get copied.
  Hamlet and Terrain carry the same noise class, and seven examples write their own smoothstep.
- Nothing runs itself.
  Rigs, tweens, followers and characters each need a call from `Update`, so 85 to 100% of `Update` in Cannonball, Rooms and Reef is wiring.
- Scene files reach only part of the engine: no emitters, animation, joints, camera rigs or ambience zones.
- 47 example files import `Rendition`, mostly for settings types: `PostSettings`, `LightMode`, `FogSettings` and `Vertex`.

Four places already do it right, and are the pattern to copy: `Emitter` and `Burst` over `view.Effects.Particles`, `Decal` over `view.Effects.Decal`, `Scenes.Go(name)` over `Scenes.Go(build)`, and `Button` over `Pressable`.
In each, the higher piece calls the public lower one.

## Goals

- Every higher-level piece is built on a public lower one, so a game can step down one level and keep the rest.
- Built-in components advance themselves each tick, in a fixed order the docs state, so `Update` holds game rules and not wiring.
- The small helpers most games need are in the engine once.
- Every scene and every object in it can be written as JSON, so an external editor can change them by writing files.
  Scene files, placed scenes, the schema and following a saved file while the game runs already exist; what's missing is the components and fields a file can't hold.
- Every example uses the highest level that does its job, and steps down only to show stepping down.

## Not in this project

- Gameplay kits: health, waves, inventory, flocking.
  They stay in the examples until two games need the same one.
- Pieces many games need, such as pathfinding.
  They come after this project, as their own designs, built by the same rule.
- The optional editor that is being tried out.
  This project is what makes one possible, though: an editor can only edit what a component and a scene file can hold, so the rule's last point and stage 4 are written with it in mind.
  Code and JSON files stay the source of truth, and a game needs no editor.
- A scheduler for the game's own code.
  It may come later as an optional piece; stage 3 names its phases so one could slot the game's systems into them without changing the order.
- A tree of nested entities.
  That decision stands.
- New rendering features.

## What would make it a failure

- A game that calls everything by hand today behaves differently, or can no longer do so.
- The order things run in can't be read from one page of the docs.
- A piece that runs itself can't be stopped for one entity, or for the whole game, with one line.
- A step made public is a second way to do what a public piece already does, not the thing that piece is built on.
- A seed stops replaying the same.
- An example gets shorter by hiding its interesting code in `examples/Shared`.

## Approaches

Three were considered.

1. **Open the steps.**
   Make the private steps public, add the helpers and rewrite the examples.
   It fixes the cliffs but leaves `Update` as wiring, so the top level still isn't where most of a game is written.
2. **Open the steps, then let built-in components run themselves.** Chosen.
   It does the first, then raises the top level.
   It narrows the "no built-in scheduler" decision without dropping it: the engine orders its own pieces, and the game still orders its own code.
   The engine already does this for bursts, animators and a rig's last write.
3. **The second, plus gameplay kits.**
   Kits are specific to a genre, so they aren't primitives, and each is a guess until a second game needs it.
   Pieces that many games need, such as pathfinding, are welcome later.

## The rule

This goes in `docs/design/engine.md` as a decision, and every later change is held to it.

- A higher-level piece does its work by calling a public lower-level one.
  If it needs something private to work, that thing is the missing step, and it becomes public.
- Stepping down replaces one piece, not the area.
  A game that swaps one component for a hand call keeps every other component working.
- Two public ways to do one thing are layered on each other, or one goes.
- A new high-level piece is a component when it belongs to a thing in the world.
- A component isn't done until a scene file can hold it and the schema describes it.
  A component that holds something only code can make names it instead: a rig by its file, an effect by its name, an entity by its path.

## Stage 1: open the steps

One PR per step, in this order, which is by how many examples it frees.
Each PR moves at least one example onto the opened step.

| Step to open | Today | Frees |
| --- | --- | --- |
| A mesh composer | `ShapeBuilder` is internal; Hamlet, Gallery, Showroom and Reef each wrote one | About 400 lines in four examples |
| An entity's world matrix in `Update` | `WorldFrame.WorldMatrix` is internal, `view.TransformOf` is `Draw` only | IK, spawning from a parented entity, Cannonball's joint position |
| A handle to a playing sound | `Audio.Play` returns nothing; loops go through internal `AudioLoops` | Stopping, moving and fading a sound from code |
| A camera path a game can sample and loop | `Cutscene.CameraAt` is internal, and a `Shot` only runs in `Director` | Hamlet's and Gallery's tours |
| The camera rigs' maths | Rigs are sealed and `CameraTurn` is internal; `Shot` repeats them | A fly camera and custom rigs without rewriting a boom |
| A pose the game supplies on `Animated` | Only an `Animator`, which rebuilds its layers every tick. The animator itself isn't changed | Custom blending without leaving entity drawing |
| A scene file spawned outside a `Scene` | `SceneBuild` needs a `Scene` | A party member from a file that outlives its scene |
| `Jumper`'s state | Private, so a double jump means rewriting coyote time and buffering | Stepping from `Walk` to `Move` |
| Cloth's drawn mesh | `ClothLook` or raw points, nothing between | A custom cloth look |
| Custom interface layout | `PrimitiveView.Measure` and `Place` are internal | A container Super doesn't have |

## Stage 2: the small helpers

These go in `Super`, in one PR each or grouped where they're tiny.

- Seeded noise at run time: value noise with octaves, and a tiling kind for textures.
- `Smoothstep` and move-towards for floats and vectors.
- A timer value for cooldowns, delays and time in a state.
- Filling a `GeneratedTexture` from a function, and a normal map from heights.
- A fly camera rig.
- A `Flicker` component, replacing `examples/Shared/Flicker.cs`.
- A panel of key toggles for demos, replacing `examples/Shared/LightingSwitch.cs` and four hand-written ones.
- The renderer's settings types a game sets (`PostSettings`, `LightMode`, `FogSettings` and the like) reachable with `using Super;`.

Each is admitted only if at least two examples use it when it lands.

## Stage 3: components that run themselves

The tick gets one stated order.
The engine's own pieces run in it; the game's code stays in `Update`, in the order its author wrote.

1. Input is rolled, and transitions, cutscenes and the physics step take their turn, as today.
   The physics step stays before `Update`, so `Update` still sees where things are drawn, and no physics game changes.
2. `Update`.
3. Movers: tweens on components and spline followers.
4. Characters walk, when `Super.Physics` is there.
   A walk is a sweep, not a step, so it needs nothing from the step that ran before `Update`.
5. Rigs placed with `OnRig` step, after what they follow has moved, so a camera never trails its target by a tick.
6. Animators, bursts, state and scene changes, and a rig's last write, as today.

What it needs:

- An after-`Update` hook, public, which `Super.Physics` and games can register.
  Physics is optional, so the core can't call it by name.
- Components for what is a hand call today: a tween that writes a `Transform`, a `SplineFollower` on an entity, a rig that steps itself, and a character that walks.
- The walking character is today's top level run for you: a `Character` with a `Jumper`, fed a ground velocity and a jump flag the game sets in `Update`.
  It calls the public `Characters.Walk`, and leaves the result on the entity for the next `Update` to read.
  A bare `Character` stays a hand call to `Move`, and gravity stays the game's, as `docs/design/physics.md` decided.
- `BoomCamera` gets its wall distance from physics through the same hook when physics is there.
- Everything that runs itself moves by `DeltaSeconds`, so `Scale = 0` is the one line that freezes all of it.
  A rig can be told to keep real tick time, for a camera that still turns behind a pause menu, as Skylark's does.
- One marker component stops the stage 3 pieces for one entity.
  It doesn't cover what already runs itself (animators, bursts, bodies); those keep their own ways.
- A game that steps a piece by hand keeps working: the hand call wins, and the piece doesn't step twice in a tick.
- A game that uses none of the new components runs tick for tick as it did, so recorded seeds still replay.

`Systems` stays as it is, called by the game.
It is the game's own code, and the audit found it costs one line.
The phases above are given public names, so a later scheduler can let a game's system ask to run in one, and a game that never asks keeps today's `Update`.

## Stage 4: scenes and objects as JSON

This is what an external editor stands on, so it doesn't wait for stage 3.
It can run beside stage 1, one PR per gap, and stage 3's new components bring their file form with them, by the rule.

The gaps today, from the "Not yet" list in `docs/ecs.md`:

- `Emitter`, `Burst` and `Decal`, which need a file format for particle effects so a file can name one.
- `Animated`, naming a rig and a starting state.
- `OnRig` and `DrawsTo`.
- Joints, ragdolls, cloth, and colliders from a model or a height field.
- `AmbienceZone`, `Ghost` and `ScopedTo`.
- Fields of type `Quaternion`, `Vector4`, `Matrix4x4` and `Surface` in a game's own components.
- The few fields left out: a parent's bone, a model's `MeshMask`, a light's cookie, and a sky's or a finish's pictures.
- Taking a component or an entity out of a placed scene.
- An entity that is renamed or moved under another parent starts anew when the file is saved, because entities are matched by path.
  An editor renames and reparents all the time, so a file may give an entity an id that survives both.
- Spawning a scene file outside a `Scene`, which is also a step in stage 1.

An object is a scene file placed in another, as today; there is no second format for it.

Not part of this stage: writing a running world back to a file, and the editor itself.
The editor owns the files and the game follows them.

## The examples

Each stage moves examples onto what it opened, in the same PR.
Examples whose level is a layout, such as Crypt, Rooms and Showroom, build it in scene files and not in `Load`, so an editor has something to open.
After stage 3, one pass moves the rest onto what already existed: `SplineFollower`, `OrbitCamera`, `SquareGrid`, `GridMap`, `Heightfield`, `TitleCard`, `content.Palette`, `Scenes.Rebuild`, `Burst` and material graphs.
`docs/guides/tower-defense.md` changes with Outpost.

Three numbers are tracked before and after, and reported in each PR:

- Lines of C# in `examples/`, 23,805 today.
- Files importing `Rendition`, 47 today.
- Examples whose `Update` is mostly wiring.
- Components a scene file can't hold, from the "Not yet" list.

An example whose picture changes needs before and after shots, as `CLAUDE.md` asks.

## Left to the builder

- The public names and shapes of each opened step.
- Whether the settings types move namespace, are forwarded, or come in through a global using from `Super.targets`.
- Whether the mesh composer is `ShapeBuilder` made public or a new type over it.
- How the hand call and the self-running step are kept from both running.
- The file format for particle effects.
- How an entity's lasting id is written in a file, and whether it's needed before the editor exists.
- The order within stage 1 when one step turns out to block another.
