# Cameras: several at once, pictures, culling and helpers

Design for the camera project, agreed on 2026-12-13.
Delete this file once the work has shipped; the lasting description goes in `docs/cameras.md`, `docs/rendering.md` and `docs/design/`.

## Why

Today one camera draws the window and that is all a camera can do.
A game can't show a security camera's feed on a monitor, a character's portrait in the inventory, or a turning item in a shop panel without drawing it by other means.
Culling only tests whether a thing is inside the view, and the only marker is `Hidden`.
Simple gameplay questions, such as "can the guard's camera see the player?", need hand-written maths.

The game programmer should get all of this with a component or a one-line call, and it should be cheap enough to use freely.

## Goals

- Several cameras draw in one frame: one for the window, any number into pictures.
- A camera's picture can be shown on a material in the world and as an image in the interface.
- Each picture camera has its own quality, from cheap to the same as the window's.
- Each picture camera has its own look: the same grade, grain, vignette, retro pixels, paint and screen effects the window can have.
- A picture is only drawn again when it has to be: every frame, every few frames, on demand, and not at all while nothing shows it.
- Cameras choose what they draw by layer, and entities can be marked always drawn.
- Small things are skipped by size on screen, and things behind big static things are skipped, when measurement shows it pays.
- One-line helpers answer whether a point, ball, box or entity is in a camera's view, and whether it was really seen.

## Not in this project

- Split screen. The design leaves room for it: a camera for the window is one more per-view state with a rectangle.
- New kinds of image effect. A CCTV look is made from the effects that exist.
- Planar mirrors, the overhead capture and FSR in picture cameras. They stay with the window's camera.
- Light probes that follow a picture camera. The probe cascades stay round the window's camera.
- Rooms and portals, and occlusion queries on the GPU.

## What would make it a failure

- The window's picture changes, or gets slower, in a game with one camera.
- A frame with picture cameras allocates on the managed heap once it is warm.
- A cheap picture camera needs a second set of lighting shaders, as the mirror has.
- It works on Vulkan but not in the browser.
- A marker or a helper needs the game programmer to know about planes, matrices or masks beyond naming a layer.

## Constraints

- Works on Vulkan and WebGPU. A feature the browser can't do is left out there and listed in `docs/web.md`.
- Every new effect or culling step gets a switch in the graphics settings, and its default is the one that looks and runs best.
- No new dead code or health findings from Roe. `FrameDrawer`, `Surface` and `Audio` are at or near Roe's member limits, so new state goes in new types.
- Work happens in the main checkout, one stage at a time, as stacked pull requests.
- Docs change in the same pull request as the code.

## Approaches

### A. Run the real pipeline once per camera (chosen)

The state that belongs to one view moves into one object: the scene targets, the history, the frame camera, the uniforms, the picked draw lists, the sun's shadow maps, the fog and cloud targets, and the descriptors that point passes at them.
The frame is recorded once for each camera that draws this frame.
Work that doesn't depend on the view is done once: the sky, the light probes, the reflection probes, local lights' shadow tiles, bones, materials and the bakes.

A camera's quality is the existing effect switches applied to that view, so the cheapest picture and the window's picture go through the same passes and shaders.

It is the larger change, and a full-quality picture costs its own targets and history.

### B. Grow the mirror's path into a general capture (rejected)

A separate small pipeline draws lit solid surfaces, sky and shadows, with a short effect chain.
It is small and cheap, but it can never reach the window's quality, has no glass, particles, fog or corner shadows, and adds a fourth set of lighting shaders beside the main one, the mirror's and the probes'.

### C. A first, with B as the cheap tier (rejected)

Two paths to keep alike, for a saving the switches already give.

The user picked A.

## Design

### 1. Gameplay helpers

Pure maths on `Camera`, with no renderer, so they work headless and in `Update`.
All take the screen's size the way `Ray` and `Pixel` do, since the view's shape depends on it.

- `camera.CanSee(point, screen)`, `camera.CanSee(center, radius, screen)` and `camera.CanSee(min, max, screen)`: whether any of it is inside the view. They honour `Shift`, `Shear`, `WideAs`, `Reach` and orthographic cameras.
- `camera.ScreenBox(center, radius, screen)`: the rectangle a ball covers in pixels, or null when out of view, for pinning a frame or a marker round something.
- `camera.PixelsAcross(center, radius, screen)`: how big it shows, for "is it large enough to matter".
- `camera.Facing(point)`: the angle between the view's direction and the point, for cones of sight narrower than the picture.
- `world.InView(cameraEntity, entity, screen, radius)`: the same test with a ball round the entity's place and the camera as placed in the world. The world holds no model bounds, which live in the renderer, so the game gives the radius; `WasSeen` is the answer that uses what was drawn.
- `world.WasSeen(cameraEntity, entity)`: whether that camera drew the entity in the last frame it drew, after every kind of culling. See part 6.

For "not behind a wall" in gameplay that must be exact and the same on every machine, the docs point to a physics ray, as clicking does today.
`WasSeen` depends on what was drawn, so it must not feed the simulation of a seeded run; the docs say so.

### 2. One state per view

A refactor with no change on screen.
`FrameTargets`, `FrameCameras`, the camera's lists in `FrameDrawPicker`, the per-view parts of `FrameUniformWriter`, the sun's `ShadowPass` maps, and the fog, cloud and post targets become one per-view object that the stages are handed, in place of reaching for the one in `FrameParts`.
The window's view is the first of them and owns the surface.

The existing GPU tests must give the same pictures before and after, and the frame must still allocate nothing.

### 3. Picture cameras

A picture is named through content, like a texture, and a camera entity is told to draw into it.
The shape below is a sketch; names are the builder's to settle with the rest of the API.

```csharp
CameraPicture feed = content.Picture(width: 512, height: 288);

world.Spawn(
    new Camera(new Vector3(4, 3, 0), Vector3.Zero),
    new DrawsTo(feed) { Quality = PictureQuality.Light, Every = 4 });

// On a monitor in the world, and in the interface.
var screen = new Material { Emissive = feed.Texture };
new Image(feed.Image);
```

- The window's camera is still the newest `Camera` entity, now among those without `DrawsTo`. `world.ActiveCamera()` keeps its meaning.
- A picture camera follows `Transform` and `Parent` and blends between ticks like any camera.
- Picture cameras draw before the window's camera. A picture that shows another picture, or itself, shows last frame's, so there is no recursion.
- A picture is a bindless texture, so materials and the interface use it with no binding work per draw.
- A picture can have a clear background with alpha, so a portrait or an item can sit over a panel.
- Pictures are freed with `content.Unload`, and a scoped entity's camera stops drawing when its state ends.

### 4. Quality, look and refresh

Quality per camera:

- `Light`, the default: lit surfaces, sky, one short sun shadow cascade, no history. No ambient occlusion, bounced light, volumetric fog, depth of field or anti-aliasing history, so it needs the least memory.
- `Low`, `Medium`, `High`, `Ultra`: what `GraphicsQuality` means for the window, applied to this view at the picture's size.
- A custom set of switches, for a game that wants one effect more or less.

A picture camera never draws finer than the window's own settings allow: an effect the player turned off stays off.
Each view with sun shadows draws its own cascades, sized by its quality.

Look per camera: a component beside the camera carries the picture's finish, the same settings `view.Effects` gives the window, so a feed can be green, grainy and in big pixels while the window is clean.

Refresh per camera:

- Every frame.
- Every N frames. Cameras on the same N are spread over different frames.
- On demand: the picture is drawn once when the camera is spawned and again when the game asks, for portraits and item icons.
- A picture that no drawn surface and no interface image showed last frame is skipped, whatever its refresh. A switch on the camera turns that off for a game that reads the picture another way.

Far from the window's camera:

- Picture cameras take part in choosing which lamps get shadow tiles, so a feed from another room shows lamps with shadows. When the atlas is full the window's camera wins.
- Light probes still follow the window's camera, so a feed from far away gets the sky's ambient light unless the place has baked lighting or a probe box of its own. This is a documented limit.

History and refresh:

- A camera that draws every frame keeps history, so anti-aliasing, occlusion and exposure work as in the window.
- A camera on "every N frames" draws without the effects that need history, whatever its quality, since stale history smears.
- An on-demand draw above `Light` draws a few frames in a row the first time, so the picture has settled before it is shown. It costs that once.

Colour:

- A picture holds finished display colour, with its look applied, which is what the interface wants.
- Shown on a surface in the world, it should look as it was made, not exposed, bloomed and graded a second time by the window. The builder gives materials a way to show a picture as a screen that glows steadily whatever the window's exposure.

The stats panel shows how many cameras drew and their GPU time.

### 5. Layers, markers and size

- An entity can carry layers, named by the game with an enum. A camera names the layers it draws. With neither, everything is drawn, as today.
- `Hidden` stays as it is. `AlwaysDrawn` keeps an entity out of every kind of culling. A layer the camera leaves out is how something is never drawn by that camera.
- Layers hide a thing from a camera's own picture only. Its shadow and its place in probes and reflections don't change, except that a camera's own sun cascades leave out what it doesn't draw.
- Studio subjects: an entity can be marked as drawn only by picture cameras. It is left out of the window, every shadow, the probes, reflections and bakes, so a character posed for a portrait never shows in the level.
- A picture camera can carry its own lighting, a key light and an ambient colour, in place of the scene's suns and sky light. A portrait then looks the same in a cave and at noon. Without it the camera is lit by the scene.
- Size culling: a draw whose ball covers less than about a pixel in a view is skipped. The threshold is a setting, with a switch, and matters most in small pictures.
- Size culling is on for every camera, the window's too. If a GPU reference picture changes because of it, the picture is looked at and updated in that pull request.

### 6. Occlusion culling

Built last, and kept only if it measurably helps the Crypt and the DungeonCrawler; otherwise it is left out and the reason noted in the design docs.

- On the CPU, per view: the big static draws nearest the camera are drawn into a small depth picture, and every other draw's bounds are tested against it. No GPU readback, so there is no lag of a frame, nothing pops, and it works in the browser.
- Occluders are chosen automatically from `Static` entities by size on screen, using their simplest version. Markers force a thing in or out.
- Only the camera's own draws are culled. Shadows, probes and reflections pick as before.
- A switch turns it off, as `Drawing.Culling` does for the view test.

`world.WasSeen` reports what each camera's pick kept, so it is right with or without this stage, only less strict without it.

### 7. Example and docs

- A new example scene shows a room watched by a few CCTV cameras on a wall of monitors, with a character portrait and a turning item in the interface.
- `docs/cameras.md` gains the helpers, picture cameras, layers and markers. `docs/rendering.md` gains the quality, look, refresh and culling settings. `docs/design/rendition.md` describes the per-view state and the occlusion test.
- The pull requests that change the screen carry before and after shots made with `--screenshot` and `--validate`.

## Order of work

Each is a pull request stacked on the last.

1. Gameplay helpers.
2. One state per view, with no change on screen.
3. Picture cameras at `Light`, shown on a material and in the interface.
4. Quality, look and refresh.
5. Layers, `AlwaysDrawn`, size culling and `WasSeen`.
6. Occlusion culling, measured.
7. The example scene and the last of the docs.

## Testing

- Helpers: hand-worked cases for perspective, orthographic, shifted, sheared and `WideAs` cameras, each proven able to fail.
- The refactor: the GPU suite's pictures unchanged, and the allocation tests still pass.
- Picture cameras: a GPU test reads a picture back and checks it shows what the camera faces; another checks a skipped picture isn't drawn.
- Culling: a test per step that a hidden thing is left out and a visible one kept, and that `AlwaysDrawn` wins.
- Before and after timings for the Crypt and the DungeonCrawler decide part 6.

## Left to the builder

- The names of the new types and calls.
- How the per-view object is split so no type passes Roe's limits.
- How "shown last frame" is tracked for a picture.
- The size of the occlusion picture, how occluders are chosen and the default pixel threshold.
- How many picture cameras one frame may draw before the rest wait a frame.

## Calls made by Claude, not the user

- `Light` is the default quality for a picture camera.
- Each view with sun shadows draws its own cascades.
- A picture camera can't exceed the player's own graphics settings.
- Mirrors, the overhead capture, FSR and camera-following light probes stay with the window's camera.
- `WasSeen` comes from the renderer's pick, and exact line of sight is left to physics.
- A new example scene instead of extending an existing one.
- Studio subjects and a picture camera's own lighting, for portraits and items.
- Picture cameras join the choice of lamp shadow tiles; far-away bounced light is a limit.
- Size culling is on for the window's camera too, at about a pixel.
- Cameras that don't draw every frame lose the effects that need history, and on-demand pictures settle over a few frames.
- A picture is finished display colour, and a screen in the world shows it without the window's exposure applied again.
