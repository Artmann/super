# Super design

Super is a C# game engine used as a library, with no editor.
Rendition is its renderer and stays a separate project.
The other pages in `docs` describe the engine as you meet it when making a game.
The pages in this folder record the reasons behind it, for people working on the engine.
Each area has its own file, so changes to different areas don't touch the same page.

## Super

- [Engine](design/engine.md): the game loop, views, cameras, input, game states, lifecycle state and the NuGet package.
- [World](design/world.md): entities, components, scenes and systems.
- [Interfaces](design/interfaces.md): `Super.Ui`'s layout, text, input and drawing.
- [Audio](design/audio.md): the mixer, the audio service and output.
- [Content](design/content.md): the asset pipeline, loading, JSON content, saves and user data.
- [Hot reload](design/hot-reload.md): reloading code and shaders while a game runs.
- [Physics](design/physics.md): bodies, characters, queries, joints and ragdolls.
- [Animation](design/animation.md): animation, pose modifiers, IK, cutscenes, tweens and splines.
- [Web](design/web.md): running a game in the browser.

## Rendition

- [Rendition](design/rendition.md): goals, decisions, the frame structure, headless runs, macOS and known simplifications.
- [Lighting](design/lighting.md): the BRDF, environment lighting, skies, fog, clouds and reflections.
- [Light probes](design/probes.md): placing, capturing and blending probes.
- [Lightmaps](design/lightmaps.md): lightmap UVs and layout, the path tracer, filtering and baking jobs.
- [Surfaces](design/surfaces.md): glass, subsurface scattering, decals, particles, grass, custom shaders, masks, toon shading and textures.
- [Post-processing](design/post-processing.md): the finish, grades, screen effects and upscaling.
- [GPU layer](design/gpu-layer.md): the layer over Vulkan, Direct3D 12 and WebGPU, choosing between them, resource lifetime and GPU culling of [placed models](rendering.md#placed-models).
- [Bakes](design/bakes.md): bake ids, freshness, the bake store and cache, and chunk bakes.
- [Ray tracing](design/ray-tracing.md): tracing from shaders and its debug view.
