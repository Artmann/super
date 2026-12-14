# Cloth: flags, curtains, capes and skirts

Design for cloth simulation, agreed on 2026-12-14.
Delete this file once the work has shipped; the lasting description goes in `docs/physics.md`, `docs/content.md` and `docs/design/physics.md`.

## Why

Super has rigid bodies, joints and ragdolls, but nothing bends like fabric.
A game can't hang a flag that moves in the wind, a curtain a player walks through, or a cape that follows a running character, without faking it with bones and clips.

## How other engines do it

Each engine's setup has the same steps; they differ in how much of it is by hand.

1. Import a skinned mesh, or pick the part of it that is cloth.
2. Make a cloth asset or component from that part.
   Unreal makes a clothing data asset from a mesh section, or a Chaos Cloth Asset built in a Dataflow graph.
   Unity adds a `Cloth` component beside a `SkinnedMeshRenderer`.
3. Paint, per vertex, how far it may leave its animated place.
   Unreal calls this Max Distance, and adds a Backstop (a distance and a sphere radius) so cloth can't swing into the body.
   Unity has Max Distance and Surface Penetration, set by selecting or painting particles in the inspector.
   A value of 0 means the vertex sticks to the skin.
4. Set the material: stretch and bend stiffness, damping, mass, gravity, friction.
   Unreal adds long-range attachment (tethers), animation drive, drag and lift for wind, and substeps and iterations.
5. Say what it collides with.
   Unity takes hand-made lists of spheres, capsules and "conic capsules" from sphere pairs, and cloth doesn't push back on the world.
   Unreal uses the character's physics asset, its ragdoll shapes.
6. Tune: self-collision, levels of detail, and a lower-detail simulation mesh that drives the drawn one.

NVIDIA's libraries are the engine room under much of this.
NvCloth drove Unity's and Unreal 4's cloth, and gave the industry tether constraints, which pull each particle back toward its nearest pinned one so long cloth doesn't stretch like rubber.
PhysX 5 moved cloth to position-based particles on the GPU, and Unreal's Chaos and Jolt are both position-based solvers (XPBD) on the CPU.

The parts that cost people time are the painting (it needs an editor), the collider lists (they go stale when the character changes), and the many knobs whose numbers mean nothing until you try them.

## What Super already has

Jolt, which Super uses for physics, has soft bodies built for this.
They have pinned vertices (inverse mass 0), edge, shear and dihedral bend constraints with compliance, long-range attachments, and skinned constraints with max distance and backstop, which is Unreal's model.
They collide with ordinary Jolt bodies by layer, and are multi-threaded and deterministic.

The native library Super ships, joltc from `JoltPhysics.Native` 1.3.0, exports all of it, including `AddSkinnedConstraint`, `AddLRAConstraint`, `AddInvBind`, `SkinVertices`, `SetVertexInvMass` and `GetSoftBodyVertexPositions`.
The C# binding, JoltPhysicsSharp 2.26.0, wraps only part: vertices, faces, `CreateConstraints(compliance, bendType)`, `CreateSoftBody`, and a public `JoltApi` with the vertex readback.
Super already declares joltc functions itself where the binding falls short (`ShapeOverlaps`), so the rest can be declared the same way, with plain pointers so the browser's interpreter can call them.

On the drawing side, `DynamicMesh` takes new triangles each frame without allocating once warm, and draws through `Model` like any other model.
A `Wind` entity already sets a breeze for grass and leaves, `RagdollFitting` already fits capsules and boxes to a skeleton, and a model's sidecar already takes per-model settings.

## Goals

- A flag, banner, curtain or sail is one component on an entity, with no asset to make.
- A cape, skirt, coat tail or hair strip on a rigged model is a few lines in the model's sidecar, set up in Blender, not in an editor Super doesn't have.
- You say where cloth is attached; how far each other vertex may roam, and the tethers that stop stretching, are worked out from that.
- The material is a named fabric, such as silk, cotton, canvas or leather, and every Jolt soft body setting can be set too.
- Cloth collides with the world's colliders on its layers, and a character's cloth with that character's body, with no collider lists.
- Cloth sways in the same `Wind` the grass does.
- It looks smooth at any frame rate, like other physics, and a seed replays the same.

## Not in this project

- An in-engine paint tool.
  Paint goes in Blender as vertex colours.
- Self-collision, cloth hitting cloth, and tearing.
- A separate low-detail simulation mesh that drives the drawn one (Unreal's proxy deformer).
  Super simulates the drawn mesh, welded at its UV seams, as Unity does.
- Cloth on the GPU.
- Soft bodies that aren't cloth, such as jelly or balloons, though Jolt's pressure makes them easy later.
- Hair strands as rods.

## What would make it a failure

- Setting up a cape takes more than marking where it's sewn on and naming a fabric.
- Cloth on a running character pokes through the body in normal play.
- Long cloth stretches like rubber, or jitters while it hangs still.
- A scene with a few flags allocates every frame, or a cape costs more than about 0.3 ms of CPU a tick.
- It works on Vulkan but not in the browser.

## Constraints

- It lives in `Super.Physics`, beside ragdolls, and needs `AddSuperPhysics`.
- Works on Vulkan and WebGPU.
  The browser's joltc build must have soft bodies; step 1 checks.
- Cloth gets an on/off switch in the graphics settings, as every effect does.
  Off, the cloth is drawn in its skinned or rest pose.
- No new dead code or health findings from Roe.
  `Physics` is a thin list of calls, so cloth gets its own public part, `PhysicsCloth`, and its own set, `ClothSet`.
- Work happens in the main checkout, one stage at a time, as stacked pull requests, with docs in the same pull request as the code.

## Approaches

### A. Jolt soft bodies (recommended)

Build cloth on the soft bodies Jolt already has, declaring the joltc functions the binding lacks.
It collides with Super's bodies for free, uses Jolt's job system and determinism, and has skinned constraints with backstops, which is the hard part for characters.
The cost is a few dozen native declarations to keep in step with joltc's headers, and being tied to what Jolt's solver can do.

### B. Super's own position-based solver

Write a small XPBD cloth solver in C#, with SIMD, and collide it against Super's colliders by hand.
It gives full control and nothing native, but repeats work Jolt has done well, needs its own collision against every shape and height fields, and its own threading.

### C. Verlet springs for flags only

A cheap mass-spring sheet with no collision, for flags and banners.
It's quick to build, but it can't do characters, and it would be thrown away when capes come.

A is the plan; B stays the fallback if step 1 finds the browser's joltc lacks soft bodies.

## Design

### 1. Sheets: flags, banners, curtains

A `Cloth` component on an entity with a `Transform` makes a rectangle of cloth in the entity's space, hanging down from its top edge by default:

```csharp
world.Spawn(
    Transform.At(pole),
    Cloth.Sheet(width: 2f, height: 1.2f, Fabric.Canvas, pinned: ClothEdge.Left),
    new ClothLook(flagSurface));
```

`ClothEdge` is a flags enum (`Top`, `Bottom`, `Left`, `Right`, and `TopCorners` from step 2), and `Cloth.Sheet` takes an optional cells-per-metre detail, about 12 by default.
Pinned vertices follow the entity's `Transform` every tick, as kinematic vertices, so a curtain rail can slide, a flag can be carried and a banner on a moving ship drags behind it.
The free vertices keep their world place and are pulled along by the pinned ones.
For a shape that isn't a rectangle, `Cloth.FromMesh(GeneratedMesh, pinned: Func<Vector3, bool>)` takes any mesh and a test of which rest-pose points are sewn on.

`ClothLook` names the `Surface` it's drawn with.
Cloth builds a `DynamicMesh` behind the scenes and draws it, so the game never sees vertices.

### 2. Cloth on rigged models

In the model's sidecar, a `cloth` list names the meshes that are cloth and their fabric:

```json
{
  "cloth": [
    { "mesh": "Cape", "fabric": "wool" },
    { "mesh": "Skirt", "fabric": "silk", "stiffness": 0.8 }
  ]
}
```

The cooker keeps each named mesh's simulation data in the cooked model: positions welded across UV seams, triangles, each welded vertex's skin influences, its freedom, and a map back to the drawn vertices.
The game turns it on with a component beside the model:

```csharp
world.Spawn(Transform.At(spot), new Model(knight), animator, new ClothWorn());
```

`ClothWorn` simulates every cloth mesh in the model, or the ones it names.
The animated skin moves each vertex's anchor every tick through Jolt's skinned constraints, and the drawn mesh is the simulated one.

### 3. Where cloth is attached, and how far it roams

This replaces painting Max Distance.
Each vertex has a freedom from 0 (stuck to the skin) to 1 (free).
The sidecar's `pin` says where it comes from, and every way is supported, so an artist picks whichever suits the model:

| `pin` | Freedom | Suits |
| --- | --- | --- |
| `"top"` (the default) | 0 along the mesh's highest edge in the rest pose, 1 elsewhere | Capes, skirts and curtains, with no work in Blender |
| `{ "joints": ["Spine2", "Neck"] }` | 0 for vertices weighted mostly to those joints, 1 elsewhere | Cloth whose skinning already says where it's sewn on |
| `{ "color": "red" }` | The vertex colour's channel (`red`, `green`, `blue` or `alpha`): black stuck, white free, grey in between | Hand-painted cloth, with the other channels left for materials |
| `{ "attribute": "cloth" }` | A float attribute of that name, as glTF exports it (`_CLOTH`) | A Blender vertex group, copied to an attribute |

Blender's vertex groups don't survive glTF or FBX export unless they move a bone, so a group has to be turned into an attribute or a colour before export; `docs/content.md` shows how in a few clicks.
Step 4 checks that Assimp reads glTF's custom attributes; if it doesn't, `attribute` is left out and the docs say to paint a colour.
Sheets made in code take the same choices as `ClothEdge` or a `Func<Vector3, float>` freedom.

From the stuck vertices Super works out the rest:

- Each vertex's max distance from its skinned place is its freedom times its distance, across the mesh, from the nearest stuck vertex.
  A vertex 40 cm down a cape may swing 40 cm, so you get Unreal's hand-painted gradient for nothing.
- A long-range attachment from each free vertex to its nearest stuck one, at that distance across the mesh, so long cloth can't stretch.
- A backstop from each vertex's skinned normal, a few centimetres behind the skin, so cloth can't swing into the body even where no collider is.

A sidecar can scale the roam (`"roam": 0.5`) or the backstop (`"backstop": 0.02`) per mesh, for the rare cloth that needs it.

### 4. Fabrics

`Fabric` is a record with every setting Jolt's soft bodies have, plus Super's own for wind:

- From the vertex attributes: edge, shear and bend compliance, the bend type (none, distance or dihedral), and the long-range attachment type and max distance multiplier.
- From the creation settings: iterations, linear damping, max linear speed, restitution, friction, gravity factor, pressure, vertex radius, whether it may sleep, and whether faces are double-sided.
- From skinned constraints: the max distance multiplier, backstop distance and backstop radius.
- Super's own: mass per square metre (turned into each vertex's inverse mass by its share of the area), drag and lift.

Named presets cover most needs: `Silk`, `Cotton`, `Wool`, `Canvas`, `Denim`, `Leather` and `Rubber`, worked out by hand against reference footage.
A preset is a starting point: `Fabric.Canvas with { Iterations = 8 }` in code, or `"fabric": "canvas", "iterations": 8` in a sidecar, where every setting has the same name.
`Stiffness` is one 0 to 1 dial that scales the compliances together, for quick tuning, and the exact compliances stay settable beside it.
A setting Jolt can change on a live body (iterations, pressure, vertex radius, the skinned multiplier) changes at the next step; the rest remake the cloth, keeping its shape and speed.

### 5. Collision

Cloth is a soft body on the colliders' layers, so it hits every static, kinematic and dynamic body there, including height fields, and pushes light dynamic bodies.
A cloth's `CollidesWith` layers default to everything but triggers.

A character's cloth hits that character's body without a collider list.
While a model wears cloth, physics keeps kinematic bodies for its parts, fitted to the skeleton by `RagdollFitting`, the same shapes its ragdoll would use, moved to the animation each tick.
When the ragdoll is on, its simulated parts take over, so cloth falls with the body.
The parts collide with the cloth only, through their own layer bit and a collision group, so they don't change how the character walks.

### 6. Wind

Cloth reads the newest `Wind` entity, as grass does, with the same gusts, worked out on the CPU from the same function as the shader.
Wind pushes each triangle by its drag and lift against the air's speed, as Unreal does, so a flag edge-on to the wind barely moves and one face-on fills.

### 7. Stepping and drawing

Jolt steps cloth with everything else, before Update.
After the step, `ClothSet` reads each cloth's vertex positions with one `GetSoftBodyVertexPositions` call into an array it keeps, and the last two ticks' positions are kept.
At draw time the positions are blended by the view's blend, normals and tangents are worked out again, the welded vertices are spread back to the drawn ones, and the result is written to the `DynamicMesh`.
Nothing allocates once warm, which a test checks.

A cloth whose entity isn't drawn by any camera keeps simulating, so it doesn't jump when seen again, but skips the mesh write.
Jolt puts settled cloth to sleep, so a flag in still air costs nothing.

### 8. The switch, limits and checks

`GraphicsSurfaces.Cloth` (on by default) turns simulation off; cloth is then drawn skinned, or at rest for sheets.
A cloth mesh over 4,000 welded vertices fails to cook, naming the mesh, since it would be too slow.
Cloth on a model with no skeleton, or a mesh the sidecar names that isn't in the file, fails to cook too.

### 9. Example and docs

A new example, `examples/Banners`, shows banners and flags on poles and walls blowing in a gusty `Wind`, one of each preset fabric side by side, a flag carried round on a moving pole to show pinned edges following their entity, and a curtain a ball rolls through.
It comes with steps 2 and 3, and grows a caped character in step 7.
The cape model is CC0 or made in Blender for the purpose, since Mixamo characters are being replaced.
`docs/physics.md` gets a Cloth section, `docs/content.md` the sidecar settings and the Blender painting, and `docs/design/physics.md` the decisions.

## Order of work

1. Declare the joltc soft body functions Super needs, and prove one pinned sheet falls and hangs in a test, on Vulkan and in the browser.
   Done: `Cloth.Sheet`, `ClothEdge` and pinned edges following the entity came forward into this step, and the browser's `joltc.a` has every soft body symbol used; running it in a page waits for the `Banners` scene in step 2.
   Step 1 found that a sheet that doesn't stretch can't sag between two pinned corners, so `TopCorners` comes with `Fabric` in step 2.
   Check how joltc 1.3.0 lays out vertex attributes and skinned constraints against its header.
2. Sheets: `TopCorners`, `Fabric` with every setting and the presets, drawing through `DynamicMesh` with blending, the switch, and the first `Banners` scene.
   Done, with wind and air drag brought forward from step 3, so `Banners` already blows, along with its README and tests.
   Dihedral bending shook a large flat sheet apart within seconds, even in still air, so fabrics bend by distance by default and `ClothBend.Angle` carries a warning.
3. Collision with world colliders, and wind, with the `Banners` example finished.
   Done: `Cloth.CollidingWith` layers, `Fabric.Lift`, and tests for bodies, triggers, layers, height fields and a thrown ball; `Banners` gained a first-person player who throws tennis balls.
   Only points collide, so a small ball faster than about 10 m/s can push through a sheet sewn on all round; substeps made it worse, so it stays a documented gap.
   `Banners` plays in Chrome: about 38 frames a second with `--aot`, 5 without. Characters needed two fixes to the browser's P/Invoke table, as no web example had one before.
4. Cooking cloth meshes from the sidecar: welding, skin influences, every `pin` choice, and the cook checks.
5. Worn cloth: skinned constraints, worked-out roam, tethers and backstops.
6. Body parts for collision, and the hand-over to the ragdoll.
7. A caped character in `Banners`, shots and docs.

Steps 2 and 3 are useful on their own: flags and curtains ship before capes.

## Testing

- A pinned sheet hangs within a hand-worked distance of its rest length after a few seconds, and doesn't stretch by more than a few percent.
- A tethered strip under gravity stays within its length plus the tolerance, and without tethers it doesn't, to prove the tether test can fail.
- A sheet dropped on a box drapes over it and no vertex ends up inside it.
- A seeded run gives the same vertex positions twice.
- Stepping and drawing a settled sheet allocates nothing.
- The cooker welds a mesh with UV seams to the right count, and reads freedom from vertex colours and from groups.
- Worn cloth on a moving skeleton keeps every vertex within its max distance and outside its backstop.
- GPU tests take shots of a flag and a cape, with `--validate`, and compare them.

## Calls made by the user

- Presets, and every Jolt soft body setting exposed too.
- A sheet's pinned vertices follow its `Transform`.
- A new example with banners blowing in the wind.
- Every way of marking where cloth is attached is supported, not one fixed way.
