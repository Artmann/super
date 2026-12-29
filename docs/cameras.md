# Cameras and clicking

This page covers placing a camera, moving it with the built-in camera helpers, and turning a mouse click into a place in the world.

A camera is an entity in the world, and `world.Spawn(new Camera(position, target))` is all a fixed camera needs.
A `Camera` is a plain value: a position, a target, a field of view and, optionally, a `Size`, a `Shift` and a `WideAs`.

## A camera entity

A camera is an entity in the [world](ecs.md), like everything it shows.
The world takes each frame from it before your `Draw` runs, so you don't need to set `view.Camera` yourself:

```csharp
var camera = world.Spawn(new Camera(new Vector3(0, 12, 12), Vector3.Zero));
```

Move the camera in `Update` and the world blends it between ticks, like any moving entity, so it's smooth at any frame rate.
A [camera helper](#camera-helpers) drives one by writing its `Current` each tick:

```csharp
public void Update(GameTime time)
{
    follow.Update(player.Position, time.TickSeconds);
    world.Get<Camera>(camera) = follow.Current;
}
```

To cut instead of swinging, such as between rooms, place the camera with `world.Teleport(camera, newCamera)`.

When several entities have a `Camera`, the newest one is used.
Remove its `Camera` or destroy it and the one before it is used again, so a close-up can come and go over the main camera.
Give a camera a `Parent` and it rides along: its position and target count from the parent, so a camera on a car follows the car.
A camera with `DrawsTo` draws into a [picture](#picture-cameras) instead and is never the one used for the window.

`world.ActiveCamera()` gives the camera in use, or null when there is none.
Pass it to `input.Mouse.Ray` to click with the camera the player sees.
A `view.Camera` set in `Draw` still wins over the world's, and a [cutscene](cutscenes.md) wins over both.

## Clicking on things

Input can only be read in `Update`, so that's where a click turns into a place in the world.
Make a ray through the cursor with the camera the player sees:

```csharp
public void Load() => world.Spawn(new Camera(new Vector3(0, 12, 12), Vector3.Zero));

public void Update(GameTime time)
{
    if (input.Pressed(MouseButton.Left) && !input.Mouse.OverUi && world.ActiveCamera() is { } camera)
    {
        var ray = input.Mouse.Ray(camera);

        // A tile: where the line through the cursor meets the ground.
        if (ray.Ground() is { } spot)
        {
            selectedTile = map.TileAt(spot);
        }

        // A colonist: the nearest one the line goes through.
        float nearest = float.MaxValue;
        foreach (var colonist in colonists)
        {
            if (ray.HitsBall(colonist.Position, 0.5f) is { } distance && distance < nearest)
            {
                nearest = distance;
                selected = colonist.Id;
            }
        }
    }
}
```

| Call | Gives |
| --- | --- |
| `ray.Ground(height)` | The point where the ray meets a flat plane at that height, or `null` |
| `ray.HitsBall(center, radius)` | The distance along the ray, or `null` on a miss |
| `ray.HitsBox(min, max)` | The distance along the ray to a box lined up with the axes, or `null` |
| `camera.Ray(pixel, screen)` | A ray through any pixel, without `Input` |
| `camera.Pixel(point, screen)` | Where a point in the world shows on screen, in pixels from the top left, or `null` when it's behind the camera. Use it to pin a marker over something |

Super doesn't search your objects for you, since only your game knows what can be clicked.
These calls test simple shapes, not a model's triangles.
With the ECS, give entities a `Collider` and [`Super.Physics`](physics.md) finds the nearest one for you.
Give them their [model's own shape](physics.md#model-shapes) and it finds the triangle under the cursor.
To drag the camera with the mouse, start and end the drag in `Update`, but place the camera in `Draw` from `view.Pointer`, the cursor as the frame starts.
`input.Mouse.Position` changes only on a tick, so a camera placed from it trails the hand.
`input.Mouse.OverUi` is true while the cursor is over the [interface](interfaces.md#the-mouse), so your game can leave those clicks alone.

## Is it in view?

A camera can tell you whether something is inside its picture, so a guard's camera can spot the player or an enemy can wait until it's on screen.
The calls are plain maths on the `Camera`, so they work in `Update` and in headless tests.
Like `camera.Pixel`, they take the screen's size, since the view's shape depends on it.

```csharp
if (world.InView(securityCamera, player, screen, radius: 0.5f))
{
    alarm.Raise();
}
```

`world.InView(camera, entity, screen, radius)` asks a camera entity about another entity, with both placed by their `Transform` and `Parent` as they stand on this tick.
It tests a ball of that radius round the entity's place, so pass roughly half the thing's size; zero asks about its origin alone.
The camera can be any entity with a `Camera`, not only the one the frame is taken from, and `world.CameraOf(entity)` gives that camera placed in the world.

| Call | Gives |
| --- | --- |
| `camera.CanSee(point, screen)` | Whether a point is inside the picture |
| `camera.CanSee(center, radius, screen)` | Whether any of a ball is inside the picture |
| `camera.CanSee(min, max, screen)` | Whether any of a box lined up with the axes is inside the picture |
| `camera.ScreenBox(center, radius, screen)` | The square a ball covers on screen, in pixels from the top left, or `null` when it's out of view. Use it to put a frame round something |
| `camera.PixelsAcross(center, radius, screen)` | How many pixels wide a ball shows, to tell when something is too small to matter |
| `camera.Facing(point)` | The angle in radians between where the camera looks and a point, for a cone of sight narrower than the picture |

The ball and box tests err towards seen: one just past a corner of the view can still count.
`ScreenBox` isn't cut off at the screen's edges, and a ball the camera is inside covers the whole screen.

None of these know about walls.
For "the guard has a clear line to the player", test the view first and then cast a [physics](physics.md) ray between the two.

## Camera helpers

Seven helpers cover the usual kinds of game.
They all work the same way, through the `CameraRig` base class: keep one in your game, step it once a tick in `Update`, and write its `Current` to a [camera entity](#a-camera-entity).
`Current` is the camera as of the last tick, which is the one to pass to `input.Mouse.Ray`.
If you draw by hand, `view.Camera(rig.At(view.Blend))` gives the same smooth blend.

| Helper | For |
| --- | --- |
| `OrbitCamera` | Circling a target, as in a strategy game or model viewer |
| `FollowCamera` | Trailing behind a target with some lag |
| `BoomCamera` | Third person, on an arm that shortens when a wall is in the way |
| `FirstPersonCamera` | Looking out from the eyes |
| `FlyCamera` | Flying freely, to look round a level or for a spectator |
| `TopDownCamera` | Looking straight down, orthographic |
| `IsometricCamera` | The true isometric angle, orthographic, turning by quarter turns |

To skip all of that, spawn the camera entity with `OnRig` and name the entity it follows:

```csharp
readonly BoomCamera boom = new() { Length = 6f };

public void Load() => world.Spawn(new OnRig(boom) { Target = player });

public void Update(GameTime time) => boom.Turn(input.Mouse.Delta * 0.005f);
```

Each tick, in the `Rigs` phase after everything else has moved, the rig follows where the target is in the world, and the world copies the rig's `Current` to the entity.
A `BoomCamera` also shortens its arm at walls when the game has an `ICameraObstacles`, which [`Super.Physics`](#third-person) registers.
The rig follows by the game's time, so it holds still while `time.Scale` is 0; set `KeepsRealTime` on the rig to keep it moving.
Once the target is destroyed the rig stays where it is.

Without a `Target`, the world still copies `Current`, and your game steps the rig:

```csharp
readonly FollowCamera follow = new();

public void Load()
{
    follow.Update(player.Position, 0f);                 // put it in place first
    world.Spawn(new OnRig(follow));
}

public void Update(GameTime time) => follow.Update(player.Position, time.TickSeconds);
```

Stepping it yourself is also how you follow something that isn't an entity, or read `Current` in the same `Update`.
A rig you update in a tick is left as you put it that tick, even with a `Target`, and an `OnRig` entity with `ByHand` is never stepped for you.

Update the rig once before spawning it, as above, or the first frame shows a plain camera looking at the middle of the world.
Write `Current` yourself when you want to change it on the way, such as to add a shake.

The first update puts a camera straight in place.
If its target teleports, call `Jump()` so the camera doesn't slide across the map.
The same goes when you set a rig's `Center`, `Size` or turn yourself, such as to show a building the player picked.
In a test, that makes the camera arrive in one tick instead of waiting for the lag to settle:

```csharp
run.Game.Camera.Rig.Center = new Vector3(40, 0, -12);
run.Game.Camera.Rig.Jump();
run.Ticks(1);                                            // the camera is there now
```

### A rig in a scene file

A [scene file](ecs.md#scene-files) puts a camera on a rig with `onRig`.
The rig says its `kind`, which is `boom`, `firstPerson`, `orbit`, `follow`, `topDown`, `isometric` or `fly`, and then any of that rig's properties, named as in code but starting with a small letter.
Angles are in degrees, and a property left out keeps the rig's own default:

```json
"camera": {
  "onRig": {
    "rig": { "kind": "boom", "length": 5, "pitch": 20, "pivot": [0, 1.4, 0] },
    "target": "yard/player"
  }
}
```

`target` is the path of the entity to follow, and with it the rig steps itself each tick.
To turn or zoom it from input, read the rig back in code with `world.Get<OnRig>(camera).Rig` and set its properties.
A kind or a property the rig doesn't have is a mistake that lists the ones there are.

### A rig of your own

When no helper fits, derive from `CameraRig` and call `ShowNext` with the camera for this tick.
The rig then blends, cuts after `Jump()` and works with `OnRig` like the built-in ones.
`CameraTurn` has the sums the helpers are made from, so yours turns and walks the same way:

```csharp
sealed class PoleCamera : CameraRig
{
    public float Yaw { get; set; }

    public void Update(Vector3 target, float length) =>
        ShowNext(new Camera(target + CameraTurn.Behind(Yaw, 0.4f) * length, target));

    // So new OnRig(pole) { Target = player } steps it for you.
    protected override void Follow(Vector3 target, float seconds, ICameraObstacles? obstacles) => Update(target, 5f);
}
```

Override `Follow` to let an `OnRig` with a `Target` step your rig; without it, a target does nothing and you call `Update` yourself.

| `CameraTurn` | Gives |
| --- | --- |
| `Behind(yaw, pitch)` | The way from a target out to a camera turned by these angles |
| `Right(yaw)`, `Ahead(yaw)` | Level ground to the right of, and ahead of, a camera turned this way |
| `Walk(yaw, stick)` | A stick as a direction on the ground, so forward goes where the camera faces |
| `Remaining(seconds, lag)` | What's left of a gap after this many seconds, for trailing something with a lag |
| `PitchLimit`, `ZoomStep` | How far a helper pitches, and what a wheel notch multiplies its distance by |

### Orbit and follow

```csharp
readonly OrbitCamera orbit = new() { Distance = 12f };
readonly FollowCamera follow = new() { Offset = new Vector3(0, 8, 10), Lag = 0.2f };

public void Update(GameTime time)
{
    // Yaw, Pitch, Distance and its limits can also be set directly.
    orbit.Turn(input.Mouse.Delta * 0.005f);
    orbit.Zoom(input.Mouse.Scroll);
    orbit.Update(tower.Position);

    // Lag is about how many seconds behind the target it stays.
    follow.Update(player.Position, time.TickSeconds);
    world.Get<Camera>(camera) = follow.Current;
}
```

### Third person

`BoomCamera` sits on an arm behind the character.
Super doesn't know your walls, so you test the arm against them and pass in how far along it you hit something:

```csharp
readonly BoomCamera boom = new() { Length = 6f, Shoulder = 0.5f };

public void Update(GameTime time)
{
    boom.Turn(input.Mouse.Delta * 0.005f);
    boom.Zoom(input.Mouse.Scroll);
    var walk = boom.Walk(actions.Vector(Control.Move));

    var arm = boom.Arm(player.Position);
    boom.Update(player.Position, time.TickSeconds, blockedAt: arm.HitsBox(wall.Min, wall.Max));
}
```

The arm pulls in at once, so the camera never shows the inside of a wall, and eases back out once the way is clear.
With several walls, pass the nearest hit.
With [`Super.Physics`](physics.md#queries), a shape cast tests every wall at once, and a ball also keeps the camera's near plane out of them:

```csharp
var blocked = physics.Queries.ShapeCast(Collider.Ball(0.3f), arm.Origin, arm.Direction, reach: boom.Length, layers: Walls);
boom.Update(player.Position, time.TickSeconds, blockedAt: blocked?.Distance);
```

`AddSuperPhysics` also registers an `ICameraObstacles`, which does that cast for you.
Ask for one in your constructor:

```csharp
boom.Update(player.Position, time.TickSeconds, blockedAt: obstacles.Distance(arm, boom.Length));
```

It stops at every collider that can't be pushed, so the player's own character and a dynamic crate don't pull the camera in.
A game with walls that aren't colliders can register an `ICameraObstacles` of its own.

`Walk` turns a stick into a direction on the ground, so forward goes where the camera faces.

### First person

```csharp
readonly FirstPersonCamera eyes = new();

public void Load() => input.Mouse.Locked = true;

public void Update(GameTime time)
{
    eyes.Turn(input.Mouse.Delta * 0.003f);
    var walk = eyes.Walk(actions.Vector(Control.Move));
    eyes.Update(player.Position);
}
```

`FirstPersonCamera` looks out from `EyeHeight` above the feet.
`Walk` stays level wherever you look, so looking up doesn't slow you down.

### Flying

```csharp
readonly FlyCamera fly = new() { Position = new Vector3(0, 10, 0) };

public void Update(GameTime time)
{
    fly.Turn(input.Mouse.Delta * 0.003f);

    // Metres a second: x to the right, y up, z ahead. Right and ahead stay level wherever it looks.
    var move = actions.Vector(Control.Move);
    fly.Move(new Vector3(move.X, actions.Value(Control.Rise), move.Y) * 8f, time.TickSeconds);

    fly.Update();
}
```

`Move` and `Update` are apart so the game can set `Position` between them, such as to keep the camera above the ground.
`LooksAhead` is how far ahead the camera's target sits, which is where shadows are sharpest.

### Top-down and isometric

Both are orthographic, and zooming changes `Size`:

```csharp
readonly IsometricCamera iso = new() { Size = 24f };

public void Update(GameTime time)
{
    iso.Zoom(input.Mouse.Scroll);

    // Pan by a step, or follow something with iso.Update(player.Position, seconds).
    iso.Pan(actions.Vector(Control.Move) * 20f * time.TickSeconds);
    iso.Update(time.TickSeconds);

    if (input.Pressed(Key.Q))
    {
        iso.Turn(1);
    }
}
```

`Lag` eases the view towards a followed centre, a zoom or a turn.
`Pan` moves the view at once, so a camera steered with keys doesn't trail them.
Pan or follow in a tick, not both: following sets `Center` again, so the view would jump by the pan and then ease back.

`Turn` moves an isometric camera round by quarter turns.
A top-down camera can't rotate.
For a top-down view with perspective, use `FollowCamera` with an `Offset` straight up.

## Orthographic cameras

A camera is perspective unless you say otherwise.
An orthographic camera has no perspective, so things keep their size however far away they are.
You give it how many world units the screen shows from bottom to top:

```csharp
var flat = Camera.Orthographic(new Vector3(0, 20, 20), Vector3.Zero, size: 30f);
```

Shadows get softer as you zoom out, because they're spread to cover the whole screen.

For an oblique view, set `Shear` on an orthographic camera.
Its two parts are how far the picture slides sideways and up for each world unit beyond the target, which stays in place.
Clicking, screen positions and culling all use the slanted view.

```csharp
var oblique = Camera.Orthographic(new Vector3(0, 0, 15), Vector3.Zero, size: 8f)
    with { Shear = new Vector2(0.25f, 0.5f) };
```

Sun shadows still cover a circle round the target, so they can run out where the shear shows ground far from it.
Planar reflections need a perspective camera.

An orthographic view reaches 10,000 units past the camera, and its depth is spread evenly over that, so surfaces less than about a millimetre apart can flicker through each other.
Set `Reach` shorter to tell apart layers that lie closer together, such as decals stacked on a floor.
It counts from the camera's position, so it must cover the distance to everything shown: a camera 40 units from its target over a scene 100 units deep needs about `Reach = 150f`.
The overhead rigs stand 500 units back and keep the default.

## Shifted cameras

`Shift` slides the picture without turning the camera, in half screens, and works with either kind of camera.
Use it to keep a character in the middle of the space left beside a side panel:

```csharp
var beside = camera with { Shift = new Vector2(0.5f, 0f) };
```

Clicking still works, because `input.Mouse.Ray` asks the camera.

## Tall screens

The field of view is the angle from top to bottom, so a narrower screen shows less from side to side.
A game made for a widescreen window loses its sides when it's recorded as a vertical video with `--size 1080x1920`.
Set `WideAs` to the shape the game was made for, and on a narrower screen the view grows taller instead:

```csharp
var camera = new Camera(eye, target) { WideAs = 16f / 9f };
var orbit = new OrbitCamera { WideAs = 16f / 9f };
```

An upright screen then shows everything a widescreen one shows from side to side, with more above and below.

![The Forest example at 1080x1920. On the left, the camera as it was made for widescreen, cut off at the sides. On the right, with WideAs = 16/9 and --ui-scale 2.5.](media/tall-screens.webp)

On a screen as wide as `WideAs` or wider, nothing changes.
It works with orthographic cameras too, where it grows `Size`, and every camera helper has the setting.
It's off unless you set it.

## Picture cameras

A camera can draw into a picture of its own in place of the window.
Show the picture on a surface for a security monitor or a rear-view mirror, or in the interface for a portrait or a map.

Make the picture with `content.Picture(width, height)`, in pixels, and give a camera a `DrawsTo` with it:

```csharp
CameraPicture feed = content.Picture(512, 288);

world.Spawn(new Camera(new Vector3(4, 3, -2), new Vector3(0, 1, 0)), new DrawsTo(feed));
```

The camera is an entity like the window's, so it follows its `Transform` and its `Parent` and blends between ticks.
The picture's shape sets the view's shape, so a wide picture gives a wide view whatever the window's size.
A camera with `DrawsTo` is never the window's camera, and `world.ActiveCamera()` passes it over.
A [scene file](ecs.md#scene-files) writes it as `"drawsTo": { "picture": [256, 256] }`, which makes a picture of that size.

To show the picture in the world, put `feed.Texture` in a surface's `EmissiveTexture`, so the screen glows with it and shows in a dark room:

```csharp
var screen = new Surface { Color = Vector3.Zero, Roughness = 0.2f, EmissiveTexture = feed.Texture };
world.Spawn(Transform.At(new Vector3(0, 2, 5)), new Model(content.Mesh(Shapes.Quad(new Vector2(1.6f, 0.9f), screen))));
```

`feed.Texture` works wherever a texture does, so `ColorTexture` gives a picture that is lit like a painting instead.
To show it in the [interface](interfaces.md), use `feed.Image` as you would any image:

```csharp
new Image(feed.Image, ImageFit.Contain).Frame(256f, 144f)
```

The picture is drawn each frame before the window's, so a screen shows this frame's.
A screen its own camera can see shows the frame before, so it repeats into itself like a monitor filming itself.
The picture is black until its camera first draws.

Give the camera a `Hidden` to stop it, and the picture keeps what it last showed.
When two cameras draw into one picture, the one told last wins, as with the window's.
`content.Unload(feed)` frees the picture once no mesh's surface names it, and a camera still told to draw into it then draws nothing.

A picture draws what the window's [graphics settings](rendering.md) draw: glass, particles, decals, ambient occlusion, bounced light, reflections, anti-aliasing, bloom and the rest.
It never has volumetric fog, fog volumes, volumetric clouds, depth of field, planar reflections, lens flare or the underwater look.
Each picture a camera draws costs about what a small window would, so keep them as small as they show and hide the cameras nobody is looking at.

`Quality` draws less in a picture than the window does, for a small screen or many of them:

```csharp
new DrawsTo(feed) { Quality = PictureQuality.Low }
```

| Quality | What the picture leaves out |
| --- | --- |
| `High` | Nothing the window draws. The default |
| `Medium` | Bounced light, reflections, soft shadow edges and the finest ambient occlusion |
| `Low` | Medium, and ambient occlusion, contact shadows and light bounced inside rough metal |
| `Lowest` | Low, and anti-aliasing, glow, lamp shadows and light through skin |

A picture is graded with the game's grade and paint, without the vignette, grain and screen effects such as a fade, which belong to the window.
The window's [look](rendering.md#looks) stays with the window.
`Look` gives the picture one of its own, laid over the game's grade, such as the grey-green, grainy feed of `Looks.SecurityCamera`:

```csharp
new DrawsTo(feed) { Look = Looks.SecurityCamera }
```

A look's `Light` changes the scene's sun and sky, so a picture leaves that part out.

A picture doesn't have to be drawn every frame.
`Every` draws it once every so many frames, and cameras with the same `Every` take turns, so four monitors drawn every fourth frame cost one picture a frame.
`OnDemand` draws it once, then only when you call `world.Redraw(camera)`, for a portrait or an item that only changes when the game says so:

```csharp
var portrait = world.Spawn(new Camera(new Vector3(0, 1.6f, 1), new Vector3(0, 1.5f, 0)), new DrawsTo(face) { OnDemand = true });

// Later, after the hero changes hats:
world.Redraw(portrait);
```

A picture between draws keeps what it last showed and costs nothing.
It has no anti-aliasing, which leans on the frame before.

At most four cameras draw pictures in one frame, or the number in the [graphics setting](rendering.md) `Drawing.PictureCameras`.
When more are due, the ones that have waited longest go first and the rest wait a frame.

Not yet:

- Skipping a picture nobody can see, such as a monitor behind the player. Hide its camera, or draw it `OnDemand`, until the player is near.
- [Simulated particles](views.md#simulated-particles) show in a picture where they were a frame ago, and overlap in the order the window's camera sees them.
- Placed models, and particles drawn as models, don't show in a picture.
- A picture is shadowed by the sun as far as the window's shadows reach, and by lamps only where the window sees them too. Light probes, reflection probes and grass follow the window's camera as well.
- Scan lines and other screen effects in a picture's own look.
- A screen showing a picture is exposed, bloomed and graded again by the window, so it looks a little different from the picture in the interface.
- A see-through background, for a portrait over the interface.
- Picture cameras need a [world](ecs.md): a game that only fills the `view` has none.
- A picture can't be a layer of a texture array, and `feed.Image.ReadPixels()` throws.
- Making a picture waits for the GPU, so make them while loading. Each has its own full set of targets and pipelines.
- The trace debug view draws no pictures.

## What each camera draws

Every camera draws every model it can see, unless you tell it otherwise.
Layers split the world between cameras, such as a minimap camera that draws markers the player's camera leaves out.
Name your layers with an enum, each value from 0 to 31, and put an entity on some with `Layers`:

```csharp
enum Layer { World = 0, Minimap = 1, FirstPerson = 2 }

world.Spawn(Transform.At(outpost), new Model(marker), Layers.Of(Layer.Minimap));
world.Spawn(new Camera(new Vector3(0, 80, 0), Vector3.Zero) { Layers = Layers.Of(Layer.Minimap) }, new DrawsTo(map) { NoParticles = true, NoDecals = true });
world.Spawn(new Camera(eye, target) { Layers = Layers.Of(Layer.World, Layer.FirstPerson) });
```

A camera draws a model when they share a layer, or when either has none, so a model with no `Layers` shows in every camera and a camera with none draws everything.
`ModelOptions.Layers` does the same for a model drawn with `view.Model`, and a camera helper such as `FollowCamera` hands its `Layers` to every camera it makes.
Particles and decals are on no layer, so every camera draws them. `NoParticles` and `NoDecals` on a `DrawsTo` leave them out of its picture.
Layers decide what a camera draws, not what lights the scene: a model a camera leaves out still casts its shadow and shows in reflections there.

A model only for pictures, such as the hero's face in a portrait or an item turning in the inventory, gets a `StudioSubject`:

```csharp
world.Spawn(Transform.At(new Vector3(0, -500, 0)), new Model(sword), new StudioSubject());
world.Spawn(new Camera(new Vector3(0, -499.5f, 1.5f), new Vector3(0, -500, 0)), new DrawsTo(slot) { OnDemand = true });
```

The window never draws it, it casts no shadow, and it stays out of bakes and light probes, so set it far from the level and give it light of its own.
Every picture camera that can see it draws it, so keep studio subjects apart, or put each on a layer of its own.

`AlwaysDrawn` keeps a model drawn by every camera wherever it is and however small, for something culling must never drop, such as a model whose shader moves it far from its bounds.
It costs a draw in every view each frame, so keep it for the few things that need it.
`ModelOptions.AlwaysDrawn` and `ModelOptions.StudioSubject` do the same for `view.Model`.
`Hidden` still hides an entity from every camera.

Cameras also leave out models too small to see, those that would cover less than a pixel across.
The [graphics settings](rendering.md) `Drawing.SmallestPixels` and `Drawing.SizeCulling` change that.
A model can ask to be left out sooner with a [visibility range](rendering.md#visibility-ranges) of its own.

Not yet:

- A camera can't tell you whether it drew an entity last frame. Use `world.InView` and a physics ray.
- A [ghost](ecs.md) is on no layer, so every camera draws it.
- A [cutscene](cutscenes.md) shot has no layers, so it draws everything.
- A studio subject has no light of its own yet: it's lit by the scene's sun, sky and lamps where it stands.

## Limits

- A camera can't roll.
- Off-centre views are only a shift, so head tracking and tiled displays aren't possible yet.
- Underwater views are wrong under an orthographic camera.
