# Content design

The reasons behind content: cooking, loading, JSON, saves and user data.

## Decisions

These are decided.

| Area | Choice | Why |
| --- | --- | --- |
| Content | JSON read by `System.Text.Json` into records, loaded up front | No extra library, and data errors surface at load time |
| Asset loading | Prepared on background threads (in a browser, which has one thread, on the main thread as the item uploads, through `ContentLoader.OnMainThread`), then uploaded until the frame's `Screen.UploadBudget` (2 ms) is used, at least one a frame, and a drawn model is waited for. Only the interactive window streams | A loading screen stays alive, nothing pops in, and disk speed can't change what a seed does. A time budget, not one item a frame, so hundreds of small meshes made in code land in a few frames instead of seconds |
| JSON content | One record per file, read into a `Catalog<T>` by `LoadAll` from the cooked data under a folder. JSON that doesn't parse fails the cook, not the load. Live reload runs only in the window and only from source: when `content.dev.json` sits beside the cooked folder, the window writes the schemas into the first root, starts `super-cook --watch` as a child process (killed with its tree when the game stops or exits, and stopped by stdin closing if the game dies), and watches `content.manifest`; a manifest written again sets `ReloadWanted`, and the next tick's `Reload` calls `Refresh` before reading the catalogs again | Every mistake is reported with its file and line at load, and a reload can't change a seeded run |
| Field attributes | `FieldHints` reads the attributes on a record's field, from the property or the constructor parameter, and both `ContentSchema` and `ContentValidator` ask it, for records and for the components of [scene files](world.md#scene-files). .NET's own attributes and JSON Schema's own words are used where they exist, and the rest goes under `x-super` | The schema and the loader can't disagree about a limit. Any editor that knows JSON Schema shows most of it, and one that knows `x-super` can offer a model picker or a unit. `ShowIf` names a field and values, never an expression, so an editor needs no C# to follow it, and `FieldCondition` turns those into the names and values a file has, once, for the load and the schema |
| Saves and levels | JSON for now, expected to be replaced | Easy to read and repair during development |
| User data | `UserData` keeps one JSON file per class in the platform's per-user folder, named by `GameOptions.Id`. `Get` loads once and shares the copy; `Save` writes a `.tmp` file and moves it over the old one; a broken file is renamed `.broken` and defaults are used. `GameHost` uses a throwaway temp folder unless given one, and the window only passes the player's folder when it's visible. In the browser the folder is in memory: `KeptUserData` puts the files kept in `localStorage` under `super/<id>/` back before the host is built, and `UserData.Changed` copies each file there as it's written or set aside | Players can read and fix the files, a crash mid-save can't lose settings, and a screenshot, recording or test can neither read nor change the player's own settings, so it repeats the same anywhere |
| Content folder | The game reads only cooked content, through `IContentFiles`: `CookedFolder` over the `content` folder beside the program, which holds `content.manifest` and objects stored by hash. Names are the source path with its extension, compared ordinally, and `Content` checks each name's kind in the manifest when it's named. Textures carry their kind and normal-map flag in the cooked header. `MemoryContent` cooks a test's sources with the built-in cookers and the material cooker on first read. The manifest sits in a volatile field, replaced whole by `Refresh` | A typo or a wrong case fails where it's named, on every OS, instead of when it's drawn. Settings live in cook rules rather than code. Background texture loads always see one whole manifest. Tests run the same cookers a build does |
| Loose files | `GeneratedTexture.Read` and `content.Sounds.Read` read a file through `LooseFiles`, outside `IContentFiles`, and `Decode` takes bytes. Pictures decode with StbImageSharp to RGBA, the cook's own decoder, and sounds go through `SoundClip.Read`, as cooked ones do. A `GeneratedTexture` checks its size against its pixels when it's made, not when it uploads. `Decode` refuses a picture over `MaxDecodedSide` from its header, before decoding, and `SoundClip.Read` refuses sample rates over 384 kHz and streams a clip that decodes past twice `MaxDecodedSeconds` instead of growing its buffer. Its bake identity hashes its width and pixels, whose length settles the height | Games that let players add content need files that weren't there at build time. A bad file fails where the game reads it, with its name, rather than in the loader. A few crafted bytes can claim gigabytes of pixels or samples, so sizes are bounded before anything that big is allocated. Square textures keep the identity they had, so no bake goes stale |
| Content sources | `CookedFolder` reads objects through `FolderObjects`, from its folder when an object is there, and otherwise from its `IContentSource`s through `ObjectArrivals`, which tries them in order, refuses bytes whose SHA-256 isn't the hash, hands what arrived to every other source's `Arrived`, and keeps the bytes in memory. A hash is fetched once, on the thread pool, and a failed fetch stays failed until `Retry`. `IContentFiles` stays synchronous: a desktop read waits for the fetch, and a browser read throws `ObjectNotHereException` for the loader. `content.Ready` and `content.Fetch`, extension members in `ContentArrivals` so `Content` stays small, hand out tasks that `ContentWaits.Settle` finishes at the start of `GameLoop.Tick`. `AddContentSource` replaces the default sources rather than adding to them | Content addressed by hash can come from anywhere and still be checked, so a CDN or a cache can't hand over the wrong bytes. Every reader of content stays as it was. On the thread pool, a desktop read can't wait for a fetch that needs the thread it's waiting on. A game's code after an `await` runs between ticks, as its own code does, so a seeded run stays the same. A game that names a CDN shouldn't also hit the page's own server |
| Pack files | A publish writes its objects into `packs/<first 32 hex of the pack's SHA-256>.pack`, at most `SuperPackSize` (64 MB) each, with `packs.index` beside the manifest giving each object's pack, offset, stored size and size. Each object is deflated on its own at the smallest setting, and stored as it is when deflate doesn't shrink it. `FolderObjects`, `FolderSource` and `HttpSource` each look in the index first, and `HttpSource` fetches an object with a `Range` request. A build's own folder stays a file per object. `SuperPackContent` turns it off | A host such as itch.io allows 1,000 files, and thousands of small files copy, zip and upload slowly. Compressing each object alone keeps reading one object cheap: one read and one inflate, with no archive to open or unpack, and a browser fetches only the bytes of what it needs. Deflate is in .NET and in every browser (`DecompressionStream`), so neither side ships a decompressor. Loose files in `bin` keep hard links and incremental cooks. Packs named by their bytes cache forever on a CDN |
| Bundles | `content.Mount` (`ContentMounting`) reads a bundle's manifest from its source and refuses it unless its `target` is the game's and its `formats` is `ContentFormats.Current`, the readers' versions (`CookedFormats.Stamp` and `CookedTexture.Version`), which every cook writes into its manifest. It then adds the source to the `FolderObjects`, listed with the objects its manifest names, and fetches the bundle's Data and Sound objects. `ObjectArrivals` asks a listed source only for what it lists, and a page lists its own server with its manifest, so a bundle's object goes from the cache straight to the bundle's server. At the start of a tick it lands: `FolderManifests` adds the manifest to the folder's own and to the bundles mounted before, refusing the whole bundle when a name already holds a different entry, and `ContentReader.ReadMounted` reads every catalog again, all or nothing, taking the manifest away again on a mistake. The game's own manifest read again keeps every mounted one, and a name it already had wins. A relative folder is under `AppContext.BaseDirectory`. A bundle is cooked alone, so its manifest names only what it holds | A bundle built against another Super would fail deep in a reader, where the message can't say why. The same name for two objects would make which one a game gets depend on mount order. Catalogs extended in place keep every `Catalog<T>` a game already holds right, as a live reload does. Data and sounds are read the moment they're named, which a browser can't wait for. The working folder of a desktop game is wherever it was started from. Without listings each bundle object cost a 404 from the page's server first |
| Material graphs | A material is a C# recipe of lazy nodes, run on the CPU at cook time into ordinary textures. Sine, cosine, power, exponent, log and atan2 come from `DMath`, never `Math`. Each node gets its seed from the graph's seed and its place in the graph, through a stream name written with the invariant culture. Each graph compiles alone, and the cooker's version comes from module ids | The renderer can't tell a graph from a texture set, and nothing runs at play time. The same graph, settings and seed give the same bytes on any thread count, and on any machine because `DMath` replaces the functions that can differ between CPUs. The GPU can't promise that, and the cache and tests rely on it. A node's pixels depend on the seed and its position, so adding a node later in the graph moves nothing before it |

## Asset pipeline

A game reads only cooked content: a `content.manifest` and `objects/<hash[0..2]>/<hash>`.
It never decodes a PNG or parses a glTF or FBX.
`Super.Cook` makes that folder from the sources, and the `Super` runtime only knows the manifest format (`ContentManifest`) and reads it through `CookedFolder`.

`IContentFiles.Read` gives an asset's bytes whole, which suits data, textures and sounds.
Models can be big (a rigged FBX with its clips can be over 100 MB), so they go through `IContentFiles.Open`, a stream.
`ItemReads.LoadModel` reads the model piece by piece on the loading thread, `Content.Rig` reads only the rig at the front of the file and `ContentModels.Meshes` only the mesh names before it, so the raw file is never held whole beside what's built from it.
`CookedFolder.Open` is a `FileStream` with a 64 KB buffer, small enough to stay off the large object heap, opened with `FileShare.Read | FileShare.Delete` so a cook running beside the game can still replace or delete the object.
Content in memory gets a `MemoryStream` over `Read` by default.

### Cooking is a pure function

An `ICooker` turns one source's bytes, its settings and the target into output bytes.
The bytes never hold a timestamp or an absolute path, and never depend on the order the disk lists files in; every sort is `StringComparer.Ordinal`.
So the same sources always make the same objects, and objects are named by the SHA-256 of their bytes: two assets with equal bytes are stored once.

### The cache key

The cache key is the SHA-256 of the cooker id, the cooker's version, the target, the settings as canonical JSON (keys sorted, so their order in the file doesn't matter) and the hash of the source.
The version is `ICooker.VersionFor(settings)`, so a cooker can fold in the version of code that only some settings use.
Other files the cooker read, such as a model's textures, aren't part of the key.
The cache record lists them with their hashes, and a record only counts while every one still matches, so editing a texture cooks its model again.
A cooker that changes its output bumps its version, which misses every old entry.

The material cooker's version, the model cooker's for a model with a graph, and the texture step keys come from the code of the cook libraries, so a change to their code misses too.
`CodeId` names that code: a hash of the assembly file without its module version id, timestamp and debug directory.
The compiler's own build id isn't used, because it changes when the code doesn't.
`CodeId` covers the PDB's checksum, and the PDB lists the build id of every assembly the code was compiled against, so a change anywhere in the renderer gives every cook library a new id.
The unwrap step runs code that lives in the renderer, so its key takes `LightmapUnwrap.Version` instead: a hash of the files in `src/Rendition/Lightmaps` and of `Vertex.cs`, which the build writes into the assembly.
An edit anywhere else in the renderer leaves it alone.

All of this only works because unchanged code builds to the same bytes.
`Directory.Build.props` sets `EnableSourceControlManagerQueries` to false, since otherwise the SDK writes the git commit into every assembly and its PDB, and any commit would miss the whole cache.

`CookCache` keeps what a cook made under that key, in `~/.super/cache` or the folder in `SUPER_CACHE`, and restores it into the store when the key matches, checking the objects' hashes first.
Deleting it is always safe.
A record keeps the cooker's warnings, so a hit prints them again and a source that needs fixing keeps saying so.
It doesn't keep notes (`CookOutput.Note`, which come out as `CookResult.Notes`, not `Problems`): a note says what the cooker did, such as making a second UV set a model lacked, so only the cook that did it prints it.
A note is printed as `<file>: note: <message>`, with no `error` or `warning` in it, so MSBuild shows it as a message and it isn't counted as a warning.

A cooker reads the files beside its source only through `CookInput.Read` and `Find`, which check names against the root's listing ordinally.
So a name that differs only in case fails with a message naming the file that is there, even though Windows would open it.
The pipeline wraps each root in a `ListedRoot`, which lists it once per cook, and every source shares that listing.
A root's `Only` globs pick which of its files `Sources.Gather` turns into sources, but the listing stays whole, so a cooker still reads a file `Only` leaves out.
The models cooker is `Super.Cook.Models`, a separate project, so `Super.Cook` carries no Assimp.

### The manifest

The manifest lists every name with its kind, hash and size, and the shared objects that have no name (see textures below).
`CookPipeline` writes objects to an `ICookedStore` as it goes, and replaces the manifest only when nothing went wrong, so a failed cook leaves the last good content.
After writing the manifest, `FolderStore.Commit` deletes the objects kept by neither the new manifest nor the one it replaced.
A running game may have read the old manifest and still be loading from it, so an object outlives its last name by one commit.
An object that can't be deleted yet, because something has it open, is left for the next commit.
So a cooked folder in `bin` can hold objects no name points to, and a publish goes through `ContentPublish.Copy` (`super-cook publish`), which copies the manifest and only what it names.
It keeps an object already in the output, since its name is the hash of its bytes, and deletes everything else there.
DungeonCrawler's desktop folder held 209 such objects, 185 MB of 837 MB, which shipped before.

A name is the path from its root with forward slashes and the extension, and parts are `name#part`, which is a split made at cook time.
The names of the meshes inside a model are a different thing; see [Models](#models).
Names are compared ordinally on every OS.
A name two sources make is an error that names both, which is why several content roots can't yet override each other.

Settings come from `cook.json` rules, deeper folders winning, then `<source>.cook.json`, which wins over all of them.
A cooker can name list settings (`ICooker.SettingsLists`, a `SettingsList` each) that add up instead.
The model cooker's `materials` gathers the sidecar's rules first, then each `cook.json`'s from the deepest up.
The paths in a `cook.json`'s rules are rewritten to be from the source's folder before the cooker sees them, so the cache key, which hashes the merged settings, changes when any of them does.
Palette names in a model's colours are turned into numbers by `CookPalette` before the settings are read, through `CookInput.Read`, so `palette.json` is a tracked read like any other.
A sidecar with no source is a warning, not an error, so a clone without its licensed models still builds.

### Cooking in parallel

`CookPipeline.Cook` lists the sources and reads their settings on one thread, then cooks the sources with `Parallel.ForEach` on `CookOptions.WorkerCount` workers, one per processor up to 8.
A model can hold hundreds of megabytes of decoded textures, so more workers than that cost memory without gaining much.
Each worker fills its own slot of an array, and the merge that follows walks the slots in source order.
That's why problems, duplicate-name errors and the manifest come out the same with any number of workers.
The first exception out of the loop is rethrown as itself, not as an `AggregateException`, so `CookPipeline.InUse` still recognises a locked file.

An `ICookedStore` is called from several workers at once.
`StoreWriter` holds a lock per hash, so two workers never write the same object at once, and an object already in the store isn't made twice.
`CookCache` guards its hash memo (`FileHashes`) with a lock and writes each object under a lock of its own.

The workers take the sources in a start order rather than by name, so a big model doesn't start last and cook alone at the end while the other workers sit idle.
After each cook `CookDurations` keeps how long every source it cooked took (not those from the cache) in `durations.json` in the cache folder, by the source's full path.
It writes a temp file and moves it over the old one, so another cook never reads half a file, and a file that is missing or doesn't read only costs the order.
The next cook starts the sources it has never timed first, by `ICooker.StartRank` (the models cooker's is 1, so models go before the rest) and then by file size, biggest first, and then the timed ones, slowest first.
Ties keep source order.
Without a cache folder there are no timings and only rank and size count.
Past 20,000 timed sources, those the last cook didn't time are dropped.
The order changes only which source starts when: the results still merge in source order.

### Inside a model cook

`ModelCooker` cooks a model, or each of its parts, in steps of their own, which share a `ModelCook` (the input, the output, the part's message prefix, the settings, the textures and the graph runs).
`ModelReader` reads the file with Assimp: the rig or the flattened scene, the embedded images, the materials (`ImportedMaterials`, each one by `MaterialImporter`, with `MaterialExtras` for its shader, toon, occlusion, wear and dirt), the meshes laid end to end (`ModelMeshes`) and the clips, and turns and scales the vertices.
It loads Assimp 6 on every platform.
Silk.NET would load Assimp 6 on Windows but Assimp 5 on a Mac and on Linux, and the two read some glTF animations differently, so the same clip cooked to other frames on a Mac.
`CollisionCook` makes the `collision` part from what it read, before anything else changes the mesh.
Then `LightmapUvs` settles the second UV set, `ModelMasks` bakes the masks, and `ModelCooker` checks the materials, compresses the textures and writes the model.

Inside one model the slow steps also overlap.
Before its materials are read, the models cooker runs the graphs they will ask for, three materials at a time (`GraphRuns.RunAhead`).
A material's detail graph runs only once its main graph has worked, as when the material asks for it.
Each run's errors wait until the material that asks for it first, so problems come out in material order, and when several runs throw, the first material's exception is the one thrown.
The mask bakes then run four materials at a time and are added to the model in material order; a bake builds its meshes when it starts, so a waiting one holds none.
Each graph run and each bake already spreads its pixels over every core, but has serial steps (compiling, packing, rasterizing, dilating) that would leave cores idle.

All of that is bounded for the whole process, not per model.
At most half the processors, from 2 to 8, run a graph at once (`MaterialGraphs.RunsAtOnce`, taken around `GraphRunner.Run` only, never while waiting for a shared run, which would deadlock), and as many bake masks (`ModelMasks.BakesAtOnce`).
Most of the memory a cook takes is garbage: the large object heap grows with the images workers drop.
So `super-cook` sets `System.GC.ConserveMemory` to 7, which makes the collector compact that heap.

### Hard links

A fresh cook saves to the cache before it writes the store, so `StoreWriter.Put` can ask `ICookedStore.TryLink` to link the store's file to the cache's copy (`CookCache.SavedObject`).
A cache hit links too, after checking the cached object's hash.
`FolderStore.TryLink` makes the link at a temp name beside the object and moves it into place, like any write.
`HardLink` calls `CreateHardLinkW` on Windows and `link` elsewhere; when it fails, such as across volumes, the bytes are written instead.
Linking is safe because neither side ever changes an object in place: the cache and the store both write a temp file and move it over the name, which leaves the other link holding the old bytes.

### Pack files

`ContentPublish.Copy` packs when `PublishOptions.PackSize` is set, which `super-cook publish --pack` does.
`PackWriter` takes the objects in order of asset name, then the unnamed shared ones by hash, so the same content always packs to the same bytes and a folder's assets lie together.
It deflates 32 objects at a time on every core and appends them in order; a new pack starts when the next object would take the open one over the limit.
A pack is written to a temp file while its SHA-256 is taken, then moved to its name, so a publish that stops halfway leaves no pack that looks whole.
A split publish (`--served`) writes the page's packs to the output folder and the others to the served folder, with one index in the output folder for both.

`packs.index` is binary, little endian: the magic `SPAK`, a version, the pack names, then for each object its 32-byte hash, pack number, offset, stored size and size, in hash order.
An object whose stored size equals its size wasn't deflated.
`PackIndex.Parse` refuses a pack name with a slash or a leading dot, so an index can't point outside `packs`.

`FolderPacks.In(folder)` reads the index when the folder has one.
`Holds` is true only when the object's pack file is in that folder, so the page of a split publish reads its own packs and leaves the rest to its sources.
`Read` opens the pack, reads the stored bytes and inflates them through `PackIndex.Unpack`, which refuses bytes that are short, don't inflate, or inflate to another size.
`HttpSource` asks for `packs.index` on its first read and treats a 404, a 403 or an answer that doesn't start with the magic as a source of loose objects.
Some hosts answer 403 for a file they lack, and some answer every unknown address with a page.
In a browser, `PageFetch.Packed` calls `fetchPacked` in `loader.js`, which asks for the range and inflates with `DecompressionStream('deflate-raw')`.
When a server answers the whole file (200) rather than the part (206), the page keeps that pack as a `Blob` and slices later objects out of it; the desktop refuses instead, as it would otherwise download a whole pack per object.
Arrived bytes still go through `ObjectArrivals`, so they're checked against their hash whichever way they came.

Not yet:

- Streaming from a pack. A packed object is read and inflated whole, so `Open` hands back a stream over memory.
- Keeping packs between publishes. Every publish deflates every object again, about 7 seconds for 826 MB on 16 cores.
- A better compressor than deflate, such as Zstandard, which would be smaller and faster to read but needs a decoder in the page.
- Ordering a pack by when the game loads things, so one range brings a whole level.

### Timings

Each source reports where its time went in a `CookedFile`: the pipeline's own phases (hash source, restore from cache, read source, hash output, write cache, write store) and the cooker's, which it times with `CookInput.Time`.
Time the cooker spent outside its own phases shows as `<id> cooker, untimed`.
`CookCache.TryRestore` says why it missed, and `CookReport` adds it all up for `--timings`.

### The step cache

A record is all or nothing per source, and one model can run a dozen graphs, bake masks and compress fifty textures.
So inside a cook a cooker can keep a slow step's result with `CookInput.StepResults.Keep(step, key, bytes)` and look it up with `Recall`.
`StepCache` stores each at `steps/<step>/<hh>/<sha256 of key>` in the cook cache, with the SHA-256 of the bytes after them, so a damaged or cut-short entry is a miss.
It writes a temp file and moves it into place, like the rest of the cache, so workers and builds can share it; a failed write is ignored.
Without a cache folder, as with `--no-cache`, both do nothing.
The key must name everything the result depends on, its code's version included.
These steps use it:

- `MaterialGraphs.RunPacked` keys a graph run by the code it can reach, the size, the graph's name from the root, and the SHA-256 of the graph or variant and of the graph a variant points to.
  Images aren't in the key, since which ones a graph reads is only known by running it.
  `CookImages` records each image's path and hash, the entry lists them, and a hit reads each image again through `CookInput.Read`, which also tracks it for the record, and misses if a hash differs.
  That's sound because the graph compiler lets a graph read nothing else.
- The entry (`KeptGraphRuns`) holds the packed RGBA8 pixels, the height as one channel: the header as is, then one Brotli stream at quality 1 of planes, one per channel, each the difference from the pixel before.
  Material pixels change slowly, so differences pack far smaller than the pixels themselves, and quickly.
  A body that doesn't decompress to exactly the right length is a miss.
  The header also holds what `MaterialChecks` found in the run, the dark and bright shares and the two flags, since the checks read the run's float images, which the entry doesn't keep.
  With them `RunSourceShared`, the material cooker's way in, recalls the entry as `RunPacked` does.
  So a material whose record misses while its run's key holds (cooked for another target or with other settings, or trimmed from the cache) is written again with its warnings and without running its graph.
- `ReachedCode` finds the code in that key, so a change to the material libraries runs only the graphs it could matter to.
  It starts at the compiled graph and at the methods that run, pack and keep it, follows every instruction through `Super.Materials`, `Super.Random` and `Super.Cook.Materials`, and hashes the methods, types, fields and constants it finds.
  It takes every virtual method of every type it reaches rather than working out which is called, so it may run a graph for nothing but never keeps a stale one.
  Members are numbered in the order they're found, since the compiler's own names and tokens shift when an unrelated method is added.
  It can't see reflection, so `MaterialGraphs.StartsOf` lists what's found that way: the graph's constructor and the properties a variant sets.
  Code outside the three libraries counts only by its name and its assembly's version.
  The graph has to be compiled first, which takes longer than the walk, so the id is a step of its own, `graph-code`, keyed by `MaterialGraphs.Version` and the graph's SHA-256.
- The graph run's key also shares runs inside the process, with or without a cache folder (see [Shared work in a cook](#shared-work-in-a-cook)).
- The model cooker keys an unwrap for [lightmap UVs](lightmaps.md#lightmap-uvs) by the SHA-256 of one material's positions, normals and indices, with `LightmapUnwrap.Version`, the hash of `LightmapUvs.cs` and the largest page it may try.
- The model cooker keys a mask bake by the SHA-256 of the model's positions and second UVs and of the material's triangles, which part each is in, and the other triangles it traces against, with the hash of the mask baker's source and the mask size.
- Neither of those two keys holds the `Super.Cook.Models` build, since `CodeId` changes with any edit to the model cooker and would bake every mask again for a change that couldn't alter one.
  Instead the `StepSourceVersions` target in `Super.Cook.Models.csproj` hashes the files that make each result and writes the hashes into the assembly, as `Rendition.csproj` does for the unwrapper, and `SourceVersions.Of` reads them.
  The masks' files are `MaskBaker.cs`, `MaskDilation.cs` and the tracer's `Bvh*.cs` (`Bvh`, `BvhBuilder`, `BvhPackets` and `BvhRegion`), which use nothing else in the library, and every input of `MaskBaker.Bake` is in the key.
  The unwraps' file is `LightmapUvs.cs`, which holds the key and the kept bytes' layout.
  Code that a mask or an unwrap comes to depend on must be added to the target's list.
- `TextureCompression` keys a compressed texture by the SHA-256 of every level's pixels, the size, the format and the encoder's version: the `Super.Cook` build, `Bc7Encoder.Version`, BCnEncoder.Net's version and the quality.
  Lookups and compressions run in parallel over the model's textures.
  The compressed texture is the object the model will name, so `StepCache.KeepObject` saves it once in the cache's `objects` and the entry holds only its hash.
  `FindObject` reads and checks the object, and an entry whose object was trimmed or damaged is a miss.
  A hit hands the object's hash and bytes to `SerializedTextures.Know`, so the texture isn't written and hashed again.
- The material and texture cookers use the same step through `TextureCompression.CompressCooked(texture, format, normalMap, input)`, but what they write is a cooked texture (`STEX`, read by the game's `CookedTexture`), not the model's `TextureData` bytes.
  Naming a `TextureData` object would store the same blocks a second time in `objects` just for the step cache, so their entry names the cooked texture they write instead: the material's part or the texture itself, which the cook keeps in `objects` anyway.
  Their key starts with `cooked 1` instead of `object 1`, and adds the kind and whether it's a normal map, which the cooked texture holds, so an entry never names an object of the other layout.
  A hit hands the cooked bytes to the output as they are, with nothing compressed or written again.
  So the cache holds each texture's blocks once, and each of these step entries is a 96-byte file: the object's hash and the entry's own check.

### Trimming the cache

The cache is kept under a limit, 4 GiB unless `SUPER_CACHE_SIZE`, `CookOptions.CacheLimit` or `--cache-limit` says otherwise, by deleting the least recently used files after each cook.
A file's last-write time is its last use.
Reading the last-access time would be free, but Windows and most Linux mounts don't keep it up to date, and a side index would need a lock between parallel cooks.
`CacheUsage` notes every record, object and step entry the cook restored, read or wrote, and when it uses one whose last-write time is more than an hour older than the cook's start it sets it to the start.
So a warm cook within the hour of the last writes nothing, and the LRU order is good to an hour.

After `Flush`, `CacheFolder.Trim` lists the folder once with `FileSystemEnumerable`, which gives sizes and times without opening a file.
It deletes temp files over an hour old, and then the oldest files of `records`, `objects` and `steps` until the total fits, a record before the objects of the same age.
It never deletes what this cook used, nor anything written after the cook started, which may be another cook's.
If what the cook used is over the limit by itself, it keeps it and warns.
`super-cook cache --trim` runs outside a cook, so it keeps every file written in the last two hours (`CacheFolder.RecentlyUsed`): a running cook that used a file without touching it saw it under an hour old at its start, so that's every file used in the last hour.

Trimming and `CacheFolder.Clear` only delete and count names the cache writes: objects and step entries named by a 64-digit lowercase hash in a folder of its first two digits, records named `<hash>.json`, `hashes.json`, and the `.<32 digits>.tmp` files each is written through.
Anything else is listed apart as "not the cache's" and left, and `Clear` then removes only the folders it left empty.
That keeps `--cache` pointed at the wrong folder from deleting it.
A content folder is the exception, since its `objects` are named as the cache's are, so both refuse a folder holding a `content.manifest` with an `InvalidOperationException`; a cook turns it into a warning.
The record and step caches write objects through one `CacheObjects.Save`, under a fixed set of 64 locks picked by the object's path, so two workers never write one object at once.

A warm cook restores whole records and never reads the step entries, so under a tight limit the step entries are the first of a game's files to go, and the next edit runs its steps from nothing.
The listing and trim are a warm cook's only added cost.
Deleting a record leaves its objects and deleting an object leaves the records naming it: both are a miss on the next cook, never a wrong result, as is a file that vanishes while a cook reads it.
An object hard-linked into a content folder only frees its space once the content drops it too.
Evicting it leaves the content folder's copy, and a later cook that needs it writes a new cache copy, which is a new file rather than a link to the old one, so its bytes are on disk twice until the content folder drops its copy.
`hashes.json`, the memo of file hashes keyed by path, size and last-write time, drops on `Flush` every key whose file is gone or has changed since (`FileHashes.CurrentKeys`, one listing per folder), so it doesn't grow with every edit.

### Shared work in a cook

Graph runs are shared between the sources of a cook, and the cooks after it in the same process, by `SharedGraphRuns`.
A graph that a material cooks on its own and two models also run at the same size runs once.
The key is the step cache's key for the run, and the run keeps the path and SHA-256 of each image it read.
The first source to ask runs the graph and the others wait for it.
A source that gets a shared run reads each image through its own `CookInput.Read`, which tracks it for the record, and runs the graph itself if any hash differs; its run then takes the stale one's place, so the cooks after it share the new one.
Only runs that worked are shared, so each source reports its own errors.
A material that runs its own graph keeps the run in the step cache as a model does.
The run holds the packed pixels and what `MaterialChecks.Measure` found in them, so the material cooker's warnings need no second look at the floats.
Runs are kept up to 1 GiB (`SharedGraphRuns.MaxSharedBytes`).
Past it the runs kept longest are dropped until the rest fit, and may run again; a run still being made is never dropped, since sources wait for it.
A run of more than 128 MiB, such as one at 4096 pixels, isn't kept at all, though the sources already waiting for it still get it.

A cache record lists its inputs in ordinal order, since a model's parallel steps read them in whatever order they finish, and the same cook should write the same record.

The models cooker shares decoded textures between the models of a cook, and the cooks after it in the same process.
They're keyed by the SHA-256 of the image bytes (and of the alpha image), the texture kind, whether it's a normal map or a glTF surface map, and the alpha cutoff its mips keep coverage for, so a hit is always the same pixels.
The memo is cleared when it passes 1 GiB.
`TextureData` turns bytes into floats through two 256-entry tables.
Turning a level into floats and back, and renormalizing a normal map's level, run in pieces of 65,536 values on several threads.
Each value is worked out on its own, so the result is the same bit for bit on any thread count.

### Shared textures

Models don't hold their textures.
The models cooker writes each texture as an object of its own (`TextureData.ToBytes`, an `RTEX` file) through `CookOutput.AddObject`, and the model names it by the SHA-256 of those bytes.
Objects with equal bytes are one file, so the thirty pieces of a kit that share one atlas store it once instead of thirty times.
A shared object has no name, so the manifest lists it in `objects`, after `assets`, and `FolderStore.Commit` keeps and prunes it like an asset's object.
`ContentManifest.AllObjects` is both.
A cache record lists its objects too, and a hit restores and checks them with its outputs; a record whose object is gone from the cache is a miss.

Each texture is written and hashed once per process, through a `ConditionalWeakTable` on the shared `TextureData`.
That works only for the decoded image every model of the cook shares.
A texture a model makes for itself, such as a widened surface texture, a graph's textures or baked masks, is a new object each time, so it's written and hashed again, though equal bytes still make one stored object.

`ItemReads.LoadModel` reads a texture through `IContentFiles.OpenObject(hash)`.
`ItemReads.LoadModelUntextured`, for `ContentModels.Read` and `BakeIdentity`, opens none and puts one clear pixel in place of each.
`CookedFolder` opens only a hash the manifest lists, so a damaged model can't name a file outside the folder.
The GPU still gets a copy of a shared texture per model, since `Renderer` frees textures with their model; sharing them there needs reference counts.
`super-cook file` writes a model with its textures inside (`ModelCookers.StandAlone`), since a file on its own has no store to find them in, and `ModelFile.Read` without a texture resolver refuses a model that names them by hash.

### Shared meshes

A model doesn't hold its vertices and indices either.
`ModelGeometry.Pack` writes them as one run of bytes, an `RGEO` object, which the models cooker adds with `CookOutput.AddObject` and the model names by hash, as it does a texture.
Models that differ only in their materials, such as the recolours of one character, then store one mesh.
In DungeonCrawler that took the models from 475 MB to 139 MB before any packing, since eighteen wardrobe recolours were two meshes.
`ModelFile.Read` opens the object through its `shared` function, which `ItemReads.LoadModel` and `ItemReads.LoadModelUntextured` give as `IContentFiles.OpenObject`, and refuses a model that names its mesh by hash when it has none.
`ModelCookers.StandAlone` puts the mesh back inside, with the textures.

The bytes keep each attribute as a run of its own, positions, then UVs and so on, which deflates better than whole vertices one after another.
A run a mesh doesn't use is left out: the joints and weights of a mesh with no skin, and the second UVs when every one is zero.
A normal or a tangent is four bytes instead of twelve or sixteen: the direction folded onto an octahedron (`ModelGeometry.PackDirection`), x in 16 bits and y in 15, with the top bit for a tangent's side.
That is within a hundredth of a degree, and reading gives a direction of length 1 back.
Directions are packed only when every one in the mesh has length 1 to within a thousandth, which the cooker makes sure of, so a mesh with a zero or a longer one keeps them all as floats.
Indices are two bytes each when the mesh has at most 65,536 vertices.
Positions and UVs stay whole floats, since models are fitted to each other edge to edge and a tiled UV runs far past 1.
A vertex of a mesh with no skin takes 28 bytes instead of 64 (36 with second UVs, which every cooked model has), and the same 64 in memory once read.
With both, DungeonCrawler's meshes are 87 MB, and 33 MB deflated in a pack.

Not yet:

- The skeleton and clips are still inside each model, so characters that share a rig store it once each.
- The GPU gets a copy of a shared mesh per model, as it does of a shared texture.
- Positions and UVs aren't made smaller, such as 16 bits within the mesh's box.

### Models

`Super.Cook.Models` reads FBX, glTF and OBJ with Assimp at cook time and writes `.rmodel` data (`ModelData` in Rendition).
An alpha cutoff that would cut nothing or everything (see the alpha cutoff notes in [Rendition design](rendition.md)) is an error that stops the cook of that model.

### Material graphs

Material graphs are cooked by `Super.Cook.Materials`.
Each `*.material.cs` file is compiled by itself with Roslyn, against `Super.Materials`, `Super.Random` and a few runtime assemblies taken from the trusted platform list, so the file's bytes are the whole input and editing game code never cooks a material again.
The assembly is emitted with an embedded portable PDB and loaded into a collectible `AssemblyLoadContext` that hands back the cooker's own `Super.Materials`, so `MaterialGraph` is one type on both sides.
An exception's line is the first stack frame in that assembly.

`GraphCompiler` reports through a callback rather than to `CookOutput`, because `CookPipeline` files every problem under the file being cooked.
For a `.material.json` variant, `MaterialGraphs` moves the graph's line into the message as `bricks.material.cs line 9: ` and passes no line.
`MaterialGraphs` holds the compile, variant and run steps for both cookers.
The material cooker runs its own source through it, and the model cooker calls `MaterialGraphs.Run` with a graph's path from the model, so a graph's errors read the same in both, with the model's `material <name>: ` in front.
Every file it reads goes through `CookInput.Read`, which tracks it, and images are read from the folder of the graph or variant named.

Compiles are cached by the SHA-256 of the source, 32 at most, and the oldest is dropped when a 33rd comes.
It isn't unloaded, since another cook may still be running it, so its context goes once nothing holds it.
Graphs compile in debug, so error lines are exact, at the cost of unoptimised code in `Pixel` bodies.
A second tree, `GlobalUsings.g.cs`, gives each graph `System`, `System.Collections.Generic` and `System.Linq`, and nullable is on.
A game with `ImplicitUsings` gets those three and more, such as `System.IO`.
The cook turns Nullable on, and a game may or may not.
The usings tree is fixed text, so it adds no errors of its own, but a graph's compile errors are reported with their lines as usual.

### Keeping graphs pure

Leaving `System.IO` out of the usings doesn't keep a graph from files, since `System.Private.CoreLib` holds `File`, `Thread`, `DateTime.Now` and `System.Random`, and `System.Runtime` forwards them.
So once the graph emits, `GraphCompiler` has `PureApiCheck` walk its own tree (not the usings tree) with the semantic model, top down.
Each expression that binds to a banned symbol is one error on its line, and its children aren't checked, so `System.IO.File.Exists` is one error, not three.

These are banned:

- the namespaces `System.IO`, `System.Net`, `System.Threading`, `System.Diagnostics`, `System.Reflection` and `System.Runtime.InteropServices`, with everything under them, except `System.Diagnostics.CodeAnalysis` (the nullable attributes);
- the types `System.Random`, `System.Environment`, `TimeProvider`, `HashCode` and `Activator`;
- the members `Now`, `UtcNow` and `Today` on `DateTime` and `DateTimeOffset`, `Guid.NewGuid`, `Guid.CreateVersion7`, `GetHashCode` on `string` and `object` (seeded per process), `Type.GetType` and `Delegate.CreateDelegate`.

A namespace on the left of a longer dotted name isn't judged alone, so `System.Diagnostics.CodeAnalysis.NotNull` passes.
A type or member there still is, so `Environment.ProcessorCount.ToString()` doesn't.
A `using` line names a namespace, so `using System.IO;` is an error even when nothing uses it.
Symbols declared in the graph itself are never banned.
A constructor is named by its type and an extension method by its declaring class, and an error is reported once per line and symbol, so `var r = new Random();` is one error.
A graph that fails the check isn't loaded or cached.
`System.Threading.Tasks` falls under `System.Threading`, which costs nothing, because the runner already spreads each node's rows over the cores.
The list catches mistakes.
It isn't a sandbox, since graphs are the project's own trusted code.

### Blur

`Blur` is two passes, across then down, each working a whole row at a time so it reads memory in order.
Its kernel stops at 3 deviations.
When that is longer than the image, the weights are folded onto the pixels they wrap to, summed in doubles, so a pass never takes more than `size` taps, however wide the blur.
The folded weights are the same numbers in the same order on every run, and each tap is a multiply then an add, never fused, so the bytes stay the same on any thread count.

### Several values at a time

A few nodes work several values at once where they know how, when `EvaluationContext.Wide` is on, which it is by default.
`Blend` (every mode but min and max) and `Levels` with a gamma of 1 work a row through `Vector<float>`, and `Perlin` works eight pixels at a time through `PerlinEight`, which needs AVX2.
`Cells` looks its points up in a table made once, for scales up to 512, and steps to a neighbouring cell without a modulo.
Each of these does the same operations in the same order as the one-value path, with no fused multiply-add, so both give the same bits.
That is what lets a machine without the instructions, such as an ARM one, cook the same image, and a test runs each node both ways and compares the bytes.

### Graphs in the game's build

Graphs compile twice on purpose.
The cook compiles each alone so its bytes are the whole input, and the game's build compiles them all together, via a `ProjectReference` to `Super.Materials` in `Super.targets`, only so the editor can complete and check them.
That output is never used, and `Private="false"` keeps the library out of the game's folder.
A test project (`IsTestProject`) copies it anyway: `MemoryContent` runs the material cooker in the test process, and `Private="false"` on the direct reference would also drop the copy that comes through `Super.Testing`.

The reference takes the `SetConfiguration` of the game's own references to the engine, the ones under `src`, found with an `Exclude` of everything else because an item condition can't read metadata while a project loads.
Otherwise a game that asks for Super in Release while it builds in Debug would build `Super.Materials` and `Super.Random` in both, and `dotnet watch` stops on the repeated `Super.Random`.
`_SuperTransitiveEngineConfiguration` does the same for the references the SDK adds through the engine's own, such as `Super.Random` through Super.
`Super.Build.Tests` checks that graph.

The cooker's `Version` is folded from the `CodeId` of `Super.Materials`, `Super.Random` and `Super.Cook.Materials`, so rebuilding any of them with a change cooks every material again.
That usually takes its run from [the step cache](#the-step-cache) and only writes the files again.
`ModelCookers.All` and `MemoryContent` both include this cooker.

### Graphs on models

A model's material rule can name a graph with `graph`.
The model cooker runs each distinct path and size once per cook of the model, parts included, packs the images into RGBA8 with `MaterialPixels`, the same code `MaterialWriter` uses, and hands the colour, normal and surface pixels to `ModelTextures.AddPixels`, deduplicated by path, size and part.

A graph material's UVs are divided by the graph's `Width` as the vertices are read, before the turn and `targetLength`.
Assimp's `FlipUVs` has already made v `1 - v` of the file's bottom-up v, so the cook turns v back, divides and turns it again, `1 - (1 - v) / w`: v keeps its direction and a tile's edge stays at the file's UV origin.
The model cooker's `VersionFor` folds `MaterialGraphs.Version` in only when the settings name a `graph` or `detailGraph`, so a change to `Super.Materials` leaves the other models cached.

### Meshes and joints

A rigged model keeps each mesh of the source as its own part, one per material, in the order the nodes hold them, and the rig importer places each mesh by its node.
Each part is named by the node that holds its mesh, falling back to the mesh's own name when the node has none, so the names are the ones an artist sees in the outliner and a multi-material mesh repeats its name.
The names go in `ModelData.MeshNames`, the same length as `Parts`.

A mesh without bones follows a joint.
Its container node (the parent of the node that holds it) becomes a joint of its own when it isn't a bone already, so a head under a neck or a sword in a hand node moves with that container's animated chain.
Each such container counts towards `Skeleton.MaxJoints`.
The mesh is placed by `global * inverse(restGlobal[J]) * inverse(inverseBind[J])` for its joint `J`, so at rest it skins back to where the node tree put it.
That matters when `J` is a real bone: its inverse bind is the bone's offset matrix, which comes from the bind pose, and the bind pose need not be the rest pose.

After the vertices are read, `RigImporter.MoveToRest` takes them out of the bind space into the rest pose, so a draw with no pose, such as a swimming fish, isn't left lying a turn away.
The move is `inverseBind[J] * restGlobal[J]` for the joint `J` that carries the most skin weight, and every inverse bind is multiplied by its inverse, so skinning lands each vertex where it did before.
One move fits every joint whose bind matches its rest by the same turn, which is the usual case of an armature turned from z-up.
A move that mirrors is skipped, since it would turn the triangles inside out.

A static model is flattened by Assimp's `PreTransformVertices` by default, which merges the meshes that share a material into one part and gives no names.
With the opt-in `keepMeshes` setting, a static model keeps its node tree instead, and `Placements` applies each mesh's node transform by hand: points by the transform, normals by its inverse transpose, and the tangent sign flips for a mirroring transform.
Each mesh then stays its own named part, and its own draw call.
`ModelData.ToBytes` refuses a name count that isn't zero or the part count, so a model with no names writes none.

The names are the first thing after the header in the `.rmodel`, before the rig, so `ModelFile.ReadMeshNames` and `ContentModels.Meshes` read them without the geometry.
`ModelFile.ReadRig` reads them on its way to the rig, so `Content.Rig` hands them to `ContentModels.RememberMeshNames`.
`ContentModels` caches each model's names by index and drops them when the model is unloaded.

### Broken tangents

Assimp's `CalculateTangentSpace` can give a triangle with no area a tangent that isn't a number, and the vertices it shares with triangles that do have area keep it.
Once it reaches the G-buffer, the lit pixel isn't a number either, and the occlusion's history spreads it into a black blob that grows frame after frame.
What Assimp gives such a triangle also differed between platforms (not a number on a Mac, which loaded Assimp 5 then, a direction on Windows), so the same model would cook to other bytes and its bake would go stale.

So `ModelReader` runs Assimp's `FindDegenerates` with `PP_FD_REMOVE` before the tangents, which takes those triangles out.
`ModelMeshes.ReadVertex` still checks every vertex's normal and tangent, for anything else that leaves a vertex without a frame.
A normal that isn't a direction becomes +Y, which only a vertex of triangles with no area can have.
A tangent that isn't a number, has no length, or lies along the normal becomes any direction at right angles to the normal, with a handedness of +1.
That covers the flat frame of a mesh without UVs too, whose fixed +X lies along the normal of a face that looks along x, but only a tangent Assimp made counts towards the warning `ModelReader` gives for the mesh.

### Showing some meshes

At draw time a `MeshMask` is a bitset over the model's parts, made for one `ModelRef`.
`View.Model` checks the mask's model, and `MeshMaskParts.AddShown` copies only the shown parts into the frame's draw list, checking that the mask's part count matches the loaded model.
A masked draw still skins the whole skeleton once.
The profiler keys copies by model and mask, so `ShownTriangles` counts only what each mask shows.

### Joint bounds

A rigged model's skeleton also keeps `Skeleton.Bounds`: for each joint, the box round the vertices whose heaviest weight is that joint, in the joint's own space (the vertex through its `InverseBind`).
The cooker measures it with `Skeleton.WithBounds` after the vertices are moved to rest and normalized, and ragdolls size their shapes from it.
A skeleton made in code has none.

### Versions

The `.rmodel` format has its own version (`Version` in `ModelFile`), and the model cooker has one for the cooked bytes.
Bump the first when the file's layout changes and the second when the cooked bytes change, and say why in the comment beside it.
An old file fails with "…is not a current model file. Cook it again." when it is read.

### Clip events

Each clip carries its events after its frames: a name, a from and a to in seconds (equal for a moment), a joint name, empty for none, and a sound path, volume and pitch variation, the path empty for none.
`ClipEventSettings.Attach` checks the sidecar's `events` against the clips and skeleton once the clips are read, and adds them to their clips; a bad event fails the cook alongside the material problems.

At run time `Rig` keeps a `ClipEventTable` per clip, with the cooked events and those from `Rig.Event`, the joint each names, and marks sorted by time (an end before a moment before a begin at the same time).
Each `Animator` has an `EventTracker`.
In `Advance`, before anything moves, `SweepStates` sweeps the stretch of clip the fading-out state and then the current state move through on the tick, using the heavier clip of each and going lap by lap for loops; then `SweepAction` sweeps each playing action from where it was.
A mark counts when it lies after the start and at or before the end, so a tick ending on it counts it once, and an action's first tick counts its start too.
Passed marks go to `TickEvents` with their fraction of the tick and the number of the sweep that found them, and `Finish` sorts them by fraction, then sweep, then arrival.
Windows are open per source: `Finish` ends any whose source stopped counting or playing and begins any a source came to count inside, so begins and ends stay paired.
Joints are read from the finished pose, and the events go into a reused array, so reading them doesn't allocate.

Clip sounds are named in content when a rig gets its `AnimatorRunner` (from `content.Rig`, or a test setting `Rig.Runner` to `Content.Animators`).
The setter calls `ClipEventTable.NameSounds` with the runner's lookup, which is `ContentSounds.Sound`, so a missing file throws at load, and `Rig.Event` names a new event's sound the same way.
`GameHost` sets `AnimatorRunner.Play` to a `ClipSoundPlayer` that calls `Audio.Play` (a delegate rather than `Audio` itself, since `Audio` holds `Content`, which holds the runner).
Each animator's `EventTracker.Finish` hands the tick's events to `TickEvents.PlaySounds`, which plays every moment and begin that has a sound at the joint times `AnimationPose.Drawn`, scaling the volume by the event's weight and letting the controller's `PickSound` swap or drop it.
`Drawn` is set by `View.Model` whenever a pose is drawn, which covers `Animated` entities, so the place comes from the last frame rather than from the game, and an animator never drawn has no place and plays nothing.
Animators advanced by hand in tests get no `Audio` and play nothing.

### Custom shaders on models

A material rule's `shader`, `shaderParameters` and `shaderTextures` are written after the materials as `ModelData.MaterialShaders`, empty or one entry (or none) per material, by name: the shader's file name, its parameters as `Vector4`s padded with zeros, and the source names of its textures.
Rendition can't resolve names, so `ItemReads.PrepareModel` reads the shaders and cooked textures on the loading thread.
`ItemUploads.UploadModel` makes them and hands them to `Renderer.Assets.CreateModel` through its `finish` callback, which can change each material before it is made.
The shaders are kept for the renderer's life, one per name.
The textures are made for each model, since `DestroyModel` frees every texture its materials name.
`CreateModel` makes only the materials some part draws with, and a texture only once a made material names it, because `DestroyModel` walks the parts and would never free the rest.
A cooked mesh can carry such a spare, like the default material Assimp adds.
`finish` still gets each made material's index in the model.
`UploadModel` makes its shader textures the same way, on first use.

### The build

`Super.targets` gives a game a `ProjectReference` to `Super.Cook.Tool` that only builds it.
`ReferenceOutputAssembly="false"` and `Private="false"` keep the tool's assembly and files out of the game, `PrivateAssets="all"` keeps it from the game's tests, and `GlobalPropertiesToRemove` drops what a publish sets, such as the runtime, so the tool always builds for the machine doing the build.
`OutputItemType` hands the tool's path to the `SuperCook` target, which runs after `Build`.
Because it's an ordinary reference, the game's own restore covers the tool and the tool builds alongside the engine.

The reference is left out of MSBuild's project graph (`IsGraphBuild`).
The Release tool references the engine, so a Debug game's graph would hold the engine twice, and `dotnet watch`, which keeps the graph's projects by path and target framework, stops with "An item with the same key has already been added".
In a graph build `SuperCook` restores and builds the tool with `MSBuild` tasks instead.
`Super.Build.Tests` checks that a game's graph holds each project once.

Starting the tool takes about a second even when every file comes from the cache, and a build of all the examples starts it once for each.
So `_SuperCookInputs` writes `super-cook.inputs` into the intermediate folder: the cook's command line, then every file in the content roots and every `.dll` beside the tool, each with its last-write time.
It's written only when it differs, and it is `SuperCook`'s input, with `super-cook.done` as its output, so MSBuild skips the target while the list stays the same.
Listing the files with their times, rather than giving the files themselves as inputs, also catches a deleted file and one replaced by an older copy, which MSBuild's own newer-than check misses.

The target touches `super-cook.done` only after a cook that exited with 0 and printed no `SUPER` problem, so a warning is printed by every build.
`_SuperCookInputs` deletes the mark when the cooked folder or `content.dev.json` is missing, when `SUPER_COOK_TIMINGS` or `SUPER_COOK_VERBOSE` is set, and when it's over an hour old.
The last is for the cache: a cook sets the time on the cache files it uses and trimming deletes the least recently used, so a game that never cooked would let its files go.
The two property names are set inside `_SuperCookSetup` because `IntermediateOutputPath` isn't set yet when `Super.targets` is read.
`CookSkipTests` runs the target with the real tool.

`SuperPublishContent` runs `super-cook publish` after `Publish`, from the cooked folder to the publish folder's `content`, and `PublishContentTests` publishes a small game twice to check that the object the first cook made stays behind.

`SuperBundle` items become `_SuperBundleRoot`s, and `SuperCook` runs the tool once for each `Bundle`, by batching on that metadata, into `bundles/<Bundle>` beside `content`.
The commands it runs use forward slashes, because away from Windows a backslash in a command is part of the folder's name, so a bundle would be cooked into a folder called `bundles\meadow` that the game never finds.
Their files and a `bundle` line for each item are in `super-cook.inputs`, so adding or changing one cooks again, and a missing `bundles` folder deletes the mark.
`SuperPublishBundles` publishes each the way `SuperPublishContent` does, and a browser publish publishes each into `obj/.../super-bundles` with every object served, which `_SuperServedContentInBundle` copies to the bundle's `bundles` folder.

A game published with a runtime gets `PublishReadyToRun`, unless it sets it itself, so the shipped program doesn't compile the engine's code just in time as it starts.

### Tiered compilation

`Super.targets` also sets `TieredCompilation` to false unless the game sets it.
With tiering, .NET first runs a method as ReadyToRun or quickly compiled code, and a background thread compiles it again at tier 1 once it has been called often enough.
Tier 1 fuses multiplies and adds (FMA) in methods such as the `System.Numerics` matrix and vector sums, which the first version doesn't, so the low bits of a result depend on which version ran.
Which one ran on a given frame depends on wall-clock time, and a value from an early frame lives on in light probes, history and exposure, so screenshots with the same seed and ticks could differ by a few pixels from run to run.
With tiering off, they match.
Start-up and CPU time per frame don't get worse.
Dynamic PGO (`TieredPGO`) needs tiering, so a game built this way doesn't get it.

### Checking content

`--check-content` runs `ContentCheck` instead of making a window.
It builds the game on the same `HostServices` as play and headless tests, so whatever catalogs the game loads are the ones checked, and nothing has to list them.

It sets `ContentMistakes.Noted`, so the mistakes go into a list.
Then a load isn't all or nothing: the catalog keeps the records that are right, and the load doesn't throw.
Going on matters because a game loads its catalogs one after another, and stopping at the first would show one catalog's mistakes a run.
A catalog that left records out keeps its `PendingRead`, which knows their ids, so a reference to one isn't a second mistake.

A catalog whose folder is missing takes every id as its own for the same reason.
An error a record's own code throws, which would stop play, is noted with its file.
Inner games share the outer game's `ContentMistakes`, so theirs are noted too.

A game may fail without a record that was left out.
That error isn't in the content, so it goes to the error output, apart from the mistakes.
The schemas aren't written then, because a `ref` lists the folders of the catalogs loaded, and some may be missing.

The game's own rules, `IContentRule<T>`, go into `ContentMistakes.Rules`, so an inner game's are found too, each with the catalog it's about.
They run after loading, when every catalog is there, and not at all when loading stopped, since a rule would then miss records that exist.
While mistakes are noted, a catalog keeps a `RecordProblems` with each record's `CheckedFile`, and `RecordFields` walks that JSON again to find the line of the field a rule names.
Lines aren't kept for every field, because only a broken rule needs one.
A rule's fix goes into the same string as its problem, after a line break, so the list still holds one string per problem and leaving out repeated ones never parts the two.
In play `AddRule` keeps nothing.

### Live content

`content.dev.json` is written beside the cooked folder by the build, and only for a game run from source.
It names the content roots, each root's `Only` globs, the `super-cook` tool and the target, and `CookProcess` passes the globs on as `--only`.
`ContentLive.GoLive` reads it through `CookedFolder.Dev`, which `Content` hands it as a function; a published game has none and never watches anything.
`ContentLive` is held by `ContentReader`, the content's `Data`, since it writes the catalogs' schemas and asks for them to be read again.
When the game's content goes live (`ContentLive.GoLive`):

1. It writes the JSON schemas into the first content root.
2. It starts a `ContentWatcher` on the cooked folder, filtered to `content.manifest`.
   The watcher waits for 100 ms of quiet before it says anything, since a manifest is written in several steps and writers rename a temp file over it.
3. It starts `super-cook --watch` through `CookProcess`: `dotnet <tool> --watch --content <root>... --out <folder> --target <target>`.
   Its output goes to the game's error stream so cook errors show where the game's own messages do.
   The tool's stdin is a pipe the game holds open and never writes to, so when the game dies the pipe closes and the tool stops.
   A game with no `dotnet` on the path still runs, and a cook started by hand is still heard.

The tool cooks once, then again after the sources have been quiet for 100 ms.
A file another program has open is tried again after the same wait; `CookPipeline.InUse` knows Windows' sharing and lock violations.
Replacing the manifest while the game is reading it fails with access denied instead, so `FolderStore` turns access denied on its atomic move, and nowhere else, into a `FileInUseException` carrying a sharing violation, after deleting its temp file.
When it commits a new manifest the watcher's timer fires on a thread-pool thread, which only sets `ContentLive.ReloadWanted`.
`LoopTick` checks that flag at the start of a tick and calls `ContentReader.Reload` on the game thread, so no catalog is ever read from two threads.

`Reload` refreshes `CookedFolder`, which parses the new manifest and swaps it in, then reads every catalog again.
The catalogs are all or nothing: a mistake in the new data is written to the log and every catalog keeps its old data.
The reload as a whole isn't: `CookedFolder` already holds the new manifest, so reading something not yet loaded, such as a model named later, sees the new content while the catalogs show the old.
The next successful cook sets this right.
A file that can't be read yet, because the cook is still writing it, asks for another reload on the next tick.

Only catalogs reload.
Models, textures and sounds that are already loaded keep what they have; see the [roadmap](../roadmap.md).
