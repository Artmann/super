# Bake design

This page explains how baked light is named, checked for freshness, stored, cached and drawn while a game runs.
It's for people working on the renderer.
For how a bake is made, see [Lightmaps](lightmaps.md).

## Bake ids

A bake stores light per static draw, so each draw needs a name that stays the same in every run, on every machine, whatever order the draws come in.
`DrawItem.BakeId` is that name.
Zero means the draw isn't static, so it stays out of every bake.
Only a `ModelDraw` with `Static` set gets one, from `view.Model(..., new ModelOptions { Static = true })` or the `Static` component.
The check below and the [freshness check](#each-frames-bakes) read it.

`StableHasher` (`src/Rendition/Baking/StableHasher.cs`) makes the hashes.
It feeds little-endian bytes to XxHash64 with seed 0, from the `System.IO.Hashing` package.
`HashCode` and `string.GetHashCode` are seeded per process, so they can't be used for anything kept between runs.

A float is divided by `StableHasher.Step`, a tenth of a millimetre, rounded to the nearest whole number in double precision, and that number is hashed.
Floats are never hashed as text, so culture can't change a hash.
Rounding makes negative zero hash as zero, and values a hair apart, such as a transform read back from a file, hash the same.
Two values just either side of a rounding boundary still hash differently, which is accepted since it only costs a rebake.
Values past about ±9e14 saturate, and every NaN hashes alike.

Nothing marks a value's type or where it ends, so a caller must feed the same sequence of values for each kind of thing it hashes.
A `Vector3` is its three floats and a `Matrix4x4` its sixteen, row by row.
A string is its UTF-8 length and then its bytes, so `"ab"` then `"c"` differs from `"a"` then `"bc"`.
Bytes, such as pixels, are their length and then themselves, unrounded.
`Reset` starts a hasher again from nothing, so a frame hashes every static draw with one hasher.

`BakeIds.Of(instanceHash, part)` (`src/Rendition/Baking/BakeIds.cs`) turns an instance's hash and a part number into an id.
It sets bit 63, so an id is never zero, and puts the part in the low 12 bits.
`BakeIds.Instance` clears those bits, giving the same value for every part of one instance, and `BakeIds.Part` reads them back.
A part runs from 0 to `BakeIds.MaxParts`, 4095, and `Of` throws `ArgumentOutOfRangeException` past that.

A static draw is held where it stands by its bake, so it can't move on its own.
`Render`, and `Capture` through it, throw `ArgumentException` for a draw with a bake id and bones, or with a bake id and a swim of nonzero amplitude, naming the draw and its id.
The check runs next to the decal check, before the frame waits on its fence or records anything, so the renderer stays ready for the next frame.
`Capture` clears its read-back buffer in a `finally`, so a frame that throws doesn't leave the next one copying into a freed buffer.
When no draw is static, the check reads one field per draw.

## Who owns a draw

A frame's baked areas are its `Baked.Space` and its `Baked.Chunks`.
`BakeAreas` (`src/Rendition/Baking/BakeAreas.cs`) decides which one owns a static draw or a light.
It returns `BakeAreas.Space` (-1), a chunk's index in the frame, or `BakeAreas.None` (-2).
It's pure and allocates nothing, since it runs once per static draw and once per light each frame.
A static model uses `OwnerOfModel`, and `BakeResolver` gives each Mixed or Baked light an owner with `OwnerOfLight`.

`OwnerOfDraw` takes the draw's sphere in world space.
The space owns the draw if the sphere touches its box at all: the centre is clamped into the box, and the draw counts when that point is within the radius.
The space is asked first, so a draw in both the space and a chunk belongs to the space.
Otherwise the first chunk whose box holds the sphere's centre owns it.
So a draw that only reaches into a chunk isn't in it, and one in two overlapping chunks belongs to the earlier one.
`OwnerOfLight` works the same way with a point: the space if its box holds the light's position, else the first chunk holding it.
Box faces count as inside.

`OwnerOfModel` takes every shown part's sphere in world space, in part order, and is `OwnerOfDraw` of their `Union`.
So a whole model always goes to one area, even when its parts straddle a chunk's edge.
It's the one rule for a model's owner.
Super gives the bake ids by it, and `BakeResolver` files those ids by it, both from the same spheres in the same order, so they always agree.

A chunk's box is in the chunk's own space, so a point is moved into chunk space first with `BakeAreas.IntoChunk`.
The transform is rigid (`BakeFiles.IsRigid`), so its inverse is the translation taken off and then the transpose of the rotation.
Each chunk-space coordinate is the dot product of the offset with one of the transform's first three rows.
This is done in doubles, so a chunk hundreds of metres from the origin keeps its edges to well under a millimetre.
`IntoChunk` is the one inverse every bake uses: for the owner checks, a chunk's bake ids and its lights' hashes.

A draw's sphere comes from `Renderer.Assets.BoundsOf(detail)`, the sphere `MeshDetail` found around the part in the model's units.
A part without detail is the point at its origin, with radius 0.
`BakeAreas.Transform` moves the sphere into the world: the centre goes through the transform, and the radius grows by its largest axis scale, as culling does.
`BakeAreas.Union` grows one sphere to hold several, such as every part of a model.
Each step keeps the bigger sphere when it already holds the other, or else spans from the far side of one to the far side of the other.
So the result holds every part but isn't always the tightest sphere.

## A static draw's ids

`DressedDraws.Fill` copies a model's shown parts into the frame's draws, and `DressedDraws.Dress` then sets each copy's transform, tint and the rest.
For a static draw it also calls `BakeIdentity.Assign` (`src/Super/Rendering/BakeIdentity.cs`).
It passes a `BakeIdDraw` (the model's identity, tint and transform) and the frame's `BakeIdAreas` (its baked space and chunks, and the `BakeIdScratch` the ids are worked out in).
`Dress` is static and takes the part spheres as an argument, so tests run it without a GPU.
`DressedDraws` reads the spheres from `Renderer.Assets.BoundsOf` into a buffer it keeps.

`Assign` moves each shown part's sphere into the world and asks `OwnerOfModel` which baked area owns the model.
When a chunk owns it, the draw's transform is made relative to the chunk: each row goes through `BakeAreas.IntoChunk`, the translation row as a point and the others as directions.
So every placed copy of a chunk gives its draws the same numbers to well under the hash's tenth of a millimetre, even hundreds of metres out.
A draw in the space or in no area keeps its world transform.

The instance hash is made of:

1. The model's identity.
2. For a draw a chunk owns, the chunk's name.
3. 1 and the tint, or 0 for none.
4. That transform.

The renderer finds a copy's lightmap by its id alone.
Without the chunk's name, the same door at the same spot in a cottage and a barn would share an id, and the barn would read the cottage's page.
A draw in the space or in no area adds no name.

Each shown part's id is `BakeIds.Of(instance, part)`, where `part` is the part's number in the whole model, not among the shown ones, so a mask doesn't renumber the parts it keeps.
The model's identity already fixes every part's mesh and material, so the part number is all a part adds.
A static model of more than `BakeIds.MaxParts` parts throws when drawn.
`View.Model` throws, through `ModelOptions`' check, for a static draw with a swim or a pose, so the renderer's own check never sees one from a view.

`ContentItems.IdentityOf(model)`, through `ModelIdentities`, hashes what the model is once, on its first static draw.
It keeps the hash until the model is unloaded or the content reloads.
The hash starts with a kind:

- 0, a built-in shape: its name, such as `cube` or `sphere`.
- 1, a cooked model: `IContentFiles.HashOf(name)`, the SHA-256 of its cooked bytes. `CookedFolder` gives the hash the manifest already keeps, without reading the file, and other `IContentFiles` hash `Read(name)`. The model is read once more (`ModelFile.Read`, with its by-hash textures left undecoded) for what it names rather than holds: each material shader's name, the SHA-256 of its SPIR-V, and each shader texture's name and `HashOf`. A texture the model keeps by hash is already in the model file's bytes.
- 2, a mesh made in code: its vertices with every field, its indices, whether it simplifies, its own texture's pixels, every surface field, each texture (a cooked one by `HashOf`, a generated one by its size, pixels, kind and normal-map flag), the shader's name and the SHA-256 of its SPIR-V, parameters, shader textures and array layers.

A shader's hash comes from `ModelIdentities.ShaderHash`, which is `ItemReads.ShaderHash` unless a test swaps it.
So editing a shader changes the ids of every static draw that uses it.
On the desktop it hashes the SPIR-V in the `shaders` folder beside the program.
The browser has only the web build, whose bytes differ.
So `Shaders.targets` (`HashDesktopShaders`) writes each fragment shader's desktop hash beside it as `shaders/web/name.frag.spv.sha256`, and the browser reads that.
A bake made on the desktop then has the same ids in the browser and is drawn rather than seen as stale.
A game that draws nothing static never hashes a model.

Every custom surface shader, `glow.frag` among them, includes `surface.glsl`.
So any change to `surface.glsl`, or a `surface_*.glsl` file it includes, changes those models' bake ids and makes a space bake that draws them stale until it's baked again.

A mesh made in code gets its lightmap UVs once, in `Content.Mesh(mesh, isStatic: true)`, through `GeneratedMesh.WithLightmapUvs`, before it's added.
The stored mesh is then both what the window uploads and what `IdentityOf` hashes.
So the identity covers the second UVs, and the same `GeneratedMesh` made with and without the flag hashes differently when the unwrap changed it.
Unwrapping on the first static draw instead would upload the mesh again mid-game and change its identity under its bake.
`Content` keeps the indices of code meshes made without the flag in a set, and drops one from it when it's unloaded.
`DressedDraws.Dress` throws for a static draw of one, after its `Static` check, so a dynamic draw costs nothing more.
Built-in shapes and cooked models always have lightmap UVs, so they're never in the set.

## Is the bake fresh?

A bake is kept with the hash of what it was made from, so a frame can tell whether it still fits.
`BakeInputHash` (`src/Rendition/Baking/BakeInputHash.cs`) makes a `BakeInputs` (`src/Rendition/Baking/BakeInputs.cs`) of four hashes, and `BakeInputs.Combined` hashes those four in order.
`BakeInputs.Changes(before)` names the parts that differ, always in the order `draws`, `lights`, `environment`, `settings`, so a stale bake can say why.
Each frame with a baked area calls these through `BakeResolver` (see [Each frame's bakes](#each-frames-bakes)).

`Draws` is the count of the area's static draws, then their `BakeId`s in ascending order.
For a space it then holds the count and, in ascending order, a `BakeInputHash.PlacedChunk` hash for each chunk that owns static draws.
That hash is the chunk's transform, rounded like every float, and the chunk's own `Draws`.
A chunk's draw ids are relative to the chunk, so without this, moving a chunk or swapping two chunks would leave the space's hash as it was, though its light now falls differently.

`Lights` is the count and the light hashes in ascending order.
For a space it then holds 1 and the sun's hash, or 0 when it has no sun.
A space's comes from `BakeInputHash.SpaceLights(lights, sun)`, which the caller hands to `BakeInputHash.Space`.
Sorting makes the hash the same whatever order the draws and lights come in.
It sorts a copy, on the stack for up to 256 values and in an array from `ArrayPool<ulong>.Shared` past that, so the caller's spans are untouched and a warm frame allocates nothing.
Hashing uses one `StableHasher` per thread, `StableHasher.ForThread`.

`BakeInputHash.Light(light, area)` hashes a Mixed or Baked light.
Realtime lights are never part of a bake, so they're never passed in.
`area` is where the light's baked area stands: the identity for a space, the chunk's own transform for a chunk.
The light is taken into the area with `BakeAreas.IntoChunk`, in doubles, so every placed copy of a chunk gives the same hash even hundreds of metres out.
The hash holds:

- The mode, position and range.
- The radius, where one that is 0 or less, or not finite, counts as `LocalLight.DefaultRadius`, as `LocalLights.RadiusOf` draws it.
- Whether it casts a shadow.
- For a spot, 1, its direction and both angles; for a point light, 0, since its direction is unused.
- Its radiance, but only for a Baked light. A Mixed light's direct light stays live, so a change of colour doesn't need a new bake.

`Key` only follows a shadow from frame to frame and `Volumetric` only lights the fog, so neither goes in.
`BakeInputHash.Sun(sun)` does the same for a `DirectionalLight`: its mode, direction and whether it casts a shadow, and its radiance when Baked.

`Environment` is `Renderer.EnvironmentHash` for a space and zero for a chunk, whose sky and sun are applied live.
`EnvironmentHash` hashes the bands and panels from the last `SetEnvironment`, kept as a hash when it's called.
It then adds the clear sky's turbidity as drawn (0 when off) and the `Environment.Intensity` of the last frame.
It follows what they hold, not the version count the light probes use, so setting the same environment again gives the same hash.

`Settings` holds:

- 0 for a space or 1 for a chunk.
- The area's own `TexelsPerMetre` (`BakedSpace.TexelsPerMetre` or `BakedChunk.TexelsPerMetre`), so two areas in one frame can differ.
- `BakeInputHash.BakerVersion`. Raising it makes every saved bake stale.
- For a space, its probe spacing.
- The area's box, since a bigger box means a different bake.

`Quality` isn't hashed.
It decides how long a bake runs, not what it shows, so a Preview bake counts as fresh; the file header records which quality made it.
A chunk's box is in its own space and its name is in the bake's path, not its inputs, so neither where a chunk stands nor what it's called changes its hash.

### Animated lights

A light that moves can't be baked, so the renderer notices which lights are changing and keeps them live.
`AnimatedLights` (`src/Rendition/Baking/AnimatedLights.cs`) is fed each frame the key and bake hash of every Mixed or Baked light, plus the frame's game time.
A `LightKey` is a flag for sun and a number, either `LocalLight.Key` or the sun's index, so a sun and a point light with the same number stay apart.
It keeps a small class per key (the last hash, when it last changed, and whether it was logged) in a `Dictionary`, and drops any key not seen this frame.

- A key seen for the first time isn't animated.
- A hash that differs from last frame's marks the key animated and restarts its timer, and the mark clears once `SettleSeconds` pass without a change.
- A key seen twice in one frame is pinned animated with its timer restarted.
- A clock that goes back clears everything, logged flags included.

The renderer keeps one, logging to `Console.Error`, and feeds it from `BakeResolver` on each frame that names a baked area.

`Settled` turns true once the frame time is `SettleSeconds` past the first frame the tracker saw, or past the frame where the clock went back.
Until then a moving light may not have been seen moving yet: on a game's first frame the swinging lantern is still in the bake's inputs, and only the second frame shows it moving.
The resolver asks the store quietly until then, so a bake made from `--bake`'s two seconds of play isn't reported stale on frame 1.

A steady frame allocates nothing, since the dictionary and a scratch list for dropped keys are reused.
It allocates only when a key first appears or a light is logged.
The log needs a light's kind, which `LightKey` doesn't carry, so an `Update` overload takes a third tuple item, `Spot`, and the plain one calls every local light a point light.

### Each frame's bakes

`BakeResolver.Resolve` (`src/Rendition/Baking/BakeResolver.cs`) decides, once a frame, which bakes are fresh and which lights they take over.
`Renderer.Render` calls it after the bake id and chunk checks, and after `EnvironmentSky.Follow`, since `EnvironmentHash` reads the sky and intensity that `Follow` sets.
`Capture` goes through `Render`, so it does the same.
A frame that names no space and no chunks returns the shared `BakeFrame.None` at once, before hashing, asking the store or feeding the tracker.
So a game without baked areas does no work and allocates nothing, and the renderer sets `Baking.LastFrame` to null.

Otherwise it runs in this order:

1. Each Mixed or Baked light gets its world-space hash, `Light(light, Matrix4x4.Identity)` or `Sun(sun)`, and all of them go to `AnimatedLights.Update` with the frame's time, before any area is hashed. Realtime lights are skipped, since they're never in a bake.
2. Each local light that is Mixed or Baked and not animated gets an owner from `BakeAreas.OwnerOfLight`: the space, a chunk, or none. One owned by a chunk is hashed again with `Light(light, chunk.Transform)`, so every copy of the chunk gives the same hash. An animated light is in no area's hash and stays live.
3. Each static draw (nonzero `BakeId`) counts in the space, whatever owns it, since every static draw blocks and bounces the space's light. When there are chunks, the draws are taken a model at a time: they're sorted by (`BakeIds.Instance`, transform, draw order), so a model's parts form a run even when other models' draws came between them. Each part's bounds go into the world with `BakeAreas.Transform`, and `BakeAreas.OwnerOfModel` picks the model's owner exactly as `BakeIdentity.Assign` did, so every id goes to the area that gave it. The transform in the sort keeps two copies of a chunk apart, since their draws share an instance hash. Only a chunk's own draws go in its hash, and a draw the space owns is never in a chunk's. One pass over the draws and one over the lights fill a list per chunk, so the work grows with the number of draws, not draws times chunks. The chunks are hashed before the space, so the space can add each owning chunk's `PlacedChunk` hash.
4. The space's suns are every sun in the bake. No sun gives a null sun hash, one gives its own hash, and several give one hash of their count and their sorted hashes. Suns never belong to a chunk.
5. Each area is checked with `IBakeStore.IsFresh(file, inputs)`, using `BakeFiles.Space(name)` or `BakeFiles.Chunk(name, inputs.Combined)`. While `AnimatedLights.Settled` is false it asks `IsFreshQuietly`, which gives the same answer without reporting a stale bake. The store is `Renderer.Baking.Bakes`, `NoBakes.Instance` by default, which answers false for everything. It's also `NoBakes.Instance` whatever `Bakes` is when the view has `RenderEffects.BakedLighting` in `Off`.
6. A light whose area is fresh keeps its mode in `BakeFrame.ModeOf`, and every other light reads as Realtime. A fresh area's Baked lights are listed in `DroppedLocalLights` or `DroppedSuns`, by their index in the frame's lists, once its bake has faded all the way in (step 7). Until then they're listed in `FadingLocalLights` or `FadingSuns` with the area's fade. The frame keeps these lists in a `FrameLightUse` (`BakeFrame.LightUse`), and each chunk's inputs, file and state in a `FrameChunkBakes` (`BakeFrame.ChunkBakes`). A fresh chunk never frees the space's lights, and a fresh space never frees a chunk's.
7. Each area's fade comes from `BakeArrivals.Arrive`, described below.

`BakeArrivals` keeps an `Arrival` per file name: whether the area was drawn live last frame, and when its bake arrived.

- The first frame that names a file gives 1 when it's fresh, so a level load or a screenshot never fades.
- A file that was live (not fresh, and not a chunk whose fresh bake is still pending in the pool) and is fresh now starts a fade at `FrameView.Time`. The fade runs `smoothstep(0, FadeSeconds, Time - At)` and ends at 1.
- A pending chunk gives 0 without counting as live, so a saved bake that only has to reach the GPU shows at once.
- Time that goes back, or `FadeSeconds` of 0, ends the fade.
- A file no frame named is pruned at the end of `Resolve`, so the next frame that names it is its first again, and a frame with no area clears them all (`ForgetArrivals`).

The renderer keeps one resolver, so a game that draws an extra view naming no area every frame, between frames that do, never sees a bake fade.
`BakeFrame.SpaceFade` and `ChunkFade(i)` give the result, 0 for a stale area.
`Renderer.Baking.FadeSeconds` sets the resolver's `FadeSeconds`, 0.5 by default; a resolver made on its own, as tests make, starts at 0 and never fades.
Super's `SceneRenderer` sets it to 0 when it's made, so a screenshot, recording, profile or bake never catches a bake half faded in, and `WindowPlay.Run` sets 0.5 for play.

When something was dropped, `Render` draws a copy of the frame view whose `Lights` and `LocalLights` leave those lights out.
It does this by calling itself once more with a flag set, so the second pass doesn't resolve again.
`BakeFreshness.Without` copies the kept lights into an array the renderer keeps, grown only when a frame has more lights, and returns the frame's own span untouched when nothing is dropped.
Its overload with a fading list and a `dim` function also keeps each fading light, with `Radiance` scaled by 1 − fade.
So the live light hands over to the bake as it comes in, and the area never goes darker than either end.

Light probes see the scaled light too, but they never freeze: each change of a light's radiance marks the probes in its range dirty, and settled probes keep being refreshed.
A reflection capture made mid-fade would keep the half-faded picture, so `RendererReflections.LightingHash` holds whether any bake drawn is still fading.
It changes once more when the fade ends, and the capture after it matches one made when the level loads with the bake saved (`BakeFadeGpuTests`).
With no fresh bake nothing is dropped, so frames look exactly as they would without baked areas, to the byte (`NoBakeGpuTests`).
A fresh space's lightmaps take a dropped light's place (see [Drawing a bake](#drawing-a-bake)).
So do a relit chunk's, once its pages are resident in the pool (see [Chunk bakes on the GPU](#chunk-bakes-on-the-gpu) and [Relighting a chunk](#relighting-a-chunk)).

The sky is worked out once, from the original view.
The second pass skips `EnvironmentSky.Follow`, and `FrameUniformWriter.Write` reads the `SkySun` that `Follow` stored rather than `SkyModel.Sun` of the view it draws.
So a dropped Baked sun keeps lighting the sky and keeps its disc, and the sky isn't baked again without it each frame (`BakedSunGpuTests`).

#### The resolver's helpers

The renderer keeps one `BakeResolver`; tests and tools make their own.
It hands parts of the work to helpers in `src/Rendition/Baking`:

- `BakeLightOwners` hashes the lights, gives each an owner and hands the lights of fresh bakes over (steps 1, 2, 4 and 6).
- `ModelOwners` files the static draws a model at a time (step 3).
- `SpaceDraws` gathers the space's draws and placed chunks.
- `BakeFileNames` caches the file names by (name, hash), so `BakeFiles.Chunk` and `BakeFiles.Space` run once for each distinct key. The cache is cleared if it passes 1024 names.
- `BakeArrivals` keeps the fades (step 7).

Together they keep every array, list and dictionary they need and only grow them (`ReusedArrays`), and the resolver keeps the `BakeFrame` it fills.
The model sort uses one cached `Comparison<int>`, since sorting with an `IComparer` makes a delegate on every call and a struct comparer is boxed.
So a steady frame allocates nothing, which `BakeResolverTests` checks with chunks, static draws and dropped lights.
The only other garbage comes from a store that allocates in `IsFresh`.

Because the frame is reused, the `BakeFrame` a call returns is valid only until the next call, `Baking.LastFrame` included.
Keep what you need from it, not the frame.
The resolver expects the chunks to have passed `BakeFiles.IsRigid`, which `Render` checks first.

### The bake store

`LightBakeStore` (`src/Rendition/Baking/LightBakeStore.cs`) is the `IBakeStore` a Super game uses.
It reads files through a `Func<string, byte[]?>`, so Rendition doesn't need to know where content lives.
`SceneBakes` gives it `ContentItems.Files.Read` for names whose kind is `ContentKind.Data`, so it sees the cooked bakes, and it logs to `Console.Error`.

`Saved(file)` and `SavedQuality(file)` read a file's header with `LightBakeFile.ReadInputsAndQuality` the first time either is asked about.
They keep its inputs and quality in a `Dictionary`, or null for a missing file or one that can't be read.
That covers a header that throws `InvalidDataException`, or a read that throws `IOException` or `UnauthorizedAccessException`, such as while a cook replaces the file.
A failure is logged once with its message and kept until `Forget`, so the file is tried again after the content reloads rather than every frame.

`IsFresh` compares the kept inputs with the frame's by value.
When they differ it logs once per file, kept in a `HashSet<string>`, joining `BakeInputs.Changes` into "draws, lights and environment".
A missing file isn't logged.
`IsFreshQuietly` makes the same comparison and logs nothing, so it doesn't use up a file's one report either.
Once every area's file has been asked about, a frame reads nothing and allocates nothing, the stale path included, which `LightBakeStoreTests` checks with `GC.GetAllocatedBytesForCurrentThread`.

The header cache isn't thread-safe, so `IsFresh`, `Saved`, `SavedQuality` and `Forget` are called from the render thread only.
`Load` reads a whole file with `LightBakeFile.Read`, keeps nothing and only calls the read function.
So the chunk pool calls it from a worker thread while the render thread goes on; `CookedFolder.Read` is `File.ReadAllBytes` on a volatile manifest, which is safe alongside.

`Forget()` clears the headers and the stale reports, so the next frame reads the headers again and logs again.
It also counts up `Reloads`, so the renderer reads the bake it holds again.
`SceneBakes.Follow` calls it when `ContentItems.Files` is a different object or `ContentReader.Reloads` has moved since the last frame; `ContentReader.Reload` counts up right after it refreshes the files.

`Forget(file)` drops one file's header and stale report instead, and doesn't count `Reloads` up.
Counting it up would make the renderer let go of every chunk bake on the GPU and upload them all again.
Instead it records the file for `IBakeStore.TakeForgotten`, which the renderer drains in `FrameBakes.TryResolve`.
That takes the file off the unreadable set and calls `ChunkBakePool.Forget`, which touches just that entry (see [Chunk bakes on the GPU](#chunk-bakes-on-the-gpu)).
It reads no file and waits for nothing, so the other chunk bakes stay resident.

`Load`, `Reloads`, `TakeForgotten` and `SavedQuality` are on `IBakeStore` with defaults:

- `Load` gives null.
- `Reloads` stays 0.
- `TakeForgotten` gives none.
- `SavedQuality` gives null, so a background bake counts a fresh area as done.

So a store that only answers `IsFresh` still works, and its areas count as baked with live soft light.
A store with a `Load` of its own, `LightBakeStore` among them, has no such excuse.
When its `Load` gives null for a file it called fresh, the file went after its header was read, such as when it's removed without a reload calling `Forget`, and the renderer treats it as unreadable (see [Drawing a bake](#drawing-a-bake)).
`ReadableBakes.GivesLightmaps` tells the two kinds of store apart from the store type's interface map, once per type.
`WindowBakes.BakeCheck` asks the same store's `Saved` and prints what `Changes` names, so `--bake-check` judges the bake the game would draw with.

Each area's texel density is on the area (`BakedSpace.TexelsPerMetre`, `BakedChunk.TexelsPerMetre`), not passed to the resolver, since it's part of what the scene asks for, like probe spacing.
`Renderer.Baking.Bake` and `BakeChunk` throw when their `BakeSettings.TexelsPerMetre` isn't the area's, since the bake they made would never be fresh.

### Drawing a bake

When a frame's space is fresh, `FrameBakes.TryResolve` (`src/Rendition/FrameBakes.cs`) makes sure its bake is on the GPU (`SpaceBake.Load`).
The loaded bake is keyed by its file, its combined inputs, the store and the store's `Reloads`, so a frame that matches reads nothing.
Otherwise the old pages are destroyed and `IBakeStore.Load` reads the file.

`BakePages.CheckSpace` checks that the page counts agree, that each page's bytes fit its size and format (`TextureData.LevelSize`), and that every draw's page exists.
`CheckProbes` checks the probes:

- The two atlases and the grid come all or none.
- The grid's spacing and corners are finite, and the spacing is above 0.
- It holds at most `BakeFiles.MaxSpaceProbes`.
- Each atlas is as wide as the bake's 64 columns of tiles (`BakedProbeAtlas.IrradianceAtlasSize`, `DepthAtlasSize`) and tall enough for a row of tiles per 64 probes, so `bakedProbeIrradiance` in `soft_light.glsl` finds every probe's tile.

Each page becomes a one-level linear texture with clamped edges, three a page: irradiance, direction and mask, with a missing mask as -1.
Each draw's `LightmapRect` becomes a `GpuLightmapRect` keyed by bake id: the rect's scale and offset and the three texture indices.
The instance buffer adds the copy's relit chunk, or -1 (see [Relighting a chunk](#relighting-a-chunk)).
`Rgba16f` irradiance from an uncooked bake goes up as `TextureFormat.Rgba16f`, eight bytes a pixel, a format only these pages use.
`CookedTexture` rejects it, since a cook never writes it.
The bake stays loaded through frames that don't draw it, so turning `BakedLighting` back on reads nothing.

A file that throws `InvalidDataException`, `IOException` or `UnauthorizedAccessException` while it's loaded or checked is logged once to `Console.Error`.
It's added to the unreadable set of `ReadableBakes`, the wrapper the resolver asks instead of `Renderer.Baking.Bakes`.
So is a file whose store has its own `Load` but gives null for it ("The file is gone, though its header was read as fresh.").
`ReadableBakes` answers not fresh for that file, so the frame is resolved again and the space's Baked lights come back.
The set is cleared when `Bakes` is another object or its `Reloads` moves.
Anything else thrown while the pages are made, such as a full texture table or running out of device memory, isn't the file's fault.
It destroys the pages made so far through the same deferred path and is rethrown.
Chunks are loaded by the pool below, which drops a chunk bake the full table refuses rather than throw.

#### Without the bindless table

A device without the bindless table, as in the browser, can't read a page from a table slot.
So `AssetsAndBakes` gives `SpaceBake` a `LayeredPages` there.
The irradiance pages become the layers of one texture array, and the direction pages followed by the mask pages the layers of another.
`BakeBinds.ShowPages` shows both to the shaders as `lightmapHalfPages` and `lightmapBytePages`.
`BakePages.LayerRects` gives each draw's rect layer numbers instead of table slots: page p's irradiance and direction are layer p of their arrays, and its mask is layer count + p.
An array's layers share one size and one format, so `BakePages.CheckLayers` turns away a bake that mixes them, which is then unreadable like any other, and its area is lit live.
The probe atlases stay textures of the table, which `ShowAtlases` names for the captures and the lighting pass.
Unloading destroys the arrays and puts `BakeBinds` back to white.

The chunk pool's pages are table slots, which those shaders can't read either, so there `FrameBakes` is made with `drawsChunks` off.
Its resolver then answers every chunk as never resident, so a baked chunk stays pending and is drawn with its lights live, as a chunk whose bake hasn't arrived is.

#### In the G-buffer

While the G-buffer pass records, `InstanceBuffer.Lightmaps` holds the loaded rects.
`AddCopies` and `AddPlacings` write each copy's `GpuLightmapRect` into a buffer at set 0 binding 10, 48 bytes a copy, beside the instance matrices.
That's the draw's `BakeId` looked up, or all -1 for a copy with no bake id or none in the bake.
Reflection and light probe captures draw the G-buffer the same way, so they see the space's baked light as the camera does.
They set no `Chunks`, so they draw a chunk's surfaces lit live, though without the `Baked` lights a fresh resident chunk takes out of the frame's light list.
The shadow passes see no rects.

`gbuffer.vert` reads the rect by `gl_InstanceIndex`.
It passes on the lightmap uv, `Uv2` times the scale plus the offset, at location 7, and the three texture indices, flat, at location 8, with the copy's chunk in w.

`writeBaked` in `surface_baked.glsl` samples the pages at level 0 and writes G-buffer target 4.
That's the irradiance over pi, turned by `(n·d * 0.5 + 0.5) / max(0.5, v·d * 0.5 + 0.5)`.
Here `n` is the shaded normal, `v` the vertex normal and `d` the direction page unpacked to -1..1.
So a normal map still shows under baked light, and an even sky (`d` near 0) leaves it unchanged.
The floor, `LIGHTMAP_LEAST_SHARE`, is the share a `d` the baker made in front of `v` always has, so such a texel is unchanged by it.
A `d` behind `v`, which a gutter texel or a smooth-shaded edge can give, would otherwise divide by nearly 0; with the floor the light is turned up at most twice.
Alpha is 1.
Target 5 gets the mask page, or 1.
A copy without a lightmap, and a ghost, writes 0 and a mask of 1.

Target 6 stores the reflection-source mask in `R8Unorm`.
The pass clears it to 0.
Opaque shaders write 1 for visible geometry that opts in through `MATERIAL_REFLECTION_SOURCE`, and 0 otherwise.
Custom transparent shaders sample the mask at set 2 binding 6 through `transparentReflectionSource`.
They read the [reflection-source capture](lighting.md#the-reflection-source-capture) at binding 7 through `transparentPlanarReflection`.
A material with `MaterialFlags.NoSceneColorCopy` is drawn without a copy of the scene behind it.
So is one whose shader never reads `sceneColor`: `GlassShaders` looks for its binding in the shader's code, where the optimizer has dropped it if nothing reads it.
A shader compiled again while the game runs counts as reading it from then on.

#### In the lighting pass

`lighting.frag` reads target 4 at set 1 binding 13 and target 5 at binding 14.
A pixel with alpha above 0.5 takes `baked.rgb` times its diffuse colour in place of the soft light from the sky or probes, and keeps its translucency.
Its diffuse occlusion is the material's AO times `mix(1, screen AO, 0.5)` (`LIGHTMAP_OCCLUSION`), since the bake already holds the shade.
Specular occlusion is unchanged.
`RendererReflections.LightingHash` adds the loaded bake's inputs while lightmaps or the bake's probes are drawn, so the probes are captured again when the bake changes.
With no bake, every pixel's alpha is 0 and the frame is the same to the byte.

#### The bake's probes

The bake's probes light what has no lightmap.
`SpaceBake.Load` puts the two probe atlases in the material table beside the pages, as one-level linear textures with clamped edges.
It adds them to `Pages`, so they're destroyed with them, and `LoadedBake.Probes` keeps the grid and the two texture indices.
`FrameBakes.SpaceProbes` gives them while the space is fresh, which also means `BakedLighting` is on, and clears them otherwise.

The frame uniforms then carry the grid in `bakedProbeMin` and `bakedProbeCounts` (w is 1 while they're drawn).
They carry the box in `bakedSpaceMin` and `bakedSpaceMax`, whose w components hold the irradiance and depth atlases' indices.
All are 0 with no fresh bake.
`bakedFade.x` holds the space's fade from `BakeFrame.SpaceFade` while its lightmaps or probes are drawn, and 1 otherwise.
`bakedProbeWeight` multiplies by it, and so does the alpha `writeBaked` gives a space's lightmapped pixel, so a space's bake fades in as a whole.

The atlases are read through the material table (set 2 binding 0, which the lighting pass binds for the materials) rather than new lighting group bindings.
The lighting group is only made again while the GPU is idle, so a bake loaded or dropped would have to wait for the GPU to remake it.

`bakedProbeIrradiance` in `soft_light.glsl` reads the atlases with the same weights as the live `probeSum`: facing, visibility from the depth moments, trilinear, and no probe inside a wall.
It reads from 2D textures laid out in `BakedProbeAtlas.Columns` (64) columns rather than the live atlas layers.
It reads at level 0 with `textureLod`, since the material table's sampler filters anisotropically and neighbouring pixels can read different tiles, so derivatives would pick a wrong level.

In `lighting.frag`, `softLight` first reads the bake's probes when the unbiased point is inside the space's box (`bakedProbeWeight` above 0).
Where they give -1, because no probe of the bake sees the point, it falls through to `liveSoftLight`.
That tries `probeIrradiance`, which reads the view's fixed grid (`view.Indirect.LightProbes(...)`) and then the camera's cascades, and then the sky.
The box test matters: the lookup clamps to the grid, so a point within a spacing past the last probe still weighs it (`BakedProbeGpuTests`, which also checks the fall through to live probes inside the box).
Near the box's faces the two are blended (see [Edge bands](#edge-bands)).
Transparent surfaces and particles don't read probes at all.

#### The shadow mask

The mask shadows Mixed lights.
`SpaceBake.Load` keeps the file's `Channels` as a key-to-channel dictionary in `LoadedBake`.
While `FrameBakes.SpaceLightmaps` is set (the space fresh, `BakedLighting` on, rects loaded) or a chunk is relit, `ChunkRelight.AssignMaskSlots` works out the frame's slots in `FrameMaskSlots`.
[Shadow mask channels](#shadow-mask-channels) explains how chunks share them.

For the space, the first sun that `BakeFrame.ModeOf` calls Mixed takes channel 0.
That's the same rule `ShadowMaskChannels.Assign` followed at bake time over the suns the bake held (Mixed and not moving), so nothing more is stored for it.
Its index is moved down past the Baked suns before it, since the frame drawn leaves those out.
A local light takes its listed channel while `ModeOf` still calls it Mixed.
Every other frame clears both.
Each of these is a frame slot, which for the space is its channel.

The sun's slot goes in `GpuLight.Radiance.w`.
A local light's goes in `GpuLocalLight.Fade.w` (the `maskChannels` argument of `LocalLights.Prepare`), packed beside the shadow flag as `castsShadow + 2 * (channel + 1)`.
So -1 for none packs as 0, and `localMaskChannel` in `light_data.glsl` unpacks it.
Two Mixed suns that swap places in the frame keep the bake fresh, because the sun hashes are sorted, so the new first sun reads the other's channel.
Storing the sun's hash beside channel 0 would close that gap, at the cost of a file version.

`lighting.frag` samples the mask once per pixel, only when the pixel is lightmapped.
`maskedVisibility` changes a light's visibility only when the pixel is lightmapped and the light has a channel.
The mask's unused channels hold 0, so the -1 is what keeps a light without one from going dark.

- A light with a shadow map takes `min(mask, real-time)`. Past the last cascade `shadowVisibility` gives 1, so there the mask alone shadows the sun, while a moving object's real-time shadow still falls inside the cascades.
- A light with no shadow map or no tile takes the mask in place of the screen AO it would use.
- A pixel without a lightmap writes a mask of 1 and keeps what it had (`ShadowMaskGpuTests`).

### Chunk bakes on the GPU

A chunk's bake goes through `ChunkBakePool` (`src/Rendition/Baking/ChunkBakePool.cs`), which the renderer keeps one of.
It loads bakes off the render thread and spreads their uploads over frames, so a chunk arriving never stalls a frame.

The resolver asks it through `BakeResolver.ChunkResident`, a hook called only for a chunk whose file is stored and fresh.
When the store has no `Load` of its own (`GivesLightmaps`), the hook answers true at once.
Otherwise `ChunkResidency` calls `ChunkBakePool.Use(file, store)`, which marks the file used this frame and returns its `Entry` when its pages are all on the GPU, or null.

A file asked about for the first time gets an entry and a `Task.Run` that calls `IBakeStore.Load` and `ChunkBakeCheck.CheckPages`.
`CheckPages` checks:

- The five transfer pages: sky red, green and blue and sun as `Rgba16f`, sun tint as `Rgba8`, all one size, at least 1x1.
- At most one irradiance page and one mask page, and as many direction pages as irradiance ones. A chunk lit only by the sky and suns has a mask page but no irradiance or direction page.
- Each plain page's size, and each page's bytes against `TextureData.LevelSize`.
- That every rect is on page 0.

Its result, the bake or the exception's message, comes back through a `ConcurrentQueue`.
A chunk that isn't resident is added to the frame with `FrameChunkBakes.Add` and a `ChunkBakeState` that says pending.
It counts in `ChunkPending`, not `ChunkFresh`, and its Baked lights stay live, so a frame never draws half a bake.
`Render` never waits on the worker.

`ChunkBakePool.EndFrame` runs once a frame, as the frame's command list begins.
It hands what the GPU may still read to the frame's retire lists, which free it once the frame's fence has signalled, so nothing is freed while a frame in flight uses it.
In order, it:

1. Takes what the workers finished. A failure removes the entry and goes to `ReadableBakes.ChunkUnreadable`, which logs it like a space's and adds the file to the unreadable set, so the chunk is lit live until a reload. A loaded bake gets one empty one-level linear texture per page.
2. Lets go of every entry no chunk named this frame.
3. Uploads through its `ChunkPageUploader`, below.
4. Drops the bakes the table refused, and swaps in finished replacements.

The uploader plans one band of rows per page, in order, until `UploadBudget` is spent.
That's `ChunkBakePool.ChunkUploadBudget`, 8 MB, unless a test sets less.
It always moves at least one `GpuTexture.RowUnit` (4 rows for block-compressed pages), so a page bigger than the budget still moves.
Each band goes to `GpuTexture.WriteRows` (`GpuDevice.WriteTexture` with `FirstRow` and `Rows`) and lands with the frame's other writes, ahead of the frame, whose retire list frees its staging.
A page is sampled only once its last band has landed and it has joined the resource table with clamped edges.
When a bake's last page is in, its rects become `GpuLightmapRect`s with its irradiance and direction slots and a mask of -1, since a chunk's mask page is read through its `ChunkData`, and the bake's bytes are let go.

Before a page's last band is recorded, the pool asks the table's `Textures.HasRoom` (a `BindlessSlots`).
A full table would free the texture it refuses at once, while this frame's and older frames' copies may still be writing it, so the band isn't recorded.
The bake is refused instead: it's let go the deferred way, pages already in the table included, and reported through `ChunkUnreadable`.
The message says the material table has no room, since the renderer holds at most 4096 textures (1024 on Direct3D 12, 955 on MoltenVK).
The chunk is then lit live until a reload, and nothing escapes `Render`.

#### Counting frames

The pool counts frames by calls to `EndFrame`, and lets a bake go when `EndFrame` runs with no `Use` of it since the last one.
That holds because the renderer draws one view a frame: each `Render` presents one image, and reflection and light probe captures neither resolve bakes nor call `Use`.
Super never draws two views in one frame.
Camera transitions show a held picture of the outgoing shot, not a second view, and there's no split screen.
A renderer that drew two views a frame would let go of the first view's chunks after the second view, and read them again on the next frame, so it would need to count presented frames instead.

#### Each chunk's rects

A chunk's rects are never merged with the space's or another chunk's.
Copies of one chunk name can hold different bakes, one per set of inputs, whose rects share bake ids, so a merged dictionary would hand a pending copy a resident copy's rect.
`InstanceBuffer.Lightmaps` holds the space's rects alone, and `InstanceBuffer.ChunkLightmaps` holds each relit chunk's rects by chunk index (`ChunkRelight.Lightmaps`, filled in `ChunkRelight.Find`).
A copy is looked up in its own chunk's rects when `Chunks` gives it one, and in the space's otherwise.
A copy whose chunk isn't relit, being pending, stale or unowned, gets chunk -1 and finds nothing among the space's rects, so it's lit live.
A hash of the named files goes into `RendererReflections.LightingHash`, so reflection probes are taken again when a chunk bake arrives or goes.

#### Reloads and replacements

A change of store or `Reloads` calls `ChunkBakePool.Clear`, which lets go of every entry the deferred way.
A file the store forgot by itself (`TakeForgotten`) goes through `ChunkBakePool.Forget`, which touches that entry alone.

- A forgotten entry that isn't resident yet is let go as eviction does: its textures retire after the frames using them, and its read's result is ignored.
- A resident one is only marked stale and keeps drawing. The next `Use` starts a replacement read into a second map, and the replacement goes up like any new bake. At the end of the frame where its last page goes up, it takes the old entry's place and the old one is released. So a bake written over, such as a Final over a Preview, never flickers to live light.
- A replacement that can't be read or put on the GPU is dropped with the old one, and the chunk is lit live as any unreadable chunk is.
- Forgetting again while a replacement is read drops that replacement, and a frame that names neither lets both go.

`Pending` counts replacements too.
Inside the pool, `HeldBakes` keeps the entries and their replacements by file, and `PageUploads` keeps the bakes going up, counts the resident ones and lets a bake's pages go.
The sky and sun transfer pages are read as [Relighting a chunk](#relighting-a-chunk) describes.

### Shadow mask channels

A bake's shadow mask has four channels, so each Mixed light that needs one is given a channel no overlapping light uses.
`ShadowMaskChannels.Assign` (`src/Rendition/Baking/ShadowMaskChannels.cs`) does this for a space and returns a `SpaceMaskChannels`: one channel for each sun and each local light, in the order given, where -1 means none.

The first Mixed sun takes channel 0, and any other sun gets none.
A local light is a member when it's Mixed and `BakeAreas.OwnerOfLight` says the space holds its position, the same rule that puts it in the space's hash, so a light the bake doesn't hold has no mask.
This covers lights that cast shadows and lights with no shadow tile alike, since a light with no tile is shadowed by the mask alone.
Members are sorted by (`Key`, index in the frame) and coloured greedily.
Each takes the lowest channel, from 1 when a sun has 0, that no earlier member with an overlapping range has taken.
Two ranges overlap when the distance between the lights is less than the sum of their ranges.
A member with no channel left is skipped by the lights after it, and its `Key` goes in `Unassigned`, in ascending order, for the bake report.
Keys make the result the same whatever order the frame lists the lights in; two lights sharing a key are told apart by index, the one case where order shows.

`ShadowMaskChannels.AssignChunk` does the same for a chunk, with three differences:

- A chunk has no sun channel, so the first Mixed light takes channel 0.
- A light belongs to the chunk when it's Mixed and its position, taken into chunk space with `BakeAreas.IntoChunk`, is inside the chunk's box (edges count).
- The colouring runs in chunk space: members are sorted by (`BakeInputHash.Light` with the chunk's transform, index in the frame) rather than by `Key`, and overlap is measured between chunk-space positions.

Every placed copy of a chunk gives its lights other keys but the same hash, so each light gets the same channel in every copy, which the one chunk bake relies on.
A light left without a channel has its `Key` added to `unassigned` in ascending order, and two lights with one hash (the same light twice) are told apart by index.

#### Frame slots

Those are bake channels, one set of four per bake.
A frame draws the space's bake and any number of chunk bakes, and the lighting pass reads one mask per pixel, so the frame works in four frame slots instead.
`MaskSlots.Assign` (`src/Rendition/Baking/MaskSlots.cs`) hands them out each frame, from `FrameMaskSlots.Assign`, without allocating.

The space keeps its channels as its slots.
The Mixed sun, when drawn, holds slot 0, and each Mixed local light in the file's `Channels` holds its channel.
Those slots count as held everywhere, since the space's lights carry no position there.

Then each Mixed local light owned by a relit chunk takes a slot greedily, smallest `Key` first.
A light qualifies when its owner (`BakeResolver.LightOwners`) is a relit chunk and its chunk-space hash (`BakeResolver.LightChunkHashes`) is in that bake's `ChunkChannels`, kept on the pool's `ChunkBakePool.Entry.Channels`.
It takes the lowest slot that isn't held by the space, by an earlier light of the same placed chunk, or by an earlier chunk light whose world range overlaps it.
The chunk's index rides in the `chunkLights` tuple for that.

One placed chunk has one table, which can name only one of its channels per slot, so its own lights never share a slot however far apart they are.
The chunk bake also gives channels in chunk-space hash order while the frame goes by key, so the overlap test alone could pair them wrongly.
So two copies of one chunk side by side, whose lights are both channel 0 in the one bake, take two slots, while lights far apart in different placed chunks share one.
A light left with no slot keeps only its real-time shadow, and its key goes in `BakeFrame.UnslottedLights`, ascending.

A light's channel in the lighting pass (`GpuLocalLight.Fade.w`) is its frame slot.
Each bake's surfaces translate when they write the G-buffer: `writeBaked` writes `outShadowMask[s]` from the bake's channel `table[s]`, or 1 where the table is -1 (`frameMaskSlots` in `surface_baked.glsl`).
A chunk's table is `ChunkData.maskSlots` (`GpuChunk.Mask0` to `Mask3`) and its mask page `ChunkData.pages.y`.
The space's table is `spaceSlots` in the chunk buffer's header: the identity, with -1 in each slot a chunk light took, so a space surface never reads its own channel for another bake's light.

The 1 matters.
A surface that a neighbouring chunk's lamp reaches has nothing for that lamp in its own bake, and 1 leaves it the lamp's real-time shadow (`ShadowMaskGpuTests`).
With no chunk relit, the slots are the space's channels and `spaceSlots` is the identity.
A chunk's copy in a reflection or light probe capture has no rect at all, so it's lit live and writes 1 in every slot.

### The bake cache

`BakeCache` (`src/Super/Rendering/BakeCache.cs`) keeps the chunk bakes made on this machine, which a player's machine can't get from cooked content.
Files go in `BakeCache.FolderFor(gameId)`, in the game's local app data and not the roaming folder:

- `LOCALAPPDATA\{id}\Bakes` on Windows.
- `~/Library/Caches/{id}/Bakes` on macOS.
- `$XDG_CACHE_HOME/{id}/bakes` or `~/.cache/{id}/bakes` on Linux.

They use the same names as the content's bakes, which hold the input hash.
`BakeCache.PlayFolder` picks the folder for live play: `Bakes` inside `--user-data` when it's given, otherwise `FolderFor`.
When `FolderFor` finds no folder in the environment, there's no cache, and one line says why.
`Game.Run` looks up the player's user-data folder only when it uses it, so `--user-data` works where the environment names none.
`SceneBakes.BakeCache` is null by default, and `ReadBake` asks it only for a name the cooked content doesn't have as data, so a cooked bake always wins.
A bake is read where `ReadBake` already runs, which can be on the render thread (see the limits below).

A file's last-write time is when it was last used.
`Read` and `Write` set it from a `TimeProvider`, so tests drive it with a `FakeTimeProvider`.
`Write` puts the bytes in a `.tmp` file next to the target and moves it over the target, so a reader never sees half a bake and a crash leaves the old one.
The `.tmp` files are left out of the size and of reads.

After a write, the cache deletes the files used longest ago, by time and then by name, until the total is at most the capacity.
The capacity is 512 MB unless the constructor is given another.

- The file just written is never deleted, even on a tie.
- A delete that fails because the file is in use is left for a later write.
- A file larger than the capacity isn't kept, and the one of that name is deleted, or left for a later write when a reader holds it open.

Names are keyed with forward slashes, so `lighting\a.lightbake` and `lighting/a.lightbake` are the same bake.
The cache never raises `Reloads`: a bake written over a damaged one calls `LightBakeStore.Forget(file)` (see [The bake store](#the-bake-store)).

#### Threads

Writes come from the thread pool and reads from the render thread, so a read never waits for file work in another thread.
One lock guards a small map in memory and is never held across file I/O.
A write goes to a temp file of its own name (`{name}.{guid}.tmp`), so two writes never share one, and is moved in outside the lock.
Trimming runs under a second lock that only writes take, and deletes outside the map's lock.
A read opens the file with `FileShare.Delete`, so a move can replace it meanwhile.

The last four bakes written are also held in memory until each is read once, so the re-read after `Forget(file)` touches no disk.
A read from memory is written onto the file's use time by the next trim.
The held bakes are also bounded by bytes, 64 MB unless the constructor is given another: the oldest go first, and a bake larger than the bound is kept on disk only.

A problem setting a use time never fails a read or a write.
A file that can't be opened or read (locked by another handle, a folder in its place, no access) counts as not kept, so the chunk is baked again.
The first write of a session sweeps `.tmp` files last written over an hour before the `TimeProvider`'s now, left by a crash.
It goes by the last-write time, since not every file system keeps a creation time.

`BakeCache` hands the work to three parts: `HeldBakes` holds the bakes in memory under its lock, `CachedBakeFiles` does the file work in the folder, and `BakeCacheTrimmer` sweeps and trims under the second lock.

#### Not yet

- A bake cached in an earlier session isn't in memory, so the first time its name is asked for it's read from disk, synchronously, on the thread that asks, which can be the render thread. It's one file read per chunk, once. Moving it off the render thread would need a read-ahead.
- The trim doesn't tell the bake store what it deleted. A chunk whose header the store read before its file was trimmed fails when its bake is next loaded and counts as unreadable. Since the bake queue remembers it finished, it may not be baked again that session, so it can stay lit live until the game restarts. It takes a world whose chunk bakes pass the capacity. A fix would need a callback from the trim that forgets the header without letting go of a bake already on the GPU, as `LightBakeStore.Forget(file)` does.

### Baking on arrival

Super turns the renderer's [background bake](lightmaps.md#background-bakes) on in play only.
`Game.Run` makes the `BakeCache` from the game's id just before `GameWindow.Run`, and hands it to `SceneBakes.BakeCache` through `GameWindow.BakeCache`, so other runs neither bake nor read the cache.

`WindowPlay.Run` turns baking on after the game goes live by calling `AutoBakeSwitch.TurnOn` (`src/Super/Rendering/AutoBakeSwitch.cs`).
`ApplyAutoBake`, called before each frame is shown, works out the plan only when `AutoBakeSwitch.Changed` says `Graphics.Baking.BakeOnArrival` or `Graphics.Baking.BakeBudget` changed, since setting `Renderer.Baking.AutoBake` restarts the running bake.
Every other run leaves the switch off.
The switch is tested on its own.
That only `Run` turns it on, and that `SceneRenderer` starts `Renderer.Baking.FadeSeconds` at 0 while `Run` sets 0.5, need a window and aren't tested.

`AutoBakePolicy.For` (`src/Super/Rendering/AutoBakePolicy.cs`) makes the plan:

- Null when the switch is off or the GPU can't trace.
- From source, where `CookedFolder.Dev` has roots: spaces and chunks at Preview then Final, 4 ms a frame, with the first root as the space folder.
- Published: chunks only, at Preview, 2 ms a frame, and no space folder.

`SceneBakes.BakeOnArrival` sets `Renderer.Baking.AutoBake` with `BakeSaver.Done` as its `Done`.

`BakeSaver` (`src/Super/Rendering/BakeSaver.cs`) gets each finished file on the render thread and chains its work onto the last bake's task on the thread pool.
So files are kept in the order they finished, and a Final never loses to a Preview finished before it.
It reads the file's header first, to log the bake's time, and so a file that doesn't read back is never kept.

- A space's file (`done.File` equals `BakeFiles.Space(done.Name)`) is written into the space folder through a `{name}.{guid}.tmp` file and a move. The watch cook then cooks it, and the content reload reads it again.
- A chunk's file goes to `BakeCache.Write`, and its name to `WrittenBakes.Written`, a `ConcurrentQueue`. `SceneBakes.Follow` drains it on the render thread with `WrittenBakes.ForgetIn` into `LightBakeStore.Forget(file)`, so the store reads the new file, from the cache's memory, on the next frame.

Every exception is caught and logged as one line, since nothing else would hear of it, and the area stays lit live.
`SceneRenderer.Dispose` waits up to 10 seconds for the saver after the renderer has gone, so a bake that finished just before the window closed is still kept.
A new saver is made only when the space folder or the cache changes, after waiting for the old one.

The reload after a space's file calls `LightBakeStore.Forget()`, which lets go of every chunk bake too.
So in a scene with both a space and chunks, the chunks are lit live for a moment and their headers are read again on the render thread; no example has both yet.
Forgetting only the space's file would need the reload to say which files changed, which it doesn't.

`WindowPlay.DrawFrame` hands `Renderer.Baking.Progress` to `LoopInterface.BakeProgress` (through `GameLoop.DrawSteps`) before `Draw`.
In play (`LoopInterface.ShowsBakes`), `LoopInterface.LayOut` puts the game's interface in a `ZStack` with `BakeOverlay`'s line.
The game's view is always the first child, and the line's place is null when nothing bakes, so the root's type never changes and the game's interface keeps its state as the line comes and goes.
The stats panel (`StatsOverlay`, shown while `GameStats.Shown` is on) takes the third place in the same `ZStack`, null while hidden, for the same reason.
The fourth is the line that says [whether a change is in](hot-reload.md#knowing-whether-a-change-is-in).

Where the GPU can't trace, `SceneBakes.SaysWhyNotBaking` is set from source.
After `Render`, the first frame with a space that isn't fresh, or a chunk that is neither fresh nor pending, logs `Not baking {name}: {reason}` once.
`NotBakingNotice` (`src/Super/Rendering/NotBakingNotice.cs`) makes that decision from the frame's `BakeFrame`, and says nothing while baked lighting is switched off.

### The stats panel

While `GameStats.Shown` is on, `WindowFrames.Show` has `RenderStatsFeed` turn on `Renderer.Settings.MeasureGpu`, unless a `--profile` run is measuring.
After each frame it hands `GameStats.AddRender` the GPU's pass times, the wait for the GPU and the display, and the frame's counts.
The pass times arrive a frame or two late and are empty on frames the GPU didn't time.
So GPU time is averaged over the frames that had times, and the wait over every rendered frame.
`EndFrame` takes the averages and the five slowest passes into `FrameStats.Render` twice a second.

Draw calls come from `DrawCallCount.Issued`, a static counter that `SceneDraws.Record` bumps with `Interlocked.Increment` after each `CmdDrawIndexed`, since the scene's draws are recorded on several threads.
`FrameRecorder.Record` reads it before and after recording the frame and keeps the difference in `Renderer.Stats.DrawCalls`, which is 0 while the renderer isn't measured.
Triangles and shadow tiles are the counters the renderer already keeps for `--profile`, and GPU memory is `GpuMemory.UsedBytes` and `ReservedBytes`.

`WindowInputFeed`'s key callback hands every mapped key to `GameStats.TakeKey` first.
It flips `Shown` on a press of `ToggleKey` (F3 by default, null for none) and says the key was taken, so it isn't forwarded to `Input`.
`ReloadStatus.TakeKey` (F2) comes second and works the same way, but only takes the key when the game runs from source.
The callback reads `ToggleKey` on each key, so a change while playing takes effect at once.
A `--stats` screenshot calls `GameStats.Restart` after the probes settle, then renders until the first update with the renderer measured, up to 600 frames.
So the shot's panel shows the scene as captured, not the settling frames.

### The .lightbake file

`LightBakeFile` (`src/Rendition/Baking/LightBakeFile.cs`) is a baked space or chunk on disk.
`ToBytes` writes it and `Read` reads it, all little-endian.
Light keys are `int`, as `LocalLight.Key` is.
The layout, in order:

- The header, 41 bytes, never compressed: magic `0x4B41424C` ("LBAK") as a `uint`, the version (3) as an `int`, the four `BakeInputs` hashes (draws, lights, environment, settings) as `ulong`s, and the `BakeQuality` as a byte. Quality sits here and not in the hashes because a bake made at another quality isn't stale. `ReadInputs` copies only these 41 bytes, so a freshness check never inflates a page.
- The packing, a `LightBakePacking` byte that says how every page's pixels are compressed: 0 Brotli, 1 Deflate. The baker writes Brotli, which packs smaller. `LightBakeCooker` writes Deflate when it cooks for the web, since .NET in the browser has no Brotli and throws `PlatformNotSupportedException` unpacking it. Versions 1 and 2 have no packing byte and are Brotli.
- Draws: a count, then for each the `ulong` bake id and its `LightmapRect` (page `int`, scale x and y, offset x and y as `float`s).
- A flags byte: 1 probe irradiance, 2 probe depth, 4 probe settings, 8 transfer, 16 plain light.
- If 16 is set, the irradiance pages and then the direction pages, each a count and then the pages. A chunk with no Baked or Mixed light and no glowing surface has no plain light, so it stores neither, and `Irradiance` and `Direction` read as null. A space always has them, and `SpaceBake.Load` rejects one without, naming the file.
- Mask pages: a count, then the pages.
- The probe atlases (flags 1 and 2), then the probe settings (flag 4), when set. The probe settings are `Min` xyz, `Max` xyz and `Spacing`, all `float`s.
- If 8 is set, the transfer: five pages. `SkyRed`, `SkyGreen`, `SkyBlue` and `Sun` are `Rgba16f`, holding the four L1 coefficients of [Chunk transfer](#chunk-transfer) in RGBA, and `SunTint` is `Rgba8`. The tint is the sun's colour per texel divided by its largest channel, and `Sun` holds that channel's share, so one set of coefficients serves all three colours. Only a chunk has it.
- Channels, for a space: a count, then (light key, channel) as two `int`s each.
- Chunk channels: a count, then (light hash `ulong`, channel `int`). A chunk keys its mask channels by the light's chunk-space hash, `BakeInputHash.Light(light, chunkTransform)`, because every copy of a chunk gives its lights different keys and the hash is the same for all.
- The report: a count and the keys of the Mixed lights that found no channel, the invalid texel share (`float`), the samples (`int`) and the time as `long` ticks.

A page is its width and height (`int`s), its `LightBakePageFormat` (a byte: 0 `Rgba16f`, 1 `Rgba8`, 2 `Bc6h`, 3 `Bc7`), the raw pixel length and the compressed length (`int`s), then the pixels compressed as the packing says.

`LightBakeCooker` (`src/Super.Cook/Cookers/LightBakeCooker.cs`) rewrites pages as BC6H or BC7 into the same container through the format byte.
`Rgba16f` irradiance becomes `Bc6h`, and `Rgba8` direction and mask become `Bc7`, with the header untouched so `ReadInputs` gives the same hashes.
Probe atlases, transfer pages and pages with a side that isn't a multiple of 4 are kept as they are.
`Bc7Encoder` does BC7.
BC6H goes through BCnEncoder.Net at `Balanced` quality.
`Bc6hEncoder` first writes all-zero 4x4 blocks as a black block without encoding them, then packs the rest into one strip to encode in parallel.
Channels are floored at 0.0001, because that encoder writes exact zeros beside small values as 65504 at the Fast and Balanced qualities.
The cooker's version folds in `Bc7Encoder.Version` and `Bc6hEncoder.Version`.
`TextureFormat.Bc6h` maps to `BC6HUfloatBlock`.

#### Reading a damaged file

`Read` takes versions 1 to 3, so an older space bake still reads; a version 1 file has `Transfer` null and no chunk channels.
It throws `InvalidDataException` for:

- A wrong magic, giving the value found and the value expected.
- Any other version, naming the version found and the ones it reads.
- A packing byte other than 0 or 1, naming it.
- Bytes that end early, or a count or length that is more than the bytes left ("cut off"), so a damaged count can't ask for gigabytes.
- A negative width or height, a raw length that differs from what the size and format take, or pixels that inflate to more than the raw length. The raw length is width x height x 8 bytes for `Rgba16f`, x 4 for `Rgba8`, and ceil(width / 4) x ceil(height / 4) x 16 for `Bc6h` and `Bc7`.
- A page larger than any bake makes, naming its size and the limit: a lightmap page over `LightmapLayout.PageSize` (2048) a side, a probe irradiance atlas over `BakedProbeAtlas.IrradianceAtlasSize` (640), or a depth atlas over `DepthAtlasSize` (1152), the sizes that hold `BakeFiles.MaxSpaceProbes`.

The buffer is only allocated after the length checks, and the size limits bound it at 32 MB.
So a damaged size can't take the game down with an out-of-memory error, which nothing catches.

## Chunk transfer

A baked chunk can be placed many times, facing any way, under any sky, so it can't store finished light.
It stores instead how light from outside reaches its surfaces, as L1 spherical harmonics (SH): four numbers per colour.
`ShL1` (`src/Rendition/Baking/ShL1.cs`) is the one place that defines them, with CPU tests that don't need the GPU.
The shaders mirror this file.

The basis is `Y0 = 1 / (2 sqrt(pi)) = 0.282094792` for the constant band, and `Y1 = sqrt(3) / (2 sqrt(pi)) = 0.488602512` times a unit direction's component for the linear band.
The slot order is (y, z, x): `C0` is the constant, `C1` goes with y, `C2` with z and `C3` with x.
A function's value in a direction is `C0 Y0 + Y1 (C1 y + C2 z + C3 x)`.

`Direction(d, L)` projects a delta of radiance `L` from `d`, and `Uniform(L)` projects a sky of the same radiance everywhere, which is only `C0 = 4 pi Y0 L`.
`Dot(a, b)` sums `a * b` over the four slots, which is the integral of the product of the two functions.
The transfer already holds the cosine, so its `Dot` with the sky's projection is the irradiance, with no further weighting.
For example, a cosine lobe about +y has transfer (pi Y0, 2/3 pi Y1, 0, 0), and its `Dot` with `Uniform(1)` is `pi`, the irradiance of a unit sky over a plane.

`Rotate(rotation)` turns a chunk's transfer by the chunk's transform.
(`C3`, `C1`, `C2`) turn as the vector (x, y, z) does, with `Vector3.TransformNormal` (System.Numerics uses row vectors).
So a direction `d` moves to `d R`, and the turned function's value there is the original's value at `d`.
A quarter turn about y sends +x to -z.
It uses the upper 3x3 of a rigid transform and throws `ArgumentException` for anything `BakeFiles.IsRigid` rejects, since a scale would scale the coefficients without turning them.

### Baking a chunk

`Renderer.Baking.BakeChunk` and `Baking.Bake` both run a `BakeJob` (see [Baking as a job](lightmaps.md#baking-as-a-job)), made from an `AreaJob`.
The `AreaJob` holds the draws and lights in the area's own space, whether it's a chunk, its layout, the sky's intensity, whether the plain light is kept, and a space's probes.
The lights carry their mask channels.
The job sets up the texels, which builds its top-level structure from the area's draws, traces, then filters and dilates each page, and `Finish` encodes them.
A space's job is its frame as it stands, and traces the space's probes after the pages.

A chunk's job holds only the static draws `BakeResolver.ChunkIds` files under it, the same ones its inputs hash.
Each is moved by `BakeAreas.Relative` into the chunk's space, so a chunk's bake is the same wherever it stands and nothing outside it blocks or bounces its light.
Copies of a chunk share ids, so a draw is taken only when `BakeResolver.Owners` also gives it to the chosen copy.
So a frame that places the chunk many times bakes the same file from any one of them (`BakeChunkGpuTests`).

Its layout is `LightmapLayout.BuildSingle`: draws share rectangles as in `Build`, and the rectangles go on one page with `Single`.
The baker works on 2048-texel pages, so the page is baked at the top left of one (`LightmapLayout.OnFullPage`), and every page the file stores is cut to the layout's `PageSide` after encoding (`BakeEncoding.Crop`).

Its lights are its own local `Baked` and `Mixed` lights that hold still, the ones `BakeAreas.OwnerOfLight` gives the chunk, with position and direction moved by `BakeAreas.IntoChunk`.
Mask channels come from `ShadowMaskChannels.AssignChunk`, with every other light counted as `Realtime`, and are listed in `ChunkChannels` by `BakeInputHash.Light` under the chunk's transform.
A chunk has no sun channel and no probes.

The plain light has no sky (`skyIntensity` 0) and no suns.
Its irradiance and direction pages are kept only when the chunk has a light or a glowing static surface (`MaterialFacts.Glows`, any emissive channel above 0).
That counts a surface with no lightmap of its own, such as a swaying one: it's still traced, so its glow still lights the chunk's other surfaces.

For a chunk, `bake_trace.comp` sets `chunk` in its push constants.
`bake_paths.glsl`, compiled with `BAKE_TRANSFER` there and without it for the probes, sums the transfer into five more `rgba32f` sums alongside the plain light.
A space binds 1 x 1 images there that are never written, and draws its random numbers the same way, so a space's bake isn't changed by the transfer.
The rules, in the chunk's space:

- Sky. A path that misses everything adds `throughput * Y(w)` to the red, green and blue coefficients, where `w` is the direction it left in, at any bounce including the first. The first direction is drawn by the cosine, so the stored value is `pi` times the mean, and a lone plane under a unit sky has `Dot` with `Uniform(1)` of `pi` (C0 = `pi Y0`).
- Sun. At each surface the path reaches after leaving the texel, one ray goes out in a direction `w_s` drawn uniformly over the sphere, as next-event estimation for a sun from `w_s`. If it reaches `BAKE_SUN_DISTANCE` it adds `throughput * albedo / pi * max(0, n . w_s) * 4 pi * Y(w_s)`, times `pi` as the sky is. The sum is by luminance, one set of coefficients for all colours, and the light's colour is summed apart. The texel's own view of the sun is left out, since the sun's direct light stays live, so a lone plane has no sun transfer.

The two extra random numbers are drawn at every surface the path reaches, whether the ray goes or not.

The transfer is dilated as the plain light is, with `bake_dilate.comp`'s rings run twice over ten floats at a time through the page's own filter run.
`BakeEncoding.TransferRun` uploads each half and `BakeEncoding.ReadTransferRun` takes it back.
First a NaN becomes 0, and anything past a half's range is clamped to it.
The transfer isn't smoothed, so at Preview, 64 paths a texel, its bounce is grainy where the plain light would be smooth.

`BakeEncoding.EncodeTransfer` then writes the sky's and sun's coefficients in RGBA16F, and the sun's colour in RGBA8 as `SunTint`, divided by its largest channel.
The sun's coefficients are scaled by that channel over the colour's luminance, so `SunTint * Sun` is each colour's transfer.
A texel no rectangle or dilation reaches holds no transfer and a white tint.

### Relighting a chunk

Every copy of a chunk reads the one bake, and the frame's sky and suns are turned into each copy's space.
So the same house can face north or south, at noon or at dusk, from one bake.

#### The sky's coefficients

The sky is projected by `SkySh` (`src/Rendition/Passes/SkySh.cs`) and `sky_sh.comp`, one group of 256 threads, into a 64-byte buffer at set 0 binding 12.
It holds four `vec4`s: coefficient k's red, green and blue and its luminance, unscaled by the environment's intensity.
It reads the 64² sky cube as its 16² mip would be, without making one.
Each thread takes one cell of a 16 x 16 grid on every face and reads it as four bilinear taps at the centres of 2 x 2 texel blocks, so a cell is the mean of its 4 x 4 texels.
Each tap is weighted by its block's exact solid angle.
A sky of the same radiance everywhere gives `C0 = 4 pi Y0 L` to well within 1%.
It's recorded before the G-buffer pass, after the sky cube is updated, only on frames that draw a relit chunk, so a sky change shows the very next frame.

#### The chunk buffer

The frame's chunks are at set 0 binding 11 (`chunks.glsl`).
First comes an 80-byte header (`ChunkRelight.HeaderBytes`) of the suns and the space's mask table.
Then comes a `ChunkData` per placed chunk, up to 256 (`BakeFiles.MaxChunks`), 128 bytes each and matching `GpuChunk` in `GpuChunk.cs`:

- `sun[4]`: every `Mixed` and `Baked` sun summed as deltas, each its radiance times `Y` towards it, in world space. A sun that moves is still counted, so a chunk's bounce follows a moving sun.
- `spaceSlots`, in the header: for each frame mask slot, the space bake's channel that holds it, or -1 where a chunk's light took it. It's written every frame, chunks or none (see [Shadow mask channels](#shadow-mask-channels)).
- `intoChunk`, a `mat3x4`: from the world into the chunk's space, the transpose of the rigid transform's 3x3 with `-dot(t, row)` in w. So `vec4(world, 1) * intoChunk` is the point and `vec4(direction, 0) * intoChunk` the direction.
- `min` and `max`, the chunk's box in its own space. `min.w` is the chunk's `EdgeBlend` in metres (see [Edge bands](#edge-bands)), and `max.w` how far its bake has faded in, from 0 to 1.
- `maskSlots`: for each frame mask slot, the channel of the chunk bake's mask that holds it, or -1 where none of this copy's lights holds the slot.
- `transfer`, the bindless slots of the sky's red, green and blue transfer pages and the sun's.
- `pages`: `x` the sun tint page's slot and `y` the shadow mask page's, or -1. A chunk's transfer pages are read through `ChunkData`, not through the copy's `GpuLightmapRect`.

`ChunkRelight.Find` fills these after the resolver runs.
A chunk is relit when its bake is fresh, resident in the pool and has transfer pages.
`BakeResolver.Owners` gives each draw's owning chunk, from the same filing as its ids, and a draw owned by a relit chunk gets that chunk's index.
`DrawSelection.Select` reports each kept draw's index among the frame's draws.
The instance buffer writes the chunk into `GpuLightmapRect.Chunk` for a copy that has a lightmap, looked up in that chunk's own rects.
Only the camera's G-buffer pass sets it; reflection and light probe captures draw a chunk's surfaces lit live.

`gbuffer.vert` passes the chunk in w of the flat `ivec4` at location 8 rather than as an `int` of its own.
`transparent.frag` shares the vertex shader, and a lone unread `int` output draws a validation warning.
The chunk-space position goes out at location 9, for the [edge band](#edge-bands).
The mask is read at the copy's lightmap UV, which is already the chunk's.

#### In the shader

`writeBaked` adds `chunkLight`.
Each colour's sky set is turned into the chunk's space by `intoChunkSh`, whose vector part (`C3`, `C1`, `C2`) turns as (x, y, z) does.
It's dotted with that colour's transfer, times the environment's intensity.
The summed suns are turned the same way and dotted with the sun page, times the tint.
The plain page's light, if any, is added to that.
With no plain page, `d` is the luminance transfer's vector part weighted by the turned sky's.
Either way it's turned back to the world by `outOfChunkDirection`, the transpose.

That `d` can point behind the surface.
The transfer's vector part leans the way its paths escaped, not the way their light came in.
Light that bounced off a ceiling and left through a window below it leans down, and a sky brighter below the horizon leans down too.
A `d` behind the surface takes `(n·d / 2 + 1/2) / max(1/2, v·d / 2 + 1/2)` towards 0 and turns the light off, leaving crisp holes in a surface's light.
A space bake's `d` comes from the first, cosine-sampled bounce and is always in front.
So with no plain page, the part of `d` behind the vertex normal is taken off, `d -= min(d·v, 0) v`.
That leaves the factor at 1 without a normal map, and still lets a normal map shade by the part along the surface.
`ChunkRelightGpuTests.Chunk_floor_under_a_sky_brighter_below_is_lit_like_a_space_bake` covers it.

Multiplying the two vectors axis by axis doesn't give the product's own lean either, which would be `t0 l + l0 t`, and doesn't turn with the chunk.
It only picks the way a normal map shades, so it's kept.

#### Limits

- L1 keeps only the sky's broad shape. It's exact for an even sky, but a sky much brighter at the horizon than overhead is smeared over the zenith, so an open floor reads too bright. `ChunkRelightGpuTests.Chunk_stays_near_a_space_bake` holds a chunk's floor to within 21 steps of 255 of a space baked under the same clear sky.

### Edge bands

A chunk's bake sees only the chunk, and a space's probes only the space, so each would meet the live light at its edge with a step.
Instead, both are blended into the live light near the edge, each frame.
So neither band is in a bake's hash, and a chunk's `EdgeBlend` can change while its bake stays fresh.

#### A chunk's band

A chunk's band runs `EdgeBlend` metres (0.5 by default, `BakedChunk.DefaultEdgeBlend`) in from its box's ±x and ±z sides.
The top and bottom have none, since floors and roofs don't meet the world there.
`chunkEdgeWeight` in `surface_baked.glsl` takes the pixel's chunk-space position (location 9), the distance to the nearest of the four sides, and `smoothstep(0, EdgeBlend, distance)`.
`EdgeBlend` 0 gives 1 everywhere.
`writeBaked` puts the weight in `outBaked.a`, leaving the rgb unweighted.
A space's lightmap and every pixel of a chunk with no relight write exactly 1 once their bake has faded in, and a pixel with no lightmap writes 0.

`lighting.frag` treats `a > 0` as lightmapped.
At 1 it takes the baked rule alone, so a space-lightmapped pixel is drawn bit for bit as it would be without the band.
So is an unlightmapped one, unless it's inside a space's probe band, below, whose blend changes its soft light.
In between, it:

- Takes `mix(softLight, baked.rgb, a)` for the diffuse light.
- Mixes the live ambient occlusion with the lightmap's by `a`.
- Has `maskedVisibility` move the mask's visibility towards the live shadow's by the same weight: a shadowed light takes `min(mix(1, mask, a), live)`, an unshadowed one `mix(live, mask, a)`.

The weight is per pixel, so a light is counted once across the band, never by both sides (`EdgeBandGpuTests.Edge_band_keeps_a_light_counted_once`).

A bake fading in uses the same blend.
`writeBaked` multiplies a chunk pixel's weight by the chunk's fade, which `ChunkRelight.Find` puts in `ChunkData.max.w` from `BakeFrame.ChunkFade`, and a space's lightmapped pixel writes `frame.bakedFade.x` instead of 1.
So a fade at 1 draws bit for bit as no fade, and one at 0 as live.
`BakeFiles.CheckEdgeBlend` throws for a negative or NaN blend, or one over half the box's smaller side across x and z, where opposite bands would overlap.

#### A space's probe band

A space's probe band runs one `probeSpacing` in from all six faces of its box.
`bakedProbeWeight` is the product of the three axes' `smoothstep(0, spacing, distance in from the nearer face)`.
`softLight` returns `mix(liveSoftLight, bakedProbeIrradiance, weight)`.
Where the bake's probes give -1 the weight is 0, and at 1 the bake's probes are returned alone.
`frame.bakedProbeCounts.w` is 1 for the band, 0 with no fresh space bake, and 2 for a hard box, which only `FrameUniformWriter.BakedProbeBand`, an internal test hook, asks for.
Either way the weight is then multiplied by `frame.bakedFade.x`, the space's fade.
The space's lightmap has no band, since the space's static surfaces end inside its box.

#### How steep the bands are

Both bands are a smoothstep over a fixed width W, whose steepest slope is 1.5 / W.
So across a gap D between the two lights, a step s changes the picture by at most about 1.5 * D * s / W.
A darker bake against a brighter live light, or a narrower band, shows a steeper change.
`EdgeBandGpuTests` measures D from the two plateaus and holds each band to that bound, plus 2 for rounding and the bake's own noise.
The bake's own light near the edge adds to the band's slope: walls that end at a chunk's side let its bake see the sky open up there, and its floor brightens over the last few tenths of a metre on top of the band.
