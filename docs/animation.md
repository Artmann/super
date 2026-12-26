# Animation

Super plays skeletal animation on rigged models.
You import a character and its clips, describe its states (idling, walking, running, sitting) and its actions (waving, shooting, looking), and an `Animator` blends between them.
The GPU bends the model to the skeleton, and its shadow bends with it.

`examples/Fox` is a working character: a walk-to-run blend driven by speed, dust and a footstep sound from each paw, an idle when it stops, and a head turn played over either.
Its model is the Khronos [Fox.glb](https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/Fox), in the shared assets folder as `assets/fox/fox.glb` (see [assets/README.md](../assets/README.md)), and the build cooks it.
W and S, or up and down, change the pace, and Space or a click looks around.

## Importing a rigged model

A rigged FBX or glTF goes through the same model cooker as any other [model](rendering.md#models).
When a mesh has bones, the cooker keeps the skeleton, the bone weights and every clip in the file, sampled at 30 frames a second.

Mixamo and similar tools hand out one file per animation.
List the extra files in the model's `<file>.cook.json` sidecar, by their path from the model's folder.
Clips from the same rig are matched to the model's joints by name, and clips from another skeleton are [retargeted](#clips-from-another-skeleton):

```json
// characters/hero.fbx.cook.json
{
  "targetLength": 1.8,
  "animations": [
    { "file": "walk.fbx", "name": "Walk" },
    { "file": "run.fbx", "name": "Run" },
    { "file": "wave.fbx" }
  ]
}
```

Without a `name`, a clip is named after its file.
A file of several clips, such as an animation library, keeps each clip's own name, and the `name` goes in front of it, so `{ "file": "../ual/ual.glb", "name": "ual/" }` gives `ual/Walk_Loop`, `ual/Jump_Start` and the rest.
When the file's clips have no names, or share one, as Mixamo's `mixamo.com` takes do, they're numbered after the `name` or the file instead: `Dance1`, `Dance2`.
Download Mixamo clips "without skin" to keep them small; the character itself comes from one file "with skin".

A clip that walks or steps across the ground plays its steps and then snaps back when the next clip takes over, because the engine doesn't move the character with it.
Either use [root motion](#root-motion), or add `"inPlace": true` to cook the clip on the spot.
In place, the clip's root (the first joint it moves, such as Mixamo's hips) stays over the spot where the first frame puts it, but still rises and falls.
Use it for clips that travel when Mixamo offers no "in place" download:

```json
{ "file": "rallying.fbx", "name": "Rallying", "inPlace": true }
```

A mesh without bones, such as a sword or a helmet, follows the node that holds it, such as a hand or a neck, and plays the clips that move that node.
Each such node counts towards the 256 joints a model can have, so a file with hundreds of loose meshes can run out.

### Clips from another skeleton

A clip made for another character plays on yours, as long as both are humanoids.
Mixamo clips play on a character from Unreal, Blender, VRoid or Unity, and the other way round, with no setting.
The cook sees that the clip file's skeleton isn't the model's and retargets every clip in it onto the model.

It works out which joint is which human bone from the joints' names, in the usual conventions: Mixamo's `mixamorig:LeftUpLeg`, Unreal's `thigh_l`, Blender's `upperleg.l`, Rigify's `DEF-thigh.L`, VRM's `J_Bip_L_UpperLeg`, 3ds Max's `Bip01 L Thigh` and Unity's `LeftUpperLeg`.
A humanoid needs hips, a spine, a head, and the upper arm, lower arm, hand, upper leg, lower leg and foot on each side.
Fingers, toes, eyes and a neck are used when both skeletons have them.

Each bone takes the clip's turn from its rest, so a model standing in an A-pose plays clips made in a T-pose with its arms where the clip puts them.
The hips travel as far as the clip's, scaled by how long the model's legs are against the clip's, so a short character takes shorter steps and sits on a lower seat.
Every other bone keeps the model's own length.
Joints that aren't human bones, such as a tail, a cape or a ponytail, stay in their rest pose.

A model whose thighs and shins are shaped unlike the clip's ends up with its feet beside where the clip's stand, so they slide or float.
Plant them with `"feet": "planted"`:

```json
{ "file": "../ual/ual.glb", "name": "ual/", "feet": "planted" }
```

The cook then bends each leg so its foot goes as far from its rest as the clip's foot does, scaled like the hips.
The foot keeps the clip's turn, and the knee keeps bending the way it did.
A foot is planted while its ankle is within a tenth of the hips' height of where it rests, and free from three tenths up, so a kick keeps the clip's shape.
On Troupe's knight, 1.2 m tall, this brings the grounded feet from 3.7 cm off on average to under 0.1 cm.
It has no effect on clips made for the model's own skeleton, which aren't retargeted.

When a joint's name doesn't say which bone it is, name it in `humanoid`, on the model or on the clip file, by [Unity's bone names](https://docs.unity3d.com/ScriptReference/HumanBodyBones.html).
A joint of `null` takes a bone away that was found wrongly:

```json
{
  "humanoid": { "Hips": "pelvis_main", "LeftUpperLeg": "leg_upper_L", "Chest": null },
  "animations": [
    { "file": "dance.fbx", "humanoid": { "Head": "cranium" } }
  ]
}
```

The cooked model keeps the bones it found, and a [ragdoll](physics.md#ragdolls) and [reaching](#reaching) use the same ones.
In code they are `rig.Skeleton.Humanoid`, which gives each `HumanBone`'s joint, and `rig.Skeleton.NameOf(HumanBone.Head)` gives the joint's name.

The cook fails when a clip file is for another skeleton and either skeleton isn't a humanoid, and says which bones it lacks and which it found.
If the clip moves joints the model has by name, it plays them joint by joint as before, and the build warns instead.

`examples/Troupe` shows it: a KayKit knight and a low-poly person play the clips of the Universal Animation Library beside its own mannequin, and Space or the arrow keys change the move.

## The rig

`content.Rig(path)` reads the skeleton and clips of a cooked model, and names the model too, so you don't need `content.Model` for a character:

```csharp
var rig = content.Rig("fox/fox.glb");

ClipRef walk = rig.Clip("Walk");          // Throws, listing the clips, if there's none.
BoneMask head = rig.Mask("b_Neck_04");    // This joint and everything under it.
Motion pace = rig.Blend((walk, 0.6f), (rig.Clip("Run"), 2.4f));
```

A [content record](content.md) can hold a `Rig` field too, written as the model's name, so which model a character uses lives in its data file.

A mask limits an action to part of the body: the upper body for shooting while the legs keep walking, or an arm for a wave.
A `BoneMask` decides which bones a clip moves.
Don't confuse it with a `MeshMask`, which decides which meshes of a model are drawn at all; see [Showing some meshes](views.md#showing-some-meshes).

A blend picks between clips by a number, such as speed.
Between two points it mixes the two clips, and beyond the ends it plays the nearest one.

## The controller

An `AnimationController` describes a kind of character once.
Its states and actions are your own enums:

```csharp
enum FoxState { Idle, Moving }
enum FoxAction { Look }

var controller = new AnimationController<FoxState, FoxAction>(rig) { CrossFadeSeconds = 0.3f }
    .State(FoxState.Idle, rig.Clip("Survey"))
    .State(FoxState.Moving, rig.Blend((rig.Clip("Walk"), 0.6f), (rig.Clip("Run"), 2.4f)))
    .Action(FoxAction.Look, rig.Clip("Survey"), rig.Mask("b_Neck_04"), fadeSeconds: 0.4f);
```

| Call | What it does |
| --- | --- |
| `State(state, clip, speed)` | A base state that loops one clip |
| `State(state, motion, speed)` | A base state that loops a blend, picked by `Parameter` |
| `Action(action, clip, mask, fadeSeconds, speed)` | A one-shot clip played over the state. Without a mask it covers the whole body |
| `CrossFadeSeconds` | How long a change of state blends, 0.2 by default |
| `InertialBlending` | Set before `Start` to carry the old pose and velocity into the new state over `CrossFadeSeconds`. Only the incoming state advances and reports events during this blend |
| `EventThreshold` | How much a fading clip must show for its events to count, a half by default. See [Events](#events) |
| `PickSound` | Picks the sound each clip event plays, such as by the ground underfoot. See [Sounds from events](#sounds-from-events) |
| `Start(state)` | An `Animator` for one character, in this state |

Share one controller between every character of a kind, and give each its own animator.

## The animator

Your `Update` says what the character is doing, and the engine does the rest.
After every `Update`, the game loop moves each animator on by one tick, so you never step it yourself.

```csharp
Entity fox;

public void Load() => fox = world.Spawn(Transform.At(position), new Animated(controller.Start(FoxState.Idle)));

public void Update(GameTime time)
{
    var animator = world.Get<Animated>(fox).Value;
    animator.Set(Speed < 0.05f ? FoxState.Idle : FoxState.Moving);
    animator.Parameter = Speed;
    if (actions.Pressed(Control.Look))
    {
        animator.Moves.Play(FoxAction.Look);
    }
}
```

An entity that only plays one clip round and round needs no controller when it's in a [scene file](ecs.md#scene-files): `"animated": { "rig": "fox/fox.glb", "clip": "Walk", "speed": 1.5 }`.

An `Animated` entity is drawn as the rig's model in the animator's current pose; see [With the ECS](#with-the-ecs).
When drawing by hand, `view.Model(key, animator, transform)` does the same for one frame.

| Member | What it does |
| --- | --- |
| `Set(state)` | Changes the base state, cross-fading from the old one. Setting the same state does nothing |
| `IsIn(state)` | Whether it's in that state |
| `Parameter` | Picks the mix in a blended state |
| `Phase` | How far through the state's cycle, from 0 to 1 |
| `IsCrossFading` | Whether a change of state is still blending |
| `Moves.Play(action)` | Plays an action from its start. Playing it again restarts it |
| `Moves.Stop(action)` | Ends an action early |
| `Moves.IsPlaying(action)` | Whether an action is still playing. It ends when its clip does |
| `Moves.Crossed(action, seconds)` | True on the one tick an action passed that moment of its clip |
| `Moves.TimeOf(action)` | How far into its clip an action is, in seconds, or null when it isn't playing |
| `Events` | The clip events the last tick passed, in order. See [Events](#events) |
| `IsActive(name)` | Whether a window event with that name is open now |
| `Speed` | How fast everything plays, 1 by default. 0 holds the character still |
| `Pose` | What to draw, for `view.Model(key, model, transform, pose)` when you pick the model yourself |

A blended state plays its clips at speeds that make them finish their cycles together, so a walk and a run mixed half and half stay in step.
Changing state keeps the cycle's phase, so feet land where they would have.

Actions fade in and out over their `fadeSeconds` and play over whatever the state is doing.
With a mask, the rest of the body carries on: walk and wave, walk and shoot.
Several actions can play at once; later ones in the enum go on top.

Use `Moves.Crossed` to make things happen partway through a clip, so a shot fires when the trigger is squeezed rather than when the clip starts:

```csharp
if (_animator.Moves.Crossed(SoldierAction.Shoot, 0.25f))
{
    FireBullet();
}
```

`Moves.Crossed(action, 0)` is true on the tick the action starts, right after `Moves.Play`.
Later moments come true in a later `Update`, once the engine has moved the clip past them.
For moments that belong to the clip wherever it plays, such as footsteps in a walk, mark them as [events](#events) instead.

The game loop runs every animator started from a rig that came from `content.Rig`, until nothing in the game holds it any more.
Destroy a character's entity, and its animator stops with it.
Animators move on game ticks, so a seed replays the same, and the pose keeps moving smoothly between ticks when drawn.
Pausing doesn't stop them, because the loop keeps ticking, so set `Speed = 0` on the characters you want frozen.
They do slow down with [`GameTime.Scale`](getting-started.md#a-first-game), as in a [cutscene](cutscenes.md#slow-motion).

## Events

An event marks a moment in a clip, such as a paw landing or a sword connecting, or a window, such as the half second a hitbox is live.
The animator reports the events it passed on each tick, from whatever clip passed them.
That's how a game learns when an attack hits without timing it by hand.

Mark them in the model's sidecar, next to the clips.
A `time` is a moment, and a `from` and `to` is a window, both in seconds into the clip.
Name a `joint` to be told where it was:

```json
// fox/fox.glb.cook.json
{
  "events": [
    { "clip": "Walk", "time": 0.05, "name": "step", "joint": "b_RightFoot02_022" },
    { "clip": "Walk", "time": 0.6, "name": "step", "joint": "b_LeftFoot02_018" }
  ]
}
```

```json
// characters/hero.fbx.cook.json
{ "clip": "Slash", "from": 0.3, "to": 0.45, "name": "hit", "joint": "RightHand" }
```

The cook fails on an event that names a clip or joint the model doesn't have, or that runs past its clip.
You can also mark them from code, before the animators that play them start:

```csharp
var rig = content.Rig("characters/hero.fbx");
rig.Event(rig.Clip("Slash"), "hit", from: 0.3f, to: 0.45f, joint: "RightHand");
rig.Event(rig.Clip("Slash"), "whoosh", at: 0.2f);
```

Then read them in `Update`.
`Events` holds what the last tick passed, in the order it happened, and reading it doesn't allocate:

```csharp
foreach (var e in _animator.Events)
{
    if (e is { Name: "step", Kind: AnimationEventKind.Moment, Joint: { } paw })
    {
        KickUpDust((paw * foxTransform).Translation);
    }
}

if (_animator.IsActive("hit"))
{
    DamageWhatTheSwordTouches();
}
```

Each event has its `Name`, its `Kind` (a `Moment`, or the `Begin` or `End` of a window), the `Clip` it came from, the `Weight` that clip had from 0 to 1, and `Joint`.
`Joint` is where the named joint was at the end of the tick, in the model's space, or null when the event names none.
Multiply it by the character's transform to put it in the world, as the Fox does to put dust under each paw.
`IsActive(name)` says whether a window with that name is open now, which suits damage that lasts as long as the swing.

A looping clip reports its events every time round, and a long tick reports every event it skipped, in order.
Every `Begin` gets its `End`, even when an action is stopped mid-window.

A blended state reports the events of its heavier clip only, so a walk mixed with a run doesn't land twice as many feet.
During a cross-fade, a clip reports only while its share is at or above the controller's `EventThreshold`, so the outgoing walk and the incoming run don't both step.
Set it to 0 to hear from every clip with any weight.
Actions report in full while they play.

Events come from the tick after `Update`, like `Crossed`, so an `Update` sees the events of the tick before it.

![The Fox trotting, before and after step events: on the right, dust settles where each paw landed](media/fox-step-dust.webp)

### Sounds from events

An event can play a sound by itself, such as a footstep or the whoosh of a swing.
Give it a `sound` by its content name, and the game loop plays it at the event's joint on the tick the clip passes it, with no code in `Update`:

```json
// fox/fox.glb.cook.json
{ "clip": "Walk", "time": 0.6, "name": "step", "joint": "b_LeftFoot02_018",
  "sound": "sounds/step.wav", "volume": 0.6, "pitchVariation": 0.08 }
```

`volume` is 1 by default.
`pitchVariation` moves each play's pitch up or down by up to that much, from 0 up to but not including 1, so 0.08 is Â±8% and a run of steps doesn't sound like one sample repeated.
An event with a sound needs no name; it's named after its sound.
From code, pass a `ClipSound`:

```csharp
rig.Event(rig.Clip("Slash"), "whoosh", at: 0.2f, joint: "RightHand", sound: new ClipSound("sounds/whoosh.wav", volume: 0.8f));
```

The sound plays like an [`audio.Play`](audio.md#playing-sounds) at the joint's place in the world, on the Effects channel, and follows [`GameTime.Scale`](audio.md#time-scale-and-pausing).
An event without a joint plays at the model's origin.
An animator that hasn't been drawn yet plays nothing, since it isn't anywhere.

A window plays its sound as it begins.
The same rules choose which events play as which are reported, and the volume is scaled by the clip's `Weight`.
A missing sound file stops the game at load with a `ContentException` naming it, not on the first step.

To pick the sound by what the character stands on, set `PickSound` on the controller.
It gets where the sound would play, the event and the clip's sound, and returns the sound to play, or null to play nothing:

```csharp
controller.PickSound = (at, e, sound) => Ground.At(at) switch
{
    Surface.Stone => _stoneStep,
    Surface.Water => _splash,
    _ => sound,
};
```

The Fox plays a soft paw thud with each step: [the recording, with sound](media/fox-footsteps.mp4).

## Root motion

Mixamo's dodges, rolls and dives move the body across the ground.
Played as they are, the mesh leaves the character behind and snaps back when the clip ends.
Root motion takes that travel out of the clips and hands it to your game instead:

```csharp
var rig = content.Rig("archer.glb");
rig.RootMotion("mixamorig:Hips");
```

Name the joint that carries the body.
Its travel over the ground comes out of every clip, while its height stays in, so a jump still leaves the ground.
Each tick, `animator.RootMotion` says how far the clips carried the character, in the model's space.
Turn it by the character's rotation and scale, then add it to where they stand:

```csharp
_position += Vector3.Transform(_animator.RootMotion, Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationY(_facing));
```

Blends and actions mix it as they mix the pose, so a dodge fading in moves the character a little at first.
Call `RootMotion` once per rig, before starting animators.
Asking for another joint later throws.

### Turns

A turn on the spot, or a run that curves, turns the body as well as moving it.
With travel alone, the character snaps back to the way it faced when the clip ends.
Name those clips after the joint, and their turns come out too:

```csharp
rig.RootMotion("mixamorig:Hips", rig.Clip("turn-left"), rig.Clip("turn-right"));
```

Only the turn about the up axis comes out, so a lean or a stoop stays in the pose.
`animator.RootTurn` says how far the clips turned the character on the last tick, in radians, the way `Matrix4x4.CreateRotationY` turns.
The travel is in the facing the character had before that turn, so move them first, then turn them:

```csharp
_position += Vector3.Transform(_animator.RootMotion, Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationY(_facing));
_facing += _animator.RootTurn;
```

Clips you don't name keep their turns in the pose, so a game that only adds travel isn't turned by surprise.
Name every turning clip in one call; asking again with other clips throws.

## Joints

`animator.Joint(name)` is where a joint is in the model this tick, such as the hand an arrow leaves from.
Multiply it by the character's own transform to place it in the world:

```csharp
var nock = _animator.Joint("mixamorig:arrow") * transform;
var arrow = new Arrow(nock.Translation, direction);
```

An unknown name throws, listing the joints the rig has.

`animator.Joint` is for gameplay, so it stays on the tick, while the character is drawn a little past it.
To draw something on a joint by hand, use `view.Joint(animator, name)`, which gives the joint where this frame draws it, so a sword doesn't trail the hand:

```csharp
view.Model(key, animator, transform);
view.Model(swordKey, sword, view.Joint(animator, "mixamorig:RightHand") * transform);
```

To plan ahead, `rig.Joint(clip, seconds, name)` says where a joint is at a moment of a clip played alone, in the same model space: where the sword will be at the height of a swing, say.
It works out the whole skeleton each time, so use it to search a clip once, not every frame.

## Setting joints yourself

For procedural motion, such as feet placed on uneven ground or a head turned to look at something, set joints directly through `pose.Joints`.
`pose.Joints.Set` takes a joint's local pose, relative to its parent, and puts it over whatever the clips give.
The other joints still follow the clips, or stay at rest if there are none:

```csharp
var rig = content.Rig("bug.glb");
var pose = new AnimationPose(rig);
int knee = pose.Joints.Index("Leg_F_Tibia_L");

public void Draw(View view)
{
    // Work out from state already blended with view.Blend; set joints aren't moved ahead.
    pose.Joints.Set(knee, new JointPose(rest.Position, kneeTurn, Vector3.One));
    view.Model(BugKey, rig.Model!.Value, transform, pose);
}
```

A set joint stays until it's set again or `pose.Joints.Clear()` hands every joint back to the clips.
It works on an animator's pose too (`animator.Pose`), so you can adjust a walk clip.
The skeleton's `Rest`, `Parents` and `Names` give what you need to work out where joints are in the model.

Set joints, turns, looks and reaches aren't blended between ticks, so set them in `Draw` from blended values; the clips under them still are.

### Turning joints

`pose.Joints.Turn(joint, turn)` swings a joint, and everything under it, by a turn in the model's space, on top of what the clips give.
A struck body bending back, or a head turned to look, is a turn shared along a few joints.
Turns go on in order down the skeleton, so turning the waist and the chest each by half bends the back by the whole.
`Quaternion.Identity` takes the turn away.

### Pose modifiers

Implement `IPoseModifier.Apply(ref PoseContext pose, GameTime time)` to change the blended local pose once per tick.
For example, lean around the hip in model space.

```csharp
sealed class Lean(int hip, float angle) : IPoseModifier
{
    public void Apply(ref PoseContext pose, GameTime time)
    {
        var hipModel = pose.Model(hip);
        pose.SetModel(hip, hipModel * Matrix4x4.CreateRotationZ(angle, hipModel.Translation));
    }
}
```

Register with `var slot = animator.Pose.Modifiers.Add(new Lean(hip, 0.2f))`.
Slots run in insertion order, each blending its result over its input with `slot.Weight` from zero to one.
Zero weight and `slot.Enabled = false` skip the call and freeze its state.
Set `pose.Modifiers.World` each tick to supply the character's model-to-world transform.
Use `Local` and `SetLocal` for parent-relative edits, and `Rest`, `Length` and `Parent` for rig data.
The model transform includes the imported root.
A standalone `new AnimationPose(new Rig(skeleton, []))` starts at rest without clips.
Call `pose.UpdateModifiers(time)` yourself on standalone poses.
Content animators do this after game update, before clip events finish.
Explicit joint edits and IK follow the modifiers, then joint limits and finally physical overrides.

The model sidecar accepts `"jointLimits": { "elbow": { "axis": [1,0,0], "swing": 0, "min": 0, "max": 2.6 } }`.
Angles are radians from the rest pose about a joint-local axis.
Zero swing gives a hinge, positive swing opens a cone, and min and max bound twist.
Mixamo forearms and lower legs default to a 2.8 radian cone and ±1.6 radians of twist about local Y.
Explicit entries replace these defaults.
Limits can leave a constrained tip short of its goal.

Run Fox with `FOX_IK=lean` for a figure-eight run.
Call `pose.DrawSkeleton(debug, model)` and pass `--debug skeleton` to see bones, axes, limits, gaze targets, reaches and poles.

### Springs and secondary motion

A `Spring` holds coefficients for one time step.
Keep the value and velocity between calls and rebuild the coefficients if the time step changes.

```csharp
var spring = new Spring(frequency: 3, damping: 0.7f, seconds: time.DeltaSeconds);
position = spring.Follow(position, target, ref velocity);
rotation = spring.Follow(rotation, facing, ref angularVelocity);
```

Frequency is in hertz.
Damping 1 approaches the target critically, values between 0 and 1 allow overshoot, and 0 oscillates without settling.
Use a float velocity for a scalar and a Vector3 for a position or a quaternion's angular velocity in radians per second.
The closed-form update assumes a constant target over the step.

To lag one joint behind its animated world orientation, add `new SpringBone(joint, frequency: 3, damping: 0.65f)` to the pose's modifiers.
For a tail or rope, pass consecutive joint indices including the tip to a `DynamicChain`.

```csharp
var tail = new DynamicChain(rig.Skeleton, baseJoint, middleJoint, tipJoint)
{
    Gravity = new Vector3(0, -3, 0),
    Stiffness = 260,
    Damping = 15,
};
pose.Modifiers.Add(tail).Weight = 0.8f;
```

Update `pose.Modifiers.World` before each tick and call `Reset()` after teleporting.
The chain's stiffness is acceleration per unit displacement and its damping is a velocity decay rate per second.
Its Verlet simulation advances at most 0.1 seconds per tick in substeps of at most 1/120 second.
Supply world-space `BodyCapsule` values in `tail.Colliders` and update their endpoints as the body moves.
Equal endpoints describe a sphere.
Collision correction acts on particles and is approximate where constraints compete.

Use `new AdditiveMotion(joint, seed)` for small offsets over the clip.
Set `Breath` to a local translation amplitude, `Noise` to a per-axis angular amplitude, and `Lean` to the current roll in radians.
Call `Recoil(radians)` for a kick that decays over time.
Keep one instance per character.

### Procedural walking

Give `Gait` one `StepPattern` per leg with its neutral point in model space and a lift phase in [0, 1).
For two alternating groups, assign phases 0 and 0.5.
Each swing takes `SwingFraction` of `CycleSeconds` and raises the foot by `Lift` world units at its peak.

```csharp
gait.Update(ground, model, worldVelocity, time);
if (gait.HasContact(i) && Matrix4x4.Invert(model, out var inverse))
{
    var goal = Vector3.Transform(gait[i], inverse);
    pose.Reach(legs[i], goal, new ReachOptions(Pole: goal + Vector3.UnitY));
}
```

The planner probes ahead using world velocity, keeps the foot fixed between steps and retains the previous landing when a probe misses.
`Planted(i)` distinguishes stance from swing.
Reset the planner after teleporting.
Set `FOX_IK` to `spider` for the eight-legged walker on rolling terrain or `tail` for the springy Fox.
With `--debug skeleton`, call `Draw(debug)` on a spring bone, chain or gait to inspect its targets and motion.

### Looking

`pose.Look(gaze, target)` turns a chain of joints so its last joint, such as the head, looks at a point in the model's space.
Name the chain once as a `Gaze` on the rig, from the top down to the joint that looks, each under the one before:

```csharp
var gaze = new Gaze(rig, ["b_Neck_04", "b_Head_05"]);

// The butterfly in the fox's own space, at most about 60 degrees from where the clip has the head looking.
animator.Pose.Look(gaze, butterflyInModel, maxAngle: 1.1f);
```

By default the neck and head each take half the turn.
Use `new Gaze(rig, ["neck", "head"], weights: [1, 3])` to give the head three quarters.
For a moving world point, keep one `GazeTracker` per character and call `tracker.Track(pose, model, targetInWorld, dt, smoothing: 0.1f, maxAngle: 1.1f)` once per tick.
The model matrix takes the character into world space.
Smoothing is an exponential time constant in seconds.
Use zero to snap or call `tracker.Reset()` after a teleport.
Leave out joints that carry limbs, such as a four-legged animal's chest, or the legs swing with the look.
`maxAngle`, in radians, is how far the head can turn from where the clip has it looking; past that it stops at the edge.
The head looks along the way the model faces, +z, as it is in the skeleton's rest pose.
For a rig whose head isn't facing forward at rest, give its forward axis in the joint's own space, such as `new Gaze(rig, ["head"], forward: Vector3.UnitX)`.
`weight` mixes from the clip at 0 to the whole turn at 1.
Looks go on after turns and before reaches, so a hand still reaches its goal from a turned chest.
A look on the same chain replaces the last, and weight 0 takes it away.
The Fox example's head follows a butterfly this way.

### Reaching

`pose.Reach(limb, goal)` bends an arm or a leg so its end reaches a point in the model's space, after the clips, set joints and turns.
This is often called inverse kinematics (IK).
Name the limb once from the rig, upper to lower to end, with the joint that's carried to the goal if it isn't the end:

```csharp
var arm = rig.Limb("R_shoulder", "R_elbow", "R_wrist", tip: "R_sword");

// A point on the blade, in the sword joint's own units, brought to where the blow lands.
animator.Pose.Reach(arm, goalInModel, weight, point: new Vector3(80f, 0f, 0f));
```

On a humanoid, name the hand or the foot instead, and the limb is found whatever its joints are called:

```csharp
var leg = rig.Limb(HumanBone.LeftFoot);
```

By default the hand keeps the turn the clip gives it, and the elbow stays bent the way the clip bends it.
A goal out of reach straightens the limb towards it.
`weight` mixes from the clip at 0 to the goal at 1; ease it in and out around a moment read from `animator.Moves.TimeOf(action)` to land a swing on its mark.
A reach on the same limb replaces the last, weight 0 takes it away, and `Joints.Clear()` takes away turns, looks and reaches too.

Give a pole **point** on the side where the elbow should bend.
The pole, goal and desired wrist rotation all use model space.
Stretch is the extra fraction of bone length allowed for a distant goal and defaults to zero.

```csharp
pose.Reach(arm, handle, new ReachOptions(Pole: elbowHint, EndRotation: wrist, Stretch: 0.05f));

// The main hand carries the item. Match the other hand to its grip socket.
pose.Grip(offHand, socketInItem * itemInModel, pole: otherElbowHint);
```

### Longer chains

Build an `IkChain` once with consecutive joints from root to tip.
Each optional limit caps the local turn from the incoming pose in radians, one per joint excluding the tip.

```csharp
var tail = new IkChain(rig, ["base", "middle", "end", "tip"], limits: [0.4f, 0.8f, 1f]);
tail.Reach(pose, targetInModel);
```

FABRIK works backward from the target and forward from the root.
Pass `ChainSolver.Ccd` to turn each joint toward the goal starting at the tip's parent.
Both solvers stop after at most 32 passes, so tight limits or a distant goal can leave a gap.
Set `weight: 0` to release the chain.

### Foot placement

Create a `FootPlacement` per character and supply the height of each tip above its sole in model units.
Update it once per tick after advancing the animation.

```csharp
var feet = new FootPlacement(pose, "hips", new Foot(leftLeg, 0.08f), new Foot(rightLeg, 0.08f));
feet.Update(heightfield, model, dt, smoothing: 0.08f);
```

`Super.Terrain.Heightfield` implements `IGroundQuery`.
For stairs or custom ground, implement `Probe` to return the world height and upward normal under the supplied point, or false over a gap.
The lowest contact drops the pelvis, then each leg reaches its surface and the sole tilts to the normal.
Fade the weight to zero during a jump.
This handles individual contacts and leaves full-body balance to the game.

Run `$env:FOX_IK = "slope"; dotnet run --project examples/Fox` in PowerShell.
Use `steps` for stairs, `slope-off` or `steps-off` for the original stance, and `tentacle` for a procedural chain following a moving ball.
Run `Remove-Item Env:FOX_IK` to return to the normal Fox scene.

## Morph targets

A morph target, also called a blend shape, is another shape of the same mesh, such as a face with its eyes shut or its mouth smiling.
A weight says how much of the way to that shape the mesh goes: 0 not at all, 1 all the way.
Weights add up, so half a smile and a whole blink show together.

The cooker keeps the morph targets in a glTF or FBX file by name, with how each moves its vertices, their normals and their tangents.
Only the vertices a target moves are kept, so a blink costs what the eyelids do, not the whole body.
Targets of the same name on several meshes, such as `smile` on the head and the teeth, move together.

Clips play the weight curves the file gives them, and they blend as the joints do, between states and under actions.
To set a weight from the game, name the target:

```csharp
_animator.Morph("smile", 0.8f);
_animator.Morph("smile", null);   // hand it back to the clips
```

The weight stays until you set it again, in place of whatever the clips say.
An unknown name throws, listing the targets the model has, and so do the names in `rig.Skeleton.Morphs`.
`pose.Morph` does the same for a pose without an animator.

A clip with no curve for a target lets it go back to 0, so a face relaxes when a talking clip fades out.
Under a [mask](#the-controller), such a clip leaves the target alone, so a waving arm doesn't stop a smile.

A model without a skeleton takes its weights from the draw instead:

```csharp
view.Model(BuoyKey, buoy, transform, new ModelOptions
{
    Morphs = new Dictionary<string, float> { ["dented"] = 0.5f },
});
```

The shape changes before the skeleton bends it, so shadows, reflections and [motion blur](rendering.md#motion-blur) all follow.
While every weight of a mesh is 0, it's drawn as if it had no targets, at no extra cost.

`examples/Faces` is a bust that blinks in its idle clip, moves its lips in a talking clip, and smiles or frowns while you hold S or F:

![The bust from the Faces example at rest, in mid-blink and smiling](media/faces.webp)

## Ragdolls

A [ragdoll](physics.md#ragdolls) from `Super.Physics` drives the joints it simulates over everything else: the clips, set joints, turns, looks and reaches.
The animator keeps playing underneath, so a ragdoll with some `Strength` pulls towards the clip, and one switched off blends back into whatever the animator plays by then, such as a get-up.
`animator.Joint(name)` gives where a joint is as of the last tick, ragdoll and all.

## With the ECS

Give an entity a `Transform` and an `Animated`, and the world draws the rig's model in the animator's pose.
There's nothing to update and nothing more to draw:

```csharp
var fox = world.Spawn(Transform.At(position), new Animated(controller.Start(FoxState.Idle)));
```

Systems only change what it's doing, such as `world.Get<Animated>(fox).Value.Set(FoxState.Moving)`.
Add a `Model` too when you want a tint, or to draw a different model with the same rig.

To hold something in a hand, give it a `Parent` that names a bone of the character.
Its `Transform` then counts from that joint, and it follows the joint smoothly:

```csharp
world.Spawn(
    Transform.At(new Vector3(0f, 0.05f, 0f)),
    new Model(content.Model("weapons/sword.glb")),
    new Parent(fighter, Bone: "mixamorig:RightHand"));
```

A bone the rig lacks, or a bone on a parent that is neither `Animated` nor `Posed`, throws when the frame is drawn.
Destroying the character destroys the sword too.
A bone passes on its scale, including the scale the cook gives the whole model, so on a model made in centimetres the sword needs a `Transform` a hundred times bigger.
A socket doesn't.

### A pose you build yourself

When the motion is all yours, with no states to play, skip the animator and give the entity a `Posed` with your own pose.
The world draws its `Model` skinned by that pose, and the game changes the pose in `Update`:

```csharp
var pose = new AnimationPose(content.Rig("bug.glb"));
var bug = world.Spawn(Transform.At(position), new Model(pose.Rig.Model!.Value), new Posed(pose));

public void Update(GameTime time)
{
    pose.Reach(frontLeft, foothold);
}
```

A `Parent` can name one of its bones, and `world.JointMatrix` reads its joints, just as with `Animated`.
The entity needs a `Model`: without one a `Posed` draws nothing, which is right for a rig built in code that only carries children on its bones.
An entity is `Posed` or `Animated`, never both; one with both throws when the frame is drawn or a joint is read, saying to pick one.

- Clip events, root motion and ragdolls need an animator, so they stay with `Animated`.
- Set joints, looks and reaches aren't moved ahead between ticks, so a pose changed only in `Update` moves at the tick rate.
  When that shows, change the pose in `Draw` from blended values, as under [Setting joints yourself](#setting-joints-yourself).

### Sockets

A socket is a named place on a joint, such as the grip of a sword in a hand or a hat on a head.
Set it in the model's sidecar, so the offset lives with the model and not in the game's code:

```json
// fox/fox.glb.cook.json
{
  "sockets": [
    { "name": "mouth", "joint": "b_Head_05", "offset": [0.15, -0.05, 0] }
  ]
}
```

`offset` is in metres along the joint's x, y and z axes, and `rotation` turns from them, in degrees about x, y and z: z first, then x, then y.
Both are optional.
Then name the socket where you'd name a bone:

```csharp
world.Spawn(Transform.Identity, new Model(content.Model("props/stick.glb")), new Parent(fox, "mouth"));
var mouth = _animator.Joint("mouth") * transform;
```

A socket leaves out the joint's scale, so what you attach keeps its own size, and its offset is in metres however the model was scaled.
`view.Joint(animator, name)` and `rig.Joint(clip, seconds, name)` take a socket's name too.
The cook fails on a socket that names a joint the model doesn't have, that has a joint's name, or that has another socket's name.
The Fox example carries a stick in its mouth this way.

## Limits

- A model can have up to 256 joints, and a frame can draw up to 16,384 bones. Models past that in one frame are drawn in their bind pose.
- The pose given to `view.Model` must come from the model's own rig, and the model must have been cooked with a skeleton.
- [Motion blur](rendering.md#motion-blur) streaks a limb in a straight line from where it was last frame, not along the arc it swings through, so a very fast swing streaks a little short of its curve.
- A `MeshMask` saves triangles, not bones, so it doesn't make a model cheaper to animate.
- Clips are sampled at 30 frames a second when imported, and blended linearly between frames.
- Weight curves are kept only for a model with a skeleton. A model with none needs its weights set by the game, and the cook warns when its file has such curves.
- The weights a file gives its targets at rest are ignored. Every target starts at 0.
- A weight you set takes hold on the next frame drawn. It isn't blended between ticks, so ease it over a few ticks.
- [Inertial transitions](#the-controller) smooth the joints, not the weights, which jump to the new state's.
- A weight below 0 or above 1 works, but the mesh is culled by how far its targets reach at 1, so a shape pushed well past that can vanish at the edge of the screen.
- A model without a skeleton takes no decals, and is left out of light probes and ray tracing, while any of its weights isn't 0, as skinned characters are.
- A model drawn with `Static` or its own `Levels` can't take `Morphs`.
- Only humanoids are retargeted. Clips for a quadruped or a creature play only on the skeleton they were made for, or one with the same joint names.
- Retargeted feet are only planted with `"feet": "planted"`, and only as far as the legs reach. They follow the clip's flat ground, not the game's: use [foot placement](#foot-placement) on slopes and steps.
- Retargeting takes each bone's turn from the clip file's rest pose. A clip file whose rest is one of the animation's frames rather than a standing pose plays bent the other way.
- A retargeted hand doesn't reach the same spot as the clip's, so two hands on one sword, or a hand on a wall, drift apart on a character with other arm lengths.
- A clip is retargeted when it's cooked into a model. Two models can't share one cooked clip library; each cooks the clips it lists.
- Clips can be marked as turning for root motion only in code, not in the import settings.
- A look shares its turn evenly along the chain. It can't give one joint more than another, or limit a joint on its own.
- A look's largest turn is one angle all round, so it can't let a head turn further sideways than up and down.
- A look doesn't ease towards its target. Move the target smoothly, or the head snaps to it.
- Sockets can be set only in the sidecar, not from code.
- A socket leaves out all of its joint's scale, so a joint that a clip squashes or stretches doesn't squash what's attached.
- Blends keep their clips in step by phase, not by markers such as a left foot down.
- An event's sound plays once, where the joint was on that tick. It doesn't follow the joint while it plays, and it can't be held for as long as a window is open.
