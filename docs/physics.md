# Physics

`Super.Physics` gives entities solid shapes.
Things fall, stack, bounce and get pushed.
Characters walk into walls and up stairs, joints hold bodies together, and animated characters turn into ragdolls and back.
Trigger areas notice who comes and goes, contacts say what hit what and how hard, and rays and shape casts find what's in the way.
It's built on [Jolt Physics](https://github.com/jrouwe/JoltPhysics).

It comes with the Super package, and the build copies its native library (`joltc.dll`) beside your game.
Turn it on where you register your game's services:

```csharp
using Super.Physics;

services.AddSuperPhysics();
```

From then on the physics world is stepped before each `Update`, and you can ask for `Physics` in a constructor like any other service.

## Colliders

A `Collider` is a component that gives an entity a solid shape.
It needs a `Transform`, and it moves, turns and scales with it, following `Parent` too:

```csharp
var knight = world.Spawn(
    Transform.At(position),
    Collider.Capsule(height: 1.8f, radius: 0.4f, layers: Enemies));
```

| Shape | Made with | Where it sits |
| --- | --- | --- |
| Ball | `Collider.Ball(radius, offset)` | Centred on the offset |
| Box | `Collider.Box(size, offset)` | Its full size, centred on the offset, turned with the entity |
| Capsule | `Collider.Capsule(height, radius, offset)` | Upright, standing on the offset and reaching `height` up. It suits a character whose origin is at their feet |
| Model | `Collider.Model(content.Models.Collision("props/stairs.glb"))` | Where the model is drawn. Its own triangles are static only, and the convex hull round them is for any body; see [Model shapes](#model-shapes) |
| Height field | `Collider.Heightfield(field, chunkX, chunkZ, quads)` | A terrain chunk's ground. Static only; see [Height fields](#height-fields) |

The offset is in the entity's own space.
A capsule's height must be at least twice its radius.
A collider that can't be built throws on the next step, naming its entity.

### Layers

Each collider is on one or more of 16 layers, given as bits.
It's on `Collider.DefaultLayer` (bit 0) unless you say otherwise.
Queries name the layers they look at, so a click can look at enemies only, or skip the walls, and bodies name the layers they bump into.
`collider.OnLayers(bits)` gives the same shape on other layers.

## Model shapes

A model can be solid in its own shape, cooked beside it when its [sidecar](rendering.md#models) asks:

```json
// props/stairs.glb.cook.json
{ "collision": { "shape": "mesh" } }
```

`content.Models.Collision` gives it by the model's name, and `Collider.Model` makes a collider that sits where the model is drawn:

```csharp
world.Spawn(
    Transform.At(foot),
    new Model(content.Model("props/stairs.glb")),
    Collider.Model(content.Models.Collision("props/stairs.glb")),
    Body.Static);
```

| `shape` | What it is | Use it for |
| --- | --- | --- |
| `mesh` (the default) | The model's own triangles, holes and all. The entity needs `Body.Static`, and any other body throws on the next step | Buildings, stairs, fences, rocks: what characters walk on, balls bounce off and clicks land on |
| `hull` | The convex hull round the model, as if a sheet were pulled tight round it, so hollows are filled in. Works with any body, as a trigger, as a character's shape and in shape casts and overlaps | Crates, barrels, bottles, loose rocks |

A detailed mesh can be made lighter with `"simplify": 0.05`, which merges the corners within each 5 cm cell.
The surface can move by up to a cell, so keep it well under the size of the steps and gaps that matter.
A hull keeps at most 218 points, so a round one is a percent or two smaller than its model.
A model's `parts` each take their own, named like the part: `content.Models.Collision("props/set.glb#stool")`.

Both sides of a mesh are solid to rays and shape casts, but it has no inside: a ball that starts within a closed mesh isn't pushed out.
Colliders of the same model share one shape, so a hundred of the same fence cost the memory of one.
Code can make a shape too, with `ModelCollision.Mesh(points, indices)` or `ModelCollision.Hull(points)`.

[Banners](../examples/Banners) uses one for each of its models: you walk up its stairs, slide along its walls, and look between the posts of its rail.

![The wooden stairs in Banners seen from their foot, with a label saying Stairs, 3.4 m for where the look lands](media/model-collision.webp)

## Height fields

`Collider.Heightfield` turns a [terrain](rendering.md#terrain) chunk into ground that rays hit and characters walk on.
It takes the same field and chunk as `field.Chunk`, and sits at `Transform.Identity`, where the chunk's mesh is drawn:

```csharp
var field = new Heightfield((x, z) => MathF.Sin(x * 0.05f) * MathF.Cos(z * 0.05f) * 30f, spacing: 1f);

var mesh = content.Mesh(field.Chunk(chunkX, chunkZ, quads: 64, grass, uvPerMetre: 0.125f));
var ground = world.Spawn(
    Transform.Identity,
    Collider.Heightfield(field, chunkX, chunkZ, quads: 64),
    Body.Static);

// In Draw, the mesh goes where the collider is.
view.Model(ground.Id, mesh, Matrix4x4.Identity);
```

It reads the field's heights once, when you call it, so a field whose function changes later needs a new collider.
Its triangles match the mesh's, so a character stands on the ground that's drawn, to within a few millimetres, and neighbouring chunks leave no gap.

A height field must have `Body.Static`, or it throws on the next step.
It can't be a character's shape, a shape cast, an overlap or a trigger.

## Bodies

A collider on its own is kinematic: it goes where its `Transform` says, and pushes anything dynamic out of the way, like a door or a moving platform.
Add a `Body` to say otherwise:

```csharp
world.Add(floor, Collider.Box(new Vector3(40f, 1f, 40f)));
world.Add(floor, Body.Static);

world.Add(crate, Collider.Box(Vector3.One));
world.Add(crate, Body.Dynamic(mass: 20f, friction: 0.6f));
```

| Body | What moves it | Use it for |
| --- | --- | --- |
| No `Body`, or `Body.Kinematic` | Your code, through its `Transform`. It sweeps to the new place, pushing dynamic bodies | Doors, lifts, platforms |
| `Body.Static` | Nothing. Moving it teleports it | Floors, walls and scenery; the cheapest kind |
| `Body.Dynamic(...)` | The simulation: gravity, collisions and your pushes. Physics writes its `Transform` | Crates, balls, rubble, things that are thrown |

`Body.Dynamic` takes:

| Setting | Default | What it does |
| --- | --- | --- |
| `mass` | 1 | Kilograms |
| `friction` | 0.5 | How rough it is, from 0 (ice) up |
| `bounciness` | 0 | How much speed a bounce keeps, from 0 to 1 |
| `drag`, `angularDrag` | 0.05 | How much moving and turning slow down each second |
| `gravityScale` | 1 | 0 floats, 2 falls twice as hard |
| `lockRotation` | false | Never turns, such as a box-shaped player that must stay upright |
| `continuous` | false | Checks along its whole path so a small, fast body can't pass through a thin wall. Costs more |
| `collidesWith` | every layer | The layers it bumps into. Both bodies must say yes to collide |

`body.CollidingWith(bits)` and `body.WithSurface(friction, bounciness)` change one part of any body, static and kinematic ones too.

In a [scene file](ecs.md#scenes-in-files), a collider says its shape, `box`, `ball` or `capsule`, and a body its kind, `static`, `kinematic` or `dynamic`, each with the settings above:

```json
"crate": {
  "transform": { "position": [0, 2, 0] },
  "model": "models/crate.glb",
  "collider": { "shape": "box", "size": [1, 1, 1] },
  "body": { "kind": "dynamic", "mass": 20, "friction": 0.6 }
}
```

`Character`, `Jumper` and `Trigger` can be in one too.
A collider can also be the [shape cooked beside a model](#model-shapes): `"collider": { "shape": "model", "model": "props/stairs.glb" }`.

`physics.Gravity` pulls every dynamic body, and starts at `Physics.EarthGravity` (9.81 m/s² down).

### Moving dynamic bodies

Physics owns a dynamic body's `Transform`, so it can't have a `Parent`.
Setting its `Transform` yourself teleports it, keeping its speed.
Otherwise, push it through `physics.Bodies`:

| Call | What it does |
| --- | --- |
| `physics.Bodies.Push(entity, impulse)` | A sudden push, such as a kick, hit or explosion. The velocity changes by impulse over mass |
| `physics.Bodies.Push(entity, impulse, point)` | The same, at a point in the world, so it spins when the point is off centre |
| `physics.Bodies.AddForce(entity, force)` | A steady push, in newtons, through the next step. Call it every tick for thrusters or wind |
| `physics.Bodies.AddTorque(entity, torque)` | A twist through the next step |
| `physics.Bodies.SetVelocity(entity, velocity)` | Sets its velocity outright, in metres per second |
| `physics.Bodies.SetAngularVelocity(entity, spin)` | Sets the spin, as an axis whose length is radians per second |
| `physics.Bodies.Velocity(entity)`, `physics.Bodies.AngularVelocity(entity)` | How fast any body moves and turns |

Only dynamic bodies can be pushed; pushing anything else throws.

## Characters

A `Character` is something that walks, such as the player.
Move it with `physics.Characters.Move`.
It slides along walls, climbs steps, keeps to the ground going down slopes and stairs, can't walk up slopes that are too steep, and pushes crates.
Its shape is its collider, usually a capsule standing on its feet:

```csharp
world.Add(player, Transform.At(start));
world.Add(player, Collider.Capsule(height: 1.8f, radius: 0.4f));
world.Add(player, new Character(MaxSlope: 45f, StepHeight: 0.35f));
```

`Move` walks it at once, writes where it ends up to its `Transform`, and says how it went.
Gravity and jumping are yours, so they feel the way your game wants.
Keep the vertical speed from one tick to the next:

```csharp
Vector3 velocity;
bool grounded;

public void Update(GameTime time)
{
    var walk = actions.Vector(Control.Move) * 5f;
    velocity.Y = grounded ? 0f : velocity.Y - (20f * time.DeltaSeconds);
    if (grounded && actions.Pressed(Control.Jump))
    {
        velocity.Y = 6f;
    }

    var move = physics.Characters.Move(player, new Vector3(walk.X, velocity.Y, walk.Y), time.DeltaSeconds);
    velocity = move.Velocity;
    grounded = move.Grounded;
}
```

If you only want a plain fall and a good jump, [Jumping](#jumping) does all this for you.

| `Character` setting | Default | What it does |
| --- | --- | --- |
| `MaxSlope` | 50 | The steepest ground it stands on and walks up, in degrees |
| `StepHeight` | 0.3 | The highest step it climbs, and how far down it stays on the ground, in metres |
| `CollidesWith` | every layer | The layers that block it |
| `Mass` | 70 | How hard it pushes dynamic bodies, in kilograms |

| `CharacterMove` | What it says |
| --- | --- |
| `Position` | Where it ended up, as written to its `Transform` |
| `Velocity` | How fast it really moved, after walls and slopes |
| `Footing` | `Ground`, `SteepGround` (it slides), `Unsupported` (on an edge) or `InAir` |
| `Grounded` | Whether `Footing` is `Ground` |
| `GroundNormal`, `Ground` | Which way the ground faces, and its entity |
| `GroundVelocity` | How fast the ground under it is moving, such as a lift. Zero in the air and on still ground |

A character isn't carried by what it stands on.
To ride a lift or a moving platform, add the ground's velocity to the next move:

```csharp
var move = physics.Characters.Move(player, walk + carried, time.DeltaSeconds);
carried = move.GroundVelocity;
```

`GroundVelocity` is zero from the tick the character leaves the ground, so keep the last one yourself if a jump off a moving platform should keep its speed.

A character can't have a `Parent` or a dynamic `Body`.
Setting its `Transform` teleports it.
Its collider also acts as a kinematic body, so rays and triggers find it and falling crates land on it.

### Jumping

When a plain fall and a good jump are all you want, give the character a `Jumper` and call `Walk` in place of `Move`.
It does the falling, the jumping and riding moving platforms for you:

```csharp
world.Add(player, new Jumper(JumpSpeed: 9.5f, Gravity: 24f));

public void Update(GameTime time)
{
    var stick = actions.Vector(Control.Move) * 6f;
    var walk = new Vector3(stick.X, 0f, -stick.Y);
    var move = physics.Characters.Walk(player, walk, actions.Down(Control.Jump), time.DeltaSeconds);
}
```

Pass whether the jump button is down, not whether it was just pressed.
`Walk` tells a press from a hold itself, so holding the button doesn't jump again on landing.
It also does the small things players expect without knowing it:

- Letting go on the way up makes a lower hop.
- A jump still works a moment after walking off an edge.
- A press just before landing jumps as soon as the feet touch down.
- A button already down when the jumper first walks doesn't count, so the press that started the game isn't also a jump.

The walking speed's Y is ignored.

| `Jumper` setting | Default | What it does |
| --- | --- | --- |
| `JumpSpeed` | 9.5 | How fast a jump leaves the ground, in metres per second |
| `Gravity` | 24 | How fast it speeds up falling, in metres per second each second |
| `Forgiveness` | 0.12 | A jump still works this many seconds after walking off an edge |
| `ShortHop` | 0.5 | How much of its rise is kept when the button is let go on the way up. 1 turns the short hop off |
| `Buffer` | 0.1 | A press this many seconds before landing still jumps. 0 turns it off |
| `FallScale` | 1 | Gravity is this many times stronger on the way down. Above 1 makes a snappier jump |

A jump rises its speed squared over twice the gravity, about 1.9 metres with the defaults.
`FallScale` doesn't change the height, only how fast it comes back down.

The jumper's `Rise` is how fast it's going up, and `AirTime` is the seconds since it stood on something.
Set `Rise` for a bounce pad, and set it to 0 after a teleport, or it keeps falling at the speed it had.
`Jumped` says whether it left the ground by jumping, `CanJump` whether a press would jump now, and `PressedAgo` how long a press has been waiting.

`Rearm` lets the next press jump again in the air, until it lands.
Call it once for a double jump, or when the character touches a wall for a wall jump:

```csharp
ref var jumper = ref world.Get<Jumper>(player);
if (jumper.AirTime == 0f)
{
    doubled = false;
}
else if (jumper.Jumped && !doubled && actions.Pressed(Control.Jump))
{
    jumper.Rearm();
    doubled = true;
}
```

Do that before the walk, and the press that re-armed it is the one that jumps.
`Move` is still there underneath for anything else, such as a glide.

### Walking by itself

Give the character a `Walking` as well and you don't call `Walk` at all.
Say what it means to do in `Update`, and physics walks it straight after, in the `Characters` phase, before any camera rig follows it:

```csharp
world.Spawn(Transform.At(start), Collider.Capsule(1.8f, 0.4f), new Character(), new Jumper(), new Walking());

public void Update(GameTime time)
{
    ref var walking = ref world.Get<Walking>(player);
    var stick = actions.Vector(Control.Move) * 6f;
    walking.Velocity = new Vector3(stick.X, 0f, -stick.Y);
    walking.Jump = actions.Down(Control.Jump);
}
```

| `Walking` field | What it is |
| --- | --- |
| `Velocity` | The speed to walk at over the ground. Its Y is ignored |
| `Jump` | Whether the jump button is down |
| `Last` | The `CharacterMove` the last walk gave, to read the next `Update`: `Last.Grounded`, `Last.Ground`, `Last.Velocity` |

It keeps what it was last told, so set `Velocity` to zero when nobody is steering, such as on a title screen.
It walks by the game's time, so it holds still while `time.Scale` is 0.
A character you walked with `Characters.Walk` in a tick isn't walked again that tick, and one with `ByHand` is never walked for you.
A `Walking` needs a `Character` and a `Jumper` beside it, and says so if the jumper is missing.
A [scene file](ecs.md) can hold one: `"walking": {}`, or with a `velocity` for something that marches by itself.

## Triggers

Add a `Trigger` to a collider to make it an area that notices what comes in and goes out, rather than a solid shape.
Nothing bumps into it, and queries pass through it:

```csharp
world.Add(goal, Collider.Box(new Vector3(4f, 3f, 4f)));
world.Add(goal, new Trigger(Detects: Players));

public void Update(GameTime time)
{
    foreach (var entered in physics.Triggers.Entered)
    {
        if (entered.Trigger == goal)
        {
            Win(entered.Other);
        }
    }
}
```

| Call | What it gives |
| --- | --- |
| `physics.Triggers.Entered` | Who came into a trigger in the last step, as `(Trigger, Other)` pairs |
| `physics.Triggers.Exited` | Who left one in the last step |
| `physics.Triggers.Inside(trigger)` | Who's in it now |
| `physics.Triggers.Entered<TTrigger, TOther>()` | The pairs where the area has a `TTrigger` and the visitor a `TOther` |
| `physics.Triggers.Entered<TTrigger>()` | Everyone who came into an area that has a `TTrigger` |
| `physics.Triggers.Exited<TTrigger, TOther>()`, `Exited<TTrigger>()` | The same for who left |
| `physics.Triggers.Inside<TTrigger, TOther>()` | Every pair that's inside now. `Anyone` as `TOther` takes every visitor |

With more than one kind of area, pick the events by component and skip the checks:

```csharp
foreach (var (gem, _) in physics.Triggers.Entered<Gem, Player>())
{
    score += world.Get<Gem>(gem).Worth;
    world.Destroy(gem);
}

if (physics.Triggers.Inside<Lava, Player>().Any())
{
    Burn();
}
```

These allocate nothing.
Triggers notice colliders on their `Detects` layers (every layer by default), but never other triggers.
An entity destroyed while inside counts as leaving, so check `world.IsAlive` before using one from `Exited`.
Triggers are checked after each step, so a character moved in `Update` is noticed on the next tick.

## Contacts

`physics.Contacts` lists what started touching in the last step: a crate landing, a ball hitting a wall, a ragdoll's elbow hitting the floor.
Each `Contact` gives the two entities, the point, the normal from the first into the second, and `Speed`, how fast they were closing in metres per second, which tells a tap from a crash:

```csharp
foreach (var contact in physics.Contacts)
{
    if (contact.Speed > 2f)
    {
        audio.Play(thud, at: contact.Point, volume: MathF.Min(1f, contact.Speed / 10f));
    }
}
```

There's one contact for each pair of entities, in the step they start touching.
A crate resting on the floor isn't listed again until it lifts off and lands.
Triggers don't make contacts, and neither do a ragdoll's own parts touching each other.
Read the list in `Update`: the next step replaces it.

## Joints

A `Joint` holds an entity's body to another entity's, or to a point in the world, so they move together.
Both need a `Collider`, and at least one should be dynamic:

```csharp
world.Add(door, Joint.Hinge(anchor: new Vector3(-0.5f, 0f, 0f), axis: Vector3.UnitY, to: frame,
    minAngle: -100f, maxAngle: 100f));
world.Add(lamp, Joint.Rope(anchor: new Vector3(0f, 0.3f, 0f), to: null, otherAnchor: hook, length: 2f));
```

| Joint | Made with | What it does |
| --- | --- | --- |
| Fixed | `Joint.Fixed(to)` | Welds the two as they are now |
| Ball | `Joint.Ball(anchor, to)` | Holds them at one point, turning any way, like a chain link |
| Hinge | `Joint.Hinge(anchor, axis, to, minAngle, maxAngle)` | Turns about one axis only, between two angles in degrees from where it started, like a door or a wheel |
| Rope | `Joint.Rope(anchor, to, otherAnchor, length)` | Keeps two points no more than `length` metres apart; it can go slack |
| Rod | `Joint.Rod(anchor, to, otherAnchor, length)` | Keeps two points exactly `length` metres apart |

Anchors and axes are in each entity's own space.
With no `to`, the other anchor is a point in the world.
An entity has one joint at most, so for a chain, give each link a joint back to the one before.
When the other entity is destroyed or loses its collider, the joint lets go; remove the `Joint` to let go yourself.

In a [scene file](ecs.md#scene-files) a joint says its `kind`, which is `fixed`, `ball`, `hinge`, `rope` or `rod`, and names the other entity by its path:

```json
"door": {
  "collider": { "shape": "box", "size": [1, 2, 0.1] },
  "body": { "kind": "dynamic" },
  "joint": { "kind": "hinge", "anchor": [-0.5, 0, 0], "axis": [0, 1, 0], "to": "wall/frame", "minAngle": -100, "maxAngle": 100 }
}
```

A hinge needs its `axis`, and a rope or a rod its `length`.

## Ragdolls

A `Ragdoll` makes an animated character fall, tumble and get pushed like a limp body.
It goes on an entity with a `Transform` and an `Animated`, and it needs a `RagdollBody`, which lists the body's parts and the joints between them.
Make that once per rig and share it:

```csharp
var rig = content.Rig("cannonball/stuntman.fbx");
var body = RagdollBody.Humanoid(rig);

world.Add(stuntman, Transform.At(position));
world.Add(stuntman, new Animated(controller.Start(Stance.Idle)));
world.Add(stuntman, new Ragdoll(body));
```

![A stuntman fired from a cannon, crashing through a wall of crates, lying where the ragdoll fell, and rallying the crowd](media/cannonball-round.webp)

`RagdollBody.Humanoid` suits any humanoid rig, whatever its joints are called.
A [scene file](ecs.md#scene-files) makes the same body from the rig's name: `"ragdoll": { "rig": "cannonball/stuntman.fbx", "mode": "simulated" }`, with `mass`, `strength` and `blendSeconds` when they aren't the defaults.
The cook works out which joint is which human bone, and the model's `humanoid` setting names the ones it can't; see [Clips from another skeleton](animation.md#clips-from-another-skeleton).
It has 16 parts: the pelvis, two spine parts (one for a rig with a single spine joint), the head, and the upper arm, forearm, hand, thigh, shin and foot on each side.
Each part is a box, ball or capsule fitted to the model, so the model must be cooked with its mesh.
The joints bend as a body does: elbows and knees one way only, hips further forward than back.

For another rig, list the parts yourself as `RagdollPart`s, each naming its joint and its share of the mass, with its shape, how far it swings and twists, and which way it bends.
`Friction`, `Bounciness`, `Layers`, `CollidesWith` and `Continuous` on the `RagdollBody` apply to every part.
`Bounciness` is 0.1 by default, so a body mostly thuds.
`Continuous` is on by default, so a body fired at a wall doesn't pass through it.
To change a humanoid's settings, start from its parts:

```csharp
var body = new RagdollBody(rig, RagdollBody.HumanoidParts(rig)) { Bounciness = 0.6f };
```

### Turning it on and off

Set `Mode` to switch the ragdoll:

| Mode | What happens |
| --- | --- |
| `Off` | No bodies; the animation moves the character. The default |
| `Kinematic` | Bodies follow the animation, so the character pushes crates and rays hit its limbs |
| `Simulated` | The simulation moves the bodies, and the character takes their pose |

```csharp
world.Get<Ragdoll>(stuntman) = world.Get<Ragdoll>(stuntman) with { Mode = RagdollMode.Simulated };
physics.Bodies.SetVelocity(stuntman, aim * 18f);
```

A ragdoll switched to `Simulated` starts where the animation has the limbs, moving as fast as they were moving, so a running character falls forward.
While it's simulated, the entity's `Transform` follows the pelvis.

The `physics.Bodies` calls work on the whole ragdoll, spread over its mass, straight after the switch in the same `Update`.
`Push` with a point pushes the part nearest it.
`physics.Ragdolls.PushPart(entity, "Head", impulse, point)` pushes a part by name, such as the head a ball hits.

`Strength` sets how hard the muscles pull each part towards the animation's pose.
It goes from 0, limp, to 1, which holds the pose against gravity but still gives under a blow.
In between, a character braces and stumbles.
`Mask` simulates only some joints, such as `rig.Mask("Spine")` for a body that flops above the waist while the legs keep walking.

### Getting up

Switching back to `Off` removes the bodies and blends the ragdoll's pose back into the animation over `BlendSeconds`, 0.4 by default.
`physics.Ragdolls.IsFaceUp(entity)` tells you which get-up clip to pick before the switch:

```csharp
bool faceUp = physics.Ragdolls.IsFaceUp(stuntman);
world.Get<Ragdoll>(stuntman) = world.Get<Ragdoll>(stuntman) with { Mode = RagdollMode.Off };
animator.Moves.Play(faceUp ? Move.StandUp : Move.StandUpFromFront);
```

Play the get-up in the same `Update` as the switch, as an action with `fadeSeconds: 0`, such as `.Action(Move.StandUp, rig.Clip("StandUp"), fadeSeconds: 0f)`.
The ragdoll then lines the clip up with the body, turning and moving the character so the clip's first frame lies where the body does.
The character stands up from where they fell.

### Seeing the bodies

`physics.Ragdolls.Shapes(entity, shapes)` lists each part's shape where it is now, as a `RagdollShapeView` with its joint, shape, transform, size and whether it's simulated.
Draw them over the character with [debug drawing](debugging.md) while tuning a `RagdollBody`; the [Cannonball](../examples/Cannonball) example does this on D.

![The stuntman, and the same moment with the ragdoll's boxes, balls and capsules drawn as wireframes over them](media/cannonball-bodies.webp)

## Cloth

A `Cloth` hangs a sheet of cloth from an entity, like a banner from a pole or a curtain from a rail, and a `ClothLook` draws it:

```csharp
world.Spawn(
    Transform.At(new Vector3(0f, 4f, 0f)),
    Cloth.Sheet(width: 1f, height: 2f, Fabric.Canvas),
    new ClothLook(new Surface { Color = new Vector3(0.8f, 0.1f, 0.1f), Roughness = 0.85f }));
```

![A towel and a sheet on a drying rack, a torn red and gold banner on three rings of a wooden post and a gathered blue hammock with roped sides, in a light grey room, with tennis balls flying past the banner](media/banners.webp)

In a [scene file](ecs.md#scene-files) the sheet names its fabric, and the look its material:

```json
"banner": {
  "transform": { "position": [0, 4, 0] },
  "cloth": { "width": 1, "height": 2, "fabric": "canvas", "pinned": ["topCorners", "topMiddle"] },
  "clothLook": { "surface": "cloth/banner.material.cs" }
}
```

`fabric` is `cotton`, `silk`, `wool`, `canvas`, `leather` or `rubber`, and `pinned` is the list of edges sewn on: the top when left out, and none for an empty list.
`point`, `gather` and `collidesWith` are what `Pointed`, `Gathered` and `CollidingWith` take.

The sheet lies in the entity's X-Y plane, facing +Z, with the middle of its top edge at the entity and the rest hanging down.
`Cloth.Sheet` sews its top edge on by default; pass other `ClothEdge`s, such as `ClothEdge.Left | ClothEdge.Right`, to sew on those instead, or `ClothEdge.None` for a loose sheet that falls.
`ClothEdge.TopCorners` sews on only the two top corners, like a sheet pegged on a washing line, so the top edge sags between them.
Add `ClothEdge.TopMiddle` to sew on the middle of the top edge too, like a banner hung from three rings.
The sewn-on points follow the entity as it moves and turns, parents included, and the rest of the sheet trails behind.
The entity's scale stretches the sheet.

`cellsPerMetre` sets how fine the sheet is, 12 by default.
Finer cloth folds more smoothly and costs more; a sheet can have up to 16,384 points.
Changing the `Cloth` builds the sheet again from its rest pose, and removing it drops the sheet.

`Pointed(depth)` brings the bottom edge to a point in the middle, `depth` metres below its sides, like a banner's tail:

```csharp
Cloth.Sheet(1f, 1.5f, Fabric.Wool, cellsPerMetre: 20f).Pointed(0.45f)
```

Each column still runs from the top edge to the bottom one, so the middle column is the longest and the texture stretches down to the tip.
Give the sheet an even number of columns, its width times `cellsPerMetre`, so a corner of the grid lands on the tip.

`Gathered(share)` gives the sheet that share more cloth across than its width, while its sewn-on points stay where its width puts them, so the extra cloth hangs in folds between them:

```csharp
Cloth.Sheet(1f, 1.5f, Fabric.Wool, ClothEdge.TopCorners | ClothEdge.TopMiddle, 20f).Gathered(0.3f)
```

A banner hung from three rings scallops between them, and a hammock sewn to two bars a little closer than its length sags between them.
Gather only across the edges that are left free: an edge sewn along its whole length has nowhere to put the extra cloth, so it crumples.
The gathered cloth counts towards the 16,384 points, and the texture spans the full gathered width.

### Fabrics

A `Fabric` says what the sheet is made of, and `Fabric.Cotton` is the default.
The presets go from light to heavy: `Silk` flies in the faintest breeze, `Cotton` is an everyday banner, `Wool` hangs in deep folds, `Canvas` holds wide curves, `Leather` barely bends, and `Rubber` stretches and bounces.
Start from one and change what you need with `with`:

```csharp
var sail = Fabric.Canvas with { Drag = 1.5f, MassPerSquareMetre = 0.8f };
```

| Setting | What it does | Default |
|---|---|---|
| `MassPerSquareMetre` | How heavy the cloth is, in kilograms. Light cloth flies further in the wind | 0.2 |
| `Compliance` | How far it stretches along its weave. 0 doesn't stretch | 0 |
| `ShearCompliance` | How far it stretches from corner to corner | 0 |
| `BendCompliance` | How easily it bends. Higher folds more | 0.001 |
| `Bend` | `Distance` keeps each point's distance to the points two along, `Angle` the angle between triangles, `None` lets it fold anywhere | `Distance` |
| `Tethers` | Ties each point to its nearest sewn-on point so a long sheet doesn't stretch under its own weight: `AlongCloth`, `Straight` or `None` | `AlongCloth` |
| `TetherSlack` | How far a tether lets a point go, as a share of its length. 1 is taut | 1 |
| `Iterations` | How many times a step works the constraints. More is stiffer and costs more | 8 |
| `LinearDamping` | How fast the points slow down by themselves | 0.1 |
| `MaxSpeed` | The fastest a point can move, in metres a second | 500 |
| `Restitution` | How much it bounces off what it hits, from 0 to 1 | 0 |
| `Friction` | How much it grips what it slides over | 0.2 |
| `GravityFactor` | How much of gravity pulls it | 1 |
| `Thickness` | How far its points keep from what they touch, in metres | 0.005 |
| `AllowSleeping` | Whether cloth that has stopped goes to sleep | true |
| `Drag` | How hard the air pushes on it, in a wind and as it swings through still air. 0 ignores the air | 1 |
| `Lift` | How hard air meeting it at a slant lifts it across the air's path, so it billows. 0 leaves only drag | 0.5 |

A value out of its range throws when the sheet is made, naming the setting.
`Angle` bending keeps creases, and it keeps a fold from turning inside out.
With `Distance` bending, a gathered sheet hit hard, such as by a ball near its edge, can push a fold through itself and stay bunched up, because the cloth doesn't collide with itself.
`Angle` bending pushes the fold back out.
Its `BendCompliance` works on a different scale: start at about 3, as the Banners banner does.
Much stiffer, about 0.3 or below there, it shakes the sheet apart after a few seconds, even a still one, so try it on your sheet before you use it.

### Wind

Cloth blows in the same [`Wind`](rendering.md#wind) that sways the grass, gusts included: the newest `Wind` entity's direction, laid flat, and its strength, where 1 is about 20 metres a second.
The air pushes on each triangle by how fast it crosses the cloth, so a sheet edge-on to the wind barely moves, and in still air the same push slows a swinging sheet down.
`Drag` sets how hard it pushes.
Air meeting a triangle at a slant also lifts it across the air's path, as it lifts a kite: most at 45 degrees, none head on or edge on.
`Lift` sets how hard, and silk lifts more than leather.

### Drawing

`ClothLook` draws the sheet with its `Surface`, both sides, smoothly between ticks.
The texture's top left corner is at the sheet's top left, and the back shows it mirrored.

`Thickness` draws the two sides that many metres apart, with a rim round the edge, so a heavy banner or a towel looks thick:

```csharp
new ClothLook(surface) with { Thickness = 0.016f }
```

It only changes the drawing: how close the points come to what they touch is the fabric's `Thickness`.

For holes and a ragged hem, paint them clear in the colour texture's alpha and add `SurfaceFeatures.Dithered` to the surface, so the clear parts are cut out on both sides.
The rim takes its texture from a quarter of a cell inside the edge, so a hem painted clear right at the edge leaves no rim behind.
Only the drawing is torn: the sheet still moves as a whole, and wind still pushes on the holes.

`Rope` draws a rope along some edges of the sheet, moving with them, like the cords down a hammock's sides:

```csharp
new ClothLook(canvas) with { Rope = new ClothRope(ClothEdge.Left | ClothEdge.Right, radius: 0.016f, ropeSurface) }
```

Only `Top`, `Bottom`, `Left` and `Right` count, and the rope's ends are open.
The rope's texture runs round it across u and along it on v, one unit for every turn's length.
`Graphics.Surfaces.Cloth` turns the simulation off: every sheet hangs still in its rest pose and costs nothing.
`Graphics.Fastest()` turns it off.

`physics.Cloth.Points(entity)` gives where each point of the sheet is now, in the world, row by row from the top left.
A sheet with C cells across and R down has C + 1 points in each row and R + 1 rows.

To draw a sheet yourself, leave the `ClothLook` off and write the cloth into a mesh of your own.
`physics.Cloth.WriteMesh` makes the mesh a `ClothLook` draws, both sides with smooth normals, so what's yours is the surface and how it's drawn:

```csharp
DynamicMesh sail = content.Models.DynamicMesh(canvas);

public void Draw(View view)
{
    if (physics.Cloth.WriteMesh(ship.Sail, sail, thickness: 0.01f, blend: view.Blend))
    {
        view.Model(SailKey, sail.Model, Matrix4x4.Identity, new ModelOptions { Color = tint });
    }
}
```

The vertices are in the world, so the mesh is drawn with no transform.
`blend` is how far the frame is between the last two steps; give `view.Blend` and the sheet moves smoothly, or leave it at 1 for the cloth as of the last step.
It returns false, and writes nothing, for an entity with no `Cloth` or one that hasn't been through a step yet.

- The mesh must be one made without channels.
- There's no one-sided or flat-shaded mesh, and no rope: for those, build the mesh from `Points`.

The cloth lands on static, kinematic and dynamic bodies and on height fields, and pushes light dynamic bodies aside.
It falls through triggers, and rays, triggers and contacts pass through it.
Only its points collide, each as a ball as wide as the fabric's `Thickness`, so a thin rail can slip between them.
The cloth is on `Collider.DefaultLayer` and bumps into every layer.
`CollidingWith` keeps it to some, and both sides must say yes, so a body that leaves out the default layer passes through cloth too:

```csharp
Cloth.Sheet(2f, 3f, Fabric.Wool).CollidingWith(Physics.AllLayers & ~Ghosts)
```

To hang a loose towel over a rail, make the cloth fine enough that its points are closer than the rail is thick, raise `Iterations` so it doesn't stretch through, and give it two rails a hand's width apart: over one round rail it swings off.
A sheet doubled over a rail hangs in two layers, and the cloth doesn't collide with itself, so a ball that hits one layer can push it through the other and leave the two tangled.
Where things get thrown at it, peg the sheet along its top so it hangs in one layer.

The [Banners](../examples/Banners) example shows three ways to hang cloth in a closed, light grey room in a gusty wind: a towel pegged along its top and a sheet pegged by its corners to a galvanised drying rack, a torn wool banner with a pointed tail on three rings of a wooden post, and a gathered canvas hammock with ropes down its sides between two posts.
Two sliders set the wind's strength and direction, and C calms it.
You walk round in first person, and a left click throws a tennis ball, a dynamic body that pushes the cloth aside.

Cloth is new, and still lacks:

- Worn cloth, such as capes and skirts that follow a character.
- Sheets of any shape other than a rectangle or a pointed banner, such as a round cloth or a swallowtail.
- Ropes that collide or bear weight: a `ClothRope` is only drawn.
- Cloth that stops a fast, small body: a ball as big as a tennis ball, thrown faster than about 10 metres a second at a sheet sewn on all round, can push between its points and come out the far side.
  A hanging sheet gives way instead, so a thrown ball carries it back and drops out under its hem.
- Tearing in the simulation: holes and tears are only cut out of the drawing.

## Queries

Queries ask what is where: what a mouse click points at, what's in the way, what an explosion reaches.

```csharp
public void Update(GameTime time)
{
    var ray = input.Mouse.Ray(camera);
    if (physics.Queries.Raycast(ray, layers: Enemies) is { } hit)
    {
        Target = hit.Entity;     // hit.Distance and hit.Point say where.
    }
}
```

| Call | What it does |
| --- | --- |
| `Queries.Raycast(ray, reach, layers)` | The nearest hit within `reach` metres (1000 by default) on those layers, or `null` |
| `Queries.RaycastAll(ray, hits, reach, layers)` | Every collider the ray meets, nearest first, into a list you keep |
| `Queries.ShapeCast(shape, from, direction, reach, rotation, layers)` | Sweeps a collider shape, like a thick ray, and gives the first hit with its point and surface normal, or `null` |
| `Queries.ShapeCastAll(shape, from, direction, hits, reach, rotation, layers)` | Every collider the sweep meets, nearest first |
| `Queries.Overlap(shape, position, hits, rotation, layers)` | Every entity whose collider touches the shape there |

A shape cast answers questions a ray can't: will a ball fit down this corridor, where will a falling crate land, how far can the [camera boom](cameras.md#third-person) reach.
An overlap finds what an explosion reaches, or whether there's room to stand up.
The shape's offset counts from `from` or `position`, and `rotation` turns it.
A ray or shape that starts inside a collider hits it at distance 0, but a [model's mesh](#model-shapes) has no inside, so a ray there hits its far side.
A collider is in a list of hits once, at its nearest point, and colliders at the same distance come in the order of their entities.
To pick exactly what the cursor is on, give the model its [own shape](#model-shapes): a ray then passes under an arch or between the posts of a rail.
A shape cast or overlap takes a ball, box, capsule or hull.
Queries pass through triggers.

`Physics` splits its work into six parts: `physics.Bodies` pushes and reads bodies, `physics.Characters` walks characters, `physics.Queries` asks what is where, `physics.Triggers` says who is in each trigger, `physics.Ragdolls` reads and pushes ragdolls and `physics.Cloth` reads where cloth hangs.
`Step`, `Sync`, `Gravity`, `Count` (how many colliders there are) and `Contacts` are on `Physics` itself.

To muffle sounds behind walls, hand a `PhysicsOcclusion` with the walls' layers to `audio.Occlude`; see [Walls that muffle sound](audio.md#walls-that-muffle-sound).

### When things move

Before each `Update` the game loop steps the physics world by `time.DeltaSeconds`.
Colliders move to where their entities are, dynamic bodies move on and their `Transform`s are written, then triggers are checked.
So `Update` sees the world as it was last drawn.

Entities you move during `Update` keep their old place for queries until the next tick.
Call `physics.Sync()` to move them there at once; they jump there rather than push.
A destroyed entity, or one whose `Collider` was removed, is skipped by queries at once.
When `time.Scale` is 0 nothing moves.

A step longer than 1/60 s is split, so a game at 30 ticks a second simulates two steps per tick.
With a `Physics` you make yourself, such as in a test, call `physics.Step(seconds)` to move it on.

Results repeat: the same calls give the same answers every run of a seed, on the same machine and build.

## Limits

- A mesh can't move. A moving model with hollows, such as a cart, gets one hull round all of it.
- No cylinders, and no collider made of several shapes.
- A model's whole mesh is solid, its leaves too, and a rigged model's shape is that of its rest pose.
- Collision doesn't change while the game runs; start it again to see a new shape.
- Nothing draws the colliders, to check them against the models.
- No vehicles.
- No motors or springs on joints.
- An entity has one `Joint` at most.
- A ragdoll's muscles only pull towards the animation's pose. They don't balance, so a ragdoll can't stay on its feet or walk by itself.
- A ragdoll's parts don't collide with their parent part, nor with parts their shape overlaps at rest.
- A collider's transform can't be sheared; a parent scaled unevenly over a turned child throws.
- Results repeat on one machine and build, not across machines.
- Up to 65,536 colliders.
- Games running in parallel, such as tests, take turns to step.
- Cloth doesn't collide with itself, so a fold or a second layer can be pushed through the first.
