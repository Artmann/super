# Transitions

A transition covers a change of camera: a fade to black while the player goes through a door, a dissolve between two shots of a cutscene, or a wipe that slides one view off the screen.
The same `Transition` works in play and in [cutscenes](cutscenes.md).

![A dissolve, a wipe, an iris and a soft wipe, halfway through](media/transitions.webp)

The [Transitions example](../examples/Transitions) shows every one.
It opens with a showreel, then the number keys move between stations with each transition.

```
dotnet run -c Release --project examples/Transitions
```

## The transitions

| Transition | What it does |
| --- | --- |
| `Transition.Cut` | Jumps to the new camera. This is what happens with no transition |
| `Transition.Blend(seconds, easing)` | Moves the camera from where it was to where it's going: its position, target and field of view. Eases `InOut` by default |
| `Transition.Fade(seconds, color)` | Fades out to a colour and back in. The change happens halfway, while the screen is all colour. Black by default |
| `Transition.Dissolve(seconds, easing)` | Fades the old picture out over the new one. `Linear` by default |
| `Transition.Wipe(seconds, direction, softness, easing)` | Slides an edge across the screen, showing the new picture behind it. `WipeDirection.Right`, the default, moves the edge from left to right |
| `Transition.Iris(seconds, center, softness, easing)` | Opens a circle on the new picture, from a point on the screen. The middle of the screen by default |

Seconds must be more than zero.
Softness is how wide the edge of a wipe or iris is, as a share of the way the edge travels: 0 is a hard edge, 0.05 a little blur, 0.3 a long blend.
An iris's centre has x and y from 0 to 1, with 0, 0 at the top left.

Dissolve, wipe and iris keep the last frame from before the change and show it as a still picture while the new shot plays.
Anything moving in the old shot stops, so keep them under a second or two.

The [interface](interfaces.md) is drawn on top and isn't part of a transition, so captions and menus stay sharp through it.

## In play

Ask for the `Transitions` service in your game's constructor, then play one and make the change in `atCut`:

```csharp
public sealed class MyGame(Transitions transitions, Input input) : IGame
{
    private Room _room = Room.Hall;

    public void Update(GameTime time)
    {
        if (input.Pressed(Key.E) && !transitions.IsPlaying)
        {
            transitions.Play(Transition.Fade(0.8f), () => _room = Room.Cellar);
        }
    }
}
```

A fade runs `atCut` halfway, when the screen is all colour, so the player never sees the jump.
The other transitions run it straight away: the old picture is already kept, and the next camera you set is the new one.
A blend moves from the camera last shown to whatever camera you set, every frame, so it follows a moving target.

Every transition but a blend tells the renderer the camera cut, so the next frame has no [motion blur](rendering.md#motion-blur) streaking from the old camera to the new one, and anti-aliasing doesn't ghost the old picture over the new.
When your game jumps the camera somewhere new, such as on a respawn, make the jump in `transitions.Play(Transition.Cut, atCut)` for the same reason.

When the change is going to another [scene](ecs.md#scenes), hand the transition to `scenes.Go` instead, and it swaps the scene at the right moment.

| Member | What it does |
| --- | --- |
| `Play(transition, atCut)` | Starts a transition, ending any that's playing |
| `Stop()` | Ends it now. A fade that hasn't reached its change yet runs `atCut` first |
| `IsPlaying` | Whether a transition is on screen |
| `Playing` | The transition on screen, or null |

Transitions count real time, so [slow motion](cutscenes.md#slow-motion) doesn't stretch them.

## In cutscenes

`Then(shot, transition)` goes into a shot with a transition, and `End(transition)` leaves the cutscene with one:

```csharp
director.Play(new Cutscene()
    .Then(Shot.Hold(4f, wide), Transition.Fade(1f))        // fades in from black
    .Then(Shot.Orbit(5f, () => hero.Position, new OrbitPath(6f, 2f, 0f, 1f)), Transition.Dissolve(0.8f))
    .Then(Shot.Hold(3f, close), Transition.Wipe(0.6f, WipeDirection.Left))
    .End(Transition.Fade(1f)));                            // fades out to black
```

A fade between two shots is centred on the change, so the cutscene keeps its length.
A fade on the first shot starts all colour and fades in.
Other transitions start at the change and run over the start of the next shot.

`End` with a fade fades the last shot out to the colour, then the game's own camera fades in.
Any other `End` transition plays from the cutscene's last frame into the game, but only when the cutscene runs to its end: `Director.Stop` skips it.

A cutscene throws if a transition doesn't fit: a fade's first half must fit in the shot before it, and the rest of any transition must fit in its own shot.

## Limits

- Dissolve, wipe and iris show the old shot as a still picture.
- If the window changes size during a dissolve, wipe or iris, the old picture turns black for the rest of it.
- There's one transition at a time. Starting another ends the first.
- No custom transition shaders.
- No push or slide moves.
- No transitions that blur.
- A [split screen](split-screen.md) shows the second camera in place of the picture a dissolve, wipe or iris would show, so those are left out while it's open.
