# Inner games

An inner game is a second game that runs inside yours and is drawn into a picture.
Show the picture in the interface or on a surface: a tutorial that plays itself in a help window, a preview of a level, an arcade cabinet in a tavern.

It is a whole game.
It has a world, input, interface, content and clock of its own, and its own sun, sky, shadows and bounced light.
Nothing in it can see your game's world, and your game's light doesn't reach it.
For a second camera in the same world, use a [picture camera](cameras.md#picture-cameras) or a [split screen](split-screen.md): they cost much less.

![The Arcade example: a cabinet's screen and a panel in the interface both show another game playing itself](media/inner-game-arcade.webp)

## Starting one

Ask for `InnerGames` in your game's constructor and start a game with the picture's size in pixels:

```csharp
public sealed class Hall(World world, Content content, InnerGames inner) : IGame
{
    private InnerGame<Cabinet> _cabinet = null!;

    public void Load()
    {
        _cabinet = inner.Start<Cabinet>(new InnerGameOptions(640, 360));
    }
}
```

`Cabinet` is an `IGame` like any other, and Super makes it the same way, so it asks for what it needs in its constructor.
Its `World`, `Input`, `Content`, `GameTime`, `Actions` and the rest are its own.
The player's `UserData` and `Saves` are your game's.
`_cabinet.Game` is the game itself, for reading its state.

To hand it something of yours, register it as `Game.Run` registers services:

```csharp
inner.Start<Cabinet>(new InnerGameOptions(640, 360), services => services.AddSingleton(highScores));
```

`InnerGameOptions.Seed` seeds its `GameRandom`, and `InnerGameOptions.Graphics` sets how it is drawn.
Left out, every effect is on, whatever your own graphics settings say, so turn off what a small picture doesn't need.

## Showing it

`Image` goes in the interface, and `Texture` on a surface, as a [picture camera's](cameras.md#picture-cameras) do:

```csharp
new Image(_cabinet.Image, ImageFit.Contain).Frame(320f, 180f)

var screen = new Surface { Color = Vector3.Zero, Roughness = 0.3f, EmissiveTexture = _cabinet.Texture };
world.Spawn(Transform.At(new Vector3(0f, 1.35f, 0f)), new Model(content.Mesh(Shapes.Quad(new Vector2(0.96f, 0.54f), screen))));
```

The picture holds the inner game's scene with its interface over it, laid out for a screen the picture's size.
It is black until the inner game is first drawn.

`_cabinet.Resize(width, height)` gives the picture and the inner game's screen another size while the game plays on.
`Image` is then another image, so read it from the inner game each time you show it; `Texture` stays the same.

## Playing it

An inner game plays one tick for each of yours, before your `Update`, and is drawn with each of your frames.

| Member | What it does |
| --- | --- |
| `Script` | An [`InputScript`](testing.md) that is the inner game's player: keys, the mouse and clicks on its interface by id. Set it again to play it from the start |
| `Paused` | Stops its ticks. Its picture is still drawn |
| `Hidden` | Stops its `Draw` and its picture, which keeps what it last showed and costs nothing. Its ticks play on unless it is paused. While it isn't hidden, a window that [draws on demand](rendering.md#drawing-on-demand) keeps drawing |
| `Time` | Its own clock |
| `Entering`, `Left` | Raised before and after the inner game's code runs, for each tick and each frame. For pointing a static at the game that is running |
| `Dispose()` | Ends it, and frees its picture with the next frame. Unload the models that show the picture first: while one does, it throws and the game plays on. The inner games still running end with your game |

Your game's input never reaches it, and its script never reaches yours.
Its sound is off.

The Arcade example's cabinet presses its own button every second and a half:

```csharp
_cabinet.Script = new InputScript().Wait(30).Click("hit").Wait(45).Click("hit");
```

## What it costs

An inner game is drawn by a renderer of its own, on your game's GPU device.
That renderer has every target, shadow map, light probe and pipeline a window's has, at the picture's size, and its content is loaded and uploaded apart from yours.

- Making the renderer waits for the GPU: about half a second in a release build, and as long again for its first frame. It is made the first time the inner game is drawn, so start the game while loading and keep it, and don't start one each time a window opens.
- `Resize` keeps the renderer and what it has loaded, and only makes the targets and the picture again, once, with the next frame drawn.
  It waits for the GPU to finish the frames under way, so it took 20 to 50 ms in the scenes measured: while someone drags a panel, resize a few times a second and let the interface stretch the picture in between.
- Each frame costs what drawing that scene in a small window would. Hide it while nobody can see it.
- A texture or model both games name is held twice.

In a [test](testing.md) and anywhere else without a window, an inner game plays and is drawn into its own view, and no picture is made.

Not yet:

- It needs Vulkan. On Direct3D 12 and in a browser the inner game plays, its picture stays black, and a line on the error stream says so.
  A picture larger than the GPU can hold stays black the same way, and one resized past that keeps what it showed.
- The player can't use it: only a script feeds its input. Mapping the pointer over its picture to its screen is not done.
- Its sound can't be heard.
- An inner game inside an inner game is untested.
- Its `GameDisplay` does nothing: it has no window to resize, and neither `Quit` nor `Redraw` is read.
- `--record`, `--screenshot` and `GameCapture` capture your game's window, picture included, but not the inner game's picture alone.
- Hot reload doesn't call its `CodeReloaded`.
