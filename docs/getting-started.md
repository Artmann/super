# Getting started

This page takes you from an empty folder to a game on screen, and shows where your code goes.

## Requirements

- Windows and a GPU with Vulkan 1.3 or Direct3D 12 support (see [On Windows](#on-windows)), or a Mac with Apple silicon (see [On a Mac](#on-a-mac))
- .NET 10 SDK
- The Vulkan SDK, to compile shaders: `winget install KhronosGroup.VulkanSDK`, or on a Mac `brew install shaderc`.
  A game with no shaders of its own doesn't need it.
  Building this repository does.
  On Windows the build also turns every shader into DXIL for Direct3D 12 with the SDK's `spirv-cross` and `dxc`, so a Windows build runs on both Vulkan and Direct3D 12.
  Build with `-p:SuperD3D12Shaders=false` to skip that and run on Vulkan only.

## Start a game

Super is one NuGet package, which holds the engine, the Rendition renderer, the world, physics and the test helpers:

```
dotnet new console -n MyGame
cd MyGame
dotnet add package Super
```

Put [a first game](#a-first-game) in `Program.cs` and start it with `dotnet run -c Release`.

The package sets up the build too, so there's nothing to add to the project file.
A `content` folder beside the project is [cooked by `dotnet build`](command-line.md#in-the-build), and shaders in a `Shaders` folder are [compiled](rendering.md#surface-shaders).
A test project that references the game gets the engine, the cooked content and the shaders through it.

### On Windows

A Windows build carries two GPU backends, Vulkan and Direct3D 12, and the shaders for both.
It starts on Vulkan, and draws with Direct3D 12 when Vulkan can't start or crashed on that GPU and driver last time; [choosing the GPU backend](rendering.md#choosing-the-gpu-backend) has the details and what each can do.
`--gpu vulkan` or `--gpu d3d12` picks one.
Direct3D 12 needs a GPU with feature level 11_0, resource binding tier 2, shader model 6.0 and typed UAV loads of additional formats, which most GPUs from 2015 on have.
Intel's Haswell and Broadwell GPUs have tier 1, so they run on Vulkan only.

### On a Mac

A Mac has no Vulkan of its own, so the package brings [MoltenVK](https://github.com/KhronosGroup/MoltenVK), which runs Vulkan on top of Metal.
A game runs with nothing else installed.
A few things differ from Windows:

- [Screenshots](command-line.md#screenshots) and videos check every frame with Vulkan's validation layer, which needs a Vulkan loader.
  Install it with `brew install vulkan-loader molten-vk vulkan-validationlayers`.
  The engine finds it in Homebrew's folder, or in the LunarG SDK's when `VULKAN_SDK` is set, with no other setup.
- MoltenVK can't trace rays, so light probes are drawn instead of traced, as with `--no-trace`.
  [`--bake`](command-line.md#baking-lighting) and `--debug-view trace` don't run, but a game can use bakes made on a GPU that can trace.
- AMD's FSR is built for Windows only, so `--upscaler fsr` falls back to TAA.
- The renderer holds 955 textures at once instead of 4096.
- A Retina screen has twice the pixels, so the [interface](interfaces.md#scale) is drawn twice as big to look the same.
  Screenshots and videos have exactly the pixels you ask for with `--size`.
- A drag treats Cmd as Ctrl, since Ctrl with a click means a right-click on a Mac.

### On Windows on ARM

A game runs natively on Windows on ARM, such as a Snapdragon laptop, when you publish it for that processor:

```
dotnet publish -c Release -r win-arm64
```

The published folder holds only ARM64 native libraries: GLFW, OpenAL Soft and Jolt come in their ARM64 builds, and the libraries built for x64 alone are left out.
The game is compiled ahead of time for ARM64, as `-r win-x64` does for x64.
A few things differ from an x64 PC:

- AMD's FSR is built for x64 Windows only, so `--upscaler fsr` falls back to TAA and the renderer says so once.
- The game carries both backends, as on x64, and `auto` tries Vulkan first there too, then Direct3D 12.
- Publishing for ARM works from an x64 PC, where the cook and the shader tools run as x64.
  Working on a game on an ARM machine isn't supported yet.

Not yet:

- A run on a real Snapdragon laptop: CI checks the published folder's natives and runs the engine's tests and the Direct3D 12 tests on an ARM runner, on WARP, Windows' software device.
- Deciding whether ARM should start on Direct3D 12 instead of Vulkan, which waits for that run.

## A first game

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

`Game.Run` opens the window and runs until it closes.
`ModelRef.Cube` is a built-in cube, so this runs with no files at all.
There are [other built-in shapes](rendering.md#built-in-shapes) too, such as `ModelRef.Sphere`.

Everything in the game lives in its [world](ecs.md).
The camera, the sun and the cube are each an entity, and the world draws them every frame.
`Update` turns the cube, and the world draws it turning smoothly between ticks.
The game asks for its `World` in its constructor, the same way it asks for anything else Super gives it.

A game implements `IGame`, which has six members.
Only `Update` is required:

| Member | When it runs | What it's for |
| --- | --- | --- |
| `Load()` | Once, before the first tick | Build the starting world and bind input |
| `Update(GameTime)` | A fixed number of times per second, 30 by default | Change game state. The only place input can be read |
| `Draw(View)` | Once per displayed frame, after the world has drawn its [entities](ecs.md#drawing-entities) | Draw by hand what isn't an entity, such as a glow that pulses with the frame. See [Drawing by hand](views.md). It only reads state |
| `Ui` | Once per displayed frame | Describe the [interface](interfaces.md) on top. It only reads state |
| `Scripts` | Once, after `Load` | Named input scripts for [`--script`](command-line.md#scripted-input) |
| `CodeReloaded()` | At the start of the tick after [hot reload](hot-reload.md) changed the code | Rebuild what setup code made, often with `Reenter` |

Keeping the game apart from how it looks is the most important idea in Super.
`Update` is the game.
Drawing only looks at it, so the game can run with no screen at all, and the display can run faster or slower than the game.
Each frame blends between the last two ticks so motion stays smooth; see [Drawing entities](ecs.md#drawing-entities).

`GameTime` has `Tick`, `TickSeconds`, `TicksPerSecond` and `TotalSeconds`.
Take time from it rather than the system clock, so a seed always replays the same.

`Scale` sets how fast the world moves: 1 as normal, 0.25 for slow motion, 0 to freeze it.
Ticks keep coming at the same rate, so input and the camera stay smooth.
Move things by `DeltaSeconds`, which is the tick's length times the scale, and they slow with it.
Animators from content follow it on their own, and a [cutscene](cutscenes.md#slow-motion) can set it.

## What runs in a tick

Each tick runs in one fixed order.
Your code is step 3, in the order you wrote it; the rest is Super's own.

1. Input is rolled, so `Update` sees one snapshot of the keys, the mouse and the gamepad.
2. Tick hooks run their `BeforeUpdate`: the world remembers where everything was, so frames can blend, and [physics](physics.md) takes its step.
   Transitions and cutscenes take their turn.
3. `Update`.
4. Tick hooks run their `AfterUpdate` once for each phase, in this order: `Movers`, `Characters`, `Rigs`.
   These are for pieces that move by themselves, so a camera rig follows a character that has already walked.
5. Animators and bursts advance, then state changes and scene changes land.

[`Tweened`](tweens.md#with-the-ecs) and [`Following`](splines.md#moving-along-a-spline) entities move in `Movers`, a [`Walking`](physics.md#walking-by-itself) character walks in `Characters`, and a camera rig with a [target](cameras.md#camera-helpers) follows it in `Rigs`.
An entity with the `ByHand` component is left alone in step 4, so your game can step that piece itself.
To run work of your own in a phase, register an `ITickHook` as a service and implement `AfterUpdate(TickPhase phase)`.

## Options

```csharp
Game.Run<MyGame>(new GameOptions
{
    Title = "Colony",
    Id = "colony",
    Width = 1600,
    Height = 900,
    TicksPerSecond = 60,
    Seed = 42,
});
```

Without a `Seed`, each run picks a new one, and `--seed` on the command line overrides it.
`Id` names the folder the player's [user data](user-data.md) is kept in, so don't change it once the game ships.
Without it, the title is used.
If the game falls more than a quarter of a second behind, it drops the backlog instead of trying to catch up.

## Where your code goes

Game logic is plain C#.
Split it into classes however you like, ask for them in your constructor, and call them in the order you want.
A "system" is just a class with an update method, and there's no hidden scheduler deciding what runs first.

```csharp
Game.Run<MyColony>(new GameOptions { Title = "Colony" }, services =>
{
    services.AddSingleton<Colony>();
    services.AddSingleton<Pathfinder>();
    services.AddSingleton<Woodcutting>();
    services.AddSingleton<IWeather, SeasonalWeather>();
});

class MyColony(Woodcutting woodcutting, IWeather weather) : IGame
{
    public void Update(GameTime time)
    {
        weather.Update(time);
        woodcutting.Update(time);
    }
}
```

```csharp
class Woodcutting(Colony colony, Pathfinder paths, GameRandom random)
{
    readonly RandomStream rolls = random.Stream("woodcutting");

    public void Update(GameTime time)
    {
        foreach (var worker in colony.Workers)
        {
            if (!worker.AtTree)
            {
                paths.Step(worker);
                continue;
            }

            worker.Tree.Health -= rolls.Between(1, 4);
            if (worker.Tree.Health <= 0)
            {
                colony.Remove(worker.Tree);
            }
        }
    }
}
```

Services come from the standard `Microsoft.Extensions.DependencyInjection` container, so it works just like ASP.NET.
These are already registered:

| Service | What it is |
| --- | --- |
| `World` | [The world](ecs.md): every entity, which it draws each frame |
| `Scenes`, `Systems` | [Scenes](ecs.md#scenes) and [systems](ecs.md#systems) over the world |
| `GameTime` | The current tick and tick length |
| `GameRandom` | [Seeded random numbers](random.md) |
| `Content` | Models, images, meshes, textures and [JSON catalogs](content.md) |
| `Audio` | [Sounds, music and channel volumes](audio.md) |
| `Input`, `Actions<T>` | [Input](input.md) for any enum of actions |
| `States<T>` | [Game states](states.md) for any enum |
| `GameCapture` | [Screenshots and video from code](command-line.md#capturing-from-code) |
| `GameStats` | [The F3 stats panel, and frame rate, GPU and memory figures](interfaces.md#showing-how-the-game-runs) |
| `ReloadStatus` | [The line that says whether your change is in](hot-reload.md#is-my-change-in), and its F2 key |

Everything is wired up at startup, and nothing is looked up while the game runs.
Super keeps no global state, so several games can run side by side in one process, which is what lets [tests](testing.md) run in parallel.

## What's in the package

The one `Super` package holds these assemblies, each with a namespace of the same name:

| Assembly | What it gives you | Depends on |
| --- | --- | --- |
| `Super` | Window, game loop, input, game states, the [world](ecs.md), views, cameras, interfaces, content | `Rendition`, `Super.Random` |
| `Super.Random` | Seeded random numbers. Usable alone | Nothing else here |
| `Super.Physics` | [Bodies, characters, triggers and rays](physics.md), on Jolt Physics | `Super` |
| `Super.Testing` | [Headless runs and seeded tests](testing.md) | `Super` |
| `Rendition` | The renderer. Usable alone, with no engine | Nothing else here |

The package also brings xUnit and the C# compiler, for the test helpers and for [material graphs](materials.md).

`using Super;` is enough for most games.
The settings you hand to Super that are the renderer's own types need `using Rendition;` as well, as do the types for stepping down to the renderer's own level, such as `Vertex`, `Skeleton` and `JointPose`.
To have the settings by their plain names with `using Super;` alone, set `<SuperSettingsUsings>true</SuperSettingsUsings>` in your game's project, as the examples do.
That brings: `PostSettings`, `LightMode`, `FogSettings`, `FogVolumeSettings`, `FogShape`, `LensSettings`, `LensDirt`, `TiltShiftSettings`, `PaintSettings`, `UnderwaterSettings`, `ScreenEffects`, `EdgeTint`, `ColorGrade`, `Subsurface`, `DebugView`, `TextureKind`, `VisibilityRange`, `DistanceFade`, `DecalBlend`, `ProbeQuality` and `OcclusionResolution`.
These names come from the build, as aliases, so they need a game's implicit usings, which a new project has on.
It's off unless you ask, because an alias takes its name over from a type of your own that has it.

## Work on the engine

Clone the repository, then build and test it:

```
dotnet build Super.slnx -c Release
dotnet test Super.slnx -c Release
```

The tests need no window or GPU.
GitHub Actions runs the same build and tests on every pull request and on each push to `main`, on Windows and on an Apple silicon Mac (`.github/workflows/ci.yml`).
The recording tests need `ffmpeg`, in CI and locally.

To see games running, try the examples:

```
dotnet run -c Release --project examples/ColorCube
dotnet run -c Release --project examples/Rooms
dotnet run -c Release --project examples/Crafting
dotnet run -c Release --project examples/Terrain
dotnet run -c Release --project examples/Forest
```

Terrain is endless grassy hills at sunset that you fly over with WASD, the mouse, Space and Shift, with a road a cart drives round.
Press F for a flyover that follows the cart.
Forest is a rainy forest with music and a builder hammering at a cabin; try Space and the keys 1 to 4 for the sound, and L to wipe the dirt off the lens.
The Reef example needs models that aren't in the repository; see [Rendering](rendering.md#models) for how to cook them.

Start one with `dotnet watch --project examples/Crafting --non-interactive` instead, and code you save is applied while the game runs.
See [Change code while the game runs](hot-reload.md).

### Working on the engine on a Mac

Install the shader compiler, the Vulkan loader and validation layer, and ffmpeg with Homebrew:

```
brew install shaderc vulkan-loader molten-vk vulkan-validationlayers ffmpeg
```

The GPU tests (`dotnet test tests/Rendition.Gpu.Tests -c Release`) run there too, on a surface with no window.
The ones that need ray tracing, or a GPU that counts the shaders each pass runs, fail there and say which they need.
The picture matches Windows closely, apart from the [differences above](#on-a-mac), so compare shots made on the same machine.

## Next

- [Working with coding agents](agents.md) if an agent is writing your game.
- [The world](ecs.md) to put more on screen.
- [Input](input.md) to make it playable.
- [Change code while the game runs](hot-reload.md) to try changes without restarting.
- [Build a tower defense](guides/tower-defense.md) to put it all together in a small, complete game.
- [Build a 3D platformer](guides/platformer.md) for physics, a character you steer and a camera that follows.
