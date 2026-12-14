# Split screen

A split screen shows a second camera on the right of the screen beside the game's own camera on the left, with a line between them.
It slides in from the right edge and back out again, so a game can cut away to what's happening somewhere else, such as a rival's base, a trap going off or the other end of a rope, and then return.
Everything is drawn by the same renderer, with the same lights, sky and models, so both halves are live.

The [Transitions example](../examples/Transitions) shows it: press 7 to open and close it.

```
dotnet run -c Release --project examples/Transitions -- --script split --ticks 100 --screenshot split.png
```

## In play

Ask for the `SplitScreen` service in your game's constructor, then open it on a second camera:

```csharp
public sealed class MyGame(SplitScreen split, Input input) : IGame
{
    private readonly Camera _rival = new(new Vector3(40f, 6f, 12f), new Vector3(40f, 1f, 0f));

    public void Update(GameTime time)
    {
        if (input.Pressed(Key.Tab))
        {
            if (split.IsOpen)
            {
                split.Close(0.6f);
            }
            else
            {
                split.Open(_rival, 0.6f);
            }
        }
    }
}
```

| Member | What it does |
| --- | --- |
| `Open(camera, seconds, easing)` | Opens the split on a camera, sliding in over the seconds (0.6 by default). Zero opens it at once. Opening it again points it at a new camera. It keeps the `Options` the game set |
| `Open(camera, options, seconds, easing)` | The same, with a look for the split |
| `Close(seconds, easing)` | Slides it out and closes it. Does nothing while it's closed |
| `Move(progress, seconds, easing)` | Slides an open split to a progress between 0 and 1. At 0 it stays open, out of sight, and can move back |
| `Camera` | The second camera. Set it each frame to follow something |
| `Options` | The split's look: `Share`, `DividerWidth` and `DividerColor` |
| `IsOpen` | Whether the split is open or sliding in. It turns false once the slide out from `Close` has finished |
| `Seen(camera)` | A camera as the game's half of the screen shows it, for `Camera.Ray` and `Camera.Pixel` |
| `Progress` | How far open it is: 0 is the game's camera alone, 1 is the second camera at its full share. It moves through a slide, and a new slide carries on from it |

`SplitOptions` has three settings:

| Setting | What it does |
| --- | --- |
| `Share` | The part of the screen's width the second camera takes once the split is fully open, more than 0 and at most 1. Half by default |
| `DividerWidth` | The line's width in pixels, 4 by default. Zero draws no line |
| `DividerColor` | The line's colour, black by default |

The slide counts real time, so [slow motion](cutscenes.md#slow-motion) doesn't stretch it, and a recording with `--record` steps it a tick at a time like everything else.
While `Progress` is 0 the second camera isn't drawn, so an open split that has slid all the way out costs nothing.

## What each half shows

Both cameras are drawn for the whole screen's shape, and each half shows the middle of its picture.
A camera keeps its target in the middle of its own half as the line moves, and the picture doesn't stretch.
A camera that frames its target well on a full screen frames it well here, and a narrow half crops the sides, much as a narrower window would.

The game's own picture is made that way by shifting its camera's projection sideways, as `Camera.Shift` does, by the part of the screen the second camera takes, so its middle falls in the middle of the left part.
Everything that projects through the game's own camera sees that same shifted camera, so screen positions and the left picture agree while the split is open, and the shift is gone once it has closed:

- The frame is drawn through it, and so are the grid overlays and debug lines.
- A world-anchored [interface](interfaces.md) view and the debug labels sit on what they point at.
  Past the line, the other camera covers the point, so a view there hides, or with `OffScreen.Edge` clings to the line.
- `input.Mouse.Ray(camera)` goes through the cursor as it shows on the left part, with the camera the game passes in.
- A game that works with `Camera.Ray(pixel, screen)` or `Camera.Pixel(point, screen)` itself passes its camera through `split.Seen(camera)` first.

`view.Camera` and the camera the game keeps are not changed, and the audio listener uses the game's own camera.
Picking and the world-anchored interface follow `Progress` as of the tick, so during a slide they trail the drawn frame by up to a tick's movement.
Clicking on the right half still picks through the game's own camera, so a game that wants to pick there works out the ray from the second camera itself.

## Limits

- The scene is drawn twice a frame while the split shows, so a game that's near its budget slows down while it's open. The second camera's targets are as big as the scene the game's own camera draws, so a render scale or an upscaler makes both cheaper alike, and they are freed once the split has closed.
Its finished picture is drawn into the window's held picture, scaled up with the scene when FSR upscales it, and the screen's finish sharpens and resizes both halves the same way.
- The second camera is a [picture camera](cameras.md#picture-cameras) of the renderer's own, so it draws what a picture camera does: it has no volumetric fog, fog volumes, clouds, depth of field, decals, planar reflections, lens flare or underwater look, which belong to the game's own camera.
- Its sun shadows are the cascades round the game's own camera, so they reach the second camera's picture only where those do. Light probes and reflections follow the game's own camera too, and haze is measured from the game's own origin.
- The second camera keeps its own history, so it has anti-aliasing, occlusion and exposure of its own, and the first sees the same as it would without the split.
  Its exposure starts from the game's own as it opens, so it doesn't adapt from nothing, and starts again from the game's own if the window is resized.
- Grid overlays, debug lines and debug labels are drawn for the game's own camera over the whole screen, so they're out of place on the right.
- A dissolve, wipe or iris is left out while the split shows, since the second camera's picture takes the place of the one it would show, and one that was playing when the split opened starts over from the last picture after it. Fades and blends are fine.
- The finished picture of the second camera is quantised to 8 bits before the screen's finish, so a slow gradient on the right half can show a step the left half doesn't.
- One split at a time, on the right, and the line is always vertical.
