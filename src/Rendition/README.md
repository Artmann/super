# Rendition

Rendition is a physically based renderer for .NET, on Vulkan or, on Windows, Direct3D 12.
It's the renderer of the [Super](../../README.md) game engine, and you can also use it on its own.
It draws into a window, or into nothing for tests, and does nothing else: no game loop, input or sound.

To use it from code, see [Using Rendition alone](../../docs/rendering.md#using-rendition-alone).
Decisions, the G-buffer layout and known simplifications are in [docs/design.md](../../docs/design.md).

Run the commands below from the repository root.

## What it does

- Deferred, physically based lighting with soft shadows from the sun, point and spot lights
- Bounced light from light probes, traced with ray queries where the GPU can, and baked lighting
- Reflections from the screen, reflection probes and mirror planes
- Glass, subsurface scattering, car paint clearcoat and surfaces that give off light
- Soft, lit particles, decals, fog, clouds, grass and water
- Anti-aliasing, ambient occlusion, bloom, tone mapping with AgX or ACES, and colour grading
- An overlay of flat textured quads over the finished picture, for text and interfaces
- Culling and simpler versions of distant models, for the camera and for shadows
- Your own surface shaders, written in GLSL and attached to a material
- Meshes and textures made during play without waiting for the GPU
- No managed allocations per frame

The public API is small:

- `Renderer.Assets` creates and destroys models, draw items, meshes, textures, texture arrays, materials and surface shaders, with calls such as `CreateModel`, `CreateMesh`, `CreateTexture`, `CreateMaterial`, `UpdateMaterial` and `CreateSurfaceShader`.
- `Renderer.Render(in FrameView, ReadOnlySpan<DrawItem>)` draws a frame, and `FrameView.Off` leaves effects out of it.
- `Renderer.Baking`, `Renderer.Reflections` and `Renderer.Stats` bake lighting, take reflection pictures and report timings.
- `Capture` and `RequestCapture` read a frame back.
- `Renderer.Settings.Vsync` and `Renderer.Settings.MeasureGpu` switch vsync and GPU timing per pass.
- No Vulkan types appear in the API.
  `RendererOptions.Surface` names what it draws into: a GLFW window with `RendererSurface.Window(handle)`, or nothing a window shows with `RendererSurface.Headless`.

Models are `.rmodel` files, cooked from FBX and glTF by `super-cook`.
Shaders are GLSL, compiled to SPIR-V at build time.

## Layout

| Path | Contents |
| --- | --- |
| `src/Rendition` | The renderer library |
| `src/Rendition/Passes` | The render passes and their shared targets |
| `src/Rendition/Vulkan` | Device, swapchain, buffer and pipeline helpers |
| `src/Rendition/Shaders` | GLSL source |
| `src/Rendition.Sample` | The window, orbit camera, model viewer and rotating cube |
| `src/Rendition.Sample/Shaders` | An example custom surface shader, shown with `--glow` |
| `assets` | The examples' shared source models and their cook settings. The models stay out of git |

## Requirements

- Windows and a GPU with Vulkan 1.3 or Direct3D 12 support (see [On Windows](../../docs/getting-started.md#on-windows)), or a Mac with Apple silicon (see [On a Mac](../../docs/getting-started.md#on-a-mac))
- .NET 10 SDK
- The Vulkan SDK (`winget install KhronosGroup.VulkanSDK`), to compile shaders and for the validation layers.
  Open a new terminal after installing so `VULKAN_SDK` is set.
  On a Mac, install `brew install shaderc vulkan-loader molten-vk vulkan-validationlayers` instead.

## Run

```
dotnet run -c Release --project src/Rendition.Sample
```

Press Esc to quit.
Add `-- --validate` to turn on Vulkan validation.

To view a model, pass a cooked `.rmodel` to the sample.
Drag to orbit and scroll to zoom.
The car's source files aren't in git, so save them in the shared assets folder as `assets/ford-gt/ford-gt.fbx` (see [assets/README.md](../../assets/README.md)), then cook it with `super-cook file`:

```
dotnet run --project tools/Super.Cook.Tool -- file --content assets ford-gt/ford-gt.fbx out/ford-gt.rmodel
dotnet run -c Release --project src/Rendition.Sample -- --model out/ford-gt.rmodel
```

The character works the same way, from `assets/adventurer/adventurer.glb`:

```
dotnet run --project tools/Super.Cook.Tool -- file --content assets adventurer/adventurer.glb out/adventurer.rmodel
dotnet run -c Release --project src/Rendition.Sample -- --model out/adventurer.rmodel --yaw 1.5
```

That model is [a character model](https://sketchfab.com/3d-models/592c2f0cfaf4407bab3ef40dfc095eb1) by Otto Rossi, under CC-BY-4.0.
Credit the author if you share it or pictures of it.

## Check

```
dotnet run -c Release --project src/Rendition.Sample -- --check
```

This renders 900 frames after a warm-up, resizing the window during the warm-up, and exits non-zero if the renderer allocated any managed memory or produced any validation message.

To save a picture, use `--screenshot`.
Place the camera with `--yaw`, `--pitch`, `--distance` and `--height`.
`--probes` adds a fixed light probe volume round the cube, to check bounced light.
The probes lag the spin, so the turning cube shows dark streaks with it on.

```
dotnet run -c Release --project src/Rendition.Sample -- --screenshot shot.png --model out/ford-gt.rmodel --yaw -2.4
```

Both run with validation on and never show a window, so they can run in the background while you work.
