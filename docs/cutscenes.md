# Cutscenes

A cutscene is a short film made of the game itself.
You line up shots, each a camera move, add moments when something happens, such as a character drawing a bow, and mark stretches of slow motion.
The `Director` plays it: while it runs, it holds the camera and the time scale, and when it ends both go back to the game.

The game keeps running underneath.
Characters animate, arrows fly and dummies wobble in `Update` as they always do; the cutscene only says where the camera is and nudges the story along.
`examples/Archer` is a 17-second film made this way.

```csharp
public sealed class MyGame(Director director) : IGame
{
    public void Load()
    {
        director.Play(new Cutscene()
            .Then(Shot.Move(3f,
                new Camera(new Vector3(0f, 8f, -12f), Vector3.Zero, 0.8f),
                new Camera(new Vector3(0f, 1.6f, -3f), new Vector3(0f, 1.4f, 0f), 0.6f)))
            .At(1.5f, () => hero.Animator.Moves.Play(Move.Wave))
            .Then(Shot.Orbit(4f, () => hero.Position,
                new OrbitPath(Radius: 3f, Height: 0.5f, FromAngle: 0f, ToAngle: MathF.PI),
                look: new Vector3(0f, 1.4f, 0f)))
            .Slow(4f, 6f, 0.25f));
    }
}
```

Ask for the `Director` in your game's constructor, like any other service.

## Shots

`Then` adds a shot after the last one.
Moving from one shot to the next is a cut, unless `Then(shot, transition)` gives it a fade, dissolve, wipe, iris or blend; see [Transitions](transitions.md#in-cutscenes).
The cutscene lasts as long as its shots end to end.

| Shot | What it does |
| --- | --- |
| `Shot.Hold(seconds, camera)` | A camera that doesn't move |
| `Shot.Move(seconds, from, to, easing)` | Moves from one camera to another: a crane when it rises, a dolly when it rolls in, a pan when only the target moves |
| `Shot.Track(seconds, subject, from, to, look, fieldOfView, easing)` | Rides along with something, sliding from one offset to another while looking at a point above it |
| `Shot.Orbit(seconds, subject, path, look, fieldOfView, easing)` | Circles something along an `OrbitPath(Radius, Height, FromAngle, ToAngle)` |
| `Shot.Along(seconds, rail, subject, look, fieldOfView, easing)` | Rides a [spline](splines.md) from its start to its end at an even speed, looking ahead along it or at the subject |
| `Shot.Custom(seconds, camera, easing)` | Any move: your function gets a `ShotTime` and gives a camera |

A subject is a function, such as `() => hero.Position`.
It's asked every tick, so the camera keeps up with a character as it runs.
Track offsets are in world directions, not the subject's.
Orbit angles are in radians, where 0 looks from +z and a quarter turn looks from +x.

`ShotTime` has `Amount`, how far through the shot from 0 to 1 after easing, and `Seconds`, the time since the shot began.
A custom shot can ride an arrow, cut between two dummies, or swing round a character the short way:

```csharp
.Then(Shot.Custom(2f, _ => BehindArrow(game.LastArrow)))
.Then(Shot.Custom(5f, time => Camera.Lerp(close, wide, time.Amount), Easing.InOut))
```

### Easing

Easing shapes the speed of a move.
`Linear` keeps the same speed all the way.
`In` starts slow, `Out` slows to a stop, and `InOut` does both, like a camera on a crane.
Moves, tracks, orbits and rides along a spline ease `InOut` by default; holds and custom shots are `Linear`.
Any other easing works too, such as `SineInOut` for a gentler move or `BackOut` for one that goes a little past and settles; [Tweens and curves](tweens.md) lists them all.
A custom shot can use `Ease.Apply(easing, amount)` or a `Curve`, as in `curve.Sample(time.Amount)`, to shape its own move.

### Focus

`Focus(subject, aperture, focalLength)` keeps a subject sharp through the shot, with [depth of field](rendering.md#focus) blurring what's nearer and further.
`PullFocus(at, seconds, subject, easing)` moves the focus to another subject partway through, the way a focus puller on a film set does.

```csharp
.Then(Shot.Move(1.5f, behindHer, overHerShoulder, 0.6f)
    .Focus(() => erika.Position + Chest, aperture: 2f, focalLength: 50f)
    .PullFocus(at: 0.6f, seconds: 0.7f, () => dummy.Target))
```

The focus distance is how far the subject is along the way the camera looks, so a subject at the edge of the picture is as sharp as one in the middle at the same depth.
It's asked every tick, like any subject, so the focus follows someone walking towards the camera.
A pull eases `InOut` by default and moves evenly in dioptres, one over the distance, as a lens's focus ring does: it moves quickly through the near distances and slowly through the far ones.
A subject behind the camera is held just in front of the lens.
A shot can have several pulls, each starting when it says and from wherever the focus is then.

The next shot starts with its own focus at once, after a cut or a [transition](transitions.md#in-cutscenes).
A shot without a focus leaves the game's own lens, and when the cutscene ends the game's own lens comes back.
`Focus` refuses an aperture that isn't above 0 and a negative focal length, and `PullFocus` refuses a pull that starts before the shot, lasts no time or ends after the shot, with a message that names the value.
`PullFocus` without a `Focus` first throws `InvalidOperationException`.

![The Archer film's second shot, first focused on Erika in front with the dummies soft behind her, then pulled to the dummy she's aiming at, with her shoulder soft in front](media/focus-pull-archer.webp)

### Motion blur

`MotionBlur(shutterAngle, objectsOnly)` opens the shot's own shutter for [motion blur](rendering.md#motion-blur), whatever the game's lens has.
A wide shutter smears a fast pan or an arrow in flight, and a narrow one keeps a fight crisp.

```csharp
.Then(Shot.Move(0.8f, overHerShoulder, alongTheArrow).MotionBlur(360f))
.Then(Shot.Hold(2f, onTheDummy).MotionBlur(0f))
```

360 streaks a thing over all the distance it moves in a frame, 180 over half, as film is shot.
0 closes the shutter, so the shot has no motion blur at all, and `objectsOnly: true` keeps the camera's own move sharp.
A shot without one keeps the game's own motion blur, and when the cutscene ends the game's comes back.
The frame after a cut, or after a fade, dissolve, wipe or iris, has no streaks, since the camera jumped rather than moved, while a blend keeps them.
`MotionBlur` refuses a shutter angle outside 0 to 360, with a message that names the value.
[`Graphics.Picture.MotionBlur`](rendering.md#graphics-settings) off still wins, so a player who turned it off never sees it.

### A shot's camera without playing it

`shot.CameraAt(seconds)` gives the camera that far into a shot, and `cutscene.CameraAt(seconds)` the camera at a moment of the whole cutscene.
Both are worked out from the time alone, so a game can use a cutscene as a camera path and never give it to the director:

```csharp
readonly Cutscene tour = new Cutscene()
    .Then(Shot.Hold(6f, overview))
    .Then(Shot.Move(3f, overview, doorway));

public void Update(GameTime time) =>
    world.Get<Camera>(camera) = tour.CameraAt(time.TotalSeconds % tour.Seconds);   // starts again at its end
```

Moments, slow motion, focus and transitions belong to the director, and sampling skips them.

## Moments

`At(seconds, action)` runs something at a moment, counted from the start of the cutscene.
It runs just before that tick's `Update`, so the game sees it at once.
Moments that share a tick run in the order they were added.
A moment can be anywhere in the cutscene; it needn't line up with a shot.

## Slow motion

`Slow(from, to, scale, ramp)` slows the world to `scale` between two moments, easing in and out over `ramp` seconds (0.25 by default) at each end so it doesn't jolt.
It sets [`GameTime.Scale`](getting-started.md#a-first-game), so anything moved by `DeltaSeconds` slows, and so do animators.

The cutscene's own clock counts real time.
Shots keep their pace and moments keep their place while the world runs slow, so a two-second shot of an arrow in slow motion is still two seconds long on screen.

## The director

| Member | What it does |
| --- | --- |
| `Play(cutscene)` | Starts a cutscene from its beginning on the next tick, ending any that's playing |
| `Stop()` | Ends it now, giving back the camera and the time scale |
| `IsPlaying` | Whether a cutscene is playing |
| `Playing` | The cutscene playing, or null |
| `Seconds` | How far into it, in real seconds |

While a cutscene plays, the director's camera wins over the game's own.
Keep setting your camera anyway: it's the one the game shows once the film ends, so the last shot can land on it without a jump.
When the cutscene ends, the time scale goes back to what it was when it started.

## Recording one

[`--record`](command-line.md) captures the renderer's own frames, so a cutscene recorded twice comes out the same:

```
dotnet run -c Release --project examples/Archer -- --record out/clearing.mp4 --seconds 18
```

To review a film quickly, record at a low frame rate and tile the frames into contact sheets, so one picture shows a few seconds:

```
dotnet run -c Release --project examples/Archer -- --record out/draft.mp4 --seconds 18 --fps 5
ffmpeg -i out/draft.mp4 -vf "scale=400:-1,tile=4x4" out/sheet-%02d.png
```

## Limits

- The camera can't roll, so there are no dutch angles.
- A [focus](#focus) only follows a subject. There's no rack between fixed distances, and no automatic focus on whatever is in the middle of the picture.
- A cutscene is code. There's no timeline editor and no file format for one.
