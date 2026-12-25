# Supercharge Your Game

[![CI](https://github.com/Artmann/super/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/Artmann/super/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/Super?logo=nuget)](https://www.nuget.org/packages/Super)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![Windows | macOS](https://img.shields.io/badge/platform-Windows%20%7C%20macOS-0078D4)](#try-it)
[![License: MIT](https://img.shields.io/badge/license-MIT-green)](LICENSE)

[![The Reef example: schools of fish over a coral reef](docs/media/reef.webp)](docs/media/reef.mp4)

<sub>The [Reef](examples/Reef) example: 6,240 schooling fish. Click for the full 20-second video.</sub>

Super is a modern C# game engine you use as a library, with a 3D renderer built in.
It's made so a coding agent can build, run, test and see a game with no editor and no person at the mouse.

```csharp
using System.Numerics;
using Super;

Game.Run<Spinner>(new GameOptions { Title = "Spinner" });

class Spinner(World world) : IGame
{
    Entity cube;

    public void Load()
    {
        world.Spawn(new Camera(Position: new Vector3(0, 2, 5), Target: Vector3.Zero));
        world.Spawn(new Sun(Direction: new Vector3(1, 2, 1), Color: new Vector3(3f)));
        cube = world.Spawn(new Model(ModelRef.Cube));
    }

    public void Update(GameTime time)
    {
        ref var transform = ref world.Get<Transform>(cube);
        transform.Rotation *= Quaternion.CreateFromAxisAngle(Vector3.UnitY, time.TickSeconds);
    }
}
```

## Quick Start

Open your coding agent in an empty folder or an existing C# project, then copy this
prompt into it:

```text
Set up a game in this folder with Super, a C# game engine used as a library.
It needs the .NET 10 SDK. The docs are at https://github.com/Artmann/super/tree/main/docs.

1. If there's no project yet, create a solution with a console project for the
   game, and run `dotnet new gitignore`.
2. Add the Super package from NuGet (https://www.nuget.org/packages/Super) with
   `dotnet add package Super`. Don't reference the Super repository itself.
3. Replace Program.cs with the spinning cube from docs/getting-started.md.
4. Add an xUnit test project that references the game, with one headless test
   from docs/testing.md that uses HeadlessGame and [Seeds].
5. Build, run the tests, then take a screenshot with
   `--seed 7 --ticks 60 --screenshot shots/first.png` and look at it.
```

Then ask your agent to build something:

```text
Make a small game with Super: a ball you roll around a flat arena with the arrow
keys, collecting coins that appear at random spots. Show the score in the top
corner. Add a headless test that collects a coin, and show me a screenshot.
```

## Why Super

### Made for coding agents

Everything is code and plain text.
There's no editor and no binary project format, and a [scene](docs/ecs.md#scenes) is a C# method or a JSON file, so an agent can read and write the whole game.

- Every game runs headless.
  A test plays it through the same game code, with no window and no GPU, and fails with the seed and tick that replay the problem.
- Every game has the same command line.
  `--screenshot`, `--record`, `--profile` and `--script` give an agent a picture, a video, a timing report or a scripted click, all repeatable from a seed.
- Content is JSON with generated schemas.
  Mistakes are reported with the file and line, such as `items/axe.json:4: chopPower must be a number`.
- The interface is laid out for real in headless runs, so a test can check what text is on screen and where.

### A game engine you use as a library

You write a normal .NET program.
Super gives you the window, a fixed-tick game loop, input, game states, cameras, an interface toolkit, JSON content, seeded randomness and a world of entities that draws itself.
Spawn a camera, a sun and a model, and they're on screen.
You call your own code in the order you choose.

### Modern C#

Super uses .NET 10, records, primary constructors and `Microsoft.Extensions.DependencyInjection`.
The interface is built from SwiftUI-style records.
Hot paths allocate nothing, and Super keeps no global state, so many games can run in one test process.

### A modern 3D renderer

[Rendition](src/Rendition/README.md) is a physically based renderer, on Vulkan or Direct3D 12, with soft shadows, bounced light, reflections, anti-aliasing, ambient occlusion, bloom, colour grading and your own surface shaders.
It also works on its own, without the engine.

![Paper lanterns and a pink neon bowl reflected on wet paving beside a bicycle and cherry blossoms](docs/media/alley.webp)

<sub>In [Alley](examples/Alley), rain ripples across the paving, petals drift past the lanterns and a simulated cloth curtain moves in the breeze.</sub>

![The Courtyard example: a brick wall with ivy, a barrel, a cart wheel and a puddle on flagstones and dirt](docs/media/courtyard.webp)

<sub>The [Courtyard](examples/Courtyard) example: every brick, flagstone, plank and patch of dirt is a material graph made in code.</sub>

## How a game is shaped

| Member | When it runs | What it's for |
| --- | --- | --- |
| `Load()` | Once, optional | Build the starting world |
| `Update(GameTime)` | A fixed number of times per second, 30 by default | Change game state |
| `Draw(View)` | Once per displayed frame, optional | Draw by hand what isn't an entity. It only reads state |
| `Ui` | Once per displayed frame, optional | Describe the interface on top. It only reads state |

`Update` is the game.
Drawing only looks at it, so the game runs with no screen at all, and the same seed always plays the same way.

## Try it

You need Windows and a GPU with Vulkan 1.3 or Direct3D 12, or a Mac with Apple silicon, and the .NET 10 SDK.
Super is one [NuGet package](https://www.nuget.org/packages/Super):

```
dotnet new console -n MyGame
cd MyGame
dotnet add package Super
```

[Getting started](docs/getting-started.md) has a first game to put in `Program.cs`.

To run the examples or work on the engine, clone this repository.
That also needs the Vulkan SDK (`winget install KhronosGroup.VulkanSDK`), or on a Mac the shader compiler (`brew install shaderc`):

```
dotnet build Super.slnx -c Release
dotnet test Super.slnx -c Release
dotnet run -c Release --project examples/Terrain
```

## Documentation

Start with [Getting started](docs/getting-started.md), then read what you need:

- [Working with coding agents](docs/agents.md)
- [The world](docs/ecs.md), [cameras and clicking](docs/cameras.md) and [rendering](docs/rendering.md)
- [Interfaces](docs/interfaces.md), [input](docs/input.md) and [game states](docs/states.md)
- [JSON content](docs/content.md) and [random numbers](docs/random.md)
- [Square and hex grids](docs/grids.md), for building, tiles and tactics maps
- [Testing](docs/testing.md), [the command line](docs/command-line.md), [debug drawing](docs/debugging.md) and [profiling](docs/profiling.md)
- [Drawing by hand](docs/views.md), for what isn't an entity
- [What's not here yet](docs/roadmap.md)

The [docs index](docs/README.md) lists every page, and [design.md](docs/design.md) records why things are the way they are.

## Status

Super is early and changes often.
Everything in the docs works today unless it's marked as planned.
The examples are the best place to see it running:

| Example | Shows |
| --- | --- |
| [ColorCube](examples/ColorCube) | The game loop, input actions and seeded randomness |
| [Plots](examples/Plots) | Square and hex grids, raised and turned, with the cell under the mouse and debug outlines, coordinates and a heat map |
| [Tiles](examples/Tiles) | Tile maps loaded from JSON levels: a dungeon whose walls join up as they're painted, and a hex island whose coast faces the sea |
| [ComputeGrid](examples/ComputeGrid) | A compute shader lighting a grid from a light you place, with walls you click to cast shadows |
| [Shapes](examples/Shapes) | Every built-in shape, and shapes made in code with `Shapes` |
| [Banners](examples/Banners) | Cloth: a towel and a sheet on a drying rack, a pointed wool banner on a post and a roped hammock, in a gusty wind; C calms it. Stairs to walk up, solid in their model's own shape |
| [Bricks](examples/Bricks) | A brick wall and a cobbled street whose mortar sinks in with height maps and darkens with occlusion maps, with fine grit from detail maps; P, D and O turn them off |
| [Rooms](examples/Rooms) | Game states, a loading screen, JSON content, clicking the ground, huts that rise on a curve and a wall that muffles a music box |
| [Alley](examples/Alley) | A rainy Japanese alley with planar reflections, GPU particles and cloth simulation. Press P to move the camera in or back out. |
| [Courtyard](examples/Courtyard) | Material graphs: bricks, flagstones, dirt, wood, leather and rusty metal made in code, on a courtyard modelled in Blender |
| [Crafting](examples/Crafting) | An inventory and crafting bench driven entirely by the mouse |
| [Storybook](examples/Storybook) | Every built-in interface element on its own page, in dark, light and textured themes |
| [Terrain](examples/Terrain) | Endless generated hills at sunset with GPU grass and a custom surface shader, a road built along a spline with a cart driving it, and a flyover on F |
| [Toon](examples/Toon) | A cartoon garden in flat bands of light with ink outlines, under a low sun, a lantern and fog, beside a physically based chrome ball; T and O turn them off |
| [Reef](examples/Reef) | 6,240 schooling fish as entities, water and a stats panel |
| [ReefGpu](examples/ReefGpu) | The same reef with its fish schooling in compute shaders and drawn as placed models, never read back |
| [Fox](examples/Fox) | A skinned character blending walk into run, with a head turn played over it, a head that follows a butterfly, and footsteps from its clips |
| [Faces](examples/Faces) | Morph targets: a bust that blinks and talks from its clips, and smiles and frowns when the game says so |
| [Troupe](examples/Troupe) | Retargeting: a knight, a low-poly person and a mannequin, three skeletons, playing the same clips from one animation library; Space or the arrow keys change the move |
| [Glass](examples/Glass) | Clear, frosted and tinted panes and glass balls that bend the room, with dust between them |
| [Showroom](examples/Showroom) | A bright car showroom: a red concept car opening its doors and panels as it turns on a raised turntable of rubber and brushed steel over a polished marble chequer floor with Poly Haven textures, under baked downlights, a glowing cove strip and frosted windows |
| [Archer](examples/Archer) | A short film: a cutscene with slow motion, root motion, a sky and a forest clearing |
| [Transitions](examples/Transitions) | Fades, dissolves, wipes, irises and camera blends: a showreel cutscene, then each one on a key |
| [Crypt](examples/Crypt) | A stone hall lit only by fire: torches casting shadows, brass candelabras, a lantern's beam and 126 candles, about 150 lights in all |
| [Hamlet](examples/Hamlet) | A village on a hill made from the seed, through a two-minute day: the sun and sky move, and at dusk lamps and windows light up, about 200 lights; R for a new village |
| [Gallery](examples/Gallery) | Plaster rooms along a sunlit colonnade: a bust between a red wall and a blue one, a bronze whale under a skylight, a lamp room and a candlelit chapel, live or baked |
| [Wax](examples/Wax) | Skin, candle wax and jade with subsurface scattering, each beside a plain twin under a hard light |
| [Dust](examples/Dust) | Trees falling in a clearing, throwing up soft particle dust along where they land |
| [Forge](examples/Forge) | A smithy's yard on a rainy night, all GPU particles: a trip hammer's sparks bouncing on the floor, flipbook flames with embers, chimney smoke, 100,000 raindrops that splash where they land and a sword's ribbon trail |
| [Vista](examples/Vista) | A field of 50,000 small props with ten towns on the horizon: each prop is left out once it's a few pixels across, and each far town is one merged mesh in place of its 392 parts; V and M switch them off to compare |
| [Cannonball](examples/Cannonball) | Ragdolls: a stuntman fired from a cannon tumbles through crates and balls, then gets up where they land; D shows the ragdoll's bodies |
| [Forest](examples/Forest) | Sound: a looping ambience and music, a hammering builder whose sound pans as the camera circles, and channel volumes |
| [Outpost](examples/Outpost) | A small tower defense made from built-in shapes, built step by step in [the guide](docs/guides/tower-defense.md) |
| [Skylark](examples/Skylark) | A small 3D platformer with physics, lifts and a follow camera, built step by step in [the guide](docs/guides/platformer.md) |

To play them all in the browser, `dotnet run -c Release --project tools/Super.WebExamples` publishes each one and opens a gallery of them; see [Every example in one page](docs/web.md#every-example-in-one-page).

## License

The code is under the [MIT license](LICENSE).
Some assets have their own terms, listed in [CREDITS.md](CREDITS.md).
