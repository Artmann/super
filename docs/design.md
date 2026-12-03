# Super design

Super is a C# game engine used as a library, with no editor. Rendition is its
renderer and stays a separate project. The other pages in `docs` describe the engine as a user
would meet it. This file records the reasons behind it, then Rendition's design.

## Engine decisions

These are decided. The game loop, window, randomness, input, game states, JSON content, cameras, picking, view memory, user data and headless runs are built;
the rest is not yet.

| Area | Choice | Why |
| --- | --- | --- |
| Projects | `Super`, which holds the world (`src/Super/World`, registered by `HostServices` for every game), `Super.Random`, optional `Super.Physics` and `Super.Testing`, and `Rendition`, which knows nothing of the others | Each layer stays usable without those above it |
| Namespaces | `Super.Random` keeps its types in the `Super` namespace | `using Super;` is enough, and it can't hide `System.Random` |
| Random generator | xoshiro256**, with streams seeded by hashing their name with FNV-1a | Fast and well tested. `string.GetHashCode` changes between runs, so it can't be used. A test pins the sequence, because changing it breaks every recorded seed |
| Per-draw color | A tint pushed with each draw, multiplied into the model's own material | Textured models keep their textures, and no draw needs a material of its own, so the 1024 material slots can't run out however many colors a game uses |
| Falling behind | The clock drops time beyond 0.25 seconds of backlog. After `FixedStepClock.Resume`, such as a browser tab coming back from the background, the next frame counts one tick at most and drops what was waiting | Trying to catch up after a stall would slow a struggling game further, and time the game wasn't shown isn't time the player played |
| A frame's ticks | `LoopSteps.Step(host, clock, seconds)`, an extension so `GameLoop` stays under Roe's member limit, advances the clock and runs the ticks due; the window's play, recording and profiling, and the browser, all go through it | One place decides how real time becomes ticks |
| Starting in a browser | `Game.Run` sees `OperatingSystem.IsBrowser()` and hands off to `WebGame.Start`, which builds the host with the same `Game.Prepare` as the window, hands it to `WebExports` and returns; the page then calls a `[JSExport]` per animation frame (`WebExports`), per DOM event (`DomExports`) and per gamepad poll (`GamepadExports`). Arguments only the desktop can run, such as `--screenshot` and `--bake`, and the ones that go with them, such as `--ticks` and `--seconds`, are left out before `GameArguments.Parse` (`WebGame.Arguments`), so their combination checks can't stop the page; the first prints a sentence and the game plays. The gamepad comes each frame as two calls, `Sticks` with four doubles and `Polled` with a button bitmask and the two triggers, and its name only when it changes. After each frame `WebExports` tells the page the cursor the game asks for (`DomInput.CursorChange`: arrow, hidden, or locked) only when it changed, and the page locks the pointer on the next click or key, as browsers allow a lock only then. `TGame` carries `[DynamicallyAccessedMembers]` down to `HostServices.Build` | The runtime stays alive after `Main` returns, so no loop is needed. JS interop has no `bool[]` or `float[]`, and arrays or strings every frame would allocate. A blank page says nothing, so a wrong query string still plays. The trimmer must keep the game's constructor |
| Frames in a browser | `BrowserPlay` plays a frame each time the page calls `Frame`, from the animation frame's time; the first plays no ticks, `Hidden` pauses, and after `Shown` a frame plays one tick at most. `Resized` takes the canvas's size in pixels. It draws through the same `WindowFrames` as the window, on a renderer made on `RendererSurface.Canvas()`, and `Shot` (the page's `?shot=`) plays the ticks at once and settles as `--screenshot` does, through `WindowFrames.PlayForShot`, with streaming off so content loads whole | The browser owns the frames, so there is no loop to run. A tab that comes back after minutes shouldn't run minutes of ticks at once |
| Input in a browser | `DomInput` turns the page's DOM events into the game's input as `WindowInputFeed` does for a window: keys by `KeyboardEvent.code` through `DomKeys`, touch and the wheel by `PointerEvent`, the mouse buttons as the event's `buttons` bits whenever they change (`MouseButtons` works out each press and release), and the first gamepad through `DomGamepad`. The page captures the pointer after the press reaches the game, and lets the browser keep F5, F11, F12 and keys pressed with Ctrl or Cmd, though Ctrl and Cmd themselves reach the game | `code` names where a key sits, so W A S D stay put on any layout. A browser sends `pointerdown` only for the first button held and `pointerup` only for the last, so a second button comes only as a change in `buttons`. `setPointerCapture` throws for a pointer that's gone, which must not lose the press |
| Content in a browser | The cooked content goes into the bundle's virtual file system under `content/`, so the game reads it from memory through the same paths | No fetch code, and the content arrives with the runtime in one go |
| Trimming for the browser | The game's assembly is a `TrimmerRootAssembly`. The engine's types that content is read into by reflection (`TileLevel`, `Curve`, `Spline` and their parts) are kept by `ILLink.Descriptors.xml`, embedded in Super.dll, which `ContentTrimTests` checks. The engine's own JSON uses source-generated contexts (`Graphics.ProfileJson`, `TileLevel.LevelJson`, `DevSettings.Json`), and reflection JSON is turned on for the game's records | Rooting all of Super pulls in TraceEvent, which doesn't trim. Keeping a whole type keeps its reflection JSON calls too, which the trimmer then warns about |
| Publishing for the browser | `-r browser-wasm` sets `SuperTarget=web` and AOT in Release, leaves out the desktop natives and shaders, and copies the WebAssembly bundle, with `index.html`, `style.css` and the page's scripts (`loader.js`, `gpu.js`, `audio.js` and `audio-worklet.js`), into the publish folder after the nested publish has made it. The copies are hard links where the drive allows, and a file already there with the same size and time is left alone | One folder to serve, holding nothing the browser can't use. The links keep a publish from writing hundreds of megabytes of content a second time |
| Physics in the browser | A game that references JoltPhysicsSharp gets `joltc.a` and `libJolt.a` as `NativeFileReference`s, which turns on `WasmBuildNative` and links them into `dotnet.native.wasm`. `third_party/joltc/build.ps1` builds them with the workload's Emscripten 3.1.56 and wasm SIMD, from the joltc revision JoltPhysicsSharp's version was made from; the package carries them in `buildTransitive/web/jolt`. A target strips JoltPhysicsSharp's second, conflicting `JPH_ContactListener_SetProcs` prototype from the generated P/Invoke table | JoltPhysics.Native has no browser build. The library must be named `joltc.a`, as the runtime names a P/Invoke's library after the file; a game without physics links nothing and publishes as quickly as before |
| Structure | Game code is plain classes behind `IGame`, with no built-in scheduler | The game's author owns the logic and the order it runs in |
| Time | `Update` runs on fixed ticks, `Draw` once per displayed frame and blends between ticks | Repeatable simulation, whatever the frame rate |
| Drawing | Views are plain functions of state, called every frame | Nothing to keep in sync, and loading needs no special cases |
| View memory | Kept by Super under a key and the calling line. A new key goes straight to its target, and a key not drawn for a frame is forgotten | A loaded game appears finished, with no animations replaying, and memory can't grow forever |
| Virtual tree for the world | None, unlike React and SwiftUI | Games redraw most things each frame, so comparing trees gains little and allocates |
| Virtual tree for interfaces | Yes, with SwiftUI's layout and React's hook-style state | Interfaces are trees that mostly stay the same, so skipping unchanged parts pays. They can allocate a little, and live apart from the render path |
| Interface code | CPU only, in `Super.Ui`. Rendition only sees textured quads | Layout and text run for real in headless tests, and Rendition stays usable alone |
| Interface mouse | Two speeds: hover, press and scrolling follow the mouse each frame, while clicks and drops queue and run just before `Update` | Ticks are too slow to feel right under a cursor, but anything that changes game state has to land on a tick for a seed to replay |
| Interface clipping | Per pixel in `overlay.frag`, each quad carrying a rounded clip rectangle, not scissor rectangles | One draw call, draw order kept, and rounded corners clip what's inside them |
| Interface scale | Layout runs in units, the screen divided by `UiTree.Scale`, and `UiDrawList` multiplies each quad into pixels. `GlyphAtlas` measures and draws text at the size in pixels and hands lengths back in units, with `UiFontFace` drawing characters into the `UiGlyphSheet` image and `UiLineBreaker` wrapping lines. `UiPointer` divides the mouse by the scale | Text stays sharp instead of stretched, measuring and drawing wrap at the same words, and no view has to know about the scale |
| Interface box | Background, border, radius, opacity and margin written side by side merge into one box. Padding and frame go by order | It reads like CSS, where these never depend on order, and `UiNode` only sees one box |
| Hierarchy | Flat, with attachment by transform or bone | Colony and dungeon games have thousands of independent things and little nesting |
| Cameras | A `Camera` is a plain value the game keeps, since picking happens in `Update` and showing in `Draw` | Input can only be read in `Update`, so the camera can't belong to `Draw` alone |
| Camera kinds | Perspective by default, orthographic with `Size`, asymmetric with `Shift` in half screens | A shift keeps working when the window changes shape, which fixed frustum edges wouldn't |
| Tall screens | `Camera.WideAs` widens the vertical field of view or `Size` in `Camera.Fitted(aspect)`, which the projection, `Ray` and shadow radius all go through. Off by default | One place keeps drawing and clicking in step, and games made for one window shape don't change |
| Camera boom | The game tests `BoomCamera.Arm` against its own walls and passes in the distance, by hand or with a `Super.Physics` shape cast | Super.Physics is optional, so the core can't call it, and this needs no delegate |
| Orthographic shading | Super gives the renderer an eye far behind the camera | Shaders keep one way of finding the view direction |
| Unchanging objects | `View.Cached`, by key and version number | Static worlds aren't described again each frame |
| Static entities | `WorldFrame` draws `Static` archetypes through `View.Cached` under `ArchetypeTable.StaticVersion`, drawn first, then every other archetype afresh. `World` bumps the version when an entity whose mask has `Static` is given a value (`Put`), loses a component or is destroyed, and `world.Changed(entity)` bumps it by hand for a write through `Get` | A town of static pieces costs about what replaying a `View.Cached` list does (50,000 pieces in about 2.5 ms, against 2.3 ms for `Cached`), and the world needs no flag per entity. A static child of a moving parent doesn't follow it until something changes |
| Tile maps | `view.TileMap` draws each 16 by 16 chunk of a `TileMap` through `View.Cached`, keyed by map, floor and chunk, under the chunk's `GridMap.ChunkVersion` mixed with the grid's placement and the `TileSet.Version`. Fitting a painted cell looks up a table of every pattern of joined sides, built once per group when the set is made | Painting one cell redraws one chunk, and a still map costs what replaying its cached lists does. The tables make fitting a lookup, and they're small: 16 entries for squares, 64 for hexes |
| Dependency injection | `Microsoft.Extensions.DependencyInjection`, resolved at startup only | Familiar, makes fakes one line, and costs nothing per frame |
| Global state | None | Many headless games can share one process |
| Randomness | `GameRandom` with named streams from one seed | A new roll in one system doesn't disturb another |
| Content | JSON read by `System.Text.Json` into records, loaded up front | No extra library, and data errors surface at load time |
| Input sampling | Per-tick snapshot rolled before `Update`; a tap inside one tick is Down and Pressed now, Released next tick. The window feeds keys to `Input`, the mouse to `MouseFeed` (where the interface takes its events first) and the gamepad to `GamepadInput.Polled`, and `Input.Roll` rolls all three | The window polls faster than the game ticks, and a short tap must not vanish |
| Input reads | Only in `Update`; `Draw`, `Ui` and `Load` throw | The screen stays a function of state, so a seed replays the same |
| Actions | The game's own enum, bound to a list of `Binding` values | Typed, no strings, and the list is plain data a settings screen can edit later |
| Game states | `States<TEnum>`, checked with a plain `Is`, not systems registered per state | There's no scheduler, so the game's author keeps the order, and a check costs nothing |
| State changes | Requested with `Set`, landing at the end of the tick after `Update` | Every system in a tick sees one state, and the Draw after it shows the new one |
| Archetype masks | A `ComponentMask` of four `ulong`s, so a world holds 256 component types. An archetype's column array is sized to its highest type, not 256 | Super's own components already use a good part of 64, and a fixed four words keeps the mask a value type with no allocation. Only the per-archetype match got wider, not the per-row work |
| Component type IDs | A process-wide `ComponentIndex<T>` numbers each type once, and each world's `ComponentTypes` maps that number to its own ID through an array. Each archetype keeps two edge arrays, by type ID, to the archetype with that type added or taken away, made the first time | A type ID or a move to the next archetype is an array read, not a dictionary lookup on a `Type` or a mask. IDs are still given per world, in the order the world first meets them, so queries stay in a repeatable order |
| Spawns | `SpawnPlans` works out, once per mix of given type IDs (and scene tag), the archetype the entity lands in, the required values to write and the types whose `OnAdded` handlers run, by walking the same steps as adding the components one at a time. `Spawn` then makes the entity straight in that archetype's new row and writes every value in place. A plan made before a later `Require` is dropped, by a version number on `RequiredComponents` | One row is made, not one move per component, and a spawn allocates nothing once its plan exists. Walking the same steps makes the archetypes in the same order, and makes the same values win, as the one-at-a-time path, so queries see no difference |
| Changes during a query | Spawning, destroying and adding or removing a type wait in `PendingChanges`, one call-ordered list, with their values in `PendingValues`, a typed list per component type, made when the outermost query ends. A spawn waits as one change with its plan and the given values, and lands in one move like a spawn outside a query. Values written to a component the entity has change at once, unless a removal of that type waits, when the write waits behind it; a removal counts an add still waiting. A handler that throws while they're made doesn't stop the rest: the first error is thrown after the last change. A type added and then removed in one query runs its `OnAdded` handlers just before the removal, so both kinds run | Rows never move under a loop, and games don't each keep a list to destroy afterwards. A new entity goes in the empty archetype, which no query walks, so `Create` stays immediate and the handle is real at once |
| Required components | Kept per type ID in `RequiredComponents` as typed "add if missing" entries, applied by `Add`, and folded into the spawn's plan by `Spawn`, after every given component. `Spawn` and `Require` are extension methods in `WorldSpawn`, and `Spawn` takes up to five components, the five-component one from a C# 14 `extension(World)` block, where the world isn't counted as a parameter | Applying them boxes nothing, and a given component always wins over a required one. Loops are refused when `Require` is called, so applying can't recurse forever. Five is Roe's parameter limit, and `Scene.Spawn` has the same five. Past five, both have a `params ReadOnlySpan<object>` overload: each boxed component finds its `BoxedComponent<T>`, made once per type with reflection, which gives its type ID and writes it into the row unboxed. The plan for such a spawn is kept in `SpawnPlans` under the list of its type IDs, looked up from a span on the stack, so it lands in one move like the typed ones and allocates only the boxes. `Query` stops at four |
| Reactions | `OnAdded` and `OnRemoved` handlers are kept per type ID in `Reactions`. A landed type with handlers queues an "added" entry in `PendingChanges`, and `Spawn` and `Add` hold the queue until every given and required component is on. `OnRemoved` runs at once, before the component leaves. While handlers run the world counts as querying, and a destroy queued in a query drops the adds still waiting for that entity | Handlers always see the whole entity, and their own changes join the same queue, so a handler can spawn and destroy without moving rows under anyone. A type with no handlers costs one array read per change. Components that never landed run no handlers |
| Smooth motion | `Transform` requires an internal `LastTick`, which `LastTicks.Remember` fills before each `Update` and on entering a state, skipping `Static` archetypes. `WorldFrame` and the sound sync blend from it; `Teleport` sets the transform and its `LastTick` together. A `Transform`, `Swim` or `Static` that lands resets the `LastTick` through a replacing requirement, so an entity given its transform back, or let go of being static, doesn't glide from a stale tick | Every moving entity is smooth without a component to remember, and a static one costs no copy. A first frame has no previous, so it's drawn where it is |
| Camera entities | `Newest` keeps, per one-per-frame type such as `Camera`, the holders in the order they got it, through an internal `OnAdded` reaction; a lookup walks from the end and drops holders that died or lost it. `Camera` requires an internal `LastCamera` with `replace`, which `LastTicks.Remember` fills, so `WorldFrame` blends the newest camera and places it by its entity's `Transform` or `Parent`. `Teleport` sets `LastCamera` to cut | The newest camera wins and taking it away falls back, with no active flag to keep right. A lookup costs a walk over the holders that went, once |
| Lights and settings as components | `WorldLights` walks the `Sun`, `PointLight` and `SpotLight` columns before the models, and passes each through the view call it stands for, keyed by entity ID, so the view's checks and messages are the only ones. One generic walk serves the three, with `typeof(T)` branches the JIT folds away. Point and spot positions and directions go through `WorldFrame.WorldMatrix`; a zero spot direction is the entity's +z. `Sky`, `Shadows`, `AmbientOcclusion`, `Finish` and `Outlines` are tracked by `Newest` | A light type serves both the view call and the entity, so there's one set of fields to learn. The world's settings go in before `Draw`, which can still override them |
| Hidden and ghosts | `WorldFrame.IsHidden` walks the entity's `Parent` chain, up to the same depth as `WorldMatrix`, and the model, light and sound walks each skip what it says is hidden. An archetype with `Hidden` is skipped whole. Any change to a hidden entity bumps `StaticVersion`, as one to a static entity does, so hiding a static model's parent redraws the replayed static entities. A `Ghost` column sends the row through the ghost `View.Model` overload | Hiding a parent hides what's attached to it, which is what a game hiding a building means. A hidden-parent check per row costs a short walk only for parented rows |
| Children | `World.Destroy` frees the entity, then `WorldHierarchy.DestroyChildren` takes its list from `ChildIndex` and destroys each child still alive whose `Parent` is still it, so grandchildren go through the same call and a cycle of parents ends at an entity already dead. A queued destroy cascades when the query ends, since the queue calls `Destroy`. The index is kept by `Add`, `Remove`, `Spawn` and `Destroy`, with a swap-remove per child so taking one off is one step. Handing out a writable `Parent`, through the public `Get<Parent>` or a query that includes it, marks the index unsure, and the next destroy rebuilds it from the columns once. Super's own code reads `Parent` through the internal `ParentOf`, which doesn't. `world.Children` copies its list from the same index | Before the index, each destroy walked every parented row, about 14 µs a destroy in a world of 10,000 parented entities. Now a destroy costs the same however many there are. A game that rewrites parents through `Get` every frame pays one rebuild per frame that destroys, not one walk per destroy |
| Bone parents | `WorldFrame.ParentMatrix` multiplies the parent's world matrix by `AnimatorJoints.At` when `Parent.Bone` is set. Drawing, lights, emitters, `view.TransformOf` and the camera pass `ViewClock.PoseAhead`, the seconds past the tick the skinned model is drawn at, so a sword stays in the hand between ticks; physics and sound pass null and get the joint as of the tick. `AnimatorJoints` keeps a second joint cache for the drawn pose, keyed by that ahead, beside the one `Joint` uses | One cache would recompute every joint whenever Update and drawing asked in turn. A body that followed the drawn pose would move between ticks, which the physics step can't see |
| Cameras on rigs | `OnRig` requires a `Camera`. `WorldRigs.Show` runs last in the tick, after the scene change: it writes each placed rig's `Current` to the entity's `Camera`, and when the rig's last update put it straight in place (`CameraRig.Cut`) sets `LastCamera` too | After the scene change, a camera built with a scene is right on its first frame. The rig stays a plain object the game steps, so `Walk`, `Turn` and `Arm` are still called on it directly |
| Bursts | `WorldBursts.Advance` runs in the tick after Update: it stamps each new `Burst` with the tick, and destroys the entity once `(tick - started) * TickSeconds` reaches the effect's `Duration`. `WorldBursts.Describe` draws each started burst keyed `HashCode.Combine(entity.Id, started)` at `view.SecondsSince(started)` | The start tick is the only state, kept in the component, so a one-shot effect needs no list in the game and no Draw |
| Emitters | `WorldEmitters` runs after the models and draws, for each `Emitter`, every burst started at a multiple of `Every` that's still within the effect's `Duration`, keyed `HashCode.Combine(entity.Id, start)` at the age `now - start * Every`, where `now` is `view.SecondsSince(0)`. Starts before the first tick count, so an emitter is already going on its first frame | The general form of the overlapping bursts Crypt drew by hand, with no state: the time on screen alone says which bursts play |
| Scene-owned entities | A `ScopedTo<TEnum>` tag, cleared by `World` through `IStateHook` | Everything else carries through for free, so there's no scene to hand things across. Children go with it through the cascade in `World.Destroy` (see Children), so only the top entity needs the tag |
| Scenes | An internal `SceneMember(int Scene)` tag that `Scene.Spawn` puts on first, in the same spawn. `Scenes.Apply` runs in `LoopTick` after state changes: it gathers the old scene's members, then destroys each still alive, then runs the build | A tag, not a `Parent` to a scene root, so a large static scene costs nothing per frame. Gathering first because destroying moves rows. Children go through the `World.Destroy` cascade, so a world-spawned child of a scene entity goes too |
| Scene transitions | A fade starts in `Go` with an `atCut` that only sets `_cutDue`, and `Apply` waits for it, so the swap still lands at a tick end even when the fade is stopped early or replaced. While waiting, `Go` only replaces the build. The other kinds start in `Apply`, just before the swap, so the hold takes the last frame of the old scene | A swap in the middle of the `BeforeUpdate` that runs a fade's cut would hand the game a world that changed before its Update |
| Systems | A list of `ISystem`s, the registered one or a new one made with `ActivatorUtilities`, run in the order added. Not called by the loop | The game keeps control of when they run, so pausing, states and slow motion need nothing from `Systems`, and a game that doesn't use it pays nothing |
| Asset loading | Prepared on background threads (in a browser, which has one thread, on the main thread as the item uploads, through `ContentLoader.OnMainThread`), then uploaded until the frame's `Screen.UploadBudget` (2 ms) is used, at least one a frame, and a drawn model is waited for. Only the interactive window streams | A loading screen stays alive, nothing pops in, and disk speed can't change what a seed does. A time budget, not one item a frame, so hundreds of small meshes made in code land in a few frames instead of seconds |
| JSON content | One record per file, read into a `Catalog<T>` by `LoadAll` from the cooked data under a folder. JSON that doesn't parse fails the cook, not the load. Live reload runs only in the window and only from source: when `content.dev.json` sits beside the cooked folder, the window writes the schemas into the first root, starts `super-cook --watch` as a child process (killed with its tree when the game stops or exits, and stopped by stdin closing if the game dies), and watches `content.manifest`; a manifest written again sets `ReloadWanted`, and the next tick's `Reload` calls `Refresh` before reading the catalogs again | Every mistake is reported with its file and line at load, and a reload can't change a seeded run. See `docs/superpowers/specs/2026-11-01-json-content-design.md` |
| Saves and levels | JSON early on, expected to be replaced | Easy to read and repair during development |
| User data | `UserData` keeps one JSON file per class in the platform's per-user folder, named by `GameOptions.Id`. `Get` loads once and shares the copy; `Save` writes a `.tmp` file and moves it over the old one; a broken file is renamed `.broken` and defaults are used. `GameHost` uses a throwaway temp folder unless given one, and the window only passes the player's folder when it's visible. In the browser the folder is in memory: `KeptUserData` puts the files kept in `localStorage` under `super/<id>/` back before the host is built, and `UserData.Changed` copies each file there as it's written or set aside | Players can read and fix the files, a crash mid-save can't lose settings, and a screenshot, recording or test can neither read nor change the player's own settings, so it repeats the same anywhere |
| Physics | `Super.Physics`, an optional package on Jolt Physics (JoltPhysicsSharp). A `Collider` component, with an optional `Body` (static, kinematic or dynamic), `Trigger` or `Character`. An `ITickHook` steps the world before each Update, after the ECS remembers transforms for smoothing: sync colliders to `Transform`, simulate, write dynamic Transforms, check triggers. Rays, shape casts and overlaps are filtered by 16 layer bits, with hits sorted by distance then entity | Jolt is deterministic for the same build, fast, and has a maintained C# binding; a separate package keeps the native library out of games that don't need it. Sorting hits and events keeps a seeded run from depending on Jolt's callback order. Stepping before Update means Update sees where things are drawn, and smoothing blends from where they were |
| Physics layers | Each body's Jolt object layer packs its collider's layers as the group and what it collides with as the mask (`ObjectLayerPairFilterMask`); two bodies collide when each one's group is in the other's mask. Triggers have an empty mask | Sixteen layer bits fit both halves of Jolt's 32-bit layer, so no table is needed |
| Kinematic colliders | A collider with no `Body` is kinematic. When its Transform changes, the step's sync calls `MoveKinematic`, so it sweeps there and pushes dynamic bodies; once it stops, its velocity is cleared. `Physics.Sync()` in Update teleports instead | Doors and platforms push crates without extra code, and the old ray-only behaviour stays the same |
| Dynamic bodies | Physics writes a dynamic body's world Transform after each step, so it can't have a `Parent`. It remembers what it wrote, and a Transform that differs at the next step was set by the game: the body teleports there, keeping its velocity. A new shape or `Body` rebuilds the body, keeping its velocity | The ECS Transform stays the one source of truth for drawing, and teleporting needs no extra call |
| Triggers | Jolt sensors with an empty layer mask, so they take no part in the simulation. After each step Super asks Jolt for each trigger's overlaps (`CollideShape` with the body's own centre-of-mass transform) and compares them with last step's sorted list | Jolt's sensor contact callbacks arrive on worker threads in no promised order, and miss static bodies by default; a query per trigger is simple, sorted and sees everything |
| Characters | A Jolt `CharacterVirtual` per `Character` entity, built from its collider and moved by `PhysicsCharacters.Move` with `ExtendedUpdate`, which climbs stairs and sticks to the floor. Its collider is also a kinematic body for rays, triggers and falling things, which the character's own move skips | `CharacterVirtual` is Jolt's controller for players: it isn't simulated, so the game decides gravity and jumps and it moves at once in Update |
| Physics queries | Query shapes are cached by collider and scale. Overlaps collect body IDs through an `[UnmanagedCallersOnly]` callback, because JoltPhysicsSharp's list overload allocates every call. `ShapeOverlaps` declares joltc's `JPH_NarrowPhaseQuery_CollideShape` itself, with the callback as an `IntPtr`: JoltPhysicsSharp's declaration has a function pointer type, and the browser's Mono interpreter can't make a native call with one in its signature, so the page exits. Jolt matrices act on column vectors and are stored a column at a time, which in memory is System.Numerics' own layout, so Super passes its matrices as they are. `CollideShape` takes a centre-of-mass transform, `CastShape` the shape's own | Stepping and querying a settled world allocate nothing, which a test checks |
| Physics threads | Each `Physics` has its own Jolt job system, made at its first step. joltc shares one scratch allocator and one table of the systems there are between all physics systems, and locks neither, so stepping, `Move`, and making and disposing a `Physics` take a process-wide lock, `JoltSystem.Shared`. A Jolt system reserves about 28 MB outside the managed heap for its `MaxBodies`, and owns its three layer filters; disposing the `Physics` frees all of it, which a test checks by making 200 | Without it, games stepping or starting in parallel test threads crash; with it they only take turns. The first time a thread waits on that lock, .NET allocates the lock's wait event on it, so the physics allocation tests run in a collection of their own |
| Physics code | `Physics` is the public face: it steps and syncs, and hands the rest to five public parts, `PhysicsBodies`, `PhysicsCharacters`, `PhysicsQueries`, `PhysicsTriggers` and `PhysicsRagdolls`. `JoltSystem` owns the Jolt system, its layer setup and job system. `BodySync` keeps a body per collider in step with the world and `JoltBodies` makes, moves and destroys them and knows the entity of each body ID. What else is kept in step is split into sets: `JointSet` for joint constraints, `ContactSet` for the step's contacts and `RagdollSet` for each entity's `LiveRagdoll`. `QueryFilters` and `ShapeOverlaps` are shared by queries, trigger checks and character moves, and `DisposalGuard` makes every part throw once `Physics` is disposed. `ColliderShapes` and `BodySetup` check components and turn them into Jolt settings, `QueryShapeCache` keeps query shapes, and `LayerBits` holds the layer constants, so the components need nothing from the physics world | Each piece can be read and tested on its own, and `Physics` stays a thin list of calls |
| Contacts | Jolt's `OnContactAdded` callback, on worker threads, adds each touch between two tracked entities to a list under a lock, with the closing speed from both bodies' point velocities along the normal. After the step the list is folded to the hardest contact per pair, the lower entity first, and sorted by entity | Jolt calls back in no promised order and from many threads; folding and sorting after the step makes `Physics.Contacts` repeat for a seed. A ragdoll's parts share an entity, so their touches with each other drop out for free |
| Joints | A `Joint` component becomes a Jolt `TwoBodyConstraint` (fixed, point, hinge or distance) between the entity's body and its `To`'s, or a static anchor body at the origin that collides with nothing. Each sync remakes a joint whose value or bodies changed, and drops those whose component, entity or other end is gone, before the step, and a body being destroyed drops its joints first | Settings and anchors are in each entity's space, as the game thinks of them, and turned into world space only when the constraint is made; one joint per entity keeps it an ordinary component |
| Ragdolls | A `RagdollBody` fits each part's shape to the `Skeleton.Bounds` of the joints it takes, at rest. While a `Ragdoll` isn't `Off`, physics keeps one Jolt body per part, joined to its parent by a `SwingTwistConstraint` whose limits come from the part's bend, swing and twist, with friction scaled by mass. Each part's collision group is its entity's ID, with the part as the subgroup, and a `GroupFilterTable` per ragdoll keeps each part from colliding with its parent, so two ragdolls still hit each other. `RagdollTouching` also filters any two parts whose shapes overlap at rest, tested with a capsule round each shape (round a box's corners), so they don't start out pushing apart; it looks at the shapes, not the tree, so siblings such as the thighs still collide. `RagdollTree` maps joints to parts and `RagdollFitting` works out the boxes, masses and joint axes once per `RagdollBody`. Kinematic parts are moved to where the animation has them; at the switch to simulated they start there with the speed the last two ticks give | One body per joint would be slow and unstable; a fixed part list fitted to the mesh needs no hand-placed shapes. Starting from the animation's speed lets a falling run carry on |
| Ragdoll muscles | Before each simulation step, each simulated part's spin against its parent is moved part of the way (`RagdollMuscles.Grip × Strength`) to what would close the gap to the animation's relative turn at `RagdollMuscles.Rate × Strength`. The change is shared between the part and its parent about the joint by how hard each is to turn there | A velocity drive needs no motor settings per constraint and is stable at any strength; turning about the joint, not the middles, keeps the joint from pulling the turn back out |
| Ragdoll pose | After the step physics moves the entity by how far the pelvis moved, then gives the animator each simulated joint's place in the skeleton's space at the last two steps through `AnimationPose.SetPhysical`. Evaluation puts them over the layers, turns and reaches, parents first (`HeldJoints` keeps them, and `SkeletonSpace` places joints and bends limbs in the skeleton's space), taking only turns but for the pelvis, and moves between the two by the view's blend. At `Off` the weights fade over `BlendSeconds`. If the clip then playing has its pelvis lying down (from `AnimationPose.Evaluate` with physics left off), the entity is turned about Y so the clip's flattened pelvis-up meets the body's, and moved so the clip's pelvis lands on the body's, on the ground a ray finds below it | The skeleton keeps one pose path for drawing, so masks, smoothing and the ECS need nothing new. Laying the get-up clip over the body leaves the blend only the limbs to bend, so the character doesn't slide or spin as they rise |
| Animation | An `Animator` per character is gameplay state. The game sets it in `Update`, and `GameHost` moves every animator from a `content.Rig` rig on one tick right after, through `Content.Animators`, which holds them weakly. It writes its blend as clip layers into an `AnimationPose`, which the renderer samples at draw time, `PoseAhead` seconds past the tick. Joints the game sets itself through `pose.Joints` (`PoseJoints`), such as IK, are copied over the layers last and not moved ahead, since the game blends them in Draw | Games never step or hand over poses themselves, dropped characters stop being run without a call, clips stay smooth at any frame rate, gameplay can wait on moments in a clip, and a seed replays the same, since an animator nothing holds can't affect the game |
| Root motion | `Rig.RootMotion` strips one joint's travel over the ground out of every clip at load and keeps it as a track per clip, and for the clips named as turning, the twist about up of the joint's model-space rotation from frame 0, unwrapped across frames. Travel is taken as the joint's spot minus its first spot turned by the turn so far, so a turn about the model's origin moves nothing. The animator mixes both by layer weight into `RootMotion` and `RootTurn` each tick, with travel in the facing at the tick's start; a turning loop's whole laps sum as a geometric series of turns | The game owns where a character stands and faces, so travel and turn have to come back as state rather than live in the pose. Turning is opt-in per clip so games that only add travel keep working |
| Cutscenes | A `Cutscene` is a list of shots, moments and slow stretches built in code; the `Director` runs it on the tick clock, cueing before `Update` and placing the camera after it, and sets `GameTime.Scale` | Moments land on ticks, so a recorded film replays the same. Shots keep real time while the world slows. The camera sees where things are once they've moved |
| Time scale | `GameTime.Scale` scales `DeltaSeconds`, never the tick rate | Input and the camera stay smooth in slow motion, and a frozen world still ticks |
| Tweens | `TweenValue<T>` is a struct the game keeps and moves with `Update(time)`, blending by checking `typeof(T)` for the six supported types. Its `TweenTiming` turns elapsed seconds into an eased amount, and tweens, sequences and groups share one playhead struct. Curves are cubic Hermite with slopes worked out once when built | No allocation per tick, no scheduler to own them, and they follow the tick clock and `Scale`, so a seed replays the same. Checking the type compiles away for each struct, so no interface is needed on `Vector3` or `Color` |
| Splines | Every spline is stored as cubic Bézier pieces; points become pieces by centripetal Catmull-Rom (Barry–Goldman). Length is a table of 16 Gauss–Legendre steps per piece, refined to the curve by Newton steps. Minimal frames come from double reflection, with a closed spline's leftover twist spread by distance. `Spline` keeps what it was made from and hands reading to `SplineGeometry`, which holds the pieces (`SplineCurve`), the length table (`SplineMeasure`) and the frames (`SplineFrames`). `SplineFollower` is a struct that keeps distance within one trip | One evaluator serves both kinds of spline. Centripetal points don't overshoot or loop. Distances come out within a millimetre on a few-metre piece without a big table, frames never flip and close without a snap, and a follower running for hours keeps its place since its float never grows |
| Content folder | The game reads only cooked content, through `IContentFiles`: `CookedFolder` over the `content` folder beside the program, which holds `content.manifest` and objects stored by hash. Names are the source path with its extension, compared ordinally, and `Content` checks each name's kind in the manifest when it's named. Textures carry their kind and normal-map flag in the cooked header. `MemoryContent` cooks a test's sources with the built-in cookers and the material cooker on first read. The manifest sits in a volatile field, replaced whole by `Refresh` | A typo or a wrong case fails where it's named, on every OS, instead of when it's drawn. Settings live in cook rules rather than code. Background texture loads always see one whole manifest. Tests run the same cookers a build does |
| Material graphs | A material is a C# recipe of lazy nodes, run on the CPU at cook time into ordinary textures. Sine, cosine, power, exponent, log and atan2 come from `DMath`, never `Math`. Each node gets its seed from the graph's seed and its place in the graph, through a stream name written with the invariant culture. Each graph compiles alone, and the cooker's version comes from module ids | The renderer can't tell a graph from a texture set, and nothing runs at play time. The same graph, settings and seed give the same bytes on any thread count, and on any machine because `DMath` replaces the functions that can differ between CPUs. The GPU can't promise that, and the cache and tests rely on it. A node's pixels depend on the seed and its position, so adding a node later in the graph moves nothing before it |
| Animation states | States and actions are the game's enums. One base state loops, keeping its phase across changes; actions play once over it, optionally masked to part of the skeleton. The animator keeps its state's place in `AnimatorClock` and hands the actions to `AnimatorActions` (`animator.Moves`); a rig finds clips through `RigClipIndex` and strips root travel through `RigTravel`, and a pose's own joints live in `PoseJoints` | Walk and wave, or run and shoot, need no state per combination |
| Audio mixing | Super's own `Mixer` writes 48 kHz stereo floats into a span, with a fixed 64 voice slots; OpenAL only plays the result. See [Audio mixer](#audio-mixer) | The same code runs with a device or without one, so headless runs and tests hear exactly what a player would, sample for sample |

The rule for dividing data: if gameplay cares, it's state; if only the eyes care, it's
view. Views read state and never write it, so animation can't change a simulation's
outcome. Repeatability is promised for the same build on the same kind of CPU, because
floating point results can differ between CPU types. Cooked material graphs are held to more:
their sine, cosine, power, exponent, log and atan2 come from `DMath`, so a graph cooks to the
same bytes on any machine.

Keys are passed through to per-object motion vectors (`DrawItem.Key`; see "Motion vectors"
below). Rendition still needs a check of how it copes with many thousands of draws. Skeletal animation
is in: the model cooker keeps skeletons and clips, and the vertex shader skins. Particles
are in too: a `ParticleEffect` of chained emitters turns a key and an age into particles with no state
from frame to frame; see [Particles](#particles).

`View` keeps the camera, the models, the clock (`ViewClock`: the frame count, the tick and the
blend) and view memory. The rest is split into four parts reached from the view, each holding
its own state for the frame, and `View.Begin` clears them all:

- `ViewLights` (`view.Lights`): the suns, the point and spot lights, and the shadow settings.
- `ViewIndirect` (`view.Indirect`): ambient occlusion, the screen bounce, light probes, the baked
  space and chunks, and reflection probes.
- `ViewSurroundings` (`view.Surroundings`): the sky, water, puddles and wind.
- `ViewEffects` (`view.Effects`): particles, decals, fog volumes, the finish, outlines and the
  screen transition.

`SceneRenderer` and `GameWindow` read them there, such as `view.Lights.Suns`,
`view.Indirect.BakedSpace` and `view.Effects.Post`. The checks on a light live in `LightChecks`,
and the checks on a model's options in `ModelOptions`.

## Lifecycle state in engine code

Many engine classes move through a lifecycle: a background bake waits for pages, steps,
waits for a readback and finishes; a mouse press becomes a click or a drag; a voice starts,
plays, holds and fades out. Each one writes its states down as one value, never as a set of
bools and nullable fields that only make sense together. A field that belongs to one state
lives in that state, so code in another state can't read a stale value, and a new field
can't be missed by one of several places that reset things by hand.

There is no shared state machine type. The states carry different data, run on different
threads, and some sit in hot paths where a table of transitions and delegates would cost
more than the switch it replaces. `States<TEnum>` is the game's own state machine and the
only public one. Engine code uses one of two shapes instead:

- States that carry no data of their own are a private enum in one field, and the work
  for each is a `switch` over it. `BakeJob`'s `Stage`, `States<TEnum>`'s pending change and
  whether `Audio`'s device plays or is paused, and by whom, are written this way.
- States that carry data are a small closed set of types, such as a sealed record for each,
  matched with `switch` patterns, so each state holds exactly what it needs. This allocates
  on each change, which is fine for things that change a few times a second at most, such
  as a click or a new bake. `UiGestures` holds the mouse's gestures this way, `Renderer` its
  running background bake, and `LoopHalts` what stopped the game: an Update that threw
  still draws the world, a Draw that threw shows only the error.

A nullable field can be the whole state when its value is the only data, as long as nothing
else repeats it. `Transitions` keeps a fade's pending change in one field, and that field
being set is what says the cut is still to come. `Animator` keeps the state a change left as
a nullable record struct (`StateFadeOut`, in its `AnimatorClock`), which costs nothing per change, since every character changes state
often: null means no cross-fade is running.

When two lifecycles can overlap, each gets its own field instead of one state for every
combination. `UiGestures` keeps what the left button holds (a click, a scroll bar's thumb or
a slider's `SlideHold`) apart from a drag, which can be on any button, so a right drag can run while a left click
stays held on something else.

Each change of state is one assignment, in a method named for the change. Code that runs per
sample or per draw keeps an enum on the object and decides once per block, not per item.

## Interface internals

The interface code in `src/Super/Ui` splits into small parts with one job each:

- `UiTree` keeps the root node and its `UiLayers`, and runs layout when something changed.
  `UiLayers` holds the two overlay nodes (the drag preview and the tooltip) and the popups
  open this layout.
- A popup is a `PopupModifier` with a `LayerView` child node, mounted like any other child
  so its state lives with the view that opened it. While the tree is placed, the modifier
  hands that node to `UiLayers.Open`, and once the tree is placed `UiLayers.Show` places each
  popup on the whole screen (a popup opened inside one joins the end of the list) and draws
  them above the tree, trapping ones first and toasts last. `UiNode.Emit` skips `LayerView`
  children, so a popup isn't drawn twice. `LayerView` answers `PassesPointer`, so the tree's
  own hit test passes over it; `UiLayers.Hit` tries the toasts, then the top trapping popup
  through `LayerView.HitInside`, which tries the popup's content and then its backdrop (the
  scrim, or the clear screen round a menu, whose click dismisses it), and only reaches the tree when nothing traps.
  `UiPointerSearch.Up` stops at a `LayerView`, so a click inside a popup never runs a handler
  of the view it hangs off. Toasts age in `UiLayers.Tick`, which `UiPointer` calls once a
  tick with the tick's length, so a run replays.
- Art panels go through `ThemePanel.On`, which puts a `PanelArt` behind the content as a
  `.Background(Image)` when the theme has one and builds the usual box when not, so `Card`,
  `PopupCard` and the toast card share one choice. `Button.Panel` does the same for the
  filled styles. A sliced `Image` draws through `NineSlice.Draw`, which works out the four
  x and y edges and their UVs in `stackalloc` spans and emits up to nine image quads, skipping
  any with no width or height, so it allocates nothing a frame. `NineSlice.Fit` shrinks both
  corners by the same share when they don't fit across the frame.
- Views over the world go through `UiTree.World`, a `UiWorld` that holds the frame's camera
  and the screen size. `LoopDraw` hands it the camera with `Look` before the interface updates.
  Each layout counts the `AtWorldModifier`s it places in `Anchored`, and `Look` asks for
  layout when the camera changed and that count isn't zero, so a still interface with no world
  views never lays out again. `WorldSpots.Find` places a point with `Camera.Pixel`. A view that
  clings goes to the edge along a line from the middle of the screen through its point. For a
  point behind the camera, that line comes from the point's offset along the camera's right and
  up. The modifier measures as zero and draws its arc in `EmitAfter`. The debug labels use the
  same camera through `UiWorld.Present`.
- `UiNode` is one place in the tree. `UiChildren` pairs a node's new child views with its
  old children. `UiBodyHooks` holds a component's states and the states its last Body
  read: a `State<T>` tells each reader's hooks when it changes. A scroll view's position
  is a `UiScrollState` on its node, and `UiSizeMemo` keeps a node's last six measurements,
  oldest out: a stack asks each child about four proposals (none, zero, infinity and its
  share) and a wrapping text in a row is asked about two more widths as the row is placed.
  The measurements outlast a layout. `UiNode.Update` clears them on a node that changed and on
  every node with a change below it, so the next layout measures only those again, and a row
  of buttons whose lambdas are new each frame doesn't measure their labels again. Only a new
  `UiTree.Scale`, which changes how text measures everywhere, clears them all. What moves
  without a new description, such as scrolling, focus and hover, asks for layout with
  `RequestLayout`, which places and draws again but keeps the sizes, as none of them change one.
- Stacks share their room by flexibility, least flexible first. `Stack.Share` also asks each
  child its ideal size, and while the ideal sizes of the children left still fit in the room
  left, each is offered at least its ideal. Without that floor, a row placed at the width it
  measured would offer a wrapping text only an even share and wrap it. When children have
  `LayoutPriority`, `AllotByPriority` serves them a priority at a time, highest first: each
  group gets the room left after keeping back the lower groups' smallest sizes, and shares it
  by flexibility as above. It runs for every stack on every layout, and in the browser's
  interpreter LINQ and new arrays there cost several milliseconds a frame, so it works in a
  `StackLine`, arrays a stack takes from a per-thread free list for one measure or place and
  gives back after, with an insertion sort that keeps equals in order as `OrderBy` did.
- `UiFontFace.Kerning` reads each pair of characters from the font once and keeps it: basic
  Latin in a table, other pairs in a dictionary. stb_truetype searches the font's tables for
  every pair, which was most of the time of measuring text. Inter's kerning is in a form stb
  doesn't read, so with the built-in font every pair is zero.
- `UiView.Shows(node, child)` says whether a child node takes part this frame. `IsShown`
  walks that up the tree, and drawing, hit tests, focus stops and `UiElements.Collect` all ask
  it, so a hidden view or a `ViewThatFits` child that wasn't picked stays mounted, keeping its
  state, but is never drawn, clicked, focused or seen by tests. `HiddenModifier` answers no,
  and `ViewThatFits` answers yes only for its `Chosen` child, the first whose ideal size fits
  the proposal along its axes, or the last when none does.
- `Grid` with `GridRow`s builds a `UiGridRows` for the width offered: each column's ideal
  width, which columns stretch (a cell measured wider when offered infinity), then `Fit` hands
  out the room left or shrinks the columns alike. `GridRow` measures to nothing, since only
  the grid knows its columns. `FlowStack` breaks its children into `UiFlowLine`s with `UiFlow`.
- `LazyVStack` keeps a `UiLazyWindow` (the first row made and how many) in its state and
  makes only those rows, under a `UiLazyRows` that measures the whole column from the row
  height and places each made row at its index. After placing, `UiLazyRows` finds the scroll
  view round it and works out which rows it shows. When some aren't made, it sets the window
  to them plus a screen either side. Setting state during layout re-runs the Body next
  update, so rows scrolled into view far past the window appear a frame late. With no scroll
  view round it, the window grows to every row.
- `UiEnvironment` carries the text style (`TextLook`), the `Theme`, `Disabled` and the
  `ControlSize` down the tree. `StyleModifier` and `EnvironmentModifier` change them for
  everything inside. A `Tone` becomes a colour where `.Foreground(tone)` is, from the theme in
  force there, so a `.Theme(...)` further in doesn't recolour it.
- Views draw into a `UiDrawList`, which holds the quads, the shown text and which quads are
  images. Its `UiDrawNesting` keeps the clips and opacities that wrap what's drawn now, and a
  scale: `.Scale` pushes a zoom about a centre, and `Place` turns each laid-out rect into the
  drawn one before it's clipped, so text is drawn at the scaled size and the layout never knows. The
  shapes (`AddBox`, `AddEllipse`, `AddArc`, `AddSegment`, `AddShadow`) are extensions in
  `UiShapeDrawing`, which build one `OverlayQuad` each and hand it to `UiDrawList.Add`.
- `GlyphAtlas` measures and draws text. `UiFontFace` is one font at one size and draws its
  characters into the shared `UiGlyphSheet`. Faces are kept by font, weight and size, the built-in
  Inter's under a null `GameFont`, so a game's fonts and Inter share the sheet, and `UiLineBreaker` wraps lines and cuts them
  at a line limit. Inter's Medium, SemiBold and Italic files are read the first time text asks
  for them. A game's font has only regular and bold, so its weights fold onto those two.
- Rendition's `OverlayQuad` is one shape: `Kind` picks a box (rounded, a character or an
  image), an ellipse, an arc, a line (`Segment`) or a shadow, and `Gradient` fills it with a
  linear or radial gradient from `Color` to `Color2` along `GradientPoints`. Each corner has
  its own radius in `Radii`, and the clip's in `ClipRadii`. `overlay.frag` draws every kind
  from a signed distance with one pixel of antialiasing, so the whole interface stays one
  draw call. A shadow is a rounded box blurred through the error function, with its caster
  cut out a pixel inside the caster's edge: cutting right at the edge left a dark seam where
  the caster only partly covers a pixel. Text blends in linear light, which draws dark text on
  a light ground thin, so `glyphCoverage` gives dark text the coverage sRGB blending would.
- `UiPointer` routes mouse events between the interface and the game. `UiGestures` keeps
  what the buttons hold and drag, `UiHover` how things under the cursor look, and
  `UiScrolling` moves scroll views. `UiScrollBar` is where a scroll view's bar and thumb are.
  A press on a `SlideModifier` starts a `SlideHold`. Moves only note where the cursor went,
  and `Deliver` hands the slide over with `TakeSlide` before the clicks, once a tick with the
  latest place, so a fast drag doesn't call `OnChange` once per mouse event.
- The controls (`Toggle`, `Slider`, `Stepper`, `Picker`, `ProgressView`, `Gauge`) are plain
  views made of the parts above. `MeterBar` draws a track with a filled part and an optional
  thumb, and `MeterRing` a ring with something inside it. Each control wraps itself in a
  `SemanticsModifier`, and `UiElements.Collect` turns those into the `UiElement`s that
  `UiTree.Elements` lists, folding in the `Disabled` around them. An element's id is the
  first `.Id` on it or on the views around it that hold only it. `UiIdSearch` is the walk
  `FrameOf` uses to find a view by id.
- Focus lives in `UiFocus`, which `UiPointer` owns. A stop is a `FocusModifier` with its
  `FocusKeys` (what Enter does, what left and right do, and a `UiTextInput` for a text field).
  Every control wraps itself in one, `.Focusable(...)` adds one, and `UiFocusStops` lists the
  ones that are mounted, turned on and of some size, in layout order, skipping stops inside a
  stop. While a popup traps, the list holds only the stops inside it. `UiFocusTrap` notes
  which node had focus when each trapping popup opened, moves focus into the popup (onto its
  `DefaultFocus`, which a dialog puts on its Cancel button, or else its first stop), and hands
  focus back to that node when the popup closes, if it's still there. Escape and East go to
  `UiFocusTrap.Back`, which first goes back in a navigation stack and otherwise runs the top
  popup's dismiss. A `NavigationStack` with pages to go back through, and a `TabView`, wrap
  their view in a `SignUpModifier`, which signs the way back or the tab switch up with
  `UiLayers.CanGoBack` and `UiLayers.SwitchesTabs` while the tree is placed. Parents place
  before their children, so the innermost one wins. `UiLayers.Clear` forgets both before
  each layout, and `GoBack` and `SwitchTab` only hand one out when its node is mounted and,
  while a popup traps, inside that popup. So a stack in a sheet goes back first, but a menu
  over a stack closes first. `TabKeys.Bumpers` takes the gamepad's bumpers for the tab
  switch at the end of `UiFocus.Pad`, so the game doesn't see them. `UiFocusMark` holds the focused node and whether its marker shows, always for a text
  field and otherwise once a key has moved focus. `UiTree.Layout` calls `StartDraw`, which keeps
  the last layout's marker as where a slide starts, and `FocusModifier` asks `Place` for the
  marker while drawing: the highlight's glow and fill in `Emit`, behind the control, and the
  edge or ring in `EmitAfter`. A new node starts a 0.14-second ease-out from the old marker
  only when the old node is still mounted and in the same layer (the same root above it, which
  stops at a popup's `LayerView`), and the environment isn't still. Until it lands, `Landed`
  is false and `UiTree.Update` lays out every tick, as it does while the clock moves.
  `UiFocusStops.Toward` picks an arrow's stop. Inside a `FocusWrapModifier`, when the nearest
  stop that way is outside it or there's none, it searches again among the stops inside, from
  a copy of the focused rect moved past the far edge, so the stop furthest back wins.
  Tab walks the list. An arrow picks a stop whose middle lies that way. Stops in line, overlapping it sideways,
  always win over the rest, so an arrow follows a row past a locked control rather than
  stepping into the next row. Among them it scores the gap plus twice how far a stop misses
  sideways, with a hundredth of the sideways drift to break ties.
- Keys reach the game through `KeyFeed`. `GameLoop` turns `Routes` on, so the window's key
  downs, ups, repeats and typed characters wait in `Events` in order. Once a tick, before
  the clicks, `UiFocus.PumpKeys` reads them: a key it uses is taken, and the key's up is
  taken with it, so the game sees no part of a press; everything else is applied to the
  `ButtonSet` as it would have been without routing. Repeats only ever re-press a taken key.
  The gamepad can't be queued that way, as it's polled, so `UiFocus` reads its buttons
  before the tick rolls and calls `ButtonSet.Take` on the ones it uses, which hides the press
  until the button is let go. The left stick and d-pad go through `UiPadRepeat`, which moves
  at once, after 0.4 s and then every 0.1 s, counted in ticks so it replays exactly, and
  `GamepadInput.LeftStickTaken` centres the stick for the game while focus is on.
- The device in use is set by the feeds, not read from the tick, so input the interface takes
  still counts: `KeyFeed`, `MouseFeed` (a button, the wheel, or 4 pixels of travel added up
  while another device is in use, so a slow move counts and shaking doesn't) and `TouchFeed`
  set `InputTick.PendingDevice` as events arrive, and `GamepadInput.Polled` sets it on a newly
  pressed button or a stick or trigger newly past half (a trigger 0.1 past it), so a button or
  stick held from before doesn't steal it back. `Input.Roll` copies it into the tick-gated `Input.Device`. The pad's
  family comes from its name in `Devices.FamilyOf`. `UiPointer.Pump` hands the pending device
  and family to `UiLayers.Root`, the `UiEnvironment` every layer starts from, so prompts switch
  in the frame the player does. `PromptGlyphs` and `PadGlyphs` turn a `Binding` into the glyphs
  `ButtonPrompt` draws. `ActionPrompt` copies its bindings when it's made, so a rebind makes it
  compare unequal and draw again.
- The game controls hang their state on modifiers that the input code looks for. A
  `HoldButton` is a `HoldModifier` holding its progress `State<float>`. Once a tick
  `UiPointer.BeforeRoll` hands `UiFocus.Tick` the node held down: the finger's, else the
  mouse's (`UiGestures.Pressing`, while the press is still over the node it started on).
  When neither holds one, `UiTakenKeys.Holding` gives the focused stop while Enter, Space or
  South is still down after activating it, and `UiHolds.Tick` gets the result. `UiHolds`
  counts ticks on that node, so a hold replays exactly, empties the progress when the node
  changes, and queues the action and the `Confirm` cue on the tick it fills. A focus repeat
  doesn't press a hold button again. A listening `KeyBinder` wraps itself in a
  `CaptureModifier` for its device, and `.OnAnyPress` wraps its view in one with no device,
  which takes a press from any. `UiListening.In` searches the top popup, or the tree, for one only when
  a key, a mouse button or a pad button goes down, or the stick is held. `UiListening.Key`
  (from `UiFocus.Take`), `UiListening.Mouse` (from `UiFocus.Pointed`, which `UiPointer.Down`
  asks first) and `UiListening.Pad` (at the start of `UiFocus.Pad`) hand it the press before
  anything else sees it, and swallow presses from a device it doesn't take. A `RadialMenu` is a
  `RadialModifier` holding its aim. `UiPointer.Moved` aims it from the
  angle to the middle of its frame through `UiRadial.Point`, and `UiFocus.Pad` asks
  `UiRadial.Steer` next: while the focused stop holds a wheel, the stick aims it instead of
  moving focus, and the aim stays when the stick springs back. Its slices are `Arc`s with
  `FlatEnds`, which `overlay.frag` cuts along the lines from the middle.
- Fingers come in through `TouchFeed`, routed the same way: with `Routes` on, downs, moves, ups
  and cancels wait in `Events`, and `UiPointer.Pump` hands each to `UiTouch`. A finger the
  interface doesn't take is applied to the feed's own fingers, which `TouchInput` rolls into
  the tick's `Touch` list, keeping a lifted finger for one more tick marked `Released`.
  `UiTouch` takes the first finger that lands on a view and keeps its gesture: a `Press`
  until it moves 10 units, then a `Panning` of the nearest scroll view along the way it
  mostly moved, or a `Slide` on a slider from the start. A pan's speed is smoothed each tick
  and set to nothing after a tick at rest, so a drag that stops doesn't fling; past 20 units a
  second the lift starts a `Fling`, which keeps a tenth of its speed per second and stops at an
  edge. A press counts ticks towards its long press, so it replays, and the long press turns the gesture `Spent` so the
  lift doesn't tap. GLFW has no touch, so on Windows `WindowTouch` subclasses the window with
  `SetWindowLongPtrW` and reads `WM_POINTERDOWN`, `UPDATE`, `UP` and `CAPTURECHANGED` for
  pointers of the touch type, answering them so Windows doesn't turn them into mouse
  messages. Pen and mouse pass on to GLFW.
- On Windows, GLFW checks focus with `GetActiveWindow`, which looks only at the window's own
  thread. A window that opened behind another app is active there, so GLFW reports it focused, and
  a disabled cursor gets a `ClipCursor` that holds the player's cursor in the game while they use
  another app. `OsWindow.HasFocus` also asks that the window be `GetForegroundWindow`.
  `WindowCursor.ModeFor` locks only while it has focus, and `WindowInputFeed.PollFocus` feeds
  `input.Window` each frame from that answer, since clicking into such a window sends no focus
  event.
- A text field keeps a `UiTextEdit` (the text, caret and anchor, in UTF-16 indexes kept off the
  middle of a surrogate pair) in its `TextFieldMemory` state. `UiTextKeys` turns a key into a
  new edit, and `UiTextInput.Apply` queues one `OnChange` a tick with the text as it ends up.
  Copy and paste go through `KeyFeed.Clipboard`, which only holds the text in a headless run,
  so tests never touch the system's clipboard.
- Motion runs on `UiClock`, which `UiTree` owns. `LoopDraw` passes the frame's clock to
  `UiTree.Update`, so a headless run moves on exactly with its ticks. A tree updated without a
  time moves a 60th of a second each update, and a second update at the same time, as after
  the pointer moves, wakes nothing. An unmounted node takes its hooks off the clock. A
  `UseAnimation` slot is a `UiAnimation` in the component's `UiBodyHooks`: it keeps where it
  set off from, when, the target, the seconds and the easing, and `At(now)` works out where it
  is. A new target retargets from where it is now, so a change halfway turns round. While
  one hasn't arrived, the hooks call `UiClock.NextFrame`, and at the start of the next update
  `Advance` marks those components changed, so only they run again; they ask again for as long
  as they're moving. `UseTime` asks every frame. `UiClock.Moving` (`HeadlessRun.Animating` in
  tests) is whether anything asked. Inside `.Animations(false)`, `UiEnvironment.Still` is set:
  animations retarget with no seconds and `UseTime` returns zero without asking for a frame, so
  a still interface does no work between changes. `.Transition(...)` is a `TransitionView`, a
  component that animates its own alpha and offset in from zero the first time it mounts, so
  it takes its full room at once; popups wrap their content and scrim in one. The reconciler
  drops a removed child at once, so an exit lives in a component that stays: `Presence` animates
  towards 0 and only turns into an empty `NothingView` once it gets there, and a
  `NavigationStack` keeps the page it left in a `PageSlide` and draws both pages under their own
  ids until the slide ends, so each keeps its state while it moves.
- Interface sounds are asked for where the thing happens: a click let go on its button
  (`UiPointerSearch.Clicked`, which the mouse and touch share, and which asks for `Denied` on a
  disabled one), the look changing to hover in `UiHover`, focus moving, stepping or activating
  in `UiFocus`, and popups opening or going back in `UiFocusTrap`. Each goes to the tree's
  `UiCues` as the sound from that node's theme. `UiCues` keeps a sound once however often it
  was asked for, and drops an `Open` within a quarter second of a `Press`, so a button that
  opens a sheet is heard once. `InterfaceSounds`, a draw hook, takes the queue each frame from
  the tree the frame before drew and plays it flat on the `Interface` channel, so a sound comes
  one frame after what made it. The built-in sounds are samples that `UiSynth` makes the first
  time one plays, short gliding tones with a fast decay, added to the content as clips named
  `interface/...`, so they need no files and go through the same mixer as any other sound.

## Audio mixer

`Mixer` (in `src/Super/Audio`) owns every playing voice. `Mix(span)` clears the span,
adds each voice into it and moves the sample clock (`Clock`, frames mixed) on by the
span's frame count. It hands the work to a few parts: `VoiceBank` holds the 64 voice
slots, `AmbienceBank` the 8 ambience players, `MixListening` the channel volumes, listener
and world rate (`Mixer.Listening`), and `MixFailures` the failure count (`Mixer.Failures`).
Each `Voice` reads its clip through a `VoiceSource`, which keeps a `VoiceBuffer` of source
frames and the cursor. It allocates nothing: voices live in 64 slots made up front, each
with its own read buffer, and a slot keeps the reader of the last decoded clip it played
and rebinds it for the next one. A streamed clip (over 10 s) opens a decoder when it
starts, which is the one allocation allowed, and disposes it when the voice ends or is
cut for a newer one. A decoder that throws as it is disposed is ignored, so it can't stop
the next sound starting. A looping clip goes back to its start with `Seek(0)`; nothing else seeks while mixing.
`Seek(0)` rewinds the decoder the voice already has rather than opening a new one, which
for an ogg costs about 800 KB of codebooks. NVorbis rewinds exactly unless all the audio
is in one Ogg page (a second or so, never a streamed clip), where it starts a packet late,
so the ogg reader reopens only then. An exact seek anywhere else decodes forward from the
start, because both decoders' own seeks land off. The decoders themselves allocate as they
decode (NVorbis about 10 bytes a frame, and about 25 KB per rewind; NLayer a few tens of KB
per pass), so a streamed compressed clip is the one place mixing still allocates.

**Gain.** A voice's gain is its volume × its fade × distance falloff × its channel × its
channel's ducking × Master (a voice on `Master` is scaled once). Volume and fade move per frame along
straight ramps, so a fade-in of 0.1 s is exactly 0.5 at 2400 frames. Channel volumes,
the listener and voice positions are read once per `Mix` call, and each voice's left and
right gain is worked out from them. A voice ramps those two gains in a straight line from
where the last block left them to this block's values, frame by frame, so a camera turn,
a moving source or a channel change never steps at a block edge (that would be zipper
noise). A voice's first block starts at its gains, so there is no fade from 0 beyond its
own fade-in. Once the gains are steady the ramp is flat and the output is exact.

**Ducking.** `Ducking` (`MixListening.Ducks`) holds a rule for every target and trigger
channel pair and one moment (`DuckFor`) per channel, in arrays made up front. Each has a
depth from 0 to 1 that moves in a straight line, by `frames / attack frames` per block
towards 1 while it's on and by `frames / release frames` towards 0 while it's off, and the
duck's decibels scale with the depth, so the level glides evenly in dB. At the start of
each `Mix`, after the ambiences start their voices, `VoiceBank.ChannelsPlaying` makes a
bit mask of the channels with an active voice that isn't stopping, `Ducking.Update` moves
every depth on by the block and keeps the deepest dB per channel as a gain, and
`ChannelGain` multiplies it in. So a rule is set off by any voice on its trigger, not by
its level, and the dip steps per block; the voice's gain ramp spreads each step over the
block. A moment is on while the clock is before its end, and once it is past its end and
back to depth 0 its dB is cleared, so the next `DuckFor` takes its own dB rather than the
deeper of the two. The default rules (Music −10 dB and Ambience −6 dB under Dialogue,
0.1 s attack, 0.8 s release) are set in the constructor.

**Pitch and rate.** Each output frame steps through the source by
`clip rate / 48000 × pitch × doppler`, times the world rate for voices that follow `Scale`, and
reads between source frames with linear interpolation. So a 44.1 kHz clip plays at its
own length and pitch. At a world rate of 0 a voice holds its place and is silent, then
carries on from the same frame. Fades still run while it's held. So a pause doesn't
click, the voice fades out over 5 ms (240 frames) while it keeps playing at its last
speed, and fades back in over 5 ms when it resumes.

**Doppler.** A placed voice carries a velocity and a Doppler amount (`VoiceStart.Doppler`,
0 for music, ambiences and anything else the mixer starts itself), and the listener carries a
velocity. `MixListening.Doppler` scales both velocities by the voice's amount times the global
`Audio.Doppler`, and `Spatial.Doppler` turns them into
`(c + v_listener·d) / (c + v_source·d)`, with `d` the unit vector from listener to source and
c = 343 m/s. The source's part is held to at least −c/2 so the divisor stays positive, and the
result is clamped to 0.5..2. It is worked out once per block, like the gains, so it steps at
block edges; the velocities it comes from are smoothed, so the steps are small. The mixer
never works out a speed: positions reach it at uneven times, so the game thread does that
(`HeardMotion`), from the drawn positions and `ViewClock.Now`, and sends the velocity with
each `Listener` and `MoveVoice` command. `HeardMotion` smooths exponentially with a 0.1 s
time constant, snaps below 0.01 m/s to still (so a stopped entity stops sending moves), and
treats a move faster than 100 m/s, or any move with no time passing, as a jump that resets
the velocity to 0. A one-shot voice has no velocity of its own.

**Placing.** A voice with a position is folded to mono, `(L + R) / 2`, then scaled by
the falloff and panned. A voice without one keeps its own stereo and isn't panned.

- Falloff is 1 up to `near`, 0 from `far` on, and `(near/d − near/far) / (1 − near/far)`
  in between: the inverse-distance curve, shifted and stretched to reach 0 exactly at
  `far`. With near 2 and far 50 that's 0.48 at 4 m and 0.17 at 10 m.
- Pan is the dot of the direction to the source with the listener's right,
  `normalize(cross(forward, up))`, from −1 (left) to 1 (right). It's 0 at the listener
  and when looking straight up or down.
- Equal-power panning: left `cos((pan + 1)·π/4)`, right `sin((pan + 1)·π/4)`, so the centre
  is 0.707 on each side and a sound keeps the same power as it moves across.

**Voice limit.** With all 64 slots taken, starting a voice drops the quietest voice
that isn't music or an ambience layer, judged by the volume it's heading for × falloff × channel (a stopping
voice counts at its current fade). If the new voice would be quieter than every
candidate, or every voice is protected, the new one is dropped instead and `Start` returns
`Mixer.Dropped` (−1). Music and ambience layers are never dropped, and starting one drops
the quietest other voice whatever its own volume. A dropped voice is cut at once, without a
fade, since its slot is needed now. A voice can carry a `Tag` (the game's id for it); when
the limit drops a tagged voice, refused at its start or cut for a newer one, the mixer calls
`OnDropped` with the tag. Voices that end or fail aren't reported.

**Voice ids.** An id is the slot in the low 8 bits and the slot's start count above
them. An id kept after its voice ended can't reach the next sound in that slot, and calls
on unknown, ended or dropped ids do nothing.

**Bad voices.** A voice whose reader throws while mixing (say a corrupt frame far into a
streamed ogg) is ended and the rest carry on. Only the clip's reader is guarded, so any
other exception still reaches the caller. `Mixer.Failures` (`Failed` and `LastMessage`)
counts these, skipped scattered sounds, and ambience layers that found no free voice
(`Tally`). The device's audio thread logs a line when the count grows; manual
mixing (headless, tests) logs nothing. Starting a voice opens its reader before the
slot is marked in use, so a clip that fails to open throws from `Start` and leaves the
slot free; a voice that was to be dropped for it keeps playing until the new one has begun.

**Ambience.** `StartAmbience(definition, volume, fadeSeconds)` makes the layers and
scattered timers of an `AmbienceDefinition` and returns an id (`NoAmbience`, −1, when
`MaxAmbiences`, 8, are already playing). `SetAmbienceVolume` and `StopAmbience` take that
id; stale or unknown ids do nothing. The mixer is built with a `RandomStream` (the game
gives it `new GameRandom(seed).Stream("audio")`, never its own), and everything random
below comes from it, so one seed gives the same ambience every run.

- Each layer is a looping voice on the Ambience channel at `layer volume × ambience volume`,
  fading in over `fadeSeconds`, starting at a random frame of its clip. A decoded clip
  just starts its cursor there; a streamed clip uses its decoder's own seek
  (`ISampleReader.SeekNear`) once, as the ambience starts. That is quick but lands a little
  off (a few dozen frames for an ogg, up to 1152 early for an mp3), which a random start
  doesn't mind. Decoding up to the frame, as an exact seek does, could take longer than the
  speakers' buffer.
- Each scattered entry waits a random `MinSeconds..MaxSeconds` of the sample clock, then
  plays a random one of its clips once, at a random volume within its range times the
  ambience volume as it is at that moment (it rises from 0 over `fadeSeconds` with the
  layers, so a scattered sound during the fade-in is quiet too), pitch `1 ± PitchVariation`, and a random flat pan in −0.8..0.8 (the
  balance law `Spatial.Balance`: both ears at 1 in the centre, the far ear turned down),
  and waits again. The next wait counts from the time it was due, not from when the block
  happened to start, so the gaps don't drift. A sound starts at the start of the block
  that it is due in, so it starts early, by less than one block.
- Ambience voices count against the 64 slots and show up in `Snapshot`. Layers are
  protected from the voice limit like music; scattered sounds are ordinary voices and can
  be dropped. If a layer can't start, the layers already started are stopped and the
  error reaches the caller of `StartAmbience`. A layer the limit refuses, which only
  happens when all 64 voices are music or layers, is counted in `Mixer.Failures` and the
  rest of the ambience plays. If a scattered sound can't start (say its
  clip fails to open), that one play is skipped and the next is timed as usual.
- `SetAmbienceVolume` fades the layers (and the volume new scattered sounds use) to the new
  level over the seconds given. A scattered sound already playing keeps the volume it began with.
- `StopAmbience` fades every layer out over the seconds given and starts no more
  scattered sounds. A scattered sound already playing plays to its end without a fade.
- Nothing allocates while mixing: the players are made when the mixer is built, and their
  layer and timer arrays only grow when an ambience starts, and every voice slot holds a
  decoded-clip reader from the moment the mixer is built. Streamed clips are the
  exception: one opens a decoder as it starts, and the decoders allocate as they decode
  (see the audio mixer section above).

A voice that isn't looping is removed when its clip runs out. `Stop` fades the voice to
0 over the seconds given (0 removes it at once) and removes it then.

## Audio service

`Audio` (in `src/Super/Audio`) is what games call. The game thread never touches the
`Mixer`: every change (starts, stops, volumes, positions, channel volumes, the
listener, the world rate, ambiences) becomes an `AudioCommand` pushed into
`AudioCommands`, and the mixer side applies them in order before it mixes. `Audio` keeps
the public calls (`Play`, `Music`, `Volume`) and the frame's `EndFrame` and `Advance`, and
hands the rest to its parts: `Audio.Loops` (`AudioLoops`: loops and music) and
`Audio.Ambiences` (`AudioAmbiences`) on the game thread, `Audio.Device` (`AudioDevice`: who
mixes, and the recording), and `Audio.Mixing` (`AudioMixing`: the mixer side, which owns the
`Mixer` and applies commands through `MixCommandApplier`).

**The command ring.** `AudioCommands` is a single-producer single-consumer ring of 4096
commands, made once. The producer's pushes stay hidden until `Publish`, so a frame's
changes arrive together. Its counters only grow, so full and empty can't be confused. A
push into a full ring drops the command and counts it (`Audio.Commands.Dropped`); the game
thread never waits. The size is far beyond any normal frame, and a dropped command is
recovered from where it matters. A dropped start frees its id again and returns −1; for
music, the next `Music` call with that track tries again. A dropped stop would leave a
loop, an ambience or a protected music track playing for ever. So when a start reaches a
mixer-side slot that still holds a game id, that id's stop must have been dropped, and the
old voice or ambience is stopped over 0.3 s before the slot is reused. Ids are freed and
taken last in, first out, so the next start usually lands in that slot soon after.
`TryPop` clears each slot it reads, so the ring doesn't keep an ambience definition alive.

**Ids.** `Loops.Start`, `Ambiences.Start` and `Music` pick ids on the game thread from
preallocated pools (`AudioIdPool`; 1024 voice ids, 64 ambience ids): a slot in the low 16 bits and the
slot's use count above, as in the mixer. They return at once, with no round trip.
Releasing an id frees it straight away, which is safe because the ring keeps order: the
stop reaches the mixer before any later start in that slot. The game side ignores calls
on ids it doesn't hold. The mixer side keeps, per slot (`MixIdMap`), the game id last started there and
the mixer voice or ambience id it got, `Mixer.Dropped` or `Mixer.NoAmbience` if the
mixer refused it. A command reaches a mixer voice only if its game id matches the one
stored, so a command whose start was dropped can't reach an older sound. One-shots have
no id and no mapping. A start whose clip fails to open is counted in the mixer's
`Failures` and mapped to `Dropped`, so one bad clip can't stop the mixer.

**Fades.** Loops fade in over 0.1 s, change volume over 0.1 s and fade out over 0.3 s.
Ambiences fade in, change and fade out over 2 s. Music cross-fades over `fadeSeconds`:
the old track's voice stops with that fade and the new one starts with it as its fade-in.
Music takes its ids from the same pool as loops.

**Sounds from entities.** `SoundSync` (in `src/Super/World/Audio`) is an `IDrawHook` that
`HostServices` registers for every game. After each frame's Draw it walks the entities with `Sound` and
with `Ambience` and compares them with what it sent last frame, keyed by `Entity` (id and
generation, so an id reused in the same tick is a new sound). Per entity it remembers the
loop's id and the clip, channel, near, far, volume, Doppler amount, world position and
velocity it last sent, and a `HeardMotion` that turns the drawn positions and
`ViewClock.Now` into a velocity. A new entity starts a loop, still, a changed
clip/channel/near/far/placement stops and restarts it, a changed position, velocity or
Doppler amount sends `Move` (an exact compare) and a changed volume sends
`ChangeVolume`; whatever wasn't seen is stopped. A still entity sends nothing, which
matters because draw hooks run every frame while the ring drains once a tick in manual
mode (`Audio.Commands.Written` is what the test reads). Two dictionaries swap roles each
frame so nothing allocates once warm. The position is `WorldFrame.WorldMatrix`, the
same transform, blend from `LastTick` and `Parent` chain the world draws models with. A start that
returned id -1 is tried again next frame. A loop the voice limit dropped is started again
(stopped, then started under a fresh id) once the mixer has a slot free. The mixer side
tags each loop's voice with its game id, and `OnDropped` writes that id into the
`VoiceDropReport` shared by both sides, per slot, with a volatile write; `Audio.Loops.WasDropped(id)`
compares it on the game thread, and taking an id clears its slot, so a stale entry can't match a
new id. After each `Render` the mixer side publishes how many slots are free and bumps a mix count;
`Audio.Loops.TryClaimVoice` lets the game claim each of those free slots once until the next mix.
So restarts follow free slots instead of retrying every frame against a full mixer. A
restarted loop usually lands in a free slot, but a one-shot sent in the same frame can take
it first, and then the loop cuts the quietest voice, which is reported and comes back in its turn.
A dropped `Move` or `ChangeVolume` is not resent until the
value changes again. Values are checked before `Audio` is called, so a bad one throws an
`ArgumentOutOfRangeException` naming the entity and field; a `finally` still completes the swap and
keeps entities not yet reached tracked as they were, so the next frame neither restarts nor leaks.

**Randomness.** `Audio` is built with an audio seed and makes `new GameRandom(seed)`
from it: the `"audio"` stream goes to the mixer (ambiences) and `"audio pitch"` stays on
the game thread for `Play`'s pitch variation. Two streams, because each is used by one
thread only. `GameHost` takes `int? audioSeed`; null is 1. `Game.Run`
passes `Random.Shared.Next()` for live play only, so screenshots, recordings, profiles,
headless runs and tests all sound the same each run.

**The game loop.** In `GameLoop.Draw`, through `LoopDraw`: `WorldFrame.Describe`, which draws the world's entities, then the game's optional `Draw`, then a playing cutscene's
camera, then every `IDrawHook.AfterDraw(view)`, then `Audio.EndFrame(View.Shot,
Time.Scale)`, which pushes the listener (the camera's position, facing `Target −
Position`) and the world rate and publishes the frame's commands. In manual mode
(`Audio.Device.Manual`: no device, or the device paused) `GameLoop.Tick`, through `LoopTick`, calls
`Audio.Advance(TickSeconds)` before `Update`. `Advance` publishes anything still queued, as
a frame would, so ticks with no `Draw` between them lose nothing; then `AudioMixing.MixFor`
drains the ring and mixes `round(seconds × 48000)` frames into a scratch buffer in blocks of up to 2048,
carrying the fraction of a frame to the next call so a long run doesn't drift. The mix
itself is thrown away. A sound started in `Update` is handed over at that tick's `Draw` and
first mixed by the next tick's `Advance`. `AudioMixing.Render(span)` drains then mixes one span; it's
the one call the audio thread makes.

**Reading it.** `Audio.Playing` (manual mode only, else `InvalidOperationException`)
drains what's been published, so it shows what the mixer has been told so far, and
copies `Mixer.Snapshot` into a new list. `HeadlessRun.Sounds` returns it.
`Audio.Mixing.Clock` is the mixer's sample clock (`Mixer.Clock`, a volatile field), the
one piece of mixer state any thread may read.

## Audio output

`DeviceOutput` (in `src/Super/Audio/DeviceOutput.cs`) plays the mix through the speakers.
`Game.Run` calls `Audio.Device.Open(Console.Error)` just before
`window.Run`, so only live play opens a device; screenshots, recordings and profiles
return earlier and stay manual. `Open` returns false and stays manual if the device
won't open, so the game loop keeps advancing the mixer per tick and voices still end on
time. It writes one line, `No sound device ({reason}); playing silently.`, where the
reason is the exception message from opening. Tests force this with `openOverride`, a
`Func<string?>` whose non-null result fails the open with that reason.

**The device.** `OpenAlSpeakers` opens the default device through OpenAL Soft
(`Silk.NET.OpenAL` with the `Silk.NET.OpenAL.Soft.Native` binaries, so nothing has to be
installed), asks for a 48 kHz context, needs `AL_EXT_float32` and queues
`AL_FORMAT_STEREO_FLOAT32` buffers on one source: 4 buffers of 512 frames, about 43 ms.
OpenAL only plays what Super mixed; none of its 3D features are used. It sits behind
`IAudioSink` (`Free`, `Queue`, `KeepPlaying`), so tests run the real audio thread into a
stand-in with no sound card.

**The audio thread.** `DeviceOutput` starts one background thread, "Super audio", above
normal priority. Each pass it asks the sink how many buffers have finished playing,
renders one 512-frame block through `AudioMixing.Render` for each (which drains the command
ring, then mixes) and queues it, then makes sure the source is playing. It then waits
up to 2 ms (often about 15 ms on Windows) on an event that `Resume` and `Dispose` set. If
it falls behind, every processed buffer is refilled in one pass, and a source that ran
dry and stopped is played again, so it never stays stopped. It allocates nothing per
pass. After each pass it compares `Mixer.Failures.Failed` with the count it last saw, and
when it grew writes `A sound failed and stopped ({count} so far): {LastMessage}` to the
log given to `Open`, a plain `WriteLine` inside a `try` (`AudioThreadLog`). Anything else that throws
on the thread is caught: it logs `Sound stopped: {message}` and stops rendering for good,
because the mixer may be half way through a change; the game carries on in silence. The
thread stays alive and keeps emptying the command ring with `AudioMixing.Discard()`, so the
game's commands don't pile up and count as dropped. `OpenAlSpeakers.Queue` checks
`alGetError` after queueing and throws on an error, which lands here, so a device error
gives exactly one line. If opening fails part way, `Open` deletes whatever source and
buffers it made before closing the context and device.

The pass itself is `SinkFill.Pass` (in the same file), which `PumpedOutput` shares: the block
buffer, the log and the broken flag live there, and `DeviceOutput` only adds the thread, the
lock and the wake event. Both are `IMixOutput` (`Pause`, `Resume`, `Dispose`), which
`AudioDevice` holds.

**Known limit.** The four buffers hold about 43 ms, and the thread wakes about every
15.6 ms (the Windows timer tick), so there is about 27 ms of margin before the speakers
run dry. A long pause, such as a big garbage collection, can use that up and cause an
audible gap. The thread recovers on its next pass.

**Handing the mixer over.** Each pass runs while holding a lock. `Pause` takes the same
lock and sets a flag, so when it returns the thread has finished its block and won't
touch the mixer until `Resume` clears it; the lock also makes each side's writes to the
mixer visible to the other. `Audio.Device.Pause()` pauses and makes `Manual` true, so
`Advance`, `Playing` and `Render` work on the calling thread and the game loop advances
the mixer per tick again. `Audio.Device.Resume()` hands it back. Both do nothing without
a device. Pausing is the one time the game thread waits on the audio thread, for at most
one block; it's there for recording sound from live play. The speakers run dry while paused, and the
first pass after `Resume` refills them and starts the source again.

A browser tab has one thread for sound and everything else, so `WebGame.Start` gives `UseOutput` a
`WebSpeakers`, an `IPumpedSink`, and that overload of `UseOutput` makes a `PumpedOutput` instead
of a `DeviceOutput`: no thread, and the state is `Playing` as with a device, so `Manual` is false.
`BrowserPlay.Frame` calls `Audio.Device.Pump(seconds)` after `Draw`, which hands over the
frame's sounds; `Pump` does nothing unless the state is `Playing` and the output is pumped, so
while paused the game loop mixes as usual. Each pump asks the sink how many frames it still
holds (`Queued`) and runs a `SinkFill.Pass` with the 512-frame blocks, rounded up, that bring it
to the lead. The lead is half again the slowest recent frame, between `LeastLead` (100 ms) and
`MostLead` (300 ms); the slowest frame is forgotten at 50 ms a second of play, and a frame counts
as 250 ms at most, so one stall doesn't hold the lead up for long. A machine whose frames come
120 ms apart, as headless Chrome's do for Forest without AOT, plays 180 ms behind instead of
breaking up. `WebSpeakers` gathers a pass's blocks and sends them in one `[JSImport]` call
as a `Span<byte>` memory view, which `audio.js` copies into a `Float32Array` and posts, with its
buffer transferred, to the `super-speakers` AudioWorklet in `audio-worklet.js`. The worklet
plays its queue of blocks in 128-frame quanta, writes silence when it runs out, and counts an
underrun each time it goes from playing to short. How far ahead the speakers are is worked out
on the page, not asked of the worklet: `audio.js` keeps the context time its last frame sent
will have played by, moved up to `currentTime` when the worklet ran dry, so `ahead()` is that
less `currentTime`, in frames. It returns -1 until the AudioContext runs, which browsers allow
only after a click or key (`audio.js` resumes it on the first `pointerdown` or `keydown`). The
sink's `Playing` is false then, and each pump mixes the frame's seconds, up to 0.25, and drops
them, as manual play does, so sounds keep time with the game. A shot (`BrowserPlay.Shot`)
pauses the device first, so its ticks mix by hand as a desktop shot does, and the page doesn't
make an AudioContext for one.

**Recording.** `Audio.Device.StartRecording(wavPath)` makes the audio manual (pausing a device
if there is one, which `Audio.Device.StopRecording()` resumes) and opens an `AudioRecording`, a
48 kHz stereo float WAV writer. `Advance` writes each block it mixes to it from the
scratch buffer it already uses, so nothing is allocated per tick, and the fractional
frames carried between ticks mean the file holds exactly the frames the clock mixed.
`StopRecording` goes back and fixes the header sizes. `GameCapture` starts it when the video gets its first frame
and stops it first in `StopRecording`, in a `finally` so the video is still finished; then `VideoFile.AddSound` runs
`ffmpeg -nostdin -y -i video -i wav -c:v copy -c:a aac -shortest` into a temp file beside the
video, moves it over the video and deletes the WAV. On any failure it deletes the temp
file, keeps both and writes the one-line message. Tests give it a stand-in for the
ffmpeg run.

**Closing.** `GameHost.Dispose` calls `Audio.Device.Close()` before the services go: it stops
the thread, joins it, closes the source, buffers, context and device, then
`Mixer.StopAll()` ends every ambience and voice, so streamed clips close their readers.
`Audio.Device.Close()` runs inside a `try`, so the services and the throwaway content folder are
still disposed if it throws.
`Mixer` itself isn't `IDisposable`; this is the only place voices still playing are
released.

## Asset pipeline

A game reads only cooked content: a `content.manifest` and `objects/<hash[0..2]>/<hash>`.
It never decodes a PNG or parses a glTF or FBX. `Super.Cook` makes that folder from the
sources, and the `Super` runtime only knows the manifest format (`ContentManifest`) and
reads it through `CookedFolder`.

`IContentFiles.Read` gives an asset's bytes whole, which suits data, textures and sounds.
Models are big (162 MB for a rigged FBX with its clips), so they go through
`IContentFiles.Open`, a stream: `ItemReads.LoadModel` reads the model piece by piece on
the loading thread, `Content.Rig` reads only the rig at the front of the file and
`ContentModels.Meshes` only the mesh names before it, so the raw file is never held whole beside what's built from it. `CookedFolder.Open` is a `FileStream`
with a 64 KB buffer, small enough to stay off the large object heap, opened with
`FileShare.Read | FileShare.Delete` so a cook running beside the game can still replace or
delete the object. Content in memory gets a `MemoryStream` over `Read` by default.

**Cooking is a pure function.** An `ICooker` turns one source's bytes, its settings and the
target into output bytes. The bytes never hold a timestamp or an absolute path, and never
depend on the order the disk lists files in; every sort is `StringComparer.Ordinal`. So the
same sources always make the same objects, and objects are named by the SHA-256 of their
bytes: two assets with equal bytes are stored once.

**The cache key** is the SHA-256 of the cooker id, the cooker's version, the target, the
settings as canonical JSON (keys sorted, so their order in the file doesn't matter) and the
hash of the source. Other files the cooker read, such as a model's textures, aren't part of
the key: the cache record lists them with their hashes, and a record only counts while every
one still matches, so editing a texture cooks its model again. A
cooker that changes its output bumps its version, which misses every old entry. The model and
material cookers' versions, and the mask and texture step keys, come from the code of the
cook libraries, so a change to their code misses too. `CodeId` names that code: a hash of the
assembly file without its module version id, timestamp and debug directory. The compiler's
own build id isn't used, because it changes when the code doesn't. It covers the PDB's
checksum, and the PDB lists the build id of every assembly the code was compiled against, so
one new internal method in the renderer gave every cook library a new id and the Courtyard
unwrapped and baked its masks again, for minutes. The unwrap step runs code that lives in the
renderer, so its key takes `LightmapUnwrap.Version` instead: a hash of the files in
`src/Rendition/Lightmaps` and of `Vertex.cs`, which the build writes into the assembly. An edit
anywhere else in the renderer leaves it alone. All of this only works because unchanged code
builds to the same bytes: `Directory.Build.props` sets `EnableSourceControlManagerQueries` to
false, since otherwise the SDK writes the git commit into every assembly and its PDB, and any
commit would miss the whole cache. `CookCache`
keeps what a cook made under that key, in `~/.super/cache` or the folder in `SUPER_CACHE`, and
restores it into the store when the key matches, checking the objects' hashes first.
A record keeps the cooker's warnings, so a hit prints them again and a source that
needs fixing keeps saying so. It doesn't keep notes (`CookOutput.Note`, which come out as
`CookResult.Notes`, not `Problems`): a note says what the cooker did, such as making a
second UV set a model lacked, so only the cook that did it prints it. A note is printed as
`<file>: note: <message>`, with no `error` or `warning` in it, so MSBuild shows it as a
message and it isn't counted as a warning.
Deleting it is always safe. A cooker reads the files beside its source only through
`CookInput.Read` and `Find`, which check names against the root's listing ordinally, so a
name that differs only in case fails with a message naming the file that is there, even
though Windows would open it. The pipeline wraps each root in a `ListedRoot`, which lists it
once per cook, and every source shares that listing. A root's `Only` globs pick which of its
files `Sources.Gather` turns into sources, but the listing stays whole, so a cooker still
reads a file `Only` leaves out. The models cooker is `Super.Cook.Models`, a separate project, so
`Super.Cook` carries no Assimp.

**The manifest** lists every name with its kind, hash and size, and the shared objects that
have no name (see textures below). `CookPipeline` writes
objects to an `ICookedStore` as it goes, and replaces the manifest only when nothing
went wrong, so a failed cook leaves the last good content. After writing the manifest,
`FolderStore.Commit` deletes the objects kept by neither the new manifest nor the one it
replaced: a running game may have read the old manifest and still be loading from it, so an
object outlives its last name by one commit. An object that can't be deleted yet, because
something has it open, is left for the next commit. A name is the path from its root
with forward slashes and the extension, and parts are `name#part`, which is a split made at
cook time. The names of the meshes inside a model are a different thing, see Models below. Names are compared
ordinally on every OS. A name two sources make is an error that names both, which is why
several content roots can't yet override each other. Settings come from `cook.json` rules,
deeper folders winning, then `<source>.cook.json`, which wins over all of them. A cooker can
name list settings (`ICooker.SettingsLists`, a `SettingsList` each) that add up instead: the
model cooker's `materials` gathers the sidecar's rules first, then each `cook.json`'s from the
deepest up, and the paths in a `cook.json`'s rules are rewritten to be from the source's folder
before the cooker sees them, so the cache key, which hashes the merged settings, changes when
any of them does. Palette names in
a model's colours are turned into numbers by `CookPalette` before the settings are read, through
`CookInput.Read`, so `palette.json` is a tracked read like any other. A sidecar
with no source is a warning, not an error, so a clone without its licensed models still builds.

**Cooking in parallel.** `CookPipeline.Cook` lists the sources and reads their settings on
one thread, then cooks the sources with `Parallel.ForEach` on `CookOptions.WorkerCount` workers,
one per processor up to 8. A model can hold hundreds of megabytes of decoded textures, so
more workers than that cost memory without gaining much. Each worker fills its own slot of
an array, and the merge that follows walks the slots in source order. That's why problems,
duplicate-name errors and the manifest come out the same with any number of workers. The
first exception out of the loop is rethrown as itself, not as an `AggregateException`, so
`CookPipeline.InUse` still recognises a locked file. An `ICookedStore` is called from several
workers at once. `StoreWriter` holds a lock per hash, so two workers never write the same
object at once, and an object already in the store isn't made twice. `CookCache` guards its
hash memo (`FileHashes`) with a lock and writes each object under a lock of its own.

The workers take the sources in a start order rather than by name, so a big model doesn't start
last and cook alone at the end while the other workers sit idle. After each cook
`CookDurations` keeps how long every source it cooked took (not those from the cache) in
`durations.json` in the cache folder, by the source's full path. It writes a temp file and
moves it over the old one, so another cook never reads half a file, and a file that is missing
or doesn't read only costs the order. The next cook starts the sources it has never timed
first, by `ICooker.StartRank` (the models cooker's is 1, so models go before the rest) and
then by file size, biggest first, and then the timed ones, slowest first. Ties keep source
order. Without a cache folder there are no timings and only rank and size count. Past 20,000
timed sources, those the last cook didn't time are dropped. The order changes only which
source starts when: the results still merge in source order.

`ModelCooker` cooks a model, or each of its parts, in steps of their own, which share a
`ModelCook` (the input, the output, the part's message prefix, the settings, the textures and
the graph runs). `ModelReader` reads the file with Assimp: the rig or the flattened scene, the
embedded images, the materials (`ImportedMaterials`, each one by `MaterialImporter`, with
`MaterialExtras` for its shader, toon, occlusion, wear and dirt), the meshes laid end to end
(`ModelMeshes`) and the clips, and turns and scales the vertices. Then `LightmapUvs` settles
the second UV set, `ModelMasks` bakes the masks, and `ModelCooker` checks the materials,
compresses the textures and writes the model.

Inside one model the slow steps also overlap. Before its materials are read, the models
cooker runs the graphs they will ask for, three materials at a time
(`GraphRuns.RunAhead`). A material's detail graph runs only once its main graph has worked,
as when the material asks for it. Each run's errors wait until the material that asks for it
first, so problems come out in material order as before, and when several runs throw, the
first material's exception is the one thrown. The mask bakes then run four materials at a
time and are added to the model in material order; a bake builds its meshes when it starts,
so a waiting one holds none. Each graph run and each bake already spreads its pixels over
every core, but has serial steps (compiling, packing, rasterizing, dilating) that left cores
idle.

All of that is bounded for the whole process, not per model: at most half the processors,
from 2 to 8, run a graph at once (`MaterialGraphs.RunsAtOnce`, taken around `GraphRunner.Run`
only, never while waiting for a shared run, which would deadlock) and as many bake masks
(`ModelMasks.BakesAtOnce`). Most of the memory a cook took was garbage, though: the large
object heap grew with the images workers dropped, and a cold cook of the whole Courtyard
peaked at 9 to 15 GB from run to run. `super-cook` sets `System.GC.ConserveMemory` to 7, so
the collector compacts that heap, and the same cook peaks near 6 GB in the same time. Lower
limits saved little more: four graphs and four bakes at once peaked half a gigabyte lower and
took 6 seconds longer.

**Hard links.** A fresh cook saves to the cache before it writes the store, so
`StoreWriter.Put` can ask `ICookedStore.TryLink` to link the store's file to the cache's copy
(`CookCache.SavedObject`). A cache hit links too, after checking the cached object's hash.
`FolderStore.TryLink` makes the link at a temp name beside the object and moves it into place,
like any write. `HardLink` calls `CreateHardLinkW` on Windows and `link` elsewhere; when it
fails, such as across volumes, the bytes are written as before. Linking is safe because
neither side ever changes an object in place: the cache and the store both write a temp file
and move it over the name, which leaves the other link holding the old bytes.

Each source reports where its time went in a `CookedFile`: the pipeline's own phases (hash
source, restore from cache, read source, hash output, write cache, write store) and the
cooker's, which it times with `CookInput.Time`. Time the cooker spent outside its own phases
shows as `<id> cooker, untimed`. `CookCache.TryRestore` says why it missed, and
`CookReport` adds it all up for `--timings`.

**The step cache.** A record is all or nothing per source, and one model can run a dozen
graphs, bake masks and compress fifty textures. So inside a cook a cooker can keep a slow
step's result with `CookInput.StepResults.Keep(step, key, bytes)` and look it up with `Recall`. `StepCache`
stores each at `steps/<step>/<hh>/<sha256 of key>` in the cook cache, with the SHA-256 of the
bytes after them, so a damaged or cut-short entry is a miss. It writes a temp file and moves
it into place, like the rest of the cache, so workers and builds can share it; a failed write
is ignored. Without a cache folder, as with `--no-cache`, both do nothing. The key must name
everything the result depends on, its code's version included. Four steps use it:

- `MaterialGraphs.RunPacked` keys a graph run by `MaterialGraphs.Version`, the size, the graph's
  name from the root, and the SHA-256 of the graph or variant and of the graph a variant points
  to. Images aren't in the key, since which ones a graph reads is only known by running it:
  `CookImages` records each image's path and hash, the entry lists them, and a hit reads each
  image again through `CookInput.Read`, which also tracks it for the record, and misses if a
  hash differs. That's sound because the graph compiler lets a graph read nothing else. The
  entry holds the packed RGBA8 pixels, the height as one channel, in format 3: the header as
  is, then one Brotli stream at quality 1 of planes, one per channel, each the difference
  from the pixel before. The header also holds what `MaterialChecks` found in the run, the
  dark and bright shares and the two flags, since the checks read the run's float images,
  which the entry doesn't keep. With them `RunSourceShared`, the material cooker's way in,
  recalls the entry as `RunPacked` does, so a material whose record misses while its run's key
  holds, cooked for another target or with other settings, or trimmed from the cache, is
  written again with its warnings and without running its graph. Before format 3 only models
  recalled, and with their records gone Courtyard's materials spent 83 processor-seconds
  running graphs whose runs were already kept. A change to the material libraries still runs
  every graph, since `MaterialGraphs.Version` holds their builds. Material pixels change slowly, so on twelve Courtyard runs that is
  22% of the raw 818 MB, written in about 160 ms and read in about 150 ms an entry. Plain
  Brotli or Deflate on the pixels gave 30% to 43%, and higher qualities gained a point or two
  for several times the time. A body that doesn't decompress to exactly the right length is
  a miss. The same key also shares runs inside the process, with or without a cache folder
  (see below).
- The model cooker keys an unwrap for [lightmap UVs](#lightmap-uvs) by the SHA-256 of one
  material's positions, normals and indices, with `LightmapUnwrap.Version`, the hash of
  `LightmapUvs.cs` and the largest page it may try.
- The model cooker keys a mask bake by the SHA-256 of the model's positions and second UVs and
  of the material's triangles, which part each is in, and the other triangles it traces against, with the
  hash of the mask baker's source and the mask size.

  Neither key holds the `Super.Cook.Models` build, as both once did. `CodeId` changes with any
  edit to the model cooker, which baked every mask again, 62 processor-seconds on the
  Courtyard, for a change that couldn't alter one. Instead the `StepSourceVersions` target in
  `Super.Cook.Models.csproj` hashes the files that make each result and writes the hashes into
  the assembly, as `Rendition.csproj` does for the unwrapper, and `SourceVersions.Of` reads
  them. The masks' files are `MaskBaker.cs`, `MaskDilation.cs` and `Bvh.cs`, which use nothing
  else in the library, and every input of `MaskBaker.Bake` is in the key. The unwraps' file is
  `LightmapUvs.cs`, which holds the key and the kept bytes' layout. Code that a mask or an
  unwrap comes to depend on must be added to the target's list.
- `TextureCompression` keys a compressed texture by the SHA-256 of every level's pixels, the
  size, the format and the encoder's version: the `Super.Cook` build, `Bc7Encoder.Version`,
  BCnEncoder.Net's version and the quality. Lookups and compressions run in parallel over the
  model's textures. The compressed texture is the object the model will name, so
  `StepCache.KeepObject` saves it once in the cache's `objects` and the entry holds only its
  hash; before, the same bytes were in the entry and in `objects`. `FindObject` reads and
  checks the object, and an entry whose object was trimmed or damaged is a miss. A hit hands
  the object's hash and bytes to `SerializedTextures.Know`, so the texture isn't written
  and hashed again. The material and texture cookers use the same step through
  `TextureCompression.CompressCooked(texture, format, normalMap, input)`, but what they write
  is a cooked texture (`STEX`, read by the game's `CookedTexture`), not the model's
  `TextureData` bytes. Naming a `TextureData` object would store the same blocks a second
  time in `objects` just for the step cache, so their entry names the cooked texture they
  write instead: the material's part or the texture itself, which the cook keeps in `objects`
  anyway. Their key starts with `cooked 1` instead of `object 1`, and adds the kind and
  whether it's a normal map, which the cooked texture holds, so an entry never names an
  object of the other layout. A hit hands the cooked bytes to the output as they are, with
  nothing compressed or written again. So the cache holds each texture's blocks once, and
  each of these step entries is a 96-byte file: the object's hash and the entry's own check.

**Trimming the cache.** The cache is kept under a limit, 4 GiB unless `SUPER_CACHE_SIZE`,
`CookOptions.CacheLimit` or `--cache-limit` says otherwise, by deleting the least recently
used files after each cook. A file's last-write time is its last use. Reading the last-access
time would be free but Windows and most Linux mounts don't keep it up to date, and a side
index would need a lock between parallel cooks. `CacheUsage` notes every record, object and
step entry the cook restored, read or wrote, and when it uses one whose last-write time is
more than an hour older than the cook's start it sets it to the start. So a warm cook within
the hour of the last writes nothing, and the LRU order is good to an hour. After `Flush`,
`CacheFolder.Trim` lists the folder once with `FileSystemEnumerable`, which gives sizes and
times without opening a file, deletes temp files over an hour old, and then deletes the
oldest files of `records`, `objects` and `steps` until the total fits, a record before the
objects of the same age. It never deletes what this cook used, nor anything written after
the cook started, which may be another cook's. If what the cook used is over the limit by
itself, it keeps it and warns. `super-cook cache --trim` runs outside a cook, so it keeps
every file written in the last two hours (`CacheFolder.RecentlyUsed`): a running cook that
used a file without touching it saw it under an hour old at its start, so that's every file
used in the last hour.

Trimming and `CacheFolder.Clear` only delete and count names the cache writes: objects and
step entries named by a 64-digit lowercase hash in a folder of its first two digits, records
named `<hash>.json`, `hashes.json`, and the `.<32 digits>.tmp` files each is written
through. Anything else is listed apart as "not the cache's" and left, and `Clear` then
removes only the folders it left empty. That keeps `--cache` pointed at the wrong folder
from deleting it, except a content folder, whose `objects` are named as the cache's are, so
both refuse a folder holding a `content.manifest` with an `InvalidOperationException`; a cook
turns it into a warning. The record and step caches write objects through one
`CacheObjects.Save`, under a fixed set of 64 locks picked by the object's path, so two
workers never write one object at once.
A warm cook restores whole records and never reads the step entries, so under a tight limit
the step entries are the first of a game's files to go, and the next edit runs its steps
from nothing.
On the Courtyard's 1.3 GB cache of 417 files the listing and trim take about 25 ms, a warm
cook's only added cost. Deleting a record
leaves its objects and deleting an object leaves the records naming it: both are a miss on
the next cook, never a wrong result, as is a file that vanishes while a cook reads it. An
object hard-linked into a content folder only frees its space once the content drops it too.
Evicting it leaves the content folder's copy, and a later cook that needs it writes a new
cache copy, which is a new file rather than a link to the old one, so its bytes are on disk
twice until the content folder drops its copy.
`hashes.json`, the memo of file hashes keyed by path, size and last-write time, drops on
`Flush` every key whose file is gone or has changed since (`FileHashes.CurrentKeys`, one
listing per folder), so it doesn't grow with every edit.

Graph runs are shared between the sources of a cook, and the cooks after it in the same
process, by `SharedGraphRuns`. A graph that a material cooks on its own and two models also
run at the same size runs once: the Courtyard's graphs are run by its materials, by
`courtyard.glb` and by `cards.glb`. The key is the step cache's key for the run, and the run
keeps the path and SHA-256 of each image it read. The first source to ask runs the graph and
the others wait for it. A source that gets a shared run reads each image through its own
`CookInput.Read`, which tracks it for the record, and runs the graph itself if any hash
differs, and its run then takes the stale one's place, so the cooks after it share the new
one. Only runs that worked are shared, so each source reports its own errors. A material
that runs its own graph keeps the run in the step cache as a model does. The run
holds the packed pixels and what `MaterialChecks.Measure` found in them, so the material
cooker's warnings need no second look at the floats. Runs are kept up to 1 GiB
(`SharedGraphRuns.MaxSharedBytes`). Past it the runs kept longest are dropped until the rest
fit, and may run again; a run still being made is never dropped, since sources wait for it.
A run of more than 128 MiB, such as one at 4096 pixels, isn't kept at all, though the sources
already waiting for it still get it.

A cache record lists its inputs in ordinal order, since a model's parallel steps read them in
whatever order they finish, and the same cook should write the same record.

The models cooker shares decoded textures between the models of a cook, and the cooks after
it in the same process. They're keyed by the SHA-256 of the image bytes (and of the alpha
image), the texture kind, whether it's a normal map or a glTF surface map, and the alpha
cutoff its mips keep coverage for, so a hit is always the same pixels. The memo is cleared when it passes 1 GiB. `TextureData` turns bytes
into floats through two 256-entry tables made with the same arithmetic as before, so mips
come out bit for bit the same. Turning a level into floats and back, and renormalizing a
normal map's level, run in pieces of 65,536 values on several threads. Each value is worked
out on its own, so that changes no bit either.

Models don't hold their textures. The models cooker writes each texture as an object of its
own (`TextureData.ToBytes`, an `RTEX` file) through `CookOutput.AddObject`, and the model
names it by the SHA-256 of those bytes. Objects with equal bytes are one file, so the thirty
pieces of a kit that share one atlas store it once instead of thirty times. A shared object
has no name, so the manifest lists it in `objects`, after `assets`, and `FolderStore.Commit`
keeps and prunes it like an asset's object. `ContentManifest.AllObjects` is both. A cache
record lists its objects too, and a hit restores and checks them with its outputs; a record
whose object is gone from the cache is a miss. Each texture is written and hashed once per
process, through a `ConditionalWeakTable` on the shared `TextureData`. That works only for
the decoded image every model of the cook shares. A texture a model makes for itself,
such as a widened surface texture, a graph's textures or baked masks, is a new object each
time, so it's written and hashed again, though equal bytes still make one stored object.

`ItemReads.LoadModel` reads a texture through `IContentFiles.OpenObject(hash)`.
`CookedFolder` opens only a hash the manifest lists, so a damaged model can't name a file
outside the folder. The GPU still gets a copy of a shared texture per model, since
`Renderer` frees textures with their model; sharing them there needs reference counts.
`super-cook file` writes a model with its textures inside (`ModelCookers.StandAlone`), since a
file on its own has no store to find them in, and `ModelFile.Read` without a texture
resolver refuses a model that names them by hash.

**Models.** `Super.Cook.Models` reads FBX, glTF and OBJ with Assimp at cook time and writes
`.rmodel` data (`ModelData` in Rendition). An alpha cutoff
that would cut nothing or everything (see the foliage section below) is an error that stops
the cook of that model.

Material graphs are cooked by `Super.Cook.Materials`. Each `*.material.cs` file is
compiled by itself with Roslyn, against `Super.Materials`, `Super.Random` and a few
runtime assemblies taken from the trusted platform list, so the file's bytes are the whole
input and editing game code never cooks a material again. The assembly is emitted with an
embedded portable PDB and loaded into a collectible `AssemblyLoadContext` that hands back
the cooker's own `Super.Materials`, so `MaterialGraph` is one type on both sides. An
exception's line is the first stack frame in that assembly. `GraphCompiler` reports
through a callback rather than to `CookOutput`, because `CookPipeline` files every problem
under the file being cooked: for a `.material.json` variant, `MaterialGraphs` moves the
graph's line into the message as `bricks.material.cs line 9: ` and passes no line.
`MaterialGraphs` holds the compile, variant and run steps for both cookers. The material
cooker runs its own source through it, and the model cooker calls `MaterialGraphs.Run`
with a graph's path from the model, so a graph's errors read the same in both, with the
model's `material <name>: ` in front. Every file it reads goes through `CookInput.Read`,
which tracks it, and images are read from the folder of the graph or variant named. Compiles are cached by the
SHA-256 of the source, 32 at most, and the oldest is dropped when a 33rd comes. It isn't
unloaded, since another cook may still be running it, so its context goes once nothing
holds it. Graphs compile in debug, so error lines are exact, at the cost of
unoptimised code in `Pixel` bodies. A second tree, `GlobalUsings.g.cs`, gives each
graph `System`, `System.Collections.Generic` and `System.Linq`, and nullable is on. A game with
`ImplicitUsings` gets those three and more, such as `System.IO`. The cook turns Nullable
on, and a game may or may not. The usings tree is fixed text, so it adds no errors of its
own, but a graph's compile errors are reported with their lines as usual.

Leaving `System.IO` out of the usings doesn't keep a graph from files, since
`System.Private.CoreLib` holds `File`, `Thread`, `DateTime.Now` and `System.Random`, and
`System.Runtime` forwards them. So once the graph emits, `GraphCompiler` has `PureApiCheck` walk its own
tree (not the usings tree) with the semantic model, top down. Each expression that binds
to a banned symbol is one error on its line, and its children aren't checked, so
`System.IO.File.Exists` is one error, not three. Banned are the namespaces `System.IO`,
`System.Net`, `System.Threading`, `System.Diagnostics`, `System.Reflection` and
`System.Runtime.InteropServices` with everything under them (except
`System.Diagnostics.CodeAnalysis`, the nullable attributes), the types `System.Random`,
`System.Environment`, `TimeProvider`, `HashCode` and `Activator`, and the members `Now`,
`UtcNow` and `Today` on `DateTime` and `DateTimeOffset`, `Guid.NewGuid`,
`Guid.CreateVersion7`, `GetHashCode` on `string` and `object` (seeded per process),
`Type.GetType` and `Delegate.CreateDelegate`. A namespace on the left of a longer dotted
name isn't judged alone, so `System.Diagnostics.CodeAnalysis.NotNull` passes. A type or
member there still is, so `Environment.ProcessorCount.ToString()` doesn't. The list catches
mistakes. It isn't a sandbox, since graphs are the project's own trusted code. A `using`
line names a namespace, so `using System.IO;` is an error even when nothing uses it. Symbols declared in the graph itself are never
banned. A constructor is named by its type and an extension method by its declaring
class, and an error is reported once per line and symbol, so `var r = new Random();` is
one error. A graph that fails the check isn't loaded or cached. `System.Threading.Tasks`
falls under `System.Threading`, which costs nothing, because the runner already spreads
each node's rows over the cores.

`Blur` is two passes, across then down, each working a whole row at a time so it reads
memory in order. Its kernel stops at 3 deviations. When that is longer than the image, the
weights are folded onto the pixels they wrap to, summed in doubles, so a pass never takes
more than `size` taps. At 2048 pixels a blur of radius 0.1 went from 17 seconds to 5, and
one of radius 1, whose kernel is 12,289 taps, from 225 seconds to 8. The folded weights
are the same numbers in the same order on every run, and each tap is a multiply then an
add, never fused, so the bytes stay the same on any thread count.

Graphs compile twice on purpose. The cook compiles each alone so its bytes are the whole
input, and the game's build compiles them all together, via a `ProjectReference` to `Super.Materials` in
`Super.targets`, only so the editor can complete and check them. That output is never used, and `Private="false"` keeps
the library out of the game's folder. A test project (`IsTestProject`) copies it anyway: `MemoryContent` runs the
material cooker in the test process, and `Private="false"` on the direct reference would also drop the copy that
comes through `Super.Testing`. The reference takes the `SetConfiguration` of the game's own references to
the engine, the ones under `src`, found with an `Exclude` of everything else because an item condition can't
read metadata while a project loads. A game that asks for Super in Release while it builds in Debug would
otherwise build `Super.Materials` and `Super.Random` in both, and `dotnet watch` stopped on the repeated
`Super.Random`. `_SuperTransitiveEngineConfiguration` does the same for the references the SDK adds through
the engine's own, such as `Super.Random` through Super. `Super.Build.Tests` checks that graph. The cooker's `Version` is
folded from the module version ids of `Super.Materials`, `Super.Random` and
`Super.Cook.Materials`, so rebuilding any of them with a change cooks every graph again.
The model cooker's list and `MemoryContent` both include it.

A model's material rule can name a graph with `graph`. The model cooker runs each
distinct path and size once per cook of the model, parts included, packs the images into
RGBA8 with `MaterialPixels`, the same code `MaterialWriter` uses, and hands the colour,
normal and surface pixels to `ModelTextures.AddPixels`, deduplicated by path, size and
part. A graph material's UVs are divided by the graph's `Width` as the vertices are read,
before the turn and `targetLength`. Assimp's `FlipUVs` has already made v `1 - v` of the
file's bottom-up v, so the cook turns v back, divides and turns it again, `1 - (1 - v) / w`:
v keeps its direction and a tile's edge stays at the file's UV origin. The model cooker's
`Version` folds in `MaterialGraphs.Version`, so a change to `Super.Materials` cooks every
model again, not only those with graphs, which is simpler and correct.

A rigged model keeps each mesh of the source as its own part, one per material, in the order
the nodes hold them, and the rig importer places each mesh by its node. Each part is named by
the node that holds its mesh, falling back to the mesh's own name when the node has none, so
the names are the ones an artist sees in the outliner and a multi-material mesh repeats its
name. The names go in `ModelData.MeshNames`, the same length as `Parts`.

A mesh without bones follows a joint. Its container node (the parent of the node that holds
it) becomes a joint of its own when it isn't a bone already, so a head under a neck or a sword
in a hand node moves with that container's animated chain. Each such container counts towards
`Skeleton.MaxJoints`. The mesh is placed by `global * inverse(restGlobal[J]) * inverse(inverseBind[J])`
for its joint `J`, so at rest it skins back to where the node tree put it. That matters when
`J` is a real bone: its inverse bind is the bone's offset matrix, which comes from the bind
pose, and the bind pose need not be the rest pose.

After the vertices are read, `RigImporter.MoveToRest` takes them out of the bind space into
the rest pose, so a draw with no pose, such as a swimming fish, isn't left lying a turn away.
The move is `inverseBind[J] * restGlobal[J]` for the joint `J` that carries the most skin
weight, and every inverse bind is multiplied by its inverse, so skinning lands each vertex
where it did before. One move fits every joint whose bind matches its rest by the same turn,
which is the usual case of an armature turned from z-up. A move that mirrors is skipped,
since it would turn the triangles inside out.

A static model is flattened by Assimp's `PreTransformVertices` by default, which merges the
meshes that share a material into one part and gives no names. With the opt-in `keepMeshes`
setting, a static model keeps its node tree instead, and `Placements` applies each mesh's node
transform by hand: points by the transform, normals by its inverse transpose, and the tangent
sign flips for a mirroring transform. Each mesh then stays its own named part, and its own
draw call. `ModelData.ToBytes` refuses a name count that isn't zero or the part count, so a
model with no names writes none. The names are the first thing after the header in the
`.rmodel`, before the rig, so `ModelFile.ReadMeshNames` and `ContentModels.Meshes` read them without
the geometry, and `ModelFile.ReadRig` reads them on its way to the rig, so `Content.Rig` hands
them to `ContentModels.RememberMeshNames`. `ContentModels` caches each model's names by index and
drops them when the model is unloaded.

Assimp's `CalculateTangentSpace` gives a triangle with no area a tangent that isn't a number,
and the vertices it shares with triangles that do have area keep it. Once it reaches the
G-buffer, the lit pixel isn't a number either, and the occlusion's history spreads it into a
black blob that grows frame after frame. So `ModelMeshes.ReadVertex` checks every vertex's
normal and tangent. A normal that isn't a direction becomes +Y, which only a vertex of
triangles with no area can have. A tangent that isn't a number, has no length, or lies along
the normal becomes any direction at right angles to the normal, with a handedness of +1. That
covers the flat frame of a mesh without UVs too, whose fixed +X lies along the normal of a face
that looks along x, but only a tangent Assimp made counts towards the warning `ModelReader`
gives for the mesh. The repair changes the cooked bytes of such a model, so the model cooker's
version went to 27; until it did, a cook cache kept handing out the old bytes, and a bake made
from them had other draw ids than a fresh cook, such as the browser build's.

What Assimp gives a triangle with no area also differs between platforms: on a Mac its tangent
isn't a number, on Windows it's a direction. So the same model cooked to other bytes there, and
its bake was stale. `ModelReader` now runs Assimp's `FindDegenerates` with `PP_FD_REMOVE` before
the tangents, which takes those triangles out, and the model cooker's version went to 28. The
repair stays for anything else that leaves a vertex without a frame.

At draw time a `MeshMask` is a bitset over the model's parts, made for one `ModelRef`.
`View.Model` checks the mask's model, and `MeshMaskParts.AddShown` copies only the shown parts
into the frame's draw list, checking that the mask's part count matches the loaded model. A
masked draw still skins the whole skeleton once. The profiler keys copies by model and mask,
so `ShownTriangles` counts only what each mask shows.

A rigged model's skeleton also keeps `Skeleton.Bounds`: for each joint, the box round the
vertices whose heaviest weight is that joint, in the joint's own space (the vertex through its
`InverseBind`). The cooker measures it with `Skeleton.WithBounds` after the vertices are moved
to rest and normalized, and ragdolls size their shapes from it. A skeleton made in code has none.

The `.rmodel` format is version 15 and the model cook version 25, with the material graphs'
version folded in. Their history is in the comments on `ModelData.Version` and
`ModelCooker.Version`, and an old file fails with "Cook it again" when it is read.

Each clip carries its events after its frames: a name, a from and a to in seconds (equal for a
moment), a joint name, empty for none, and a sound path, volume and pitch variation, the path
empty for none. `ClipEventSettings.Attach` checks the sidecar's `events`
against the clips and skeleton once the clips are read, and adds them to their clips; a bad event
fails the cook alongside the material problems. At run time `Rig` keeps a `ClipEventTable` per
clip, with the cooked events and those from `Rig.Event`, the joint each names, and marks sorted by
time (an end before a moment before a begin at the same time). Each `Animator` has an
`EventTracker`. In `Advance`, before anything moves, `SweepStates` sweeps the stretch of clip the
fading-out state and then the current state move through on the tick, using the heavier clip of
each and going lap by lap for loops; then `SweepAction` sweeps each playing action from where it
was. A mark counts when it lies after the start and at or before the end, so a tick ending on it
counts it once, and an action's first tick counts its start too. Passed marks go to `TickEvents`
with their fraction of the tick and the number of the sweep that found them, and `Finish` sorts
them by fraction, then sweep, then arrival. Windows are open per source: `Finish` ends any whose
source stopped counting or playing and begins any a source came to count inside, so begins and
ends stay paired. Joints are read from the finished pose, and the events go into a reused array,
so reading them doesn't allocate.

Clip sounds are named in content when a rig gets its `AnimatorRunner` (from `content.Rig`, or a
test setting `Rig.Runner` to `Content.Animators`): the setter calls `ClipEventTable.NameSounds` with
the runner's lookup, which is `ContentSounds.Sound`, so a missing file throws at load, and `Rig.Event` names a new event's sound the
same way. `GameHost` sets `AnimatorRunner.Play` to a `ClipSoundPlayer` that calls `Audio.Play`
(a delegate rather than `Audio` itself, since `Audio` holds `Content`, which holds the runner), and
each animator's `EventTracker.Finish` hands the tick's events to `TickEvents.PlaySounds`, which plays every
moment and begin that has a sound at the joint times `AnimationPose.Drawn`, scaling the volume by
the event's weight and letting the controller's `PickSound` swap or drop it. `Drawn` is set by
`View.Model` whenever a pose is drawn, which covers `Animated` entities, so the place comes from
the last frame rather than from the game, and an animator never drawn has no place and plays
nothing. Animators advanced by hand in tests get no `Audio` and play nothing.

A material rule's `shader`, `shaderParameters` and `shaderTextures` are written after the
materials as `ModelData.MaterialShaders`, empty or one entry (or none) per material, by name: the
shader's file name, its parameters as `Vector4`s padded with zeros, and the source names of its
textures. Rendition can't resolve names, so `ItemReads.PrepareModel` reads the shaders and
cooked textures on the loading thread, and `ItemUploads.UploadModel` makes them and hands them to
`Renderer.Assets.CreateModel` through its `finish` callback, which can change each material before it is
made. The shaders are kept for the renderer's life, one per name. The textures are made for each
model, since `DestroyModel` frees every texture its materials name.

**The build.** `Super.targets` gives a game a `ProjectReference` to `Super.Cook.Tool` that
only builds it: `ReferenceOutputAssembly="false"` and `Private="false"` keep the tool's
assembly and files out of the game, `PrivateAssets="all"` keeps it from the game's tests, and
`GlobalPropertiesToRemove` drops what a publish sets, such as the runtime, so the tool always
builds for the machine doing the build. `OutputItemType` hands the tool's path to the
`SuperCook` target, which runs after `Build`. Because it's an ordinary reference, the game's
own restore covers the tool and the tool builds alongside the engine. The reference is left out
of MSBuild's project graph (`IsGraphBuild`): the Release tool references the engine, so a Debug
game's graph would hold the engine twice, and `dotnet watch`, which keeps the graph's projects by
path and target framework, stopped with "An item with the same key has already been added". In a
graph build `SuperCook` restores and builds the tool with `MSBuild` tasks instead.
`Super.Build.Tests` checks that a game's graph holds each project once. An earlier version
restored and built it with `MSBuild` tasks inside `SuperCook`, which added about half a second
to every build of a game with content.

Starting the tool takes about a second even when every file comes from the cache, and a build
of all the examples starts it once for each. So `_SuperCookInputs` writes
`super-cook.inputs` into the intermediate folder: the cook's command line, then every file in
the content roots and every `.dll` beside the tool, each with its last-write time. It's
written only when it differs, and it is `SuperCook`'s input, with `super-cook.done` as its
output, so MSBuild skips the target while the list stays the same. Listing the files with
their times, rather than giving the files themselves as inputs, also catches a deleted file
and one replaced by an older copy, which MSBuild's own newer-than check misses. The target
touches `super-cook.done` only after a cook that exited with 0 and printed no `SUPER`
problem, so a warning is printed by every build. `_SuperCookInputs` deletes the mark when
the cooked folder or `content.dev.json` is missing, when `SUPER_COOK_TIMINGS` or
`SUPER_COOK_VERBOSE` is set, and when it's over an hour old. The last is for the cache: a
cook sets the time on the cache files it uses and trimming deletes the least recently used,
so a game that never cooked would let its files go. The two property names are set inside
`_SuperCookSetup` because `IntermediateOutputPath` isn't set yet when `Super.targets` is
read. `CookSkipTests` runs the target with the real tool.

A game published with a runtime gets
`PublishReadyToRun`, unless it sets it itself, so the shipped program doesn't compile the
engine's code just in time as it starts.

`Super.targets` also sets `TieredCompilation` to false unless the game sets it. With tiering,
.NET first runs a method as ReadyToRun or quickly compiled code, and a background thread
compiles it again at tier 1 once it has been called often enough. Tier 1 fuses multiplies
and adds (FMA) in methods such as the `System.Numerics` matrix and vector sums, which the
first version doesn't, so the low bits of a result depend on which version ran. Which one
ran on a given frame depends on wall-clock time, and a value from an early frame lives on in
light probes, history and exposure, so Courtyard screenshots with the same seed and ticks
came out up to 6 different ways in 8 runs, a few hundred to a few thousand pixels off by 1
or 2. With `DOTNET_TieredCompilation=0`, or with `DOTNET_EnableFMA=0` and tiering left on,
8 of 8 matched. Turning effects off only hid it on some runs: the light probes and the sun
and light shadows were enough to show it. Start-up and CPU time per frame didn't get worse
on the Courtyard. Dynamic PGO (`TieredPGO`) needs tiering, so a game built this way doesn't get it.

**`content.dev.json`** is written beside the cooked folder by the build, and
only for a game run from source. It names the content roots, each root's `Only` globs, the
`super-cook` tool and the target, and `CookProcess` passes the globs on as `--only`. `ContentLive.GoLive` reads it through `CookedFolder.Dev`, which
`Content` hands it as a function; a published game has none and never watches anything. `ContentLive` is held by
`ContentReader`, the content's `Data`, since it writes the catalogs' schemas and asks for them to be read again.
When the game's content goes live (`ContentLive.GoLive`):

1. It writes the JSON schemas into the first content root.
2. It starts a `ContentWatcher` on the cooked folder, filtered to `content.manifest`. The
   watcher waits for 100 ms of quiet before it says anything, since a manifest is written in
   several steps and writers rename a temp file over it.
3. It starts `super-cook --watch` through `CookProcess`: `dotnet <tool> --watch --content
   <root>... --out <folder> --target <target>`. Its output goes to the game's error stream
   so cook errors show where the game's own messages do. The tool's stdin is a pipe the game
   holds open and never writes to, so when the game dies the pipe closes and the tool stops. A game with no `dotnet` on the path still runs, and a cook
   started by hand is still heard.

The tool cooks once, then again after the sources have been quiet for 100 ms. A file another
program has open is tried again after the same wait; `CookPipeline.InUse` knows Windows'
sharing and lock violations. Replacing the manifest while the game is reading it fails with
access denied instead, so `FolderStore` turns access denied on its atomic move, and nowhere
else, into a `FileInUseException` carrying a sharing violation, after deleting its temp file.
When it
commits a new manifest the watcher's timer fires on a thread-pool thread, which only sets
`ContentLive.ReloadWanted`. `LoopTick` checks that flag at the start of a tick and calls
`ContentReader.Reload` on the game thread, so no catalog is ever read from two threads.

`Reload` refreshes `CookedFolder`, which parses the new manifest and swaps it in, then
reads every catalog again. The catalogs are all or nothing: a mistake in the new data is
written to the log and every catalog keeps its old data. The reload as a whole isn't:
`CookedFolder` already holds the new manifest, so reading something not yet loaded, such
as a model named later, sees the new content while the catalogs show the old. The next
successful cook sets this right. A file that can't be read yet, because the cook is still
writing it, asks for another reload on the next tick.

Only catalogs reload so far. Models, textures and sounds that are already loaded keep what
they have; see the [roadmap](roadmap.md).

## Hot reload

Super doesn't reload code itself. `dotnet watch` or an IDE applies the change through the
runtime, and Super only reacts to it. See [the user guide](hot-reload.md).

**Hearing about a change.** `[assembly: MetadataUpdateHandler(typeof(HotReload))]` makes
the runtime call `HotReload.UpdateApplication` after each update, from its own thread. All
it does is increment a counter. Each game's `LoopHalts` remembers the count it last saw, and at
the start of a tick, after the content reload, it calls `IGame.CodeReloaded` if the count
moved. So the game hears about the change on its own thread, between ticks, the same way
content reload works. `ClearCache` is empty. Hot reload keeps type identity, so the ECS
component ids keyed by `Type` stay right. System.Text.Json clears its own reflection cache,
so a property added to a content record is read on the next reload.

**Stopping instead of closing.** `GameHost.KeepsRunningAfterErrors` is set only by the
window, and only when `MetadataUpdater.IsSupported` is true and nothing is being captured.
`GameHost` builds the services (`HostServices`) and derives from `GameLoop`, which runs a tick
through `LoopTick` and a frame through `LoopDraw`. Both then catch exceptions and tell
`LoopHalts`, which holds what stopped the game. It keeps the first error
only and reports it once. It also sets `Input.Readable` back to false, since Update may
have thrown with input still open. A stopped `Tick` returns without doing anything, so
`Time.Tick` doesn't move, until the change counter moves or `ContentLive.ReloadWanted` is set.
Then it clears the stop and runs the tick, which delivers the reload and `CodeReloaded`
before `Update`.

When `Update` stopped the game, `Draw` still runs the game's `Draw`, and only the interface
is swapped for `StoppedPanel`. When `Draw` or `Ui` threw, `LoopHalts` holds a `DrawHalt` and later
frames run `LoopDraw.RunStopped` instead. It begins an empty view, ends the audio frame and shows
the panel without calling any of the game's code, so a broken Draw isn't hit every frame.
Both paths end with `StateChanges.Open` set to true again, because a Draw that threw never
reached the line that opens it.

The tick that threw isn't undone. Rolling back would mean copying the whole game every
tick, and a hot reload session is for development, where carrying on from a half-finished
tick is good enough.

**Keeping the seed across restarts.** A rude edit makes `dotnet watch` kill the process
and start it again, setting `DOTNET_WATCH_ITERATION` to 1 for its first run and counting
up for each restart. `RestartSeed.Pick` writes the seed to `super-restart-seed.txt` beside
the program on the first run, and reads it back on later ones. Without the variable it
writes nothing, so plain runs and published games are unaffected. The seed is written with
the invariant culture: under a culture such as `sv-SE`, a negative number is written with
U+2212 for the minus sign, which an invariant parse rejects.

## Live shaders

A saved shader is compiled and swapped into the running game. It doesn't go through
`dotnet watch`, which would restart the game for a file it can't apply. There are three
parts.

`src/Shaders.targets` writes a `<Project>.sources` file into the `shaders` output folder
of every project that compiles shaders. It has four lines: the path to `glslc`, the flags,
the include folder and the project's `Shaders` folder. So the running game compiles a
shader exactly as the build did, and finds the sources without guessing where the
repository is. The file isn't published, and a folder it names that doesn't exist is
ignored, so a copied build or a published game watches nothing.

`ShaderWatch` in Rendition reads those files and watches the folders. A save starts a
100 ms timer, since editors write a file in several steps, and then it compiles each stage
file that was saved, plus every stage file whose includes reach a saved file. It follows
`#include` lines itself, beside the file first and then in the include folder. `glslc`
writes to `<name>.spv.new`, which is moved over the old file only when the compile
succeeded, so a broken shader leaves the old one in place. All of this is on the timer's
thread. The game's thread calls `TakeChanged` before each frame, which returns the names
compiled since the last call, and is one lock and a count when there are none.

Live reload compiles only the `.spv` that runs, not the `<name>.layout.spv` beside it
that the GPU layer reads binding names from. A saved shader that adds, renames or moves a
binding needs a build before a pass on the GPU layer can bind it.

`RendererOptions.LiveShaders` makes the renderer able to rebuild pipelines. Every pipeline
is a `LivePipeline`, which holds the handle and converts to it, so passes bind it as they
did. With the option on, `PipelineFactory.Create` also copies the description and keeps a
function that builds the pipeline again, and the context lists every live pipeline.
`Renderer.Assets.ReloadShaders` rebuilds the ones that use a named shader, waits for the device to
be idle, and destroys the old handles. A surface shader is made from bytes, so
`CreateSurfaceShader` takes the name of its compiled file as well, and a rebuild reads the
file again. Without the option nothing is copied or listed, which is how screenshots,
tests and published games run. `GameWindow` turns it on for a shown window whose shader
folder has sources.

A rebuilt pipeline keeps its layout. A shader whose bindings, push constants or outputs
changed no longer matches the layout or the C# that fills it, and the validation layers
say so. That needs a restart.

# Rendition design

Rendition is a deferred, PBR renderer in modern .NET, generic enough for any 3D game.
It only does rendering and owns nothing beyond the window it draws into.

## Goals

- AAA-style architecture from the first commit: the rotating cube goes through
  the real deferred path, not a throwaway demo.
- No managed allocations per frame, measured and enforced by `--check`.
- Clean under the Vulkan validation layers.

## Non-goals (for now)

Editor, physics, audio, game logic and platforms other than Windows and macOS. Rendition keeps to
rendering. Game-facing features belong in Super, which has the audio (see
[Audio](audio.md)).

## Decisions

| Area | Choice | Why |
| --- | --- | --- |
| Runtime | .NET 10, unsafe code enabled | Current LTS; direct control over memory |
| Graphics API | Vulkan 1.3 minimum | Dynamic rendering and synchronization2 remove boilerplate; leaves Linux open |
| Bindings | Silk.NET.Vulkan | Thin, no per-call allocations |
| Window | Silk.NET.GLFW | Small and portable; the renderer never depends on it directly |
| Shaders | GLSL compiled to SPIR-V by `glslc` at build time, and to WGSL by naga for the web | No compiler in the shipped game; a game compiles its custom shaders the same way |
| Math | System.Numerics | SIMD-accelerated value types |
| Model import | Cooked by `Super.Cook.Models` through the asset pipeline, using Assimp, writing our own `.rmodel` | The game loads a fast flat file and never ships an FBX or glTF parser; see [Asset pipeline](#asset-pipeline) |
| Textures and materials | One global descriptor set indexed by material | Adding materials adds no binding work per draw |
| Skinning | Four joints and weights per vertex, packed as bytes. Each frame's bone matrices go in one storage buffer (set 0, binding 1, up to `Renderer.MaxBones` = 16,384, with room for as many again after them for last frame's, which motion vectors use), and a draw's push constants hold its first bone, or -1 when it has none | Unskinned models use the same shaders and vertex format, and many characters cost one upload |

## Frame structure

`Renderer` is a thin public face over a few parts. `SceneStores` holds what assets, bakes and frames share: the
GPU device and, on Vulkan, its Vulkan-only parts, the settings, the meshes, the bindless table, the GPU layer, what waits to be freed, the frame slots and the
ray tracing structures. `SceneLighting` holds the shadow maps, the sky, the reflection and light probes and the fog,
and `FrameStages` the stages below, from the G-buffer to the finish. `FrameTargets` keeps the swapchain and the
scene's targets and makes them again when the window or a resolution changes, and `TargetDescriptors` points the
passes at them. `FrameParts` hands these four to each step of a frame. `FrameDrawer` runs a frame: it keeps the
targets, takes the effects and the bakes, plans the probes, has `FrameUniformWriter` write the uniforms,
`FrameCameras` move the camera on, `FrameDrawPicker` pick the draws, `FrameRecorder` record the command buffer and
`FramePresenter` acquire, submit and present. The command buffers, pools and fences the frames record into and
wait on belong to the GPU layer's `VulkanFrames`, behind `GpuDevice.Queue`'s `WaitFrame`, `BeginFrame` and `SubmitFrame`,
since on WebGPU a frame is only a command list handed to
`queue.submit`; `FrameSlots` keeps the rest of a slot, its bind group and ring buffers. `FrameRecorder` records the frame on
the command list `BeginFrame` hands it. What still records into a Vulkan command buffer, which for now is most
of the passes, asks `VulkanFrames.Native(list)` for it, which `gpu.Native(list)` shortens: that plays what the list holds so far into the frame's command
buffer and empties the list, so the Vulkan work lands at its place in the list. It is called only between passes.
`Submit` plays what is left. The timed stages (opaque, occlusion, lighting, blend, post and finish) take the list, so
the timer's marks go on it in order, and the sky's redraws (its tables, cube faces and filtered mips), the grass, the sun's cascades, the light shadow tiles, the light clusters, the light probes and the reflection capture (their atlas barriers and id writes go through `Native`), the planar reflection, the clouds, the volumetric fog, the G-buffer and its decals, the sky's light for relit chunks, glass, particles and the probe debug spheres, the occlusion, lighting and overlay passes, the anti-aliasing and FSR's motion and exposure inputs and every post pass (depth of field, bloom, exposure, grading, lens flare, paint, tonemap and finish) record straight onto it. A `SceneList` records into the frame's list through `Begin(list)`. `RendererAssets`, `RendererBaking`, `RendererReflections` and
`RendererStats` are the public groups `Renderer.Assets`, `Baking`, `Reflections` and `Stats`.

```
ShadowPass    scene geometry   -> depth from the key light (1024, 2048 or 4096 square, up to 4 cascades)
              scene geometry   -> point and spot light shadows, tiles of one 4096 x 4096 atlas
cluster.comp  compute          -> the point and spot lights reaching each of 16 x 9 x 24 clusters, and the
                                  reflection probes whose box touches it
volumetric_inject.comp compute -> with volumetric fog, each froxel's extinction and in-scattered light from the height fog,
                                  the fog volumes' buffer, the probe atlases or the sky, the shadow maps and the
                                  clusters (under water, the water and its shafts), blended with last frame's
volumetric_integrate.comp compute -> the same summed front to back along each column, which the lighting pass,
                                  glass and particles read as the fog in front of each pixel
PlanarStage   scene geometry   -> with a mirror plane, the scene from the mirrored camera at half size: lit colour and
                                  height over the plane, halved into mips; see "Planar reflections"
GBufferPass   scene geometry   -> albedo+metallic, normal+roughness+AO, emissive+clearcoat, motion, baked light, shadow mask, depth
DecalPass     decal boxes      -> colour, normal and roughness laid over the G-buffer, reading a copy of its normals
GBufferPass   no-decal draws   -> the same targets, loaded: skinned draws and NoDecals materials, only when decals and they are both in the frame
AoPass        fullscreen       -> GTAO from depth and normals: bent normal (view space, octahedral) and visibility, RGBA8;
                                  and the screen bounce from last frame's history, B10G11R11
AoSteadyPass  fullscreen       -> both averaged with their own history of the last frames, then copied to that history
AoBlurPass    fullscreen x 2   -> both with what grain is left blurred away along the surface, across and then down
LightingPass  fullscreen       -> HDR colour (Cook-Torrance GGX PBR, traced reflections, probes), subsurface diffuse apart
SssBlurPass   fullscreen x 2   -> subsurface diffuse spread across, then down and added to HDR colour
TransparentPass  glass and particles -> blended over HDR colour together, back to front;
                                  glass forward shaded, seeing a mipped copy of HDR
TaaPass       fullscreen       -> this frame blended with history, then copied to history
  or FsrPass  fullscreen x 2, FSR -> with Upscaler.Fsr, motion and exposure for FSR, then FSR's own
                                  compute passes rebuild the frame at the window's size; see "Upscaling"
DepthOfFieldPass fullscreen x 3 -> with an open aperture, circles and near and far layers at half size, blended over the frame
BloomPass     fullscreen x 9   -> glow, by shrinking and regrowing the image
exposure_*.comp compute x 2     -> with auto exposure, a histogram of the lit frame, then the adapted exposure in a buffer
TonemapPass   fullscreen       -> display colour (white balance, colour grade, AgX or ACES)
FinishPass    fullscreen       -> swapchain, with sharpening, a transition, vignette, grain and dither
GridOverlayPass 36 x overlays -> grid lines and filled cells laid on the scene over the swapchain; see "Grid overlays"
LinePass      6 x lines        -> debug lines over the swapchain, faint where the scene hides them; see "Debug lines"
```

Everything before `FinishPass` draws at the scene size, and the finish pass, the overlay and
the capture draw at the window size. `RenderSettings.SceneSize` gives the scene size from the
window and `RenderScale` (0.5 to 2). At 1 it is the window size exactly, odd sizes included,
so a scale of 1 draws the same pixels as before render scale existed. At any other scale
both sides are rounded to the nearest even number, at least 2, so half a scene pixel never
lands on a window pixel's edge. The G-buffer and the images inside it (HDR, AO, TAA
history), bloom's chain, the exposure histogram, the light clusters' tiles (`frame.screen`),
the TAA jitter and the pixel size that picks a mesh's LOD all follow the G-buffer's extent,
so they follow the scene size with no code of their own. When the scale changes, the next
frame waits for the device to go idle once and rebuilds the targets (`FrameTargets.Rebuild`), the
same way a window resize does, and history starts again. Probes have their own small
G-buffers, and `RenderScale` isn't part of `FrameView`, so it never changes the lighting
hash or photographs a probe again. Each `GBuffer` keeps what its own images hold
(`HistoryReady`, `HeldReady` and `LdrReady` on its `PictureTargets`, `HistoryReady` on its
`OcclusionTargets`), and a new one starts with none of them. A probe's
history image is never drawn, but the lighting pass still binds it, so each face moves that
image out of `Undefined` before it is read. The screen's flags are untouched while a probe's
targets stand in, so a `finally` only has to put the screen's targets back.

When the scene and window sizes differ, the renderer sets `TransitionConstants.Style.z` to
1, and `finish.frag` reads its centre sample with a Catmull-Rom filter (`catmullRom` in
`sampling.glsl`, five bilinear taps, the same function TAA uses for history) instead of one
bilinear tap. That keeps edges sharp when the scene is stretched up from 0.5. When it is
shrunk from 2, each window pixel's centre falls between four scene pixels, and the filter
comes out close to an average of those two by two, a little sharpened by its negative lobes.
A wider filter would average more of the 2x scene, but two by two was enough to smooth the
edges. If a scene side would be longer than the device's `maxImageDimension2D`, `SceneSize`
shrinks both sides by the same factor so the longest side fits, rounded down to even
numbers. `--screenshot` copies the swapchain, so it is always the window size.

G-buffer layout:

| Target | Format | Contents |
| --- | --- | --- |
| 0 | `R8G8B8A8_SRGB` | base colour, metallic |
| 1 | `R16G16B16A16_SFLOAT` | octahedral normal (xy), roughness, the material's occlusion (or `WATER_SIDE` for puddle water); see "Occlusion maps" |
| 2 | `R16G16B16A16_SFLOAT` | emissive colour, clearcoat (or minus the translucency, for foliage, or 2 plus the material index, for subsurface) |
| 3 | `R16G16_SFLOAT` | motion since last frame, in scene pixels; see "Motion vectors" |
| 4 | `R16G16B16A16_SFLOAT` | baked diffuse light over pi, turned by the normal, and in alpha how much the lightmap counts: 1 for a lightmapped pixel, less in a chunk's edge band; cleared to 0. See "Drawing a bake" and "Edge bands" |
| 5 | `R8G8B8A8_UNORM` | the baked shadow mask, a channel per Mixed light; cleared to 1, read by the lighting for Mixed lights on lightmapped pixels |
| depth | `D32_SFLOAT` | reversed-Z, position is reconstructed from it |

A fragment shader that can `discard` has to run before the GPU knows a pixel's depth, so
hidden pixels get shaded and thrown away. Most materials never discard. Every surface
shader, the standard one and each custom one, is therefore built into two pairs of G-buffer
pipelines from the same SPIR-V. The second pair sets the `CUT_OUTS` specialization constant
(`constant_id = 0` in `surface.glsl`) to false through `PipelineDescription.Solid`, which
compiles both discards in `materialSurface` away and lets the depth test run first.
`SceneDraws.Draw` picks the solid pair for a material with no cut-out texture and neither the
`Transparent` nor the `Dithered` flag, the same test that picks the shadow pass's depth-only
pipeline. In the Courtyard this took the G-buffer pass from 3.15 to 2.89 ms at 1080p.

### Debug lines

Debug shapes ([debugging.md](debugging.md)) reach the renderer as `FrameExtras.Lines`, a span
of 48-byte `LineDraw`s: two ends, a width in window pixels, a colour and how much shows behind
the scene. `DebugCanvas` breaks every shape into lines on the CPU, so a sphere is 96 of them,
and the renderer only ever draws lines. Labels never reach it: `UiWorld.Present` places
them with `Camera.Pixel` and draws them into the interface's own draw list, after the overlays.

`LinePass` draws them in the finish stage, after `FinishPass` and before the interface
overlay, so they are never graded, blurred, tonemapped or smeared by TAA, and they stay sharp
at any render scale. Each line is one instance of six vertices, read from a per-frame vertex
buffer that starts at 4,096 lines and doubles whenever a frame needs more. `line.vert`
projects both ends with the unjittered view-projection, clips the line against the near
plane, and widens it into a quad in pixel space, one pixel wider than asked for antialiasing,
with ends pushed out by half the width so corners meet. `line.frag` reads the scene's depth
itself rather than depth testing, because the depth buffer is at the scene size and the
window may not be. Where the scene is nearer, the line shows at its hidden share, 0.25, or
fully with `OnTop`. A little slack (0.4% of the depth with perspective, about 2 cm
orthographic) keeps a line drawn along a surface, and the half-pixel jitter TAA left in the
depth, from flickering behind it. Colours are sRGB as written and turned linear in the shader,
then blended premultiplied like the overlay.

### Grid overlays

Grids drawn for the player ([grids.md](grids.md)) reach the renderer as
`FrameExtras.GridOverlays`, a span of `GridOverlayDraw`s, and `FrameExtras.GridCells`, the
bits of the cells they cover. Each overlay names a window of cells, `Columns` by `Rows` from
its `First` cell, whose bits run row by row, 32 to a word, from word `Start`. A frame holds
at most 64 overlays (`GridOverlayBatch.MaxOverlays`) and 65,536 words, about two million
cells (`MaxCellWords`). Super's `ViewOverlays` builds both from the cells a game names, with
each window the smallest one round its cells, so a far-flung pair of cells costs the whole
rectangle between them.

`GridOverlayPass` draws them in the finish stage after `FinishPass`, under the debug lines,
so like them they skip grading, TAA and the tonemap, and they stay unlit. `GridOverlayBatch`
checks each overlay and works out a box on the grid round its window's cells, with a margin
for the lines on their outer edges, reaching `Depth` above and below the grid. Each overlay is
one instance of a 36-vertex cube stretched over that box, drawn with front faces culled, so
it still covers the screen when the camera is inside it. `grid_overlay.frag` reads the
scene's depth at its pixel, takes the point back onto the grid through `FromClip`, and
discards sky, points outside the box and anything beyond the depth. It finds the point's
cell and how far it lies in from each edge as `SquareGrid` and `HexGrid` do, with a hex
rounded in cube coordinates like `Hex.Round`, and reads the bits of the cell and of each
neighbour across an edge. Lines run along every edge of a covered cell; the fill fades in
over `Softness` from edges where the covered cells end, and the border runs inside those
edges. A square checks its four corners too, so lines meeting at a corner are capped and an
inside corner of the fill turns square.

The surface's facing and how much of the grid one pixel covers come from the depth of the
neighbouring pixels, not from screen derivatives, which mix in what lies behind at the edge
of something and leave a dotted rim. For each axis the shader takes the pixel before or the
one after, whichever side's next two pixels carry the depth on in a straight line: across a
flat surface the stored depth changes evenly on the screen, so that side is on the same
surface. Taking the nearer neighbour instead goes wrong at a corner, such as a table's top
meeting its edge, where the edge seemed to face up and the rim came out dotted.

The scene's depth was drawn with TAA's shift of less than a pixel, a different one each
frame, and the overlays are drawn without it so they hold still. `FrameDrawer` hands the
frame camera's `Shift` to `GridOverlayPass.DepthShift`, and the shader reads the depth texel
nearest the shifted place, works out where that texel's ray really is, and carries its depth
to the pixel along the surface's slope from the neighbour chosen above. Steps to the next
window pixel come from the same slope, so they hold at any render scale. Read straight, the
depth put every line on a slope up to half a pixel off, a different way each frame, and the
lines flickered. Where the overlay's edge lies on the edge of a raised thing, such as a
table's top, the pixels along it still change from frame to frame, as which surface such a
pixel shows moves with the shift and the depth can't say where the edge really is. A surface facing more than 45
degrees from the grid's up fades the overlay out by 60, and the last fifth of the depth
fades too. A pixel's footprint softens every edge by one pixel, held to at most 16 times
the footprint on a surface facing the camera, so a surface seen almost edge on keeps its
lines. Colours are sRGB as written, made linear in the shader and blended premultiplied.

Because they read the scene's depth, overlays lie on anything in their box: the ground,
a raised deck, a character standing in it. They draw over glass and water, which write no
depth. The depth is at the scene size, so below render scale 1 their edges are as blocky
as the scene's, and the unantialiased edge of a raised thing leaves a one-pixel staircase.
The pass keeps per-frame buffers for the overlays and the cell words, each in its own bind
group. `SceneMarks` holds it with `LinePass` and points both at the scene's depth view.

### Motion vectors

The G-buffer pass writes how far each pixel's surface moved on screen since last frame
(`GBuffer.Motion`, `Passes/Motion.cs`). The vertex shader places each vertex twice: this
frame, as it always has, and last frame, with last frame's model matrix, skin palette, swim
and wind time, seen by last frame's camera (`frame.previousViewProjection`). Both ends leave
out the anti-aliasing shift, so a still surface under a still camera writes exactly 0.

The encoding is two 16-bit floats in scene pixels, pointing from where the surface is now
back to where it was, with x to the right and y down the picture, as texture coordinates
run. Last frame's point is at `uv + motion / sceneSize`, so something moving right one
pixel a frame writes (-1, 0). Sky, where no draw writes, is cleared to (0, 0) and has a
depth of 0, so a reader works out the camera's motion there itself. A vertex that was
behind last frame's camera writes -60,000 (`MOTION_OFF_PICTURE` in `gbuffer_marks.glsl`), which
reads as off the picture. An upscaler such as FSR that wants camera motion in the sky has
to add it, since the target only holds what the draws wrote.

Last frame's placing comes from `MotionHistory`, keyed by `DrawItem.Key`, the game's name
for one thing it draws (Super passes the entity). Each frame it remembers each key's
mesh, matrix, swim and bone range, and gives a draw its last placing only when the key was drawn
last frame, every draw with that key this frame and last stands in one place (the parts of
one model do), the key's first draw has the same mesh as last frame (a model's parts share
one mesh, so a key reused for another model doesn't borrow the old one's placing), and its
bone count hasn't changed. Anything else, a draw with no key, one new
this frame, the first frame, the frame after a resize or render scale change, or after
anti-aliasing comes back on, has no history and moves with the camera alone, as before
motion vectors existed. Last frame's placing goes in a buffer beside the instance matrices,
set 0 binding 9, 96 bytes a copy (`PreviousInstance`), and last frame's skin matrices are
copied into the bone buffer right after this frame's, so the buffer holds twice
`Renderer.MaxBones`. Probe captures use no history. Glass and particles write no
motion.

Games talk to the renderer with plain structs: `Renderer.Render(in FrameView,
ReadOnlySpan<DrawItem>)`. Meshes, textures and materials are created up front and
referenced by handles. A `DrawItem` is an index range of a mesh plus a material,
so one model shares a vertex buffer across its parts.

Models and meshes from `CreateModel` and `CreateDrawItem` also carry a bounding sphere
and up to four simpler versions, made while loading. Vertices that share a grid cell and
face the same way merge into one of them, so a simpler version is only another index
range, with no new vertices. Each frame, the camera and the shadow map each skip what
they can't see and pick the simplest version that strays by at most 1 pixel on screen
or 2 texels in the shadow map. `Renderer.Settings.MeshDetailScale` (`Graphics.Drawing.MeshDetail`) divides
both limits, so at 0.5 a version may stray twice as far. `DrawItem`s written by hand have neither, and always draw
in full.

### Fades

A distance fade and a swap between simpler versions are both dithered: a copy keeps a share
of its pixels, picked by a threshold from 0 to 1 per pixel, and the rest are discarded. The
share travels per copy in `GpuInstance.Swim.W` (`DrawItem.Dither`, read by `instanceFade()` in
`instances.glsl`), so it costs no new buffer and copies batched into one instanced call each
keep their own. 0 draws the copy whole. A share `f` above 0 keeps the pixels whose threshold
is below `f`, and one below 0 keeps those at or above `1 + f` (`fadeKeeps()` in
`material.glsl`). A swap gives the coarser version `+t` and the finer one `-(1 - t)`, so the two
keep complementary pixels and never both draw, or both miss, the same one. A distance fade
`k` scales both, `+t·k` and `-(1 - t)·k`.

Every view uses the same shares, worked out with the frame's `FadeRules` and measured
from the camera, so a shadow fades with what casts it. A draw's keep comes from
`DrawItem.Fade`, or else its material's (`MaterialTable.FadeOf`), at the middle of its bounds.
A keep of 0 drops the draw before anything else is paid for it. With bounds, the coarsest
version that passes is found as before, and when its error is within `CrossFade` (a quarter)
of the limit, the finer version is written too, just before it, so `selected` needs room for
twice the draws. The coarse version's share runs from 1 at the edge of that band to 0 at the
limit. The renderer's draw lists grow to twice the draws for this.

A dithered copy needs a pipeline that can discard, so `SceneDraws.HasHoles` counts any copy
with a share as having holes. That puts it on the cut-out pipeline (`CUT_OUTS`), keeps it out
of the depth-first pass, and splits it from solid copies of the same mesh in `SameLook` and
the number its look is mixed into. The G-buffer's threshold is interleaved gradient noise that moves each frame
(`frameNoise()` in `surface.glsl`), which TAA averages into a smooth blend. Shadow maps aren't
anti-aliased the same way, so `shadow.frag` uses the 4x4 ordered pattern it already uses for
glass, which the soft shadow filter blurs. Glass doesn't dither: `transparent.frag` scales
its output by the share (`glassShown()`), the absolute value for either half of a swap, so
glass mid-swap shows each version by its share and isn't exact.

A soft edge is `GpuMaterial.SoftEdge`, at byte 276, where the padding was. `glassShown()`
rebuilds the opaque scene's position behind the pixel from `sceneDepth`, as the refraction
does, and scales the glass by the distance to it over the soft edge, clamped to 1. The sky
(depth 0) is never near.

`Graphics.Drawing.Fades` is `RenderEffects.Fades` (bit 36). On the CPU, `FadeRules.Smooth` is off,
so a fade is a cut at its midpoint and no swap is cross-faded. The shaders learn of it
through bit 29 of `frame.off` (`OFF_FADES`), which is free in the uniform because
`DepthFirst`, the effect that owns bit 29, is only read on the CPU, so the renderer clears it
and sets bit 29 from `Fades` instead. `transparent.frag` reads it to drop the soft edge.
Probe captures draw the unselected list, so they never fade.

Model files often link only colour and normal maps. Each model's
`<file>.cook.json` sidecar connects the remaining textures and sets material
values. The surface texture holds metalness in red, roughness in green
and opacity in alpha.

A cut-out's opacity is the colour texture's alpha times the colour's alpha times the
surface texture's alpha. Asset packs and glTF keep leaf alpha in the colour texture, so
it works without a surface texture. The model cooker fails when a cutoff can't cut: no
pixel has alpha below it, or none has alpha above it. A `foliage` rule is for a tree's
leaves. It points the normals out of the crown, so the crown is lit as one shape and
not as a pile of separate cards (unless the rule says `"crown": false`, which keeps the
model's normals, for ivy and grass whose leaves aren't one shape), draws both sides, and keeps back faces from flipping
their normal. The lighting pass then lets sunlight through the leaves from behind, by the
material's own translucency. That rides in `GpuMaterial.Transmission` (`GpuMaterials.Transmission` picks it), which subsurface
uses for its own and foliage can share since the two exclude each other, and `writeSurface`
writes it negated into the clearcoat channel (`foliageChannel` in `gbuffer_marks.glsl`, never above `-1/1024` so 0
still reads as foliage). The lighting pass reads the size of a negative channel back as the
translucency.

Copies are drawn instanced. `SceneDraws.Batch` groups a pass's opaque and shadow draws
by mesh, part, material, tint and ghost, and each run of draws that match is one
`vkCmdDrawIndexed`. Skinned draws never match. The order is safe because the depth test
decides what shows. Glass is sorted by `TransparentPlan` and drawn one at a time. Each copy's model
matrix and swim go into the frame's `InstanceBuffer` (set 0, binding 2, `GpuInstance`, 80 bytes,
`instances.glsl`), and the vertex shaders read them by `gl_InstanceIndex`. The swim is the
copy's because each fish of a shoal is at its own point in the stroke: as a push constant it
made every fish its own draw, and the Reef's 6,240 fish cost 16 ms of CPU a frame where they
now cost 6. The buffer grows before a frame is recorded, sized from the selected draws. The
push constants hold only what copies share.

The draws themselves aren't sorted (`DrawOrder.Group`). Each draw's look is mixed into one
64-bit number, which finds the look in a small open-addressed table that lives for the call,
where the draw is compared with the look's first draw (`SameLook`) and counted. Only the
looks are sorted, by mesh, the part's first index, the mixed number and where the look first
came, and there are few of them: the Reef's 7,490 draws are 64 looks. Each draw then goes
straight to its place in its look's run, in the order it came. So a mesh is bound once and
its parts are drawn in the order the mesh holds them. The part's order matters: with the
parts in mixed-up order the Courtyard's G-buffer took 3.6 ms where it takes 2.8, from
overdraw. A skinned draw mixes its place in, so a crowd of one skinned model doesn't pile up
on one slot. Sorting every draw field by field took a third of the Reef's frame, sorting one
`UInt128` key a draw took 0.43 ms for those 7,490 draws, and grouping takes 0.09 ms.
Coplanar surfaces can trade places in a depth tie, which moved 0.03% of the pixels in Archer
by at most 3 of 255.

A shadow pass writes only each copy's `GpuInstance` (`InstanceBuffer.AddPlacing`), since
`shadow.vert` reads neither where a copy stood last frame (binding 9) nor its lightmap
(binding 10). Those slots keep whatever an earlier frame wrote, which nothing reads.

A frame has many views: the camera, the sun's cascades and every light's shadow tiles. What
a view needs of a draw before it looks at the draw itself doesn't depend on the view, so
`DrawBalls` measures it once a frame into arrays that stand side by side: the ball round the
draw, its radius without the wind's sway, how much its transform stretches it, and how much
of it the frame's fades keep. `DrawSelection.Select` walks the balls, so a view reads 16
bytes for a draw it can't see and never touches the draw's 176. `DetailView.CanSee` holds
its six planes as four `Vector256<float>` rows and tests a ball against all of them at once.
Picking for 24 tile views over 7,490 draws took 3.25 ms when every view measured every draw
again, and takes 1.57 ms. Hamlet's CPU was busy 3.5 ms a frame and is busy 3.0 ms, the
Reef's 5.9 ms and 5.4 ms. A draw a view keeps is still copied whole, which is what is left
of the cost.

The G-buffer pass draws depth first where that pays (`DepthFirst` in `SceneDraws.cs`). The
pass was bound by its pixels: the Courtyard is one model of 830,000 triangles with nothing
culled, and its G-buffer took 0.8 ms at 320 by 180 and 8 ms at 4K, shading surfaces that
later ones covered. So `SceneDraws.Record` runs two rounds inside the one render scope. The
first draws the chosen batches with a pipeline that has no fragment shader and writes no
colour, only depth. The second draws every batch to be shaded, and the chosen ones use the
"shown" pipelines (`PipelineDescription.DepthDrawn`): depth compare `Equal`, no depth write,
so only the surface that shows runs its fragment shader. Each batch's copies go into the
`InstanceBuffer` once and both rounds read them. `gbuffer.vert` declares
`invariant gl_Position`, so the two pipelines land on the same depth to the bit.

The first round costs by the triangle and saves by the pixel, so a batch is chosen only when
its triangles are large on screen: `DrawSelection.PixelsCovered` gives the disc its bounding
ball shows as, capped at the picture's size, and it must reach `DepthFirst.PixelsPerTriangle`,
8 pixels for each triangle. Drawing everything depth first took the Courtyard's G-buffer from
2.74 ms to 2.24 at 1080p but the Reef's, with 6.2 million small triangles, from 2.79 to 3.57;
with the threshold the Courtyard takes 2.22 and the Reef 2.81. A material with holes
(`SceneDraws.HasHoles`: a cutoff, a dithered fade) is never chosen, since only its own
fragment shader knows its depth, and it draws as before, tested against the depth already
there. Two surfaces in the very same plane both pass `Equal`, so the later of the two shows
where the earlier did before. Probe and reflection captures and the shadow passes don't draw
depth first. A surface shader must not discard pixels of a material without a cutoff: it
never could in the solid pipelines' early depth test, and here it would leave a hole.

A draw's tint rides in its push constants and multiplies the material's colour in
`writeSurface()`, so every surface shader gets it, and copies of one textured model can
each have their own hue.

A ghost rides in the same push constants, as a colour and an opacity, with opacity 0
meaning no ghost. `writeSurface()` then keeps only the surface's normal and writes one
matte colour with a little of it as emission (`GHOST_GLOW` in `material.glsl`), so a
ghost reads the same over any material and in shadow. A ghost picks its pass by its own
opacity, not its material's: solid ghosts go to the G-buffer and see-through ones to
the glass pass, where `transparent.frag` does the same swap. `SceneDraws.Belongs`
decides this, and keeps ghosts out of the shadow maps. Glass that isn't a ghost casts a
shadow.

glTF files (`.glb`, `.gltf`) carry more of this themselves, so the model cooker reads their
embedded images, the link to their metal and roughness texture, and their colour,
metal and roughness values. glTF keeps metalness in blue, so the cooker moves it to
red. A rule in the sidecar still wins over the model file. The renderer has one
UV set, and the cooker keeps the first. That's fine for the adventurer model, whose four
sets are identical.

Shadows blur with distance from the object casting them: the lighting pass finds
how far away the blocker is, then widens its sampling to match, by the sun's size
(`ShadowSettings.LightAngle`, from `view.Lights.Shadows`' `sunSize`). The game says
which area the shadow map covers through `FrameView.Shadows`. A smaller area gives
sharper shadows, so the sample fits it to the model. A wide outdoor scene asks for up
to four cascades, each a ball three times the radius of the one before.
`Renderer.Settings.MaxShadowCascades` (`Graphics.Shadowing.ShadowCascades`) caps how many are drawn, keeping the
nearest, so a lower setting gives up the far shadows and keeps the near ones as sharp.

`SunShadows.FitCascades` lays the balls along the view. `ShadowCascades.Spread` reads how far a
frustum corner leaves the view axis per metre of depth, and `ShadowCascades.FitSlice` finds the
deepest slice of the frustum, starting where the last one ended, whose corners still fit in
a ball of the cascade's radius. The ball's size never depends on the camera's angle, and
`CreateMatrix` snaps its centre to whole texels in the light's view, so edges don't crawl
as the camera turns or moves. An orthographic view, and a probe's capture, keep every ball
centred on the target instead. The light's depth range reaches past the ball towards the
sun at least as far as a ball round the target would, so a tall caster just out of view
still shadows the ground in front of the camera. It also reaches far enough to take in
every draw whose ball overlaps the column the map sees towards the sun
(`ShadowCascades.CasterReach`, over the balls `DrawBalls` measures each frame), so
a tree out of frame still dapples a wall in it. A caster can stretch the reach to no more
than six radii (`ShadowPass.MaxReach`). A longer reach spreads depth thinner, and
`FrameUniforms.ShadowBlock.ShadowDepthScales` carries the ratio so the shaders scale their bias to match.

The lighting pass picks the first cascade a point falls inside. In the outer tenth of a map
(`ShadowPass.HandOver`) a point uses the next cascade with a chance that grows towards the
edge, so the seam turns into noise that temporal anti-aliasing smooths. Shadows fade out
with distance over the last 15% of the furthest slice (`ShadowPass.FadeShare`) and near the
edge of the last map. The shadow pass draws each cascade into its own layer of the same
depth image, with its own culling and detail choice. Anything outside the last cascade, in
depth as well as sideways, counts as lit.

The image is `ShadowPass.Resolution` texels square, 2048 unless `RendererOptions.ShadowResolution`
or `Renderer.Settings.ShadowResolution` (Super's `Graphics.Shadowing.ShadowResolution`) asks for 1024 or 4096.
A change takes effect at the start of the next `Render`: the renderer waits for the device to
go idle, `ShadowPass.Resize` replaces the image, and `FrameTargets.WriteDescriptors` points the AO,
lighting and particle sets at it. That rewrite also drops a held transition picture, as a
window resize does. The texel size feeds `CreateMatrix`'s snapping, the normal offset and the
shadow passes' detail choice.

Contact shadows (`contactShadow` in `lighting.frag`) cover the centimetres the maps can't.
For the sun with the shadow, the lighting pass walks 12 steps along the light over
`ShadowSettings.ContactLength` metres (`FrameUniforms.ShadowBlock.ShadowFade.w`), from a random offset
per pixel and frame that anti-aliasing averages. Each step is projected with the camera's
matrix and `depthGap` compares its linear depth with the depth buffer's. A step more than
0.02 m behind what the camera sees there is blocked, unless it's more than 0.15 m behind
(`CONTACT_DEPTH_LIMIT`). Contact shadows are only for the last centimetres, where the map is
too coarse. A surface further in front is a nearer object passing in front, not something
touching, and the maps' PCSS already shadows it. Counting it would draw a dark halo round
everything in front of a wall, and would let each leaf of a plant shadow the ones behind it
on screen. A fixed limit, rather than one that grows with the length, keeps both away
however long the ray is. Foliage (a negative shared G-buffer channel) gets no contact
shadows at all, because the depth buffer holds only its front leaf. A hit in the last
quarter of the ray fades, and the whole effect fades over the outer tenth of the first
cascade's map (the length of the point's x and y in its matrix) and stops past it. The
result multiplies the PCSS visibility. The length is 0, so the walk is skipped, when
`RenderEffects.ContactShadows` is left out and during probe captures
(`ShadowCascades.ContactLength`), and the sun's shadows left out skip it with the rest.

One sun casts the shadows: the one the game marks with `shadows: true`, or else the first
(`FrameMaker.ShadowSun`).

Point and spot lights are clustered. `LocalLights` culls the frame's lights against
the camera (the same `DetailView` planes as models, with a far plane at the furthest
reach), and the cluster shader splits the view into 16 x 9 tiles and 24 slices in depth,
spaced exponentially from the nearest any light or [reflection probe's box](#reflections)
reaches (no nearer than the camera's near plane) to the furthest, or evenly for an
orthographic camera. One thread per cluster tests every light's sphere against a sphere
round the cluster's box, and a spot's cone too, and writes up to 256 indices, 16 bits
each, after a count and two words of reflection probe bits per cluster. The lighting pass,
glass and particles read only their pixel's cluster. Each light is a 64-byte
`GpuLocalLight`: position and range, radiance and its first shadow tile, direction and
the cosine of the outer angle (-2 for a point light), and the fade's scale, the
light's radius, its volumetric strength, and in one float whether it casts a shadow, tile or not,
and its [shadow mask](#drawing-a-bake) channel (-1 for none). A light reaches a point as `(1 + r²) / (d² + r²)` times its windowed
falloff: plain inverse square far away, 1 at a metre whatever the radius, and no more
than about `1 / r²` close up, so a torch on a wall lights the room without blowing the
wall out.

Shadows share one 4096 x 4096 depth atlas in tiles of 64 to 512 pixels. Each shadowed
light asks for a tile as wide as its reach looks on screen, rounded up to a power of
two, and the lights biggest on screen choose first. A light keeps last frame's size,
under its key, until it wants under 0.4 or over 1.2 times it, so a light near the line
doesn't flicker between sizes. Sizes that don't fit are halved, and a light that won't
fit at 64 gets no shadow. A point light takes six tiles, one per cube face, and a spot
one. The tiles are laid out biggest first along a Z-order curve, which packs powers of
two with no gaps, and tiles of one size go in the order of their lights' keys, so a light
keeps its place from frame to frame. An unstable sort on size alone shuffled lights of one
size between frames once there were more than 16, which redrew their kept shadows. Each tile's projection is widened by three texels so the soft filter
doesn't read across its edge, and its depth is reversed with the light's range at 0. The
shadow pass draws the tiles in one render pass, a viewport each, with its own culling
and detail choice, and the shading is the sun's blocker search and filter scaled to a
light 0.8 times its radius wide (`SHADOW_WIDTH_PER_RADIUS`). Glass and particles take the lights without shadows.

The atlas keeps its depths from frame to frame, and a tile is only drawn again when what
it would draw changed. `ShadowTileCache` hashes each tile's matrix and place in the atlas
with what its casters show the light: mesh, index range, transform, swim, cross-fade
dither, and the material's `MaterialFacts.ShadowShape`, a hash of its opacity, cut-off, their
textures and its flags, so a material that only changes colour keeps its shadows. `LightShadowTiles` picks each
tile's draws and asks the cache, and records the tiles to draw. A tile
matches the hash that its own place held last frame, and a place no tile used last frame
is drawn again, since another tile may have drawn over it. A tile with a skinned caster,
or one that sways in the wind, is drawn every frame, as those move on the GPU with nothing
in the draw changing. Destroying a mesh, texture or material, or reloading shaders, bumps
a count (`ShadowWorld`, in `SceneStores`) that forgets every tile, as a handle may come back for something else. A drawn
tile is cleared over its own square by drawing the far plane across it (see "GPU layer"),
and the pass loads the rest. When no tile needs drawing, the pass and its barriers are skipped. In the Crypt at
1600 by 900, 19 of its 32 tiles are kept each frame; the other 13 see the lantern swinging
on its chain. `--profile` prints the count as "Light shadow tiles".

Two frames can be in flight. Render targets are shared between frames, and
pipeline barriers order the access; per-frame state is limited to command
buffers, sync objects and the uniform buffer.

### Effects left out

`FrameView.Off` is a set of `RenderEffects` the frame skips, filled from Super's `Graphics`.
A skipped pass records nothing but still calls `GpuTimer.Mark`, since the timer's pass names
are fixed. Where the GPU has `pipelineStatisticsQuery`, the frame's timer also counts the
vertex, fragment and compute shaders each pass runs, with one pipeline statistics query a pass
begun and ended at the marks. Marks go only between render passes, since WebGPU writes
timestamps only there and a query can't begin or end inside one. `Renderer.Stats.GpuWork` hands them out beside `GpuTimes`. A skipped
pass counts exactly zero, while a pass that still runs counts every shader, even those that
return at once, so `EffectsOffGpuTests` checks each switch by its count, not its time. Every image a later pass binds must still be in a valid layout, so a skipped
pass moves its output from `Undefined` to `ShaderReadOnlyOptimal` instead (the sun's shadow
map, the blurred AO, bloom's result). The contents are then undefined, so the shaders that
bind them read the same set from `FrameUniforms.CountBlock.Off` (`frame.off` and `isOff()` in
`common.glsl`) and don't sample them: lighting takes AO as 1 and no traced reflection, and
tonemapping skips the bloom mix. The sun's shadows off sends no cascades, so lighting counts
every point as lit, and light shadows off hands out no atlas tiles, so every light's tile is -1.

Without anti-aliasing the camera isn't jittered, and bloom and tonemapping read the HDR image
in place of the resolved one. Those descriptor sets can't change while a frame is in
flight, so the switch waits for the device to go idle once and rewrites them. Traced
reflections still need last frame's picture, so the HDR image is copied to history instead
of the resolved one. With reflections off too, nothing is copied and history counts as
stale. Vsync switches by remaking the swapchain on the next frame, after waiting for the device
to go idle once. The scene's targets are kept when the window's size didn't change, so the
anti-aliasing history carries on and the picture is the same as it would have been with no switch.

`RenderEffects.Materials` skips no pass. It's read where surfaces are written: `writeSurface()`
in `surface.glsl` writes `PLAIN_COLOR` and `PLAIN_ROUGHNESS` from `common.glsl`, no metal, full
AO and the mesh's own normal, after the surface shader has run, so every custom material is
covered with no change of its own. Emissive and foliage translucency are kept, and a cut-out
still discards before it gets there. `transparent.frag` keeps the surface's alpha but takes the
plain colour and roughness, and samples the scene straight behind with no refraction or frost.
Ghosts are left as they are, since they're already a flat colour.

`RenderEffects.WearAndDirt` skips no pass either. `applyLayers()` returns before reading the
mask texture, so the surface keeps its own colour and roughness. It is bit 10, after
`LightProbes` and `MultiscatterSpecular`. Probe captures and traces draw no wear or dirt, so
it is in neither `Reflections.LightingHash` nor the light probes' lighting key, and flipping it
updates no probe.

Bits 19 to 28 skip no pass either; each is read where its effect is made:

- `HeightMaps` (bit 19, `OFF_HEIGHT_MAPS`): `parallaxUvIn` in `surface.glsl` returns the uv as
  it is, after taking the screen derivatives, so custom shaders that call `parallaxUv` are covered
  too. Puddles still read the height texture to sink into grooves.
- `Specular` (bit 20, `OFF_SPECULAR`): `lighting.frag` sets metallic, the clear coat and f0 to 0
  after the puddle water's f0, and skips the trace, the reflection lookup, `environmentBrdf` and
  the multiscatter compensation, so the environment's specular is 0 at no cost. With f0 at 0,
  `shade()` gives no highlight and the full diffuse with no change of its own. `transparent.frag`
  does the same with its f0, so glass has no reflectance and its coverage is its opacity.
- `EnvironmentLight` (bit 21, `OFF_ENVIRONMENT_LIGHT`): every read of the sky's irradiance and
  reflection cubes outside the probes goes through `skyIrradiance` and `skyReflection` in
  `common.glsl`, which return `frame.flatIrradiance` and `frame.flatReflection`. Those are the
  mean of each cube's six face centres at its coarsest mip, which `CubeCentres` copies into a
  host-visible buffer at the end of each update, in the same command buffer, so reading them
  waits for nothing and the switch costs no lookups at all. After an update recorded in a
  frame, they are the last finished update's. Working it out per pixel took six and
  made the lighting pass slower with the switch off than on. `probe_trace.comp` and
  `probe_fold.comp` still see the real sky, so the bounce keeps its colour.
- `Emissive` (bit 22, `OFF_EMISSIVE`): `writeSurface()` zeroes `surface.emissive` after the surface
  shader has run, and after ghosts have returned with their glow. `transparent.frag` zeroes the
  material's emissive before the ghost's is set, and `probeRadiance` in `probe_light.glsl` leaves
  it out, so neither captures nor traced probes see glows. Bakes keep theirs.
- `Vignette`, `Grain`, `Sharpening` and `ColorGrading` (bits 23 to 26), and `ColorLut` (bit 42), work
  on the CPU: `PostGrade.Without` sets the matching `PostSettings` to neutral before
  `FrameUniformWriter` packs them and `GradeLut.Take` keys the bake on them, and `finish.frag`
  already skips the sharpening work when its strength is 0.
- `ChromaticAberration`, `SpeedBlur`, `Flashes` and `ScreenEffects` (bits 43 to 46) work on the CPU
  too: `PostGrade.Without` zeroes the matching amounts of `PostSettings.Screen`, and `ScreenEffects`
  keeps only the fade. The shaders skip each effect at 0, so none needs a shader flag. See
  [Screen effects](#screen-effects).
- `LensFlare` (bit 47) skips the flare in `LensFlarePass.Take`, as an intensity of 0 or no light
  on screen does: neither the visibility nor the draw is recorded, and the flare's target is
  cleared once so the tonemap adds nothing. See [Lens flare](#lens-flare).
- `Paint` (bit 48) makes `PaintConstants.For` return null, as an amount of 0 or a debug view does,
  so `PaintPass.Record` records nothing. See [Paint](#paint).
- `PlanarReflections` (bit 53) makes `PlanarStage.PlaneHeight` null, so the frame has no mirror:
  `PlanarStage.Record` draws nothing and `frame.mirrorPlane.y` is 0, which the lighting reads as
  off. See [Planar reflections](#planar-reflections).
- `Culling` (bit 27) makes `DetailView.CanSee` true for every ball, for the camera, the
  cascades and the light tiles alike. `SimplerModels` (bit 28) hands `DetailView` a `MaxError`
  of 0, which no simpler level meets, since every level's error is above 0.
- `DepthFirst` (bit 29) keeps the camera's `DetailView` from `GBufferPass.Record`, so
  `SceneDraws.Record` runs its shading round alone.

`Subsurface` (bit 31, `OFF_SUBSURFACE`) is the last bit the shaders can read. `RenderEffects` is a `long` now, and the
renderer passes only its low 32 bits on, as `frame.off` (`ShadedEffects` in `FrameUniformWriter.cs`). Bit 30 is the debug view bit,
so no effect uses it, and bit 31 fills the `int`: a switch the shaders must read after this needs a new uniform field,
or a bit the shaders don't otherwise read, as `Fades` (bit 36) borrows bit 29 (see [Fades](#fades)).
`writeSurface()` in `surface.glsl` marks a subsurface surface plain, so the lighting shades it as matte and writes no
scatter. `Particles` (bit 32), `LocalLights` (33), `Haze` (34) and `Underwater` (35) have no shader flag; the renderer
tests them on the CPU. With `LocalLights` off, `DrawnLocalLights` gives the frame no local lights, though bakes still read
the view's. With `Haze` off the fade is sent as 0 to 0. With `Underwater` off, `Underwater()` is false and the water
uniforms stay zero. With `Particles` off, nothing is uploaded.

`EnvironmentLight` and `Emissive` change what a reflection probe photographs, so they are in
`Reflections.LightingHash`, and `Emissive` is in the light probes' lighting key too. `Specular`
and `HeightMaps` aren't, since captures draw no shine and no height. `Underwater` is in both,
since the water changes the sunlight a probe sees.

The frame limit lives in Super's window loop, not the renderer (`FrameLimiter`). Each frame
gets a slot one period after the last, so a long frame is made up by a shorter wait. A frame
more than a period past its slot starts the count again instead of rushing to catch up. It
sleeps in 1 ms steps, with the Windows timer set to 1 ms while a limit is on, and spins the
last 2 ms.

## The BRDF

`brdf.glsl` holds the surface response that `lighting.frag` and `transparent.frag` share:
GGX distribution, height-correlated Smith visibility and Schlick Fresnel for each light, and
for the environment a Lazarov and Karis curve fit (`environmentBrdf`) that splits what
reaches the eye into a scale and a bias on f0, so no lookup texture is needed. GGX counts
only light that leaves the surface after one bounce, so rough surfaces come out too dark.
`multiscatterCompensation` gives that back after Fdez-Agüera (2019): the share a white
surface reflects in one bounce is Ess = scale + bias, and specular is multiplied by
1 + f0 · (1 − Ess) / Ess. It depends on f0, so rough metals gain the most (up to about twice
at full roughness) and dielectrics a few percent. In this curve fit the scale plus the bias
comes to 1 − 0.55 · roughness whatever the angle, so the compensation doesn't change with the
view; a lookup texture of the true Ess would add that, and lift grazing angles a little more.
Both passes apply it to every light and to the environment reflection. The clearcoat layer
isn't compensated, since at its fixed 0.06 roughness Ess is close to 1.
`RenderEffects.MultiscatterSpecular` (bit 9, `OFF_MULTISCATTER_SPECULAR`) turns it off, from
Super's `Graphics.Lighting.MultiscatterSpecular`.

## Environment lighting

`Renderer.SetEnvironment` describes the surroundings as colour bands plus up to
eight glowing panels, and `EnvironmentMap` turns that into two cube maps. One holds
a blurred reflection per roughness step and the other the soft light on matte
surfaces. Lighting then needs a single lookup per pixel. It's generated rather than
loaded from a photo, so a game can describe its own space and the softboxes can
line up with the lights.

`EnvironmentMap.Record` writes the whole update into a command buffer, with barriers on
both sides, so it can go in a frame without waiting for the GPU. `EnvironmentPrefilter`
records the draws and filters, each through a `CubeShader`. `environment.comp` draws
three levels analytically: a private 256² source cube (bands or clear sky, with panels,
without the sun's disc or the clouds), mip 0 of the reflection cube (with the disc and the
clouds), and the 64² `Sky` cube (no panels, no disc, with the clouds, so the soft light
greys under them). The rough reflections are filtered from the source cube, so they leave
the clouds out (see "Clouds" below). The source and sky cubes get their mips by `MipDraws`, which halves each
from the one above (see "Mips by drawing" under the GPU layer).
`environment_filter.comp` then filters the rest from those mip chains by filtered
importance sampling (Colbert and Křivánek): each sample reads its source at
`lod = max(0.5 · log2(Ωs / Ωp), 0)`, where `Ωs = 1 / (N · pdf)` is the sample's share of the
sphere and `Ωp = 4π / (6 · size²)` a source texel's, so a few samples read pre-blurred
texels instead of many reading sharp ones. The paper adds 1 to the lod; here that blurred the
rough mips past a 4096-sample reference and pulled the floor up into the lobe, so the bias
is 0. Reflection mips 1 to 5 use GGX with V = N at roughness `mip / 5`, `pdf = D / 4`, from
32 samples at mip 1 doubling each level to 512 at mip 5, since the rougher lobes cover more
of the sphere and the smaller mips cost the same in all. The irradiance cube takes 256
cosine-weighted samples of the sky cube, `pdf = cos θ / π`. In Hamlet's frame on High, on an RTX
4060 Ti, the whole update takes about 1 ms of GPU time: the source, sharp and sky cubes with the
irradiance about 0.25 ms, mip 1 0.31 ms, mips 2 to 4 0.26 ms together and mip 5 0.21 ms.

That is twice the half millisecond a frame can spare, so a frame doesn't redraw it all.
`RecordFrame` after a change draws the sharp part, everything but the rough reflections, and
the first of three slices of them, mip 1, then mips 2 to 4, then mip 5, which even out the
cost (`RoughSlices` keeps the turn); each later `RecordFrame` draws the next slice from the
source cube the change drew. A sky that
changes every frame keeps the slices turning, so each rough mip is at most three frames
old, and a frame costs about 0.5 ms. In Hamlet's sunset the lag doesn't show: the scene below
the sky changes by under one level of brightness from one frame to the next.

`Bake` is `SetDescription` plus `Record`, every level at once, in a submit that waits, for
tests. The renderer keeps the description and the clear sky, marks the environment pending
when either changes, and records `RecordFrame` in the next frame's command buffer, right
after the GPU timer starts, as the "Sky" pass. While the sky then holds still, each frame
records the next slice until all three are done. A change still pending at the very first frame
records every level at once instead, so a sky a game sets before it, and a screenshot of it, never show the default
studio in the rough reflections. The bake slice and chunk copies recorded
before it in that frame still read the previous sky, a frame behind. The paths that draw
outside a frame (a blocking bake, the constructor) call
`EnvironmentSky.Flush`, which records the whole update in its own submit and waits when
anything is pending or slices are left. `Flat` follows a frame or two behind, since it
reads what the GPU last finished, and its reflection half reads mip 5, so it can trail the
last slice. `Sky` is a view of the sky cube's first mip only, so the light probes, reflection
probe captures and `SkySh` see one level as before. A reflection probe capture is recorded
after the frame's sky update, so it sees the new sky.

Panels appear only in reflections. The direct lights already provide their diffuse
light, and baking it too would count that light twice and overexpose the scene. A third,
small cube, `Sky`, holds the sharp studio without panels for light probe captures, for the
same reason.

`FrameView.Environment.ShowAsBackground` draws the reflection cube, times `Environment.Intensity`,
as the background instead of the flat `Background.Radiance`, and the distance fade then
mixes toward the cube in the direction of the view. A far hill melts into the sky just
behind it rather than into one grey. Super's `view.Surroundings.Sky` turns it on; the studio and
underwater views leave it off. A `Background.FadeColor` overrides both backgrounds, and
`Background.FadeOrigin` measures the fade across the ground from that point instead of
from the camera, so a tall tree fades no sooner than the ground it stands on.
The direction used to look up the cube is still taken from the camera.

Super keeps one set of bands, from water first, then the sky, then the plain studio, and
sets them again only when they change, so a steady sky costs nothing per frame and a sky
animated every frame costs the update's half millisecond each frame, with no wait.

### The clear sky

`FrameView.Environment.Sky.Turbidity` above zero swaps the bands above the horizon for a physical sky
after Hillaire, "A Scalable and Production Ready Sky and Atmosphere Rendering Technique"
(2020), in `Shaders/atmosphere.glsl`. Distances are kilometres: a planet of 6360 km with
100 km of air, Rayleigh scattering falling off over 8 km, ozone in a tent 15 km either
side of 25 km, and an aerosol falling off over 1.2 km. The aerosol comes from the
turbidity: Ångström's β = 0.04608T − 0.04586, as Preetham relates them, its optical depth
at 550 nm τ = β·0.55^-1.3, spread so straight up it has that depth, nine tenths
scattering. `Vulkan/SkyAtmosphere.cs` draws three rgba16f tables, each with its own
compute shader: the transmittance (256 × 64) and the light scattered many times
(32 × 32), redrawn only when the turbidity changes, and the sky seen from 50 m up
(192 × 108, Hillaire's sky-view table with its horizon packed tight), redrawn on every
sky change. The tables rest in the `General` layout. `environment.comp` reads the sky-view through binding 2 of the cube shaders'
layout, present for every cube, and adds `NIGHT_GLOW`, a faint blue that keeps night from
going black. `SOLAR_STRENGTH` (13) is the sun at the top of the air in the renderer's
units, where a sun light of about 8 is the real 100 klux; it gives a turbidity-3 sky with
the sun 60° up the average brightness the Preetham sky it replaced had, so the examples'
exposures held. `Passes/Atmosphere.cs` holds the transmittance and the aerosol in C#, so
tests can check them against hand-worked values, and `Passes/SkyModel.cs` picks the sun:
the shadow-casting light among the frame's first `MaxLights`, else the first, skipping a
light aimed at `AnalyticSky.Moon` (a dot product above 0.99999, under a quarter of a
degree off) and falling back to the first light when every light is, so a game's moonlight casting the night's shadows doesn't move the sky.

`SkyModel.Tinted` multiplies that sun's radiance by `Atmosphere.SunTint`, its
transmittance through the air divided by the transmittance at 60° up, faded out over the
disc's own radius as it sets. The renderer's public `Render`, `Bake` and `BakeChunk` pass
the tinted view on, so the lighting, the shadows, the probes, the bakes and the disc all
see one sun; the copy lives in a buffer the renderer keeps, so it allocates nothing per
frame. The lighting hashes need nothing new, since the tint follows from the turbidity,
the light and `LightAngle` they already cover. Below the horizon the bake fades from the
sky at the horizon into the floor band, which `EnvironmentUniforms.Floor.W` scales by
`Atmosphere.GroundLight`: the tinted sun on a level floor plus a quarter as much from the
sky, 1 at 60° up and never under 0.002, so `Ground` darkens through dusk.

Far surfaces fade into the air through `throughAir()` in `sky.glsl`, in closed form for
air of one density, the ground's, all the way: the surface times exp(−σd), plus the sun's
light and the sky's average, `flatIrradiance` times the environment intensity, scattered
towards the eye times (1 − exp(−σd))/σ. The frame uniforms carry it as `airExtinction`
(per metre, and the aerosol's scattering) and `airSun` (the sunlight reaching the air
from `Atmosphere.Air`, and w = 1 when the fade is on). `SkyModel.AirShows` turns it
off under a view's own haze, which takes precedence even while `RenderEffects.Haze` hides
it, and with `RenderEffects.AerialPerspective` off; the gradient sky has no air.
Reflection probe captures leave it out, as they leave out the haze. The lighting pass, glass and particles apply it, after the height fog.

The disc is `LightAngle` across, which is a diameter, and as bright as the light's
radiance spread over its solid angle, 4π sin²(r/2) for radius r, held at
`SkyModel.MaxDiscRadiance` (30000) because the render targets are half floats and bloom
adds to it. It has a short smoothstep edge so it doesn't alias. The bake adds it only to
mip 0 of the reflection cube. The rough mips, the irradiance cube and `EnvironmentMap.Sky`
keep the circumsolar glow but not the disc, because the direct light already gives its
highlight and its diffuse light; a disc there would count it twice and turn into specks in
the prefiltered mips. `reflection_sky.comp`, which fills a reflection probe capture's sky,
leaves it out for the same reason. The background reads `EnvironmentMap.Background`,
the prefilter's source cube, which holds the sky without the disc, and adds the disc per
pixel from `sunDisc`, so the disc stays sharp at any resolution and sinks behind the
horizon with the sun. What hazy surfaces, fog and particles fade into, `skyBehind()`, is
that same cube, since mip 0's disc would show through a distant hill as a hot spot for
bloom to spread. `SkyModel.Sun` holds a turbidity above zero to 1.7 to 10, the range
`SkySettings` takes.

The frame uniforms carry `skySun` (towards the sun, and the turbidity) and `sunDisc`
(its radiance, and the cosine of its radius). The renderer compares `SkyModel.Sun` with
what it last baked each frame and, on a change, marks the environment pending so the
frame records the update with the same bands, so moving the sun under a clear sky
updates it every frame without waiting. That doesn't bump the environment version: the lighting hashes that decide
when probes recapture already cover the turbidity, the lights and `LightAngle`. The uniforms
take `skySun` and `sunDisc` from that baked `SkySun`, not from the view being drawn, so a
frame drawn again without a baked sun keeps the sky's sun (see "Each frame's bakes").

The moon and the stars are drawn only in the background, per pixel in `lighting.frag`'s
nothing-drawn branch next to the disc, and never baked into the environment's cubes, so
they cost nothing in reflections or probes and changing them rebuilds nothing.
`SkyModel.Night` fills three frame uniforms after `airSun`: `moon` (towards it, and w = 1
when there is one), `moonRadiance` (`SkyModel.MoonRadiance` times `Atmosphere.SunTint` for
the moon's direction, so it reddens low and goes out below the horizon like the sun) and
`stars` (x the brightest star's peak, `SkyModel.StarBrightness` faded in by a smoothstep
on the sun's elevation from −`StarsAppear` to −`StarsFull`, and y the rotation). All
three are zero under a gradient sky, and reflection probe captures draw none of them; `HideStars` and
`RenderEffects.Stars` zero only x. `moonDisc()` in `sky.glsl` treats the moon as a ball
of radius `MOON_RADIUS`, which must match `SkyModel.MoonAngularRadius`, lit by `skySun`
with a little earthshine and three soft dark seas fixed to its face. `starLight()` turns
the direction about y, cuts the sky into a 120-per-unit grid of cells, and a hashed 4% of
cells hold one star kept off the cell's edges; each is a Gaussian at least 0.7 pixels
wide whose peak drops as it widens, so its total light, and so its look, holds as the
view zooms or moves. The pixel's width comes from the direction one pixel over, since
`fwidth` is undefined in a branch only some pixels take.

### Photographed skies

`Super.Cook/Cookers/SkyCooker.cs` turns an equirectangular `.hdr` into `SkyImageData`, a
data part: six rgba16f faces 256 texels across with every mip, laid out like
`cubeDirection` in `environment.comp` (`SkyImageData.FaceDirection`), with the picture's
middle towards −Z. Each face texel averages a 4 × 4 grid of bilinear reads of the picture.
Before that it finds the sun: the brightest texel, kept only if it is over 20 times the
picture's mean, and every texel within 5° of it that is over 10 times the mean. The
patch's light above the mean of the ring out to 7° becomes a disc as wide as the patch,
spread evenly over it (clamped to 65504 for half floats); its direction is the centre of
that light, and the patch is cut down to the ring's level. `SkyImageData.ReadSunDirection` reads only the
header, so `content.Sky` knows the sun's direction without loading the faces.

`EnvironmentSky` keeps each `CreateSkyImage` cube in its list of images with its sun and an XxHash64
of its texels, and frees them only when it is disposed. `SkyModel.Photographed` gives a
`SkySun` with turbidity 0, the sun turned by the rotation, its disc scaled by 2^exposure and
clamped to 30000, and the image, rotation and scale; `EnvironmentUniforms` writes these to
the Environment block's `image` (1, cos, sin, scale). The cube sits in binding 3 of every
cube shader's layout; while no image is set, `EnvironmentPrefilter` binds `_noImage`, a
one-texel black cube, so the layout never changes. Binding 4 holds the clouds' weather map,
which `SceneLighting` makes first, in a `CloudNoise`, and hands to `EnvironmentSky` (see "Clouds"
below). Swapping the image rewrites that
binding, so `EnvironmentSky.Follow` waits for the device to go idle first; turning or brightening it is an
ordinary sky change. `photographed()` turns the direction, reads the mip whose texels are
about as wide as the target's, and adds the disc only where `draw.disc` is 1, so the sun
shows in the sharp level and, through `lighting.frag`'s nothing-drawn branch, behind the
scene, but the direct light gives everything else. `EnvironmentHash`,
`Reflections.LightingHash` and `ProbeLightingKey` include the content hash or handle, the
rotation and the exposure, so the bakes and probes see a new picture.

### Height fog

`fog.glsl` holds the fog that `lighting.frag`, `transparent.frag` and `particle.frag`
apply after lighting, before the haze. The density is `d·exp(-k(y - h))`, so along a ray
between heights y₀ and y₁ over length L the optical depth has a closed form,
`d·L·(exp(-k(y₀ - h)) - exp(-k(y₁ - h)))/(k(y₁ - y₀))`. The code takes it from the lower end
y_low, as `d·exp(-k(y_low - h))·L·(1 - exp(-x))/x` with x = k|y₁ - y₀|, because the plain
difference breaks in floats: high above the fog the near term rounds to 0 and the far one
over the climb to infinity, and far below it both overflow, giving NaN either way. Here the
share `(1 - exp(-x))/x` stays in (0, 1], so the depth is at worst 0 or infinite. A ray
with x under 1e-4 is taken as level, `d·exp(-k(y_low - h))·L`, which is off by under 0.005%;
just above that, float rounding in `1 - exp(-x)` is off by up to about 0.06%. `Passes/Fog.cs` holds the same sum in C# (`Fog.Transmittance`) for the tests. A
surface keeps its light times the transmittance T and gains the fog's colour times 1 - T.
The light held apart for the subsurface blur is dimmed by T too. Glass adds the fog's
colour times its coverage, since what shows through it was already fogged when the opaque
scene was lit; particles add it before their premultiply. The fog's colour is
`skyBehind()` in the view direction lifted to the horizon, so no disc and no ground, plus
`SunScatter` times each sun's radiance times `pow(max(dot(view, sun), 0), 8)`. The sky
background itself gets none.

The frame uniforms carry `fog` (density, height, falloff, sun scatter). `Fog.Pack` zeroes
it with `RenderEffects.Fog` off and under water, and a density of 0 makes every shader skip
the fog. Light probe updates and reflection probe captures never apply fog
(`probe_capture.frag` and `reflection_capture.frag` have none). Light probes and reflection probes therefore capture clear air: fog belongs to the
view that looks through it, not to the light in the scene. That is why the fog is in neither
the light probes' lighting key nor `Reflections.LightingHash`, and changing it recaptures nothing.

Two limits follow from where the fog is drawn. Screen-space reflections read the previous
finished frame, which is already fogged, so a reflected surface gets its fog once on the way
to the mirror and again from the mirror to the camera: a little too much fog in reflections.
And since the sky background gets no plain fog, the sun's glow shows on geometry seen against the
sun but not on the open sky beside it, so a silhouette can sit brighter than the sky around it.
With the volumetric fog on, the sky does get the volume's light, so this only shows past
`VolumetricDistance`.

### Volumetric fog

Near the camera the height fog is worked out in a froxel grid instead of in closed form.
`Passes/VolumetricFog.cs` holds the grid's size and what the frame uniforms get, and
`Vulkan/VolumetricFogVolume.cs` the GPU side. The grid has one cell per c×c scene pixels
(after render scale, rounded up) and S slices, where c is `Renderer.Settings.VolumetricFogCellSize`
(4 to 32, 8 by default) and S is `Renderer.Settings.VolumetricFogSlices` (16 to 128, 64 by default).
Slice boundary i lies at view depth `n·(f/n)^(i/S)`, where f is `VolumetricDistance` and n, where the exponential split
starts, is the smaller of 1 m and f/2. Cell 0 runs from the camera to boundary 1 and every
other cell from its boundary to the next. So the first cell is one deep block, 0 to about
1.06 m at the default reach of 48 and 64 slices, and past it the slices are thin and grow with distance:
about 6 cm just past 1 m and about 2.8 m at 48 m. Fog within a metre of the eye is too thin
to show any detail, and the first cell's light is faded in linearly from the camera (see
`fogInFront()` below), so it is one cell rather than several. The frame uniforms carry `volumetric` (reach, n, anisotropy, and 1 when last frame's
volume can be used), right after `curve`, and then `volumetricGrid` (S, c, the number of
fog volumes). The shaders read S from there; the cell size reaches them only through the images' size. `VolumetricFog.Pack` zeroes it, which makes every
shader take the plain path untouched, with `RenderEffects.VolumetricFog` off, a distance of 0,
while a probe is captured, and when there is nothing to draw: neither a scene
fog with density (and `RenderEffects.Fog` on) nor a fog volume (and `RenderEffects.FogVolumes` on).
Under water (see "Under water" below) the reach is `UnderwaterSettings.ShaftDistance` instead
of `VolumetricDistance`, and the volume is drawn with or without fog, since it holds the water.

Three rgba16f 3D images, about 35 MB at 1600×900, stay in the general layout for good. They
are made the first time a frame draws the fog, at the scene's size, and remade with it, or,
after a device wait, when the cell size or slice count changes, which drops the history.
Turning `RenderEffects.VolumetricFog` off, or both `RenderEffects.Fog` and
`RenderEffects.FogVolumes`, frees them after a device wait, and turning one on again makes
them anew with no history. Without them binding 8 of
the frame group holds a 1×1×1 texel of (0, 0, 0, 1), which lets everything through. Two passes run after the shadow maps and the cluster lists, before
the lighting pass, and the shadow maps' barriers list the compute stage among their readers.
`GpuTimer` reports the two together as "Volumetric fog", and the light lists before them as
"Light clusters". At 1600×900 they take about 0.16 ms in the Courtyard. In the Crypt at
1920×1080, with its floor mist and live probes, they take about 1.3 ms, of which about 0.5 ms
is the probe light (0.8 ms with `RenderEffects.LightProbes` off), because its many lights make
the inject pass work harder. The cost grows with the cell count, so a larger `Graphics.Atmosphere.VolumetricFogCellSize`
or fewer `VolumetricFogSlices` is the first thing to try when the fog is slow, and with the number of
fog volumes, as each cell sums every one.

`volumetric_inject.comp` writes one of two injected volumes and samples the other as
history. For each cell it finds the view ray through the cell's centre from
`inverseViewProjection` (two points unprojected, so a parallel view works too) and picks
a depth inside the cell from a 3-bit reversed counter of `frameNumber`, the base-2 van der
Corput sequence of 8, so a fixed frame number gives the same points. It stores the
extinction σ in alpha, per metre, and in rgb the light scattered towards the camera per
metre, σ_s·L. σ is the height fog's `fogDensity()` plus each fog volume's density there
(see "Fog volumes" below), and σ_s is the same sum with each volume's density times its
colour, so height fog scatters what it stops and a coloured volume stops every colour but
scatters only its own. When σ is 0 the cell skips the lights. L is
the ambient `fogAmbient()`, plus each sun's
radiance times one tap of its shadow cascade times the Henyey-Greenstein phase of the angle
between the view ray and the sun, plus each point and spot light from the cell's cluster
times `localLightReaching()`, one tap of its shadow tile (`localShadowInAir`), its
`Volumetric` strength (`fade.z` in `light_data.glsl`) and the phase. The sun's shadow in air
fades out with distance as the surfaces' does. `fogAmbient()` is `probeAirLight()` from
`probes.glsl`, the probe sum with its `air` flag set: each probe's irradiance is the mean of
facing up and facing down, which is E/π, so it reads the radiance of an even sky, and the air
scatters the same every way, so no 1/π is needed. Air has no surface, so the flag also drops
the sum's facing weight and its push along the normal, which halves the atlas reads. The soft
light changes little across a few cells, since the probes are a metre or more apart, so each
invocation of the inject pass lights a block of 2×2 cells (`BLOCK`, matched by `InjectBlock` in
`VolumetricFogVolume`, which dispatches groups of 16×16 cells) and finds the ambient once for
them, on the block's middle ray at the first cell's depth that has air to light. Together these
took the probe light in the Crypt from about 2.9 ms to about 0.5 ms at 1920×1080.
It reads the probe atlases at set 1 bindings 11 and 12 (`PROBE_ATLAS_SET 1`), when the
frame has a probe volume or cascades. Where no probe answers, it falls back to the
sky light `fogSkyLight()` (the plain fog's colour without its sun glow). The probe
counts are zero while a probe is captured, so the fallback covers that too, though the
fog is off then anyway. Cells that straddle a wall take light from probes on both sides,
so fog touching a closed room's wall leaks a cell's width of the outside light. Then the cell's world point is projected
with `previousViewProjection`; if it lands on screen and inside last frame's slices, the
history at that spot is blended in at 90%. Off screen, outside the slices, or on the
first frame after the fog was skipped, the new value stands alone.

`volumetric_integrate.comp` walks each column front to back. A cell's length in metres
is its depth span times the length of the ray's per-unit-depth step, its transmittance
`exp(-σ·L)`, and it adds `kept·rgb·(1 - T)/σ`, the cell's scattered light summed through
its own depth, or `kept·rgb·L` when σ is below 1e-6. For height fog, where rgb is σ times
the light, that is the plain fog's rule of colour times what is hidden. Texel i of the
result holds the light in front of, and the transmittance to, the far side of cell i.

#### Under water

Under water the volume holds the water near the camera, and the shafts of light that
`water.glsl` used to march per pixel are cells of it, so the sun's shadow cuts them. The
height fog's uniforms are zeroed under water, so σ is only the fog volumes'. Inject adds
`waterInScatter()` to every cell's rgb whatever σ is: the water's own light,
`waterAbsorption·waterColor(towards)`, which summed through the water gives the closed
form's tint, and with `ShaftStrength` above 0 and a light, the shafts, `ShaftStrength` times
the caustic pattern at `SHAFT_PATTERN_SCALE` traced up to the surface, one tap of the sun's
shadow in air, `0.5 + 0.5·dot(towards, l)` and `waterAbsorbed()` over the way down, in
the shallow colour. Integrate keeps a transmittance per channel for its running light,
with σ plus the water's absorption, since the water stops red, green and blue apart, but
stores in a only the fog volumes' share, `exp(-Σσ·L)`, as readers work the water's own share
out from the distance.

`throughWater()` reads the volume at the point and returns
`near.rgb + near.a·(color·kept + waterColor·(keptAtReach - kept))`, where kept is
`waterAbsorbed()` over the whole distance and keptAtReach over the part of it inside the
reach, so past the reach the closed form's tint carries on from where the volume ends. Inside
it keptAtReach equals kept and only the volume's light is added. With the volume off it is
the closed form as before, with no shafts. `fogInFront()` takes the plain path under water,
which is clear, so glass and particles keep their old look; particles still leave out the
shafts, which would be added once per puff. With `ShaftStrength` at 0, the Reef's water
matches the closed form to within one level of 255 in every part of the frame.

#### Fog volumes

`view.Effects.FogVolume` keeps up to 64 `FogVolumeDraw`s a frame in `FrameView.Extras.FogVolumes`, and
`FogVolumePack` packs them into 128-byte std430 `GpuFogVolume`s: the inverse transform, the
colour and density, the shape, edge fade, noise and 1/noise size, the wind with the radius
of a sphere round the centre that holds the shape (√3/2 times the longest axis), and the
centre. Set 1 of the fog passes holds them at binding 5, in one buffer the CPU writes per
descriptor set (see "Buffers the CPU writes every frame"). The set a frame binds alternates with each frame that draws the fog, so the
frame that last read a buffer is at least two fog frames back and its fence has been waited
on before the renderer writes it again. `volumetricGrid.z` is the count.

`fog_volumes.glsl`'s `fogVolumeDensity()` skips a volume whose bounding sphere doesn't hold
the point, moves the point into the unit shape and finds how far in it is, 0 on the surface
and 1 at the middle: `1 - 2·max|p|` for the box, `1 - 2·|p|` for the ellipsoid, the smaller
of `1 - 2·|p.xz|` and `1 - 2·|p.y|` for the cylinder, and for the cone the radius
`0.5·(0.5 - y)` in place of 0.5. Outside is below 0. The density rises linearly over the
edge fade, and with noise it is multiplied by `mix(1, n, noise)`, where n is three octaves of
gradient noise at `(p - centre - wind·time)/noiseSize`, in world metres, pushed apart with
`smoothstep(0.25, 0.75)`. `FogVolumePack.Density()` is the same in C# without the noise, for
the tests.

`fog.glsl`'s `fogInFront()` replaces the old transmittance and fog light in
`lighting.frag`, `transparent.frag` and `particle.frag`. With no volume it is the plain fog
exactly. Inside the reach it reads the integrated volume trilinearly at the surface's
screen position and depth; in the first cell it fades linearly from nothing at the camera.
Past the reach it adds the plain fog from the volume's far edge to the surface,
`inside.rgb + inside.a·plain`, with transmittance `inside.a·T`. `fogOverSky()` does the
same for the sky background at the reach, so shafts show against the sky.

The grid is coarse, so the limits are those of froxel fog. Light bleeds a cell, 8 pixels,
across silhouettes, and a thin shaft narrower than a cell blurs into its neighbours. The
history makes a moving light or a fast camera smear for a few frames. Inside the volume
the sun's glow comes from the phase function, not `SunScatter`, so its shape changes at the
reach unless the two roughly agree.

### Clouds

The clouds follow Schneider's Horizon Zero Dawn talk (2015) and Nubis (2017): a layer of cumulus
over a curved planet, shaped from tiling noise and a weather map, marched at a fraction of the
screen's size and filled out over frames. Their light is Beer's law with a two-lobed
Henyey-Greenstein phase, Wrenninge's octaves of multiple scattering ("Oz: The Great and
Volumetric", 2013) and Hillaire's energy-conserving step (Frostbite, 2016). The user guide is
"Clouds" in rendering.md.

`CloudModel` decides everything on the CPU. `Tier` gives 0 (no clouds) unless the sky is physical
(`SkyModel.Physical`: a turbidity and no photograph), `Weather.Clouds` has some (`Any`: coverage or
cirrus) and `RenderEffects.Clouds` is on; then 1, a flat layer, with `RenderEffects.VolumetricClouds`
off, and 2, the march, with it on. `KeyLight` picks the light on them: the sun while it is above
`SunSets` (the sine of -0.05) or there is no moon, then the light aimed at the moon (`SkyModel.IsMoon`),
or none, when only the sky lights them. `Pack` fills the frame block's `FrameCloudBlock`: the rays
relative to the camera and last frame's matrix for the reprojection, the shape (coverage, density,
base, depth), the light, and where the camera stands in each noise texture once the wind has carried
it. `Drifted` works that out in doubles and wraps it to the texture's period, so a game that runs for
months keeps its precision; the cirrus drifts at twice the wind and the detail noise adds a churn of
its own, so edges move even in still air.

On the GPU, `CloudStage` keeps the clouds' resources and decides each frame whether they are drawn:
`CloudNoise` holds the noise textures, `CloudTargets` the shadow map, the march, the picture and its
two histories at one size, and `CloudPasses` the three compute passes and their groups, which run on
the GPU layer (see "GPU layer").
`KeepTargets` makes or frees the targets before a frame is recorded, so a resize remakes them there
too.

#### Noise

`cloud_noise.glsl` holds periodic gradient and cellular noise hashed with PCG3D (Jarzynski and Olano,
JCGT 2020), and `cloud_noise.comp` bakes it into three textures, each tiling across a period of the
ground that `CloudModel` matches: a 128³ shape texture over 6000 m (a gradient noise carved by
cellular noise into heaps, and three finer cellular octaves), a 32³ detail texture over 500 m to fray
the edges, and a 512² weather map over 40960 m that says where the clouds gather and holds the
cirrus's streaks, read four times finer. The weather map, 2 MB, is made with `CloudNoise`, before the sky, since the
sky captures read it whether or not the clouds are drawn yet; the shape and detail are made the first
time a frame draws clouds, with the targets, and kept from then on: a sky that clears and clouds over
again, as a look easing in and out does, never waits for the device. Only a new size makes the targets
again, and only while the clouds are drawn. While they're off the frame block says so (`CloudLight.w`
0, `CloudShadow.w` -1) and the flare's visibility pass takes a flag, so nothing reads the last clouds
left in the kept picture.

#### The march

`cloud_march.comp` runs at a quarter of the screen's width and height, on one pixel of each 2×2 of
the half-size picture per frame (`CloudFrame.x` turns through the four). Its rays are spread over
the picture's own size, from `CloudLean.zw`, since the picture rounds an odd scene up and so isn't
always twice the march's size. Each ray finds where it
enters and leaves the shell between the base and the top (`cloud_layer.glsl`, worked out from the
difference of heights so the planet's radius doesn't swamp single precision), from below, above or
inside, and takes `Steps` (64) steps straight up and up to 128 across, out to 80 km, with a jittered
start. A step first reads the shape alone and reads the detail only where there is cloud; past 10 km
the detail fades out, since it would only shimmer. Each sample's light is the sun through
`cloudDepthTowardsLight` (a few lengthening steps towards the light, the far ones without detail),
the scattering octaves and a powder term that darkens the edges facing the light, plus the sky around
it from the physical sky's sky-view table, darker at the bottoms. The march stops once less than 1%
shows through. It also keeps the light-weighted mean distance, and the air between the camera and the
clouds hazes them over that distance with the sky's extinction at the ground times `AirThinning`, so
far clouds melt into the horizon. On tier 1 a single layer at `FLAT_FRACTION` (0.15) of the way up
stands in for the march: one density sample, lit the same way, with a thickness from the layer's depth.
The cirrus is a sheet at 8000 m, behind the cumulus, on both tiers.

`cloud_resolve.comp` fills the half-size picture. The pixel marched this frame keeps half the fresh
value (`FRESH`) against last frame's; the other three take last frame's, reprojected where the
clouds were (a ray that met no cloud is taken as 1000 km off, so only turning moves it) and clamped
to the colours the march found around them, so they follow the view without smearing. Without a
usable history they take the march blended between its texels. The picture is written twice, once
for this frame's readers and once as the next frame's history. rgb is the clouds' light and a how
much of what lies behind shows through.

The frame group holds the shadow map at binding 14 and the picture at binding 15; until the clouds are
drawn both are stand-in texels that let all the light through. `lighting.frag`'s `underClouds()`
puts the picture over the sky, and over a surface farther than where its ray enters the layer, so
mountains standing in the clouds are hidden by them. `GpuTimer` reports the shadow, march and resolve
together as "Clouds"; at 1920×1080 in Hamlet the march costs about a tenth of a High frame and the
flat layer about a twentieth of a Medium frame.

#### Shadows

`cloud_shadow.comp` draws a 512² map round the camera, ±5000 m, of how much of the key light reaches
the ground through ten steps of the layer towards it, never less than 8%, since light the clouds
scatter forwards still gets through. `Pack` snaps its centre to a texel so it doesn't crawl as the
camera moves. `cloudShadowAt()` in `cloud_shadow.glsl` projects a point along the light to the
ground and reads it, for the light in `CloudShadow.w` only (-1 when `RenderEffects.CloudShadows` is
off, the coverage is 0 or there is no key light), and fades towards the clouds' average at the map's
edge so distant hills don't show its border. `water.glsl`'s sun radiance multiplies by it, which
reaches the lighting pass and the particles, and `volumetric_inject.comp` multiplies each sun's
shadow in air by it, so the fog's shafts fall between the clouds.

#### In the sky captures

The environment's captures can't afford the march, so `environment.comp`'s `overClouds()` draws the
cirrus and a single flat layer from the weather map's puffs, lit with the same `cloud_light.glsl`, on
reflections mip 0 and the `Sky` cube (`Clouds = 1`). The `Sky` cube feeds the soft light, so an
overcast sky greys and dims what it lights. The background leaves them out, since the lighting pass
draws the real ones over it, and the source cube does too, so the rough reflections have no clouds.
`CloudModel.Capture` gives the captures their clouds: none when the tier is 0, the light divided by
the environment's intensity, since the captures are scaled by it later, and the weather position
snapped to `CaptureStep` (250 m), so the wind moves the captures on in steps, about every half minute
at a fair breeze, rather than redrawing them every frame. `EnvironmentSky` hashes the view's clouds
whether or not they are drawn, so switching them off doesn't make a bake stale.

## Reflections

A reflection comes from the most accurate source that can answer. First, a ray walks
through the depth buffer (screen-space reflection) and reads what it hits from the
previous finished frame. Slightly rough surfaces tilt the ray at random per pixel and
per frame, and temporal anti-aliasing averages that into a blur. Rays that leave the
screen fall back to a reflection probe, and without a probe to the studio.

The rays are traced in a pass of their own, `reflections.frag`, between the occlusion
blur and the lighting, which `GpuTimer` reports as "Reflections". It writes
`GBuffer.Traced` (RGBA16F): the colour each ray found, with alpha how far to trust it,
or -1 where the surface is too rough to trace or nothing was drawn. `lighting.frag`
reads it at set 1 binding 15 and blends it over the probe's reflection as before.
`screen_trace.glsl` holds what the two shaders share: `traceStrength`, which says
whether a surface is traced at all, and which pixel of a block is traced this frame.

At `ReflectionResolution.Half`, the default, the target is half the scene's size each
way, rounded up, and each of its texels traces one pixel of a 2 × 2 block: the corner
`tracedCorner()` picks from the frame number, which goes round all four in four frames.
The traced pixel uses its own depth, normal and random numbers, so over four frames
every pixel gets exactly the ray it would have traced at `Full`. The lighting gives a
pixel the four traced pixels round it, weighted by how near they are, how close their
depth is (`TRACED_DEPTH_FALLOFF`) and how far their normal agrees (`TRACED_NORMAL_POWER`),
so a reflection doesn't leak across an edge. Rays that found nothing lower the trust
without darkening the colour. At `Full` the target is the scene's size and each pixel
reads its own texel. The lighting tells the two apart by comparing the target's size
with the depth buffer's, and a change of `Renderer.Settings.ReflectionResolution` rebuilds the
targets as a change of render scale does.

`LightingStage.RecordReflections` (`src/Rendition/LightingStage.cs`) leaves the pass out when nothing would be traced: with
`RenderEffects.Reflections` or `Specular` off, or with no last frame to read. It still moves the target to a readable layout, since the
lighting binds it, and `traceStrength` is 0 in the same cases, so it is never read.

A probe is a cube map captured from one spot inside a frame, then blurred per roughness
step. Each probe has a box for the space it describes, and a reflected ray runs on to that
box before the lookup, so reflections line up with where they really land instead of
sliding as the camera moves. The sample's probe sits inside the car, and sees out through
the backs of its one-sided faces, which captures cull. The lookup lives in `reflection_probes.glsl` (`probeReflection`), shared by
`lighting.frag` and `transparent.frag`, so glass reflects the probes the same way lit
surfaces do; the glass pass binds the probe cube array at set 2, binding 4. Glass sees no
screen-space reflection.

The probes live in one cube map array (`ProbeCubes`), RGBA16F with 128 × 128 faces
and six mips, about 1 MB a probe. `ReflectionProbes` keeps which probe each cube holds, a
line of probes waiting for a capture, and the blur. `Renderer.Reflections.Add` takes a
cube and puts the probe at the back of the line; `Reflections.Update` puts it in line
again with a new placement, keeping its place if it's already waiting. The array starts with
room for 8 and doubles, up to 64 (`ReflectionProbeOrder.MaxProbes`), when a probe is added
with no cube free. Growing waits for the GPU, copies every cube into the bigger array with the layer's
`CommandList.Copy`, a mip at a time, so each probe keeps its place, and the renderer makes the lighting group and glass's environment group again with
the new view. A probe keeps its cube until `Reflections.Remove` frees it for the next one
added, so removing one leaves the rest as they are, and `Reflections.Clear` frees them all.

Each frame captures at most one probe, the one at the front of the line, and nothing waits
for the GPU. `FrameReflectionCapture.Plan` takes it before the uniforms are written and has
`ReflectionCapturePass.Plan` keep the draws within 100 m (`ReflectionCapturePass.Reach`) that
`ProbeCapturePass.Captures` allows, and plan a sun shadow map of its own: a 1024² `ProbeSunShadow`
centred on the probe's box, reaching twice its half-diagonal, whose matrix goes to
`FrameUniforms.SunBlock.ReflectionSunMatrix`. `FrameReflectionCapture.Record` runs after the light probes'
update, inside the frame's command buffer. It draws the map, then the scene round the probe
into the six faces of a 128² capture cube, as the light probes' capture does: the shared
`ProbeCapturePass.CapturePipelines` and `CubeCapture`, in one multiview pass or a pass a face,
but culled one-sided pipelines and `reflection_capture.frag`. That shader lights each surface
with `probeDirectLight` from `probe_light.glsl` (the suns through the capture's map, every local
light through `localShadowInAir`) over pi, plus `softLight` from `soft_light.glsl`, which the
lighting pass uses too: the bake's probes, the live light probes, then the sky. A metal takes
its colour times the soft light. Texels nothing covered keep alpha 0, and
`reflection_sky.comp` fills them with the sky behind them, as the lighting pass draws it
without the sun's disc. `MipDraws` then halves the capture into a full chain of eight mips.
`ReflectionProbes.RecordFilter` blurs it into the probe's six mips with `ReflectionFilter`, which runs `reflection_probe.comp`:
64 GGX samples a texel, each read from the capture's mip whose texels cover about as much of
the sphere as the sample stands for (filtered importance sampling, Křivánek and Colbert,
2008), so the rough levels are smooth without hundreds of reads. The blur runs through the GPU
layer, with a bind group for each mip of each probe's cube, made the first time it is filtered
and again when the cubes grow: growing frees the old views, and a new one can get a freed one's handle, so the filter forgets every group's views then rather than trusting the handles to differ. The layer's barriers wait for earlier frames' reads of the
cube before the blur writes it, and the frame's own lighting waits for the blur, so the frame
shows the new picture. The probe's
placement is stored then, so a probe shows from the frame of its first capture. A frame that
throws between planning and recording puts the probe back at the front (`PutBack`).
`Reflections.CapturesDrawn` and `GpuWaits.WaitIdleCount` (`VulkanContext.Waits`) let tests and `--profile` check
that captures happen without stopping, and the GPU timer shows the capture and blur as the
"Reflection probes" pass, after "Light probes".

Each frame `ReflectionProbeOrder` picks the probes whose box the view can see and sorts
them: higher `ReflectionProbe.Priority` first, then the smaller box, then the lower cube,
so a room's probe goes before the yard's round it. It writes them in that order to the
frame's probe buffer (frame group binding 13, `GpuReflectionProbe`, whose `BoxMin.w` is the
probe's cube in the array), and the depths their boxes span widen the clusters' slices
(`LocalLights.Prepare`'s `cover`). `cluster.comp` then marks, in two words a cluster, the
probes whose box touches the cluster's piece of the view, boxed in the world. The clusters
are built whenever there are local lights or probes in view. `probeReflection` walks the
pixel's cluster's bits from the lowest, which is the probe trusted most, and blends at
most four (`BLENDED_PROBES`): each takes what the ones before it left, fading out over its
`blend` towards its box's sides, and the studio fills what's left.

`Renderer.Reflections.LightingHash` sums up what lights every probe's picture: the light probes'
`RendererReflections.ProbeLightingKey` (the suns, the environment's version and intensity, the clear sky, whether
sun shadows are drawn, and the `SunShadows`, `Materials`, `LightShadows`, `Emissive` and
`Underwater` switches), the `LocalLights` and `EnvironmentLight` switches, the light probe box,
whether the light probes are in use and have settled at least once since their storage was
made, and the bakes drawn and whether one is still fading in (see "Each frame's bakes"). A
probe captured while the light probes fill in is redone once they first settle. The live
`ProbesSettled` isn't used, because it turns false whenever the camera crosses a cell of the two
finest cascades or a light changes. `RendererReflections.LightsHash` adds, per probe, the point
and spot lights that reach its box: their keys, ranges, cones and shadow switches. Their colours
and positions are left out, so a flickering candle or a swinging lantern, which moved 0.6 m and
crossed any grid fine enough to matter, doesn't keep probes busy. The camera and the view's
shadow settings are out of both, since a capture frames the sun on its own box.

Super places probes with `view.Indirect.ReflectionProbe`. `ReflectionProbeUpdater.Update`, before
each frame's `Render`, asks `ReflectionProbeSchedule.ShouldCapture` about each key: a new key, or
a request that differs from the last one asked for (moved, a new box, version or update mode),
always asks; then `ProbeUpdate.OnChange` asks when the two hashes combined differ from the last,
`OnRequest` never, and `Always` whenever the renderer isn't still waiting to draw its last
capture, so every `Always` probe takes its turn in the line. It adds new keys and updates the
rest, and only then tells the schedule with `Asked`, so a call that throws leaves the two in
step. A key missing from a frame is removed alone, and the rest keep their pictures. With the
`Reflections` switch off Super wants no probes, so it removes them and glass falls back to the
studio cube. A screenshot renders one more frame per probe after the light probes settle, since
each waits in line at most once.

### Planar reflections

`PlanarStage` (`src/Rendition/PlanarStage.cs`) draws the scene a second time from the camera
mirrored in one level plane, and the lighting pass lays that picture over the traced reflection
on surfaces that lie in the plane. `PlanarStage.PlaneHeight` picks the plane:
`FrameExtras.ReflectionPlane` when the frame has one, else the puddles' level while
`RenderEffects.Puddles` is on, and none at all with `RenderEffects.PlanarReflections` off. Super
fills `FrameExtras.ReflectionPlane` from `view.Surroundings.ReflectionPlane`, which the newest
`MirrorPlane` component sets.

`MirrorView.TryMake` (`src/Rendition/MirrorView.cs`) builds the mirror's matrices from the
camera's. The view is the camera's view times the reflection in the plane, and a flip of x
afterwards keeps the triangles' winding, so the ordinary culled pipelines draw it. The near
plane is then swapped for the mirror plane itself with Lengyel's oblique clip (Lengyel,
"Oblique View Frustum Depth Projection and Clipping", 2005), in reversed-Z, so nothing below the
water is drawn and no clip plane is needed in the shaders. Leaning the near plane squeezes depth,
so the z row is scaled to keep the plane's farthest corner of the view in front of the far plane
(`DepthReach`, 0.999). Under an orthographic camera w is 1 everywhere and the view ends at its far
plane, so depth falls with height alone and the z row is scaled to the highest of the eight corners of the box it
sees instead (`Highest`). The camera must stand at least `MirrorView.LowestCamera`, 1 cm, above the
plane, or the frame has no mirror; level with it, the oblique plane would hold the eye.

The picture, `MirrorTargets`, is half the scene's size each way, in two layers of one
`R16G16B16A16_SFLOAT` array with up to seven mips (`MaxMips`), and a depth buffer.
`MirrorPipeline` draws into it through `SceneDraws.Record`: `mirror.vert` places the camera's
own draws, with their skinning, swimming and wind, and `mirror.frag` lights them as a reflection probe's
capture does: `probe_light.glsl` for the suns, through the frame's own cascades in one
comparison, and the local lights, then `soft_light.glsl`. The light leaves each point towards
the mirrored eye, which is where the real camera sees it from through the plane. Layer 0 takes
the colour with a coverage of 1, and layer 1 how high the surface stands over the plane; both
are cleared to 0. `MipDraws`, which the glass pass's copy of the picture shares, then
halves both layers down the chain, so each mip holds the coverage-weighted average of what was
drawn. `FrameDrawPicker.SelectMirror` picks the draws with the mirrored view's frustum and
level of detail, and the mirror's set (set 2) holds the light probes' atlases, the sun's
cascades and the environment's irradiance, made as a layer group by `LitCaptureGroup`, which
`ReflectionCapturePass` shares. `GpuTimer` reports it as "Planar reflection", after
"Reflection probes". While no frame wants a mirror, `KeepTargets` shrinks the picture to one
texel, and each change of size waits for the GPU once.

`planarReflection` in `lighting.frag` reads the picture at set 1 binding 18. A surface takes it
within `PLANAR_NEAR` (1 cm) of the plane, fading out by `PLANAR_FAR` (5 cm), facing up and with
roughness under 0.8, and it fades towards the picture's edges. The point is projected with the
mirror's view-projection; a bumpy normal moves it by the difference between its reflected ray
and the flat plane's, times `PLANAR_BEND`. The blur works the way contact hardening does for a
soft shadow: a ray spreads by about the GGX alpha (roughness squared) for each metre it goes,
and it goes as far past the plane as the thing it meets stands above it, so the spread on the
mirror's picture is `w · alpha · h / (h + c)`, where `h` is that height, `c` the camera's height
above the plane and `w` the picture's pixels per unit of tangent. An orthographic camera's rays are parallel, so
the spread is `w · alpha · h` with `w` the picture's pixels per metre; `PlanarStage.Write` marks it by writing -1 for
`c`. That picks the mip. The height
is read from layer 1 at a mip as wide as the widest blur could reach, so a point beside a post,
where nothing was drawn, still blurs it over; then read again only as wide as the blur that gave,
so the post's foot comes back sharp. The colour is divided by its coverage, and by the
environment's intensity, since the lighting multiplies every reflection by it again. The
reflection is mixed over the traced one by its weight times the coverage, and over the clear
coat's reflection too, at the base roughness.

What the mirror leaves out: grass, the marched clouds, glass, particles, decals and fog, since
they draw in passes of their own after the lighting, and every pass after the lighting, such as
ambient occlusion, bloom, depth of field and paint. Its surfaces are lit without their shine and
without the traced, probe or planar reflections, and the sky behind them is left as coverage 0,
so the probes and the traced reflection fill it. Ghosts and dithered fades are drawn solid.
`PlanarReflectionGpuTests` checks that a glowing panel above the camera's view shows in a smooth
floor only with the switch on, and that a post on a rough floor reflects narrow at its foot and
spread further from it.

## Light probes

Light probes give bounced diffuse light, in the way of DDGI (Majercik et al., 2019), updated
by tracing rays where the GPU can and by rasterising where it can't. The renderer keeps four cascades of probes round
the camera (`ProbeCascades`, below) with no setup, and `FrameView.LightProbes` can add a box
and a spacing of its own, a fixed grid that `ProbeGrid` lays out, x fastest, and that wins where
it reaches. `ProbeVolume` owns two
atlases of octahedral tiles (`ProbeVolumeAtlases`, with the staging slots), the faces a batch is drawn
into (`ProbeFaces`) and the fold, blend and invalidate passes (`ProbeVolumePasses`). The irradiance atlas (RGBA16F) has an 8×8 tile per probe and the
depth atlas (RG16F, RGBA16F on the web, see "Bind groups on the web") a 16×16 one, each with a one-texel border copied from across the
octahedral map's edges, so bilinear filtering wraps round. Both stay in the `General` layout,
written by compute and read by the lighting pass, and start black.

Each atlas is a 2D array of five layers: layers 0 to 3 hold the four `ProbeCascades` cascades,
finest first, and layer 4 holds the fixed grid. A probe's slot is its tile in its layer, row by
row. A layer is as many tiles square as fit the larger of a cascade (counts x × y × z) and 4,096
fixed-grid probes: 64 × 64 tiles at `ProbeQuality.Low`, 84 × 83 at `Medium` and 128 × 128 at
`High`. Both atlases and all five layers take about
43 MB at Low, 73 MB at Medium and 172 MB at High, against 8.6 MB for the single fixed-grid atlas
before. `EnsureStorage(quality)` makes them on the first frame with the probes on, and again,
cleared, after `Renderer.Settings.ProbeQuality` (High by default, set from `Graphics.Lighting.ProbeQuality`) changes; `Release()` frees them when
`RenderEffects.LightProbes` is switched off. Each of the three waits for the device once, in
`SceneLighting.KeepProbeStorage` (through `LightProbes.Ensure` and `Release`, `src/Rendition/LightProbes.cs`) before the frame's fence. With the switch off nothing else is allocated
and nothing is recorded, and switching it back on starts every probe uncaptured.

A probe's irradiance alpha is its valid flag: 1 once it has been captured, 0 while it is still
cleared. The lookup multiplies each probe's trilinear weight by it, so a probe never captured
counts for nothing rather than for black, and `ProbeGrid.Weight` takes the same `captured`.

An update draws a probe's six faces at 16² with `ProbeCapturePass`, into the probe's slot of
`ProbeVolume.Faces` (a `ProbeFaces`), through the GPU layer's `CubeCapture`. Where the device has
multiview, one pass a probe draws all six faces at once, with view mask `0x3F` and
`probe_capture.vert`, `gl_ViewIndex` picking the face. Without it, as in the browser, every face
of the frame's batch is drawn in one pass into `ProbeFaces.Atlas`, a texture with a row of six
faces a slot, each face its own viewport, with `probe_capture_face.vert`, the probe constant's w
picking the face. After the pass `ProbeFaces.CopyFromAtlas` copies each face into its layer, so
the fold reads the same layers either way. A pass a face was 192 passes a frame at High's 32
probes, and their beginning and ending cost the browser about 3 ms. Both vertex shaders share
`probe_capture.glsl`. Each face is a 90° reversed-Z
projection with no far plane and a near plane of 1 mm (`CAPTURE_NEAR`), so a probe a few
centimetres from a wall still sees the wall rather than through it; the depth is 32-bit float,
which keeps the same relative precision whatever the near plane. It is forward shading in one pass,
`probe_capture.vert` and `probe_capture.frag`, with no G-buffer. Each surface sends on the light
`probeRadiance` in `probe_light.glsl` gives it: `albedo * (direct / π + bounce) + emissive`, where
direct is the suns plus every point and spot light of the frame in range (cone included), and
bounce is `probeIrradiance` at the surface, the light the probes already hold, which gives the
second and later bounces over successive updates. The shadow-casting sun's visibility comes from
`ProbeSunShadow`, and a local light's from its own tile in the frame's shadow atlas when it has
one, so the update is recorded after the tile atlas; a light without a tile is unblocked. Alpha
holds the distance to the probe. Every draw is two-sided, and a back face writes black at a
negative distance; where nothing is drawn the clear colour marks the sky. No reflections, coat,
fog, occlusion or transparency are drawn, as probes keep only soft diffuse light. Under water a
sun's light is dimmed by `waterAbsorbed` over its way down from the surface, as in the lighting
pass, from `water_absorption.glsl`, which a compute shader can include where `water.glsl` can't;
the moving caustics are left out, since a probe takes many frames to fill in.

`ProbeCapturePass.Prepare` picks each probe's draws on the CPU: a draw whose bounds are more than
16 spacings of the probe's cascade away is left out, and so are ghosts, skinned and swimming
draws, empty draws and anything see-through, since they move on their own or would spoil the
alpha. Wind is drawn at rest. A draw with no bounds (no `Detail`) is never culled. Each draw is
drawn at the simplest of its versions that strays by at most `CubeCapture.DetailError` (1)
texel of a 16² face from the probe, divided by `MeshDetailScale` like the camera's limit, and
`LevelPick` picks it from the distance to the draw's ball. `CubeCapture.Gather` lists every
capturable draw and its versions once a frame, and `Keep` picks per probe. Most of a probe's
view is far away, so most draws fall to their simplest version. The instances
go into the frame's instance buffer, which is sized for them first. It takes the batch's probes in
order until their draws reach `MaxTrianglesPerFrame` (8 million, counted once per probe, not per
face) or `MaxDrawsPerFrame` (6,000 instanced draws, as `CubeCapture.Batches` groups them,
where a draw into one face without multiview counts six times; the first probe is always taken), and the renderer cuts the batch there, so the rest stay
as they were in the scheduler for a later frame. Thirty-two probes round Courtyard's 830,000
triangles lost the device without the first. Without the second, Archer's 32 probes made 120,000
draws a frame in the browser, which spent 8.7 s of .NET time on them under the interpreter.

`ProbeSunShadow` is one parallel 2048² map of the shadow-casting sun, centred on the camera and
wide enough for the coarsest cascade, since the frame's own cascades are fitted to the view and
miss probes behind the camera. It is drawn through the shadow pass's pipelines only when the
sun turns, when the camera has moved an eighth of its width, or every 240 frames, so moved
things show up; each costs one shadow draw in that frame, the same work as the main shadow pass.
Like the capture it leaves out ghosts and skinned and swimming draws, as `TraceScene.Collect`
does, and draws what sways in the wind at rest (`Still` in the `SceneDrawOptions` it hands `ShadowPass.RecordInto`), so a probe
updated long ago never keeps the shadow of a pose that has gone. It leaves out see-through draws
too (`ProbeSunShadow.Casts`), as traced shadow rays pass glass, so neither path's probes see a
pane's shadow from the sun.

`probe_fold.comp` then reduces each face 2×2 into shared memory and
works out both tiles in one dispatch: irradiance is the cosine-weighted mean of the radiance
over the hemisphere, the same E/π as the environment's irradiance cube, and depth is the
mean and the mean square of the distance around each direction, gathered with a cos⁵⁰ lobe
so a wall's edge stays sharp. Distances are clamped to twice the spacing. Where the probe saw
nothing the fold puts in the environment times its intensity (the clear sky above the horizon
when there is one), never the sun's disc, since the sun reaches surfaces directly. It does so
even when the view shows a plain background there instead. Without probes, `softLight` lights
a surface from the environment's irradiance cube times that intensity, so a probe in the open
has to see the same environment to read the same. It used to see the background radiance, and
in Super a scene with no sky has a dark grey background of 0.15 but a studio environment of
0.25 at the floor to 0.6 overhead at intensity 0.8, so its shade came out darker with probes
than without. The background now only colours the pixels where nothing is drawn. The maths
lives in `probe_fold.glsl`, which has no bindings of its own, so a traced capture can fold the
same way. The direction each cube face texel looks in comes from `cube_faces.glsl`
(`cubeDirection`, `cubeWorldDirection`), which the bake's probes share; see "Baking probes".

The fold runs one workgroup per probe, each folding its faces into its own slot, and a frame folds
its batch in one dispatch for each run of probes in the same cascade, as the spacing that clamps the
distances is the cascade's. It used to dispatch once per probe, and as the GPU layer puts a barrier
between passes that write the same buffer, the 32 folds of a High frame ran one after another: about
16 ms in Chrome, which froze the browser (see "How fast it is" in web.md).

The fold doesn't write the atlases. It writes a slot of the staging buffer
(`ProbeVolumeAtlases.Staging`, one bordered tile pair of 4,192 bytes per slot, as many slots as the
traced budget: about 4.3 MB at High), and `RecordBlend(list, frame, ids, alpha, snap)` then moves staging
slot i into probe `ids[i]` with `probe_blend.comp`, one workgroup per probe. A probe not yet captured
takes the new tile whole; one that was moves towards it by alpha, so its light settles over a few
updates instead of flickering. The inside mark in the depth tile's first texel is never blended:
when the old or the new tile has it, the new texel is copied. Rasterised updates blend with
alpha 0.5 (`Renderer.RasterBlend`), and traced updates with 0.25 (`Renderer.TracedBlend`). Traced
updates also pass `snap`, 0.05 (`Renderer.TracedSnap`): the blend compares the mean of the whole new
tile with the mean of the old one, and a probe whose light changed by a share s of the brighter
of the two moves `clamp(s / snap, alpha, 1)` of the way, so a change of 5% or more is taken whole
and smaller ones, such as noise, still move a quarter. This is DDGI's lowered hysteresis for big
changes, measured on the tile's mean because single texels of 128 rays are too noisy to tell a
change from noise. In the white room test it gets 80% of the bounce in about 10 refreshes instead
of about 40, and the readings after convergence flicker no more than before; a snap of 0.025 made a
dim probe flicker about half as much again. Rasterised updates don't snap, as they weren't
measured.

A change only snaps when it is bigger than the update's own noise could make it. Where a small
bright thing is seen by only a few rays, those few rays move the tile's mean by far more than 5%
from one update to the next. In a dark room lit only by an emissive square covering about 3% of
the probe's sphere (about four of its 128 rays), the probe wandered by 10.7% (standard deviation
over mean, 20 updates after convergence) against 0.1% in the white room. So `probe_trace.comp`
measures each update's noise: it splits the rays into eight groups of 16 (ray i in group i mod 8,
each still spread over the sphere), and the spread of the groups' mean luminance gives the standard
error of the mean of all 128, as a share of it. It passes this in the staged tile's texel 0 alpha,
which the blend never writes to the atlas. Treating the rays as independent would overstate the
noise many times over in a smoothly lit room, because the spiral spreads them far more evenly than
chance, and would stop the white room from snapping at all. The blend takes `alpha` whenever the
change is no more than three standard errors (`NOISE_ERRORS`), and the ramp above otherwise.
Rasterised captures leave the noise at 0. With this, the emitter's probe wanders by 2.8% and the
white room's by 0.2%. The white room gets 79% of its bounce in 12 refreshes, where it got 85%
before (the test asks for 70%). A change made by a small light turning on is noisy in the same way,
so it fills in at a quarter an update rather than snapping. The test
`A_traced_probe_lit_by_a_small_bright_emitter_holds_as_steady_as_one_in_a_lit_room` measures both
rooms and fails without the check. All of this is recorded into the frame's command buffer with
barriers and no waits.

Where the GPU can trace (`SceneStores.Tracing` is set), `ProbeTracePass` replaces the capture, the
sun map and the fold. `probe_trace.comp` runs one workgroup of 128 invocations per probe of the
batch, one ray each. The directions are a spherical Fibonacci set turned by a random rotation
(Shoemake's) seeded by hashing the scheduler's `Frame` with the probe's cascade and slot, so each
update of a probe looks along new directions and the blend averages them. A ray starts at the
probe and reaches 10⁴ m, so it finds whatever it faces. A miss gives the same sky the fold puts
in, at a distance of twice the spacing. A hit on the back of a one-sided surface gives black at
minus the distance and counts towards the inside mark, as a rasterised back face does. Any other
hit is shaded with `probeRadiance`, the same `probe_light.glsl` the capture uses, with its
visibility from shadow rays (`traceVisible`) instead of shadow maps: one towards the shadow-casting
sun, and one towards each point or spot light in range that casts shadows, stopping 2 cm short
of it. A light needs no shadow tile for this, so one out of view, or left out of a full atlas,
still doesn't light the probes through a wall; `GpuLocalLight.Fade.w` marks the lights that cast
shadows, since a light without a tile has -1 for its tile either way. The rasterized capture
can only read tiles, so there such a light still shines through walls (see the limitations). Every shadow ray starts 5 cm off the surface. Then the workgroup sums its 128 samples
into the probe's two tiles in its staging slot, with the same cosine and cos⁵⁰ weights as
`probe_fold.comp`, distances clamped to twice the spacing, and `RecordBlend` blends them in.

Glass, water and anything else `Transparent` is skipped by every probe ray, shadow rays
included, though the top-level structure keeps it, so the trace debug view still shows it.
The rasterised capture and its sun map leave see-through draws out, so for what the probes see
and for the sun's shadow both paths agree; a pane that stopped rays would shut the light out of
a glasshouse, and one tinted by its colour would paint the whole room. They differ in one place:
the rasterised capture reads a local light's shadow from that light's tile in the frame's atlas,
which it shares with the main view, where glass casts a shadow, so there a pane still shades the
probes from a point or spot light, while the traced probes' shadow rays pass it. Cut-outs are still tested, so light passes through the holes in leaves.

A traced batch is `ProbeBudget.Traced` probes (256, 512 or 1,024 by `ProbeQuality`), with no
triangle budget, since a ray's cost hardly depends on the scene's size. The pass's descriptor
sets are written once the probes' storage exists; the probes buffer holds the batch's positions,
spacings and ids, one per frame in flight. Its time shows as the "Light probes" pass in the GPU
timer, after "Shadows"; a rasterised update is timed there too. Traced probes settle within a few
dozen frames, long before the light bounced between walls has built up: each update adds one
more bounce, so a white room has 80% of its bounce after about 10 updates of each probe and 95%
after about 30, as the last few percent change too little to snap.

Depth is stored because irradiance alone leaks. A probe on the far side of a wall sees
bright sky, and blending it in would light the room. Each of the eight probes round a point
is weighted by trilinear distance, by a wrapped cosine that favours probes in front of the
surface, and by Chebyshev's inequality on the depth moments: if the point is further from
the probe than the mean distance it saw that way, the probe probably can't see it, and its
weight falls as the variance allows (cubed, to cut it harder). The point is first moved
0.2 spacings off the surface, three-quarters along the normal and a quarter towards the
viewer, so a probe's view of the surface itself doesn't shadow it. `ProbeGrid.Weight` does
the same sums in C# for the tests, with what the probe saw towards the point in a `ProbeSight`. A probe that saw more than half back faces sits inside
something; the fold writes -1 into its depth tile's first border texel and the lookup
skips it.

`probeIrradiance` in `probes.glsl` tries the layers in order. First the fixed grid: wherever
its eight probes give a total weight of at least 0.001, which is inside the box and up to a
spacing round it, the grid answers. Then the finest cascade that holds the point by the
`Finest` rule, whose origins and spacings come from the frame's `probeCascadeOrigin[4]` and
whose counts come from `probeCascadeCounts` (w is 1 once a cascade layer has been written). Over
the cascade's outermost held cell the answer fades into the next coarser cascade, so the edge
between them doesn't show. When the cascade's probes round the point give a total under 0.001,
because they aren't captured yet or can't see the point, the next coarser cascade is asked
instead. When nothing answers the lookup returns -1, and `softLight` uses the sky.

The lookup uses the bent normal from ambient occlusion, and replaces only the sky's
diffuse light; specular still comes from screen-space reflections, reflection probes and
the sky. Soft light is now worked out in absolute units in `softLight()`: the sky cube times
the environment intensity, or the probe value as captured.

The probes update a few a frame inside `Renderer.Render`, with no waits. `SceneLighting.KeepProbeStorage`
runs before the frame's fence, as above. `LightProbes.Plan` runs before the frame's uniforms are
written. Its `ProbeBatch` (`src/Rendition/ProbeBatch.cs`) moves the cascades to the camera and hands the `ScrollResult` to the scheduler, and
queues a `probe_invalidate.comp` dispatch for each cascade that scrolled, which clears the tiles
of the slots it handed to new probes so they read as uncaptured instead of as the probes that
left. When `FrameView.LightProbes` changes it sets or clears the scheduler's fixed grid and
clears layer 4 the same way. `ProbeLightingKey` hashes the suns' directions, colours and shadow
flags, the environment (a version bumped by `SetEnvironment`), its intensity, the sky's
turbidity, whether the sun's shadow is on, and the sun-shadow, light-shadow, plain-materials and underwater
switches. Not wear and dirt, which neither path draws into a probe. When it changes, `EverythingChanged` marks every probe dirty.
Geometry and the camera are not in it.
`ProbeLightTracker.Follow` compares the frame's point and spot lights with last frame's by `Key`: a
light that appeared, moved, turned, changed colour or range, or went away calls `LightChanged`
for where it was and where it is. The light is compared with what its probes were last marked
for, not with last frame, and a colour counts as changed once any channel is more than
`ColorDrift`, a third, of the brighter colour's brightest channel away. A torch flickering by a
tenth each frame so stays within it, and a light going out never does. Then `Next` picks the batch: where the GPU traces,
`ProbeBudget.Traced` probes and nothing more; otherwise `ProbeBudget.Raster` probes (8, 16 or 32
by `ProbeQuality`), and `ProbeCapturePass.Prepare` culls their draws and cuts the batch at the
triangle budget. Updates are counted in frames, never seconds.

`LightProbes.Record` runs after the shadow tile atlas: the invalidations, the probes' sun map
when it is due, the captures, the fold and the blend, then `Updated` tells the scheduler which
probes are clean. `LightProbes.UpdatesLastFrame` says how many were updated, and `ProbesSettled`, which
is public, is the scheduler's `Settled`, false while the probes are switched off and true on a
GPU that can't run them. Super's `WindowFrames.Screenshot` renders on after its 48
settle frames until `ProbesSettled`, at most `ScreenshotProbeFrames` (2,048) more, through
`ExtraSettleFrames`, and prints how many it took or that it hit the cap; with `Graphics.Lighting.LightProbes`
off it doesn't wait. A whole screenshot run renders without vsync, through
`RendererSettings(…, takingShot: true)`, because nobody sees its frames and the count of frames, not
the time, decides what the shot shows. That covers the last 120 ticks, which are drawn as they play,
the 48 settle frames, the wait for the probes and the shot itself: 168 frames or more that each
waited for the display before. Recordings and profiles keep vsync. At first only the wait for the
probes ran without it, and that alone measured as follows. At 1280×720 on the development machine, Gallery with
`--no-trace` waits 1,534 frames, which took 20.5 s at about 13 ms a frame with vsync and now takes
8.9 s at about 5 ms, for a bit-identical shot. Courtyard with `--no-trace` hits the 2,048-frame cap
either way at about 16.6 ms a frame, as its GPU work is the limit, so it isn't faster. An earlier
attempt made Courtyard about four times slower because it set vsync off after `ApplyGraphics` had
set it on, so the setting flipped twice each frame and each flip remade the swapchain and the
targets, waiting for the device every frame. Setting it once a frame avoids that. The 250 ms
presents to a hidden window measured then didn't come back. Recordings don't wait. `Settled` counts only cascades 0 and 1 and the fixed grid.
Dirty probes in those go before never-captured probes in the coarse cascades, so a light moved
near the camera is picked up within a few frames even while cascades 2 and 3 are still filling
in. A quarter of each batch, rounded down, stays kept for never-captured probes in any cascade
or the fixed grid while any are left, so a light that changes every frame, like a flickering
lantern, can't keep the coarse cascades empty. Under a budget of 4 that quarter is 0 and nothing
is kept; the shipped budgets are 8 or more. A dirty probe keeps its old light in use until it is redone, so a change
fades in over the frames it takes to reach every probe rather than flashing. Without
`GpuAbilities.HalfFloatPairs`, a format compute can read and write two half floats in, the probes are off.
Without multiview they still update, a face a viewport of the atlas. The first face writes each batch's copies
into the instance buffer and the other five draw those same copies, so a capture takes the room
the frame counted for it once, not six times.

`ProbeCascades` is the layout of the live probes round the camera. The renderer moves its own
copy to the camera each frame and passes the origins to the shaders. It keeps four cascades at
0.5, 1, 2 and 4 m spacing. Each is a
box of cells, 32 × 16 × 32 at `ProbeQuality.High`, 24 × 12 × 24 at `Medium` and 16 × 8 × 16 at
`Low`. A cell's index is `floor(position / spacing)`, and a probe sits at the cell index times
the spacing, so probes keep their world positions however the box moves. `Move` snaps each
cascade so the camera's cell is the one at index count / 2 from the origin; the camera therefore
has to cross a whole spacing before that cascade moves. Slots are toroidal: a cell's slot is its
index modulo the box size on each axis, taken positive, with x fastest. A move of n cells along
one axis replaces only the n slices that fell off the far side, and those are the slots
`ScrollResult.NewSlots` lists, to be captured again. A move of a whole box width or more along
any axis, and the first move, makes the whole cascade new (`Teleported`). `Finest(p)` picks the
first cascade where, on every axis, `(Origin + 1) * spacing <= p < (Origin + count - 1) * spacing`,
so the lookup's eight probes are always inside the box; -1 means none holds the point. The shader
repeats this rule and the slot maths.

`ProbeScheduler` picks which probes a frame updates.
It keeps each probe's state in `ProbeStates`, which also holds the probes that aren't clean in a
`ProbeWaitList` and every capture in a `ProbeCaptureQueue`. `ProbeBatchPicker` builds each frame's
batch from them, and `ProbeGridPlacement` says where the fixed grid's probes are.
A probe is `ProbeId(cascade, slot)`, where cascade 4 is the fixed grid; the grid's positions are
given with `SetFixedGrid`. Each probe is never captured, dirty or clean. `Scrolled` makes the
`ScrollResult`'s new slots never captured, `LightChanged(center, range)` makes the clean probes in
range dirty, and `EverythingChanged` (sun, sky or environment) makes all of them dirty; a dirty
probe keeps its old value in use until it is updated. `Next(budget, camera, forward)` returns at
most `budget` distinct probes. Dirty probes in cascades 0 and 1 and the fixed grid come first,
less `Math.Min(waiting, budget / 4)` kept for never-captured probes, where `waiting` counts the
never-captured probes of any group that made the list. Then come
never-captured probes, then the other dirty probes, then clean probes in order of the frames
since their last update. Among dirty and never-captured probes the nearer probe goes first, finer
cascades win at equal distance (squared distance is scaled by `(1 + cascade / 2)²`) and probes in
front of the camera count as nearer (×0.75). Among clean probes the oldest goes first and
distance only breaks ties, so no probe waits longer than about probes ÷ budget frames, or
probes ÷ `refreshBudget` once settled and past the bounce window below. Ties end in the lowest cascade and slot, so the same calls
always give the same batches. `Frame` counts the
calls to `Next`, and ages are in frames, never seconds. `Next` doesn't scan every probe. The probes
that aren't clean are kept in a list, added to as `Scrolled`, `LightChanged` and `EverythingChanged`
change them and dropped from once they are captured. `ProbeWaitList` holds what choosing needs side
by side, in three arrays: which probe, where it is, and its tier. A per-cascade array of places says
where each slot is listed, so a captured probe leaves at once by the last one taking its place.
`Next` reads those arrays from end to end and turns each probe into one 64-bit number (`ProbeKeys`):
from the top its tier, the bits of its scaled distance, its cascade and its slot, so the lower number
is the better probe and the number is also the probe's id. `BringLowestForward` then splits the
numbers around one of them and goes on with the side the budget ends in, which brings the best
`budget` to the front in a few passes, and only those are sorted. A binary heap of candidates did
this before, and cost a sift for nearly every probe when they came farthest first, as a scrolled
cascade lists them: choosing 1,024 of 65,536 waiting probes took 0.90 ms, and takes 0.43 ms now.
Hamlet's CPU was busy 4.3 ms a frame and is busy 3.5 ms. Clean probes are found through a queue of captures in the order `Updated` made them, so
the oldest are at its front: `Next` reads whole frames of captures from the front until it has
enough to fill what is left of the budget, sorts those, and takes the best. A capture whose probe
has been captured again since, or is no longer clean, is skipped, and the queue is packed down when
it fills. A settled frame at High (65,536 probes) so looks at about a budget of probes, not all of
them.
`Settled` means cascades 0 and 1 and the fixed grid are all captured and clean. It reads a count of
probes that aren't clean, kept per cascade as probes change state, so reading it every frame scans
nothing. `LightChanged` doesn't scan every probe either: per axis it works out the cells of each
cascade's box, and of the fixed grid, that the light's sphere overlaps, and checks only those
probes' distance. A light in range of a few cells costs a few probes, and a light outside a box
costs nothing there. Scanning every probe for every changed light took 80% of Crypt's CPU samples
at High, where each flickering torch calls it twice a frame, for its old light and its new one:
its CPU was busy 15.6 ms a frame, and with the cells only it is busy 3.0 ms. A grid whose
positions were never set falls back to checking each of its probes.

Once warm, the probe path allocates nothing on the CPU, whether or not the camera crosses a cell.
`Next` sorts the probes it chose in place, the numbers as numbers and the clean candidates by
`IComparable` (a sort given a comparer would make a delegate), and
refills one list it hands back each call. `Move` hands back one cached `ScrollResult` when no
cascade moved, and on a crossing refills arrays and per-cascade slot lists the cascades own, which
`NewSlots` hands back. The renderer copies the batch into a list of its own and cuts it there. On
the traced path, `TraceScene.Collect` reuses one instance list and one part array for the frame's
top-level structure, and `RayTracing.TopLevel` reuses its array of bottom-level addresses and the
one recycler each top-level target hands to the frame's release list. Three tests measure
`GC.GetAllocatedBytesForCurrentThread` around these calls and expect 0 bytes: one runs scheduler
frames with a light changing every frame, one alternates the camera across cells of every cascade
(`Move`, `NewSlots`, `Scrolled`, `Next` and `Updated`), and one collects the same 60 draws 100
times. A GPU test renders a settled traced red-wall scene for 60 frames with the probes on and
again with them off, and expects no more bytes with them on (both are 73,920 bytes: the rest of
`Render` still allocates about 1.2 KB a frame in that scene). `Rendition.Sample --check` measures
a different scene, the sample's own, over 900 frames after a 240-frame warm-up: 676,800 bytes
(752 B a frame), the same at the commit that made the probe path allocation-free and today
(three runs of each). The two figures are not parts of one total. Neither is zero yet, so
`--check` still exits 1.

The ProbeBudget is 8 raster and 256 traced probes a frame at Low, 16 and 512 at Medium, and 32
and 1,024 at High. The traced path refreshes clean probes for their age at only a quarter of its
budget (`TracedRefresh`: 64, 128 and 256), which `Next` takes as `refreshBudget`, but only once
`Settled` is true and the bounce has had time to build. Each refresh adds one more bounce, so
`Next` counts the clean refreshes it hands out since the last frame that had a never-captured or
dirty probe in any group, and keeps the whole budget until that count reaches
`BounceRefreshes` (12) refreshes of every probe: 768 frames at High, about 13 seconds at 60 fps.
A light change, a scroll that brings in new probes or a new grid starts the count again. It is a
count of refreshes, not a GPU reading, so it is the same on every run. Never-captured and dirty
probes always get the whole budget. Refreshing the whole
budget kept the probe pass busy in a settled scene: at High and 1280 × 720, `--profile` measured
0.97 ms of GPU time a frame in Rooms and 0.62 ms in Bricks, and with the quarter it measures 0.27
and 0.22 ms once the window has passed. At 256 refreshes a frame a probe at High is refreshed
every 256 frames, against every 64 at the whole budget. In the white test room, traced at High,
the near probes settle in 37 frames, and the bounce reaches half its full reading after about
220 frames, 80% after about 740, 90% after about 3,900 and 95% after more than 6,000. Holding
the whole budget for good would reach 90% after about 1,600 and 95% after about 2,600, and
dropping to the quarter at once took about 540 frames for half and 2,100 for 80%. Scenes
whose near probes never settle keep the whole budget: Crypt's swinging lantern dirties probes
every frame (its flickering torches did too, until they had to drift by a third), and Gallery's camera tour keeps bringing in new ones (0.42 ms). On the
CPU, `Next` used to scan every probe each frame whatever the budget, which `--profile` put at about
1 ms a frame at High. Reading only the waiting probes and the oldest captures took the Courtyard's
CPU time from 1.6 to 0.7 ms a frame, and left `Next` under 1% of the game thread's samples.

`ProbeDebugPass` draws `DebugView.Probes`. A frame's `BlendStage.Record` runs it after the transparent pass and only while `_lightProbesInUse`, so with
the probes off it records nothing and no atlases are made. It needs no buffers: probe_debug.vert
builds a 12 × 8 UV sphere (576 vertices) from `gl_VertexIndex` and finds its probe from
`gl_InstanceIndex`. The first instances are cascade 0's cells, placed and slotted with the same
origin and wrap maths as probes.glsl; the rest are the fixed grid's probes, layer 4. Cascades 1
to 3 aren't drawn. A cascade
probe inside the fixed grid's box is moved behind the near plane, since the grid's probes light
that space. The radius is 0.15 × spacing. probe_debug.frag reads the atlases through the lighting
set (bindings 11 and 12), so it works on either update path. It shows the texel of the probe's
own irradiance tile for the sphere's normal, not `probeIrradiance` at its centre, so each sphere
is what that one probe holds, unblended with its neighbours or coarser cascades. An uncaptured
probe (`probeCaptured` is 0) is drawn as a screen-space-thin grey wireframe of 8 longitudes and 6
latitudes, and an inside probe (`probeInside`) is discarded. Depth goes from read-only to
attachment for the draw and back, so the spheres hide each other and the scene behind them.
The view leaves tone mapping and every effect on; unlike the trace view it sets no debug bit.

## Lightmap UVs

`LightmapUnwrap.Unwrap` gives a mesh a second UV set (`Vertex.Uv2`) for baked lighting, and
`LightmapUnwrap.Problem` checks such a set and names the first thing wrong with it, or
returns null. Both keep the triangles and their order; `Unwrap` only splits a vertex where
two charts meet. The steps live beside it in `src/Rendition/Lightmaps`: `UnwrapCharts` grows
the charts and `ChartCutter` cuts them back, `ChartPage` lays them out on the page,
`TriangleOverlap` and `FarShareSearch` find triangles that overlap or share a texel, and
`UvSet` and `TexelOwners` hold what `Problem` reads.

Charts are found without looking at the first UVs, so a texture seam doesn't cut one.
Corners are welded by exact position, and two triangles join across an edge only when the
vertex normals on both sides agree, so hard edges always cut. A chart grows breadth-first
from the lowest free triangle while each new triangle stays within 60 degrees of the
chart's running area-weighted mean normal. A finished chart then drops every triangle more
than 75 degrees from its final mean normal, since a big face grown late can pull the mean
round until an early small face is nearly edge-on and its density collapses, and keeps only
the part still joined to its first triangle. It is laid flat on the mean normal's plane. If
any two of its triangles overlap there, as on a ramp that turns over itself or where a
triangle folds back, it is cut back to the part grown before the later of the two. Dropped
and cut triangles grow charts of their own first. Triangles with no area join a
neighbour's chart, breadth-first so a run of them all finds one, or get a chart of their
own one texel wide.

Each flat chart is turned to its smallest bounding rectangle and scaled by its own
`sqrt(world area / flat area)`, so a chart tilted from its plane gets the same density as a
flat one. One scale for the whole mesh, in texels per metre at the page size `Unwrap` is
given (the 512-texel `ReferenceSize` unless the caller names another), starts where the
charts' areas, each with its rectangle margin and gutter added, would just fill the page.
It grows or shrinks by a tenth until it crosses between fitting and not fitting in
`SkylinePacker` with a two-texel `Gutter`, then halves the gap six times and keeps the
largest scale that fit. `ChartRectangle` gives each chart's rectangle: its width in texels
rounded up plus one, with the chart centred, so every texel it touches, counted
conservatively, lies inside its rectangle and the gutter `Problem` checks is the one the
packer kept.

Once packed, two triangles of one chart can still touch the same texel while lying far
apart on the surface, when a chart curls round so its arms come within a texel of each
other. Their lighting would bleed across. For each such pair `Unwrap` takes the point of
each triangle nearest the texel's centre, and if those are more than four texels apart on
the surface, measured by the triangles' own stretch, it cuts the chart back to before the
later triangle, as for an overlap, regrows the rest and packs again.

`Problem` finds charts as triangles joined by edges whose corners match in both position
and UV. It checks, in order, that every corner is inside 0 to 1, that no texel at 512, or
the size it's given, is touched by two charts, that no two triangles of one chart overlap
by more than a hundredth of a texel, that no two triangles of one chart share a texel
while lying far apart by the rule above, that at least two empty texels lie between
different charts, and that texel density, per chart, varies less than four times across
the mesh. The overlap inside a chart is measured by area rather than by touched texels,
because neighbours in a fan share texels along their edges.

The model cooker runs this step once a model's vertices and indices are complete, scaled and
centred, and before masks bake, so masks and lighting read the same set. It works per mask
group, the parts of one material, which is what `MaskBaker` bakes one mask for. Each group
has its own 0 to 1, and two groups may overlap each other there, so the lightmap gives each
group its own rectangle. A group keeps the file's second UV set when every one of its meshes
has one and `Problem` passes it for that group alone. Otherwise only that group is unwrapped:
at 512, and at 1024 and then 2048 when its charts don't fit, with the two-texel gutter at
that size. If they don't fit at 2048 either, the model's cook stops with `Unwrap`'s message
and the material's name. The cooked model doesn't record the size a group was unwrapped at.
A group unwrapped above 512 has a gutter of under two texels in a 512 rectangle, like any
group whose lightmap rectangle is smaller than the size its set was made for, so the
lightmap layout's dilation must cover that.

The cooker notes which groups got new ones, with `CookOutput.Note`, since the user did
nothing wrong; a note isn't a warning and isn't kept in the cook cache. A model of one material, or one whose every
material had none, gets one line, `made a second UV set for lighting: ` and the reason: `the
file has none`, how many of its meshes have none when only some do, or `Problem`'s sentence.
Meshes are counted after flattening, which can join a material's meshes that have the same
attributes, so the count can be lower than the file's. Otherwise the materials that had
none share a line, `made a second UV set for lighting: materials a, b and c have none`, and
each of the rest gets `material a: made a second UV set for lighting: ` and its reason. The
note is only for an unwrap that ran. One recalled from the step cache says nothing, and
neither does a cook whose whole model comes from the record cache.

The step cache keeps each group's unwrap under the `lightmap-uv` step, keyed by the SHA-256
of the group's vertices' positions and normals and its indices, which is all `Unwrap` reads,
with `LightmapUnwrap.Version` and the hash of `LightmapUvs.cs`, the source that defines
`Unwrap` and the kept bytes, and the largest page size it may try. The kept bytes are, for each of the group's new vertices,
the group's old vertex it copies and its new second UVs, then the group's new indices, so a
recall rebuilds the split vertices without unwrapping. Groups kept as they were hold on to
their vertices in order, and the unwrapped groups' vertices follow. Every group of a cooked
model therefore passes `Problem` on its own, at 512 or at the larger size it was unwrapped
at.

Generated meshes are one group each. `Shapes` don't unwrap: they know their pieces, so
`ShapeBuilder` makes each `Grid` (a box face, a revolved side, an extrusion strip) and each
`Disc` cap one chart. A grid keeps its columns and rows, each column as wide in metres as its
widest row and each row as tall as its tallest column, so a chart is only ever stretched
where the surface narrows, never squeezed, and two triangles that share a texel are always
neighbours. A row that is all one point, a pole or a cone's tip, becomes one point in the
chart, so the fan round it is joined by edges and `Problem` sees one chart rather than a
ring of single triangles touching at a texel. A cap is laid out by its own x and z. `Build`
packs the charts' rectangles, sized by `ChartRectangle`'s rule (extent rounded up plus one,
chart centred), with `SkylinePacker` and a two-texel gutter at one texels-per-metre for the
whole shape: the most that lets the longest side fit, or else the largest that fits. That one
is found by bisection, starting between a scale that fits and the one at which the charts'
summed area fills the page, which no packing can beat, and stopping when the two are within
0.1%, which takes about a dozen packs rather than 40. It tries 512, then 1024, then 2048
(`LightmapUnwrap.LargestSize`, the one limit the cooker, shapes and `WithLightmapUvs`
share). Extrusions along a spline go through the same `ShapeBuilder`, so they need no unwrap
either. `Flat` and `Bend` keep the `Uv2` they're given, so a tightly bent mesh can fail
`Problem`. A `Heightfield` chunk's `Uv2` is its grid position over its quads, so the one
chart fills 0 to 1. `GeneratedMesh.WithLightmapUvs` returns the mesh when `Problem` passes
its set at 512, the only size it checks, as the cooker does, since the layout counts on 512;
otherwise it unwraps at 512, then 1024 and 2048 when the charts don't fit. A set laid out
for 1024 that fails at 512 is replaced. A mesh whose `Uv2` are all one point, as when nothing
set them, goes straight to the unwrap without the check, unless it has no area to light, since
that can't pass and the check is about as slow as the unwrap in the browser.

`FarShareSearch` only visits texels two triangles touch. It takes each triangle's run of
touched texels along each row from `UnwrapMath.TouchedRows`, which are contiguous, sorts
the runs by row and start as plain numbers, and walks only where runs overlap. The sort is
on `long`s because sorting tuples with the default comparer is many times slower under the
browser's interpreter. `TexelOwners` claims texels by the same runs.

## Lightmap layout

`LightmapLayout.Build` (`src/Rendition/Lightmaps/LightmapLayout.cs`) gives each static draw a
square on a lightmap page. It is pure, needs no GPU, and returns a `LightmapRect` (page, scale,
offset) for each bake id, so a bake and the frames that read it agree on where a draw's light
is. Later steps rasterize into these squares, keep them in the `.lightbake` file and sample them.

A draw takes part when its `BakeId` is non-zero and `getsLightmap`, which `Build` requires,
says its material may have one. `DrawItem` doesn't say whether its material sways in the wind
or is see-through; the material does, so the caller decides, and a draw it refuses gets no
rectangle and is not in `Left`. Draws are keyed by (`BakeIds.Instance`, transform, material):
parts of one instance, in one place, with one material share a rectangle, since each
material's `Uv2` fills its own 0 to 1. The parts are draws of one mesh with different index
ranges, so one key always means one mesh: two different meshes under one key would write over
each other's texels, and `Build` throws `InvalidOperationException`, naming the instance.

The side is `sqrt(area) * TexelsPerMetre` rounded and clamped to 8 to 1024 texels. The area
is the sum, over the draws that share a rectangle, of the area of the triangles in each
draw's index range (`FirstIndex`, `IndexCount`), in the mesh's own units, times
`|det(M)|^(2/3)`, with `M` the transform's upper 3 by 3: the determinant is how much volume
scales, so its two thirds power is how much area scales for a uniform scale (a 2x scale gives
4x). A non-uniform scale is approximated by its geometric mean. So a wall of 10 square
metres and a trim of 0.5 of one mesh get sides of 63 and 14 at 20 texels a metre, not 65
each, because a material's `Uv2` is unwrapped from only that material's triangles. The area
comes from the `meshArea` callback, `(mesh, firstIndex, indexCount)`. `Renderer.Assets.CreateMesh`
keeps a running total of each mesh's triangle areas (`LightmapLayout.CumulativeAreas`, four
bytes a triangle), and `SceneStores.AreaOf` reads a range from it with `LightmapLayout.RangeArea`
as the difference of two entries, so a range past the end counts only what the mesh has.

Pages are 2048 texels square and there are at most 8. Squares are sorted by side, largest
first (ties by their first draw's order), and each page takes as many from the front as
`SkylinePacker.TryPack` fits with a `LightmapUnwrap.Gutter` of 2: all of them if they fit,
else a bisection on how many. The rest go to the next page. A 1024 side plus its gutter leaves
room for only one on a page. Draws whose squares are not placed after 8 pages are named in
`Left`, in draw order. `Scale` is the side over 2048 and `Offset` the corner over 2048, so
the draw's 0 to 1 covers the square itself and the gutter lies outside it. The bisection
assumes a smaller prefix fits whenever a bigger one does, which the skyline mostly keeps; when
it doesn't, a page is left a little emptier. Nothing fills one page's gaps with smaller
squares from later ones. The packing itself is `SquarePacking`
(`src/Rendition/Lightmaps/SquarePacking.cs`), which places `LightmapSquare`s, one per
rectangle, for both `Build` and `Single`.

A chunk's lightmap is one page of its own size, from `LightmapLayout.Single`. It takes
`LightmapChart`s (a bake id and an area in square metres) and the density, and gives each the
same square as `Build` would (`sqrt(area) * texelsPerMetre`, clamped to 8 to 1024). It then
tries `SkylinePacker.TryPack` on a page of 64, 128, 256 and so on up to 2048, and keeps the
first side that holds every square with the gutter. Two squares of 127 and their gutters make
258 across, so three of them fit 256; make one 128 and the page is 512. `PageSide` says which
side was chosen (2048 for `Build`), and `Scale` and `Offset` are relative to it. A chart that
is not placed even at 2048 is named in `Left`, in the order given. The largest squares that fit
together are kept first, by the same bisection `Build` uses, and then each remaining square, largest
first, is added if everything still packs, since there is no next page to take it. The baker reports
the rest, which are lit
live. A layout from `Single` has one page (page 0), or none when it is given no charts.

`LightmapLayout.BuildSingle` takes draws, the area callback and `getsLightmap` as `Build` does, groups them by the same
key and measures each group the same way, then hands the groups to `Single` as charts and gives every draw of a group
its chart's rectangle. A group's chart is named by its first draw's bake id, and every draw of a group that doesn't fit
is in `Left`. `Renderer.Baking.Bake` and `Baking.BakeChunk` read `Left` once the layout is built, and throw
`InvalidOperationException` when it holds anything, giving how many draws did not fit and suggesting fewer texels a
metre or a smaller area. Without it those draws would have no rectangle, lose their Baked lights' direct light, and
the bake would still report success. `Single` can leave charts out (a chunk of more squares than one 2048 page holds),
so the chunk path needs the check too. `--bake` prints the message as one line and exits with 1
(`Game.TryBake`).

## Texel setup

`Baker` (`src/Rendition/Baking/Baker.cs`) is the GPU baker, and texel setup is its first
stage. `SetUpTexels(cmd, layout, draws)` records it: for every texel of every page in a
`LightmapLayout`, it finds the world position, geometric normal and shading normal of the
surface under it, and whether the texel is valid. [The path tracer](#the-path-tracer) traces light from these. The
baker owns its images, pipelines and descriptor sets; none of the frame's bindings change. Its parts are separate
types in `src/Rendition/Baking`: `TexelPages` holds the pages and which bake has claimed them, `TexelDraw` draws the
static draws into them (through `TileResolve` without conservative rasterization), `TexelValidity` marks the valid
texels, `BakeTracePass` traces the paths and reads back their sums (`SumsReadBack`), and `BakeProbePass` traces the
probes. The three ray-traced compute shaders share `BakeComputePass` for their layouts and pass loop, and the sizes
and formats they share are on `BakeGpu`.

Each page has four 2048 square images: position (`rgba32f`, w is the number of the rectangle
covering the texel, from 1, and 0 where nothing does), geometric normal and shading normal
(`rgba16f`), and validity (`r8`, 1 for a covered texel outside walls). They are made the first
time a layout needs that many pages and kept, and `SetUpTexels` leaves them in the general layout for compute shaders and
copies. `ReadTexels` copies a region back for tests, 11 floats a texel.

`bake_texels.vert` draws each static draw with a rectangle into its page, using its second UV
set, `Vertex.Uv2` (vertex attribute 6, the same set the wear and dirt masks read), as the
position: `Uv2 * Scale + Offset` is 0 to 1 on the page, and twice that minus one is clip
space. The draw's transform, rectangle and the rectangle's number are push constants, so the
pipeline has no descriptor sets. `bake_texels.frag` writes the world position, with the
rectangle's number in w, and the normal blended from the vertices, both moved by the transform
as `gbuffer.vert` moves them. The geometric normal comes from how the position changes from texel to texel, turned to the side the vertex normals face,
since second UVs may be mirrored. Nothing is culled.

A triangle thinner than a texel can miss every texel's centre and leave its texels empty, so
coverage must count any part of a texel. Where the device has
`VK_EXT_conservative_rasterization` (`DeviceAbilities.ConservativeRasterization`), the pipeline
overestimates: every texel a triangle touches is drawn, its attributes taken at the texel's
centre, extended along the triangle's plane. A draw's own rectangle therefore spreads one texel
into its gutter, which is what the gutter is for. Those texels hold their own rectangle's number,
so the filter keeps them with their chart. Elsewhere the page is drawn in 512 square
tiles into 8x multisampled targets (or the most samples below 8 the device has), with the
viewport still spanning the page so a rectangle lands on the same texels from any tile, and
`bake_resolve.comp` copies each tile into the page. The positions and normals are `centroid`,
so every covered sample of a texel holds a point on its triangle; the resolve takes the first
covered sample, and with the standard sample positions the lower samples lie nearer the centre.
Tiles no rectangle reaches stay cleared. `Baker.ForceMultisample` takes this path on any device,
so the GPU tests run both.

`bake_validity.comp` then marks texels inside walls. From each covered texel, 1 mm along its
geometric normal, it sends 16 rays of 5 cm over the hemisphere, spread by a Fibonacci spiral
even in the cosine and turned by a hash of the texel. It traces them with `trace.glsl` through
the same acceleration structures the frame uses: `SetUpTexels` builds a top-level structure from
all the draws with `TraceScene.Collect` and `SceneStores.TraceFlagsOf`, so walls that aren't baked
still count. A ray that hits the back of a one-sided surface means the texel is enclosed; when
more than half do (`BakeGpu.InvalidShare`), the texel is invalid. A texel nothing covers is
invalid too. The validity shader binds its own set 0 and the resource table as set 1.

## The path tracer

Tracing is the baker's second stage, run as steps of a `BakeJob` (see "Baking as a job"), and `bake_trace.comp` with `bake_lights.glsl` is its
shader. The path itself, from its first direction to its last bounce, is `pathFrom` in
`bake_paths.glsl`, which the probes' shader shares (see "Baking probes"). One pass sends one
path from every valid texel of a page's region (the bounding box of its rectangles) and adds
what it brings back to three `rgba32f` sums: irradiance, direction and shadow mask. The
irradiance sum's w adds the square of each pass's luminance. Sums are float32 so 1024 passes
add up without losing the small ones. The baker reads them back and divides by the passes, and
turns irradiance w into the variance of the mean luminance, `(E[l²] - E[l]²) / passes`, which
tells the filter how noisy each texel is; the filter cleans the page up (see "Filtering and
dilation") and `BakeEncoding.Encode` then writes it as the file stores it. `BakeEncoding`
(`src/Rendition/Baking/BakeEncoding.cs`) holds all the CPU side of turning what the baker read
back into the file's pages, with no GPU work of its own. Every texel's random
numbers come from a hash of its place and the pass, so a bake of the same scene with the same
settings gives the same file.

Each pass first adds the light reaching the texel straight from the lights. Then a path starts
1 mm (`BakeGpu.TraceLift`) along the texel's geometric normal and goes out cosine-weighted,
through the same acceleration structures and material tables as the frame (`trace.glsl`). At
each surface it meets, the path adds the surface's emission, takes the surface's diffuse colour
into its throughput, adds the light reaching that surface from the lights, and bounces. It
makes at most 4 bounces (`MAX_BOUNCES`), and from the second on Russian roulette may end it,
weighting the survivors up. Hitting the back of a one-sided surface ends it in the dark, since
that is inside something. A path that misses everything adds the sky cube, times π and
`skyIntensity`, as the sky lights a surface under it; with `skyIntensity` 0 the sky is left
out.

Lights are sampled at every surface (next-event estimation) over their area, so their shadows
come out soft: a point light over the disc of its sphere facing the point, a spot over its disc
across its axis, a sun over a cone `ShadowSettings.LightAngle` across. A local light dims with
distance and range as `localLightReaching` has it at runtime, measured to its centre. With up
to 16 lights (`ALL_LIGHTS_UP_TO`) every light is sampled; above that, 8 candidates
(`CANDIDATES`) are picked at random and one is kept by resampled importance sampling, weighted
by how much it would give unshadowed. The direct light of a `Mixed` light is skipped at the
texel itself, since the frame draws it live; its light reaches the texel after a bounce. Its
random numbers are drawn all the same, so the paths that follow don't depend on light modes. A
`Baked` light is counted at every surface.

A shadow ray treats a surface whose material is see-through as a pane: it walks up to 8
(`MAX_LAYERS`) of them and weakens the light by 1 minus each one's opacity, without tinting it,
as the frame's shadows do. Anything opaque stops it. Each extra layer costs another query.

The direction sum adds the direction of each light sampled at the texel and the path's first
direction, each weighted by the luminance it brought, with the luminances in w. Dividing one by
the other gives the mean direction, whose length says how much the light leans one way; the
filter does this before it smooths. It is stored as `d * 0.5 + 0.5` in RGBA8 with `|d|` in
alpha. A texel that isn't valid gets nothing from the tracer and is filled by dilation; one
that dilation doesn't reach holds no light, direction (0, 0, 0) and a mask of 1.

The shadow mask comes from shadow rays alone. Each `Mixed` light with a channel from
`ShadowMaskChannels.Assign` carries it in its own bake light (`fadeKind.w`, -1 for none), and
every pass sends one ray from the texel to a random point on each such light that reaches it,
adding what gets through to that light's channel: 1 when nothing is in the way and the panes'
transmission when only panes are. A texel beyond the light's range or outside a spot's cone
gets 0. Several local lights share a channel when their ranges don't overlap, so at most one of
them reaches a texel, and each is measured where it shines. The mean is the share of the light
the texel sees. A channel with no light holds 0 on valid texels and 1 elsewhere; nothing reads
it.

Passes go to the GPU in batches. The first is one pass; after each, `Bake` times it and
sizes the next to fit `Renderer.BakeBatchBudget` (80 ms) at that rate, at most double the last,
so no submit holds the GPU long enough to trip a device timeout. A chunk's trace also sums its sky and sun transfer;
see "Baking a chunk" under "Chunk transfer". `Renderer.Baking.Bake` takes the
lights' modes from `BakeResolver`, so the bake and the frame agree on which lights are moving.
The job builds and holds its own top-level structure, released only when the job is disposed, so it
stays alive for the whole trace even if frames are drawn between steps.

## Filtering and dilation

The filter runs on each traced page before `Encode`, on the GPU, over the same
region the tracer covered. `BakeFilter` (`src/Rendition/Baking/BakeFilter.cs`) owns its pipelines; a job records it with
`BakeFilter.Record` into a `FilterRun` from
`Baker.CreateFilter`; `Baker.FilterAndDilate` runs it and waits, for tests. It uploads the region's means into three `rgba32f` images, works
between two copies of them, and reads the result back. Two shaders do the work, and they share
one descriptor set: the page's position, geometric normal and validity, the three inputs and the
three outputs.

`bake_filter.comp` runs first with `stage` 0, which prepares the values. A value that isn't a
number becomes 0, and one past a half float's ±65,504 (infinite ones too) is clamped to it, so
one bad path can't spread through the filter or overflow the file. The direction sum becomes its
mean direction, no longer than 1. A texel that isn't valid is emptied. From here irradiance w is
1 on a texel that holds light and 0 on one that doesn't, and direction w carries the variance
of the texel's mean luminance through the passes.

Then, when `BakeSettings.Filter` is on (the default), come 4 passes of an edge-aware à-trous
filter with steps of 1, 2, 4 and 8 texels, which reach 30 texels out with only 25 taps a pass.
Each tap's weight is the 5-tap B-spline (3/8, 1/4, 1/16 out from the middle) on both axes,
times four edge terms. The first is a Gaussian on the world distance between the two texels
whose sigma is two of the pass's steps (2, 4, 8 and 16 texels), so each pass reaches its own
taps, keeping its outer ones at exp(-0.5) on a flat chart, but drops a tap that lies much
further away in the world than on the page, such as across a seam inside one rectangle. The
second is a Gaussian on how far the tap sits off this texel's plane, with a sigma of half a
texel, so steps stop it. The third is the cosine between their geometric normals to the 32nd
power, so creases stop it. The fourth stops it at a change in the light, as SVGF does:
`exp(-|l_p - l_q| / (4 sqrt(var_p) + 1e-6))`, where l is luminance and var_p is the variance
of this texel's mean luminance, averaged over its 3 x 3 neighbours of the same rectangle so one
texel whose few paths happened to agree doesn't stop the filter alone. A difference within a
few standard deviations of the noise blends; one past that doesn't. The 1e-6 only keeps the
term defined, so a texel with no noise, such as one in a `Baked` light's full shadow or under
it in full view, takes nothing from a neighbour whose light differs at all. The variance is
filtered with the squared weights, `Σw² var / (Σw)²`, so each pass sees the noise left after
the last. A texel's world size is the distance to its neighbours of the same rectangle, so the
terms work at any density. Where the light is noisy the passes spread a texel's light over
roughly 8 texels either way, about 40 cm at the default 20 texels a metre. Only taps that hold
light and were drawn for the same rectangle count, which keeps one chart's light out of another
even where conservative drawing has pushed both into the gutter between them.

So the filter blurs noise and keeps edges: a flat lightmap comes out flat, a `Baked` light's
converged shadow edge stays within a texel or two of where it was traced, and the sky seen on
the rim of a face that reaches out past a wall isn't carried in under it. What still blurs is
light that changes by less than its own noise: a penumbra that is noisy itself, as at
`Preview`, can soften a little, and a gentle gradient under heavy noise flattens. Blotches wider
than the filter's reach stay. The irradiance and direction are filtered; the shadow mask isn't,
since its noise is only inside penumbrae and blurring it would soften every shadow's edge.

`bake_dilate.comp` then runs 8 rings, filtering or not. In each, a texel that holds no light and
has neighbours that do takes the mean of their irradiance, direction and mask, and holds light
from then on. A covered texel only takes neighbours drawn for its own rectangle; a gutter texel
nothing covers takes any. Every texel leaves with direction w set to 1, dropping the variance. Eight rings fill invalid texels up to eight deep and every gutter,
which is only two texels wide, as `MaskBaker` dilates its masks, so bilinear
filtering and mips at an edge read the chart. `TracedPage.Filled` marks every texel that holds
light, and `Encode` writes those. It casts irradiance to half floats through `Light`, which turns
a value that isn't a number or is below 0 into 0 and holds one past 65,504 there, so the light
added up by the filter, or a page that skipped it, never reaches the file as infinity, which
`writeBaked` would carry into the HDR target for bloom to spread.

A page's filter runs inside its `BakeJob`: the step that reads the page's sums back reads them and
fills the `FilterRun`'s staging on the thread pool, and the first step after that work is done records
the upload, the filter and dilation passes and the copy back, and returns `AwaitGpu`. The next step
reads the filtered light from the staging, on the thread pool too. A chunk then runs each transfer
run through the same `FilterRun` the same way, one readback a run. Probes aren't filtered; each is one point with its own many rays, with no neighbours
in a texture to borrow from.

## Baking probes

A space's `BakeJob` bakes its light probes after the lightmap, with the same scene and
lights, into the file's probe pages. The settings are the space's own box and `ProbeSpacing`
(`BakedSpace` from `view.Indirect.BakedLighting`), so `ProbeGrid` lays the baked probes out exactly as it
would live probes in that box, at most `BakeFiles.MaxSpaceProbes` (4,096); `Renderer.Baking.Bake`
refuses a space with more before it starts. The tiles are the live probes' own, but the pages
keep a fixed layout of their own, `BakedProbeAtlas`: one 2D page each, 64 tiles across, probe i at
column i % 64 and row i / 64. The live atlases are five layers sized by `ProbeQuality`, so a bake
can't share their layout, and `probes.glsl` reads both.

`bake_probes.comp` traces what a live capture draws: each probe's six 16² cube faces. Probes go
in batches of 64 (`BakeGpu.ProbesPerBatch`), each a row of six faces in a 96 × 1024 `rgba32f` sum.
One pass sends four paths through every face texel, one through the centre of each quarter, with
`pathFrom` from `bake_paths.glsl`, so they meet the same first surfaces each pass and the bounces
after them differ. The texel keeps radiance, the paths' mean light divided by π, and the mean
distance to their first surfaces, negative when most of them saw a back face, as a live capture
writes its alpha. Each distance is clamped to twice the spacing first, as the fold clamps it, so a
path that met nothing never reaches the fold's sky mark: it already added the sky itself, and the
fold mustn't add it again. The last pass writes the mean, clamped to 65,000 to fit half floats,
to an `rgba16f` copy of the faces. Four paths a texel at 16² send as many paths as one at 32²,
which the baker drew before the live probes' faces shrank to 16².

A light is too small for a texel's paths to find, so its direct light is splatted. Each
pass picks one point on every light that isn't `Mixed` (`bakeLightReaching` in
`bake_lights.glsl`, the light reaching a point before any cosine), finds the face texel that
looks at it (`cubeFaceOf` in `cube_faces.glsl`), and that texel adds the light, shadowed by
`transmission`, divided by the solid angle it covers. A `Mixed` light's direct light is left out
here as it is at a lightmap texel, since the frame draws it live; its light still arrives after
a bounce through `pathFrom`. `Baked` lights, emission and the sky count in full.

The fold is the live one. The baker keeps a `ProbeVolume` of its own at `ProbeQuality.Low`, made by
`PreparedBakers.Prepare` (`BakeProbePass.EnsureVolume`), and
for each group of up to `ProbeFaces.Slots` (8) probes copies their faces into the faces image, one slot each,
folds the group with one `ProbeVolumeTraces.RecordFold`, and `RecordStagingReadBack` copies the staging slots to a
host buffer. So the tiles, borders, depth moments and inside marks come from `probe_fold.comp`
itself, not a copy of it. `BakeEncoding.WriteTile` writes each probe's float32 tiles into the pages as
`Rgba16f`: irradiance (640²) with alpha 1, and depth (1152²) widened from two channels with blue and
alpha 0, since the file has no two-channel format. Tiles past the last probe stay black. The
volume's own atlases are never written.

A probe face texel sees one direction rather than a cosine-weighted hemisphere, and the fold
averages about a thousand of them into each tile texel, so probes take a sixteenth of the
lightmap's passes: 4 at `Preview`, 64 at `Final`. Passes are batched by the same 80 ms budget as
the lightmap's. Random numbers come from the probe, the texel, the quarter and the pass, so the
same scene bakes the same probes.

At runtime `softLight` in `lighting.frag` looks for soft light in this order. A point inside a
baked space whose bake is loaded reads the bake's probes (`bakedProbeIrradiance`). Where no baked
probe sees it, for example where every nearby one is inside a wall, it falls back to the
`view.Indirect.LightProbes` box (layer 4 of the live atlases), then to the live cascades round the camera,
and last to the environment. A surface with a lightmap never gets here: its soft light is the
lightmap's.

## Baking as a job

A bake runs as a `BakeJob` (`src/Rendition/Baking/BakeJob.cs`): a series of steps, each recording a slice of the work
into a command buffer the caller submits. `BakeJobs.CreateSpaceJob` and `BakeJobs.CreateChunkJob`
(`src/Rendition/BakeJobs.cs`) make one. They do every check `Bake` and `BakeChunk` do, resolve the inputs, lay out the
draws and take the lights, and copy the draws and lights into the job, but record nothing and never wait for the GPU.
Making the `Baker` and its probe volume does wait, so `PreparedBakers.Prepare` makes them, once, outside a frame; a
`Create*Job` before it throws rather than wait. The probe volume is the same size for every space, since a bake folds
its probes a few at a time through its slots, so the one `Prepare` makes serves every bake. A chunk has no probes, so
`Prepare(probes: false)` makes only the `Baker`, and a chunk still bakes on a GPU the probe fold can't run on. `Bake`
and `BakeChunk` still wait for the GPU, flush uploads, bake the sky and call `Prepare`, then make the same job and step
it to the end with `BakeJobs.RunToEnd`, one `SubmitAndWait` a step. A background bake can instead run a few steps a
frame.

`Step(cmd, passes)` returns `Continue`, `AwaitGpu`, `AwaitCpu` or `Done`, and traces at most `passes` passes.
`AwaitCpu` means the step started work on the thread pool: turning a readback into arrays and filling the next upload,
tens of megabytes for a large page. Later steps return `AwaitCpu` and record nothing until that work is done; the first
step that finds it done records what follows on the caller's thread and rethrows the work's exception, if any.
`CpuBusy` says whether the work still runs, and `WaitForCpu` waits for it, which `Bake` and `BakeChunk` do. The steps,
in order:

1. Texel setup. The job takes the baker's pages (`TexelPages.Claim`), builds a top-level structure from its draws and
   records texel setup against it (`BakeTracePass.BuildHeldScene`, `Baker.RecordTexels`).
2. For each page, its paths a slice of passes at a time. The first slice makes the region's sums, writes the page's
   trace set and clears the sums (`PageTrace`). The step that traces the last pass also copies the sums, positions and
   validity into a host-visible buffer (`BakeTracePass.RecordReadBack`) and returns `AwaitGpu`.
3. The next step frees the sum targets, creates the filter run (`Baker.CreateFilter`) and returns `AwaitCpu` while the
   thread pool reads that buffer (`SumsReadBack.Read`) and fills the filter's upload. The step that finds it done
   records the filter (`BakeFilter.Record`) and returns `AwaitGpu`.
4. The step after that reads the filtered page on the thread pool, and keeps it. A chunk's page then runs both halves
   of its transfer through the same filter run, each read back and the next filled on the thread pool
   (`BakeEncoding.TransferRun`, `BakeEncoding.ReadTransferRun`).
5. For a space, its probes, 64 at a time: a slice of the batch's passes at a time, cleared first. Then a step for each
   group of up to `FaceSlots` probes folds them and copies their tiles back, and returns `AwaitGpu`. The step after it
   writes those tiles into the atlases.
6. `Done` once nothing is left.

`ReadsBack` says whether the next step reads what the last one copied, so the caller must wait for that submit first.

The job keeps the stages in a table of steps over `BakeStage`, each step giving a `BakeStep`: what it asks of the
caller and the stage after it. `BakeJobKit` holds what every step works with (the baker, the area and its layout, the
pool, lights and held scene, and the work done), `BakePageSteps` runs the pages and keeps what they leave in
`PageResults`, `BakeProbeSteps` runs the probes into `ProbeAtlases`, and `BakeCpuWork` runs the thread pool's part.
`BakeJobInfo` names what the job makes: its file, the area's name, its inputs and its settings.

`Finish` encodes and crops the pages, encodes a chunk's transfer, and makes the file's bytes. It needs no GPU, so a
background bake can call it off the render thread. `Progress` goes from 0 to 1 by the texel and probe paths traced,
and only reaches 1 at `Done`.

The file is the same however the passes are sliced, so a job stepped one pass at a time matches `Bake` byte for byte
(`BakeJobGpuTests`). Each pass's random numbers come from its own number (`Pass` in the push constants), not from where
a submit started. The sums add up across submits in the same order. The steps hand over through the same readbacks the
waiting baker used, and the filter, fold and encoding are unchanged.

The job owns its descriptor pool (`BakeJobPools.Create`, with room for all of its sets), its lights buffer, its sums, its
filter run, its probe targets and its readback buffers. Its top-level structure is held through
`RayTracing.TopLevel(cmd, instances, out release)`, so a `Render` between steps doesn't recycle it. The baker's pages,
probe volume and the top-level build's scratch are shared, so one job runs at a time. A second job's setup throws
`InvalidOperationException` until the first is disposed. Dispose a job only once the GPU is done with its last step.
`Dispose` waits for the job's work on the thread pool, since that work reads the job's mapped buffers.
`Bake` and `BakeChunk` size each step by `Renderer.BakeBatchBudget`: one pass first, then as many as fit 80 ms at the
last step's rate, at most double, starting over at one after a step that traced nothing.

## Background bakes

With `Renderer.Baking.AutoBake` set, the renderer bakes the areas a frame names whose bake is missing or stale by itself, one
`BakeJob` at a time, a step a frame inside the frame's own command buffer. Nothing waits for the GPU: the frames
(`AutoBakeGpuTests`) never move `GpuWaits.SubmitAndWaitCount`.

`BackgroundBakes` (`src/Rendition/BackgroundBakes.cs`) does the work. Setting `AutoBake` stops the running job and
calls `PreparedBakers.Prepare(probes: Spaces)`, which may wait the first time, so it is set outside a frame. A device
that can't trace skips both, and every frame then does nothing new. A device that traces but can't bake (`Prepare`
throws) reports it once to the console and bakes nothing until `AutoBake` is set again.

Each frame, after `FrameBakes.TryResolve`, `BackgroundBakes.Update` lists the frame's wants (`BakeWants`) and hands them to a `BakeQueue`
(`src/Rendition/Baking/BakeQueue.cs`). Nothing is wanted before `AnimatedLights.Settled`, since a light that moves may
not have been seen moving yet. The space is wanted when `AutoBake.Spaces` is set and the store has no fresh bake of its
inputs (`IsFreshQuietly`, so a frame doesn't log). A chunk is wanted the same way unless its fresh bake is
`ChunkPending` or it owns no static draws. `BakeQueue.Wants` decides both. A fresh area is still wanted when
`IBakeStore.SavedQuality` says its file was baked at a quality before the last in `AutoBake.Qualities`: the saved
quality and every one before it count as finished, so the next to start is the one after it, and a Preview saved before
the game restarted still gets its Final. A store that can't tell the quality (the default answers null) leaves a fresh
area wanted only while this queue has finished some of its qualities but not all (`BakeQueue.Unfinished`). The queue
keeps one want per file, the copy nearest the camera. It picks the area whose next quality comes first in
`AutoBake.Qualities`, then the nearest by its box's middle, then by file name. It remembers each finished file, inputs
and quality, failures too, and never starts one again, so a saved file the store hasn't read yet doesn't loop. A
running job whose file a frame names with other inputs is stopped (`BakeQueue.Named`, asked of every named area, wanted
or not, so an old bake never overwrites a file that is already fresh), and changing the scene again starts its bake
over. The queue has already forgotten that job, and may start the next in the same frame, so the renderer retires it
without telling the queue it stopped. A job whose area the frame doesn't name carries on. `BakeProgress` is null when
no job runs and no area waits; while areas wait and none runs yet it has an empty name. The queue reuses its lists, so a frame with no wants allocates
nothing.

`BakeSlicer.RecordSlice` (`src/Rendition/BakeSlicer.cs`) runs after the chunk uploads are recorded and before the
frame's top-level build. It records one step between two timestamps of a `GpuTimer` of its own ("Background bake"), read
back by `BakeSliceTimer.Measure` once the
slot's fence has passed. A trace step's passes start at one and become `clamp(budget / msPerPass, 1, 2 × last)` from
each measurement. The measurement comes two frames late, so the passes double about every other frame. A step that
traces nothing (setup, readbacks, filters, folds) starts the count over at one, and an epoch number stops a slice
measured from before then from resizing the next stage. A step that returns `AwaitGpu` holds the job until as many more
frames as there are frames in flight have been submitted, since by then the fence of the frame that carried the step
has passed and its readback has landed. A step that returns `AwaitCpu` leaves the job to the thread pool, and each
frame's step until that work is done records nothing and takes microseconds. `BakeSlicer.StepCpuMilliseconds` is how
long the last step took on the render thread: at 180 texels a metre the readback steps take one or two milliseconds,
where turning the readbacks into arrays on the render thread took over 500 ms in one frame
(`AutoBakeGpuTests` checks every step of such a bake stays within the budget). Until a job's setup step has run, the baker's pages may still be held by the
last job's file being made, so the slice waits for them.

The running job is one property of the slicer, `BakeSlicer.Running`, holding a `SteppingBake` (with the frame count an
`AwaitGpu` waits for), a `FinishingBake`, or nothing. Each carries the job with the area and quality it bakes.

At `Done` the job's `Finish` runs on the thread pool (`BakeFinisher`), since encoding the pages takes longer than a frame. The job stays
the running one meanwhile, as a `FinishingBake`, holding the baker's pages, so no other job sets up. A later `Render` takes the bytes from a
`ConcurrentQueue`, disposes the job, tells the queue, and calls `AutoBake.Done` on the render thread before it resolves
the frame's bakes. Nothing catches an exception from `Done`, so it passes out of `Render`.

A stopped job may have steps in frames still in flight, so it is disposed with the destroyed resources of the last
submitted frame's slot. A job that never stepped holds nothing the GPU reads and goes at once. A job whose work on the
thread pool still runs when its slot comes round is parked instead, and the first frame that draws baked lights after that work ends disposes
it, so `Render` never waits for it; `BackgroundBakes.DropAll` waits. The job's held top-level
structure points at bottom-level structures it doesn't own, so anything that frees one of those, or what they read,
must stop it first. Every such path goes through `BackgroundBakes.StopIfReads`: `DestroyMesh`, destroying a material or a
texture, and `UpdateMaterial` when the change makes `ForgetMaterial` drop the material's structures. Each stops the
running job when its draws use the mesh or material, a texture through the materials of its draws, and the queue starts
the area again from the scene. A job whose file is being made reads nothing on the GPU, so it is left to finish.
`AutoBakeGpuTests` turns a wall see-through and destroys a texture mid-bake and checks the job starts over.
`Bake`, `BakeChunk` and `Dispose` wait for the GPU,
then drop every background bake, waiting for any file being made, since the whole bake needs the baker's pages.

Measured on the development desktop's GPU at a 4 ms budget: the test's room, a 4 metre floor and three walls, at 180
texels a metre (about 1.3 million texels) traces about a quarter of a millisecond a pass, so a trace slice settles
near 16 passes. Its filter takes about 4 ms in one step and each probe fold about 0.6 ms. Those steps aren't split, so
a page of more than about two million texels can take a frame past the budget. The readback arrays are new on each
page, tens of megabytes on the large object heap for a large page. They are made on the thread pool, but a garbage
collection they set off can still pause the render thread; pooling them is left for later. At 4 texels a metre a whole Preview
bake of that room takes about 100 frames, most of them the probes' folds and their readbacks.

## Paint and glass

Clearcoat adds a second, very smooth reflection on top of the surface, like the
lacquer on a car, and dims what's underneath by the light it reflects. Its roughness
and strength of reflection are fixed in `lighting.frag`, so the G-buffer stores only
how much coat a surface has.

The G-buffer holds one surface per pixel, so glass can't go through it. Glass is
shaded as it's drawn, after lighting, and tests against the depth of the opaque scene
without writing to it. Its reflection, from the reflection probes where they cover it and
the studio elsewhere, stays at full strength however clear the glass is, and only its own
colour is scaled by opacity.

`TransparentPass` draws glass and particles in one render pass, in the order
`TransparentPlan` gives: glass sorted furthest first by the middle of its bounds along
the view, with runs of the already sorted particles between. Particles are depth
tested by hand in their shader, so their pipeline keeps the depth attachment format
but always passes the test (`CompareFunction.Always`, without writes), and depth is in
`DepthReadOnlyOptimal` throughout each pass, both attached and sampled. The layer moves it back
to rest between passes, ready to sample, so the passes after read it as any other texture.

Glass sees what's behind it through `GBuffer.SceneColor`, a copy of HDR with up to 7
mips, each drawn from the one before. `MipDraws` copies HDR into the first mip with a draw
and halves it down the rest, and is made again when the targets are. Frosted glass reads a blurrier mip, about 8
mips per unit of roughness. The rendering pauses for a copy before the first glass
that can use one, and again before glass whose screen rectangle overlaps anything
drawn since the last copy, so a pane sees the panes and dust behind it. Rectangles come
from the draw's bounds sphere, or the whole screen when that reaches behind the eye.
After `TransparentPlan.MaxCopies` (4) copies, overlapping glass falls back to
premultiplied blending without bending. That fallback, and see-through ghosts, which
never copy, set the push constant `tint.w` to 0. Glass that sees the copy adds it,
times what its coverage lets through, and writes alpha 1.

Bending is one refraction at the near surface, `refract(-v, n, 1/ior)`, followed to
the opaque surface behind or half a metre, whichever is nearer, then projected to the
screen. A lookup that would land on something in front of the glass uses the straight
line instead. Glass casts a dithered shadow: `shadow.frag` drops a share of its texels
from a 4x4 ordered pattern, as much as `(1 - opacity) * 0.75`, and the soft shadow
filter and TAA average the pattern into a lighter shadow.

## Subsurface scattering

Skin, wax and jade follow Jimenez et al., "Separable Subsurface Scattering" (2015): the
lighting pass writes the diffuse light of subsurface pixels to a second target, `Scatter`,
and leaves it out of the HDR colour. Two passes of `sss_blur.frag` then spread it across
the screen and down it, the second adding the result onto the HDR colour with a
premultiplied blend whose alpha is 0. Specular light and glow stay sharp.

The G-buffer has no room for another channel, so a subsurface pixel puts its material
index, plus 2, where clearcoat goes. Clearcoat stays within 0 and 1 and foliage is
negative, so the three can't be mistaken for one another, and half floats hold whole
numbers exactly up to 2048, beyond the 1024 materials. The lighting pass and the blur
bind the material table as set 2 to read the spread and transmission. `Scatter` carries
the index plus 1 in its alpha, 0 for every other pixel.

Each tap is weighed by a Gaussian of the distance between the two points in the world,
per colour channel, with a standard deviation of half the spread. Distance in the world
rather than on screen keeps the blur the same size at any range and stops light from
bleeding across a silhouette to whatever is behind, so there is no halo. The taps reach
three standard deviations of the widest colour, at most 96 pixels, and shift a little
every frame so anti-aliasing turns the gaps between them into smooth grain. When no
material has subsurface both blur passes are skipped. With `RenderEffects.Subsurface` off, `writeSurface()` marks
no surface and the blur is skipped, so the surface is lit as plain matte.

## Decals

A decal is a box. `view.Effects.Decal` takes its matrix, a `Surface` made of textures and a
`DecalBlend`, and refuses a box that can't be inverted, a weight outside 0 to 1, a surface
shader and a 257th decal before anything is drawn. `DecalMaterials` turns each surface into
a material of its own once (colour, normal and surface textures, no flags) and hands the
renderer `FrameView.Extras.Decals`. It keeps those materials, with the frame each was last used,
until content unloads; past `MaxDecalMaterials` (512, twice what a frame can use) it lets go
of every one the current frame didn't use, so a new `Surface` value each frame can't fill the
material slots. `Renderer.Assets.DestroyMaterial` holds the slot until the frames in flight finish. `DecalBatch.Pack` checks them again and packs each one into a
160-byte `GpuDecal`: the box, its inverse, the four weights and the material index.
`DecalPass` keeps those in a vertex buffer the CPU writes for each frame in flight, read as
per-instance attributes, so the frame group is unchanged, and draws all of them in one
draw of 36 vertices per instance, through the GPU layer. `decal.vert` builds the cube from
`gl_VertexIndex` and swaps two corners of every triangle when the box is mirrored, so its
winding stays the same.

`DecalPass` runs right after `GBufferPass`, before ambient occlusion, so AO, lighting,
reflections and everything after see the decals as part of the surfaces. Its pipeline culls
front faces and has no depth attachment, so a box draws its back faces even with the camera
inside it. Nothing in front of a decal needs testing: it lands on whatever the depth
buffer holds, which is the nearest surface.
`decal.frag` reads the depth, rebuilds the world position from `inverseViewProjection`,
takes it into the box with the inverse, and discards it outside the box or at the far
plane. A pixel at the far plane has no finite position, so it is moved just outside the
box first, before its neighbours' derivatives can pick up an infinity from it. The UV is
the box's local x and -z mapped from -0.5..0.5 to 0..1. Its derivatives
are taken before any discard and clamped to four times what a flat surface at that depth
would give, so the mip doesn't jump to the smallest at a depth edge, and they're scaled by
the frame's mip bias, so render scale and TAA sharpen decals as they do the rest.

A decal fades where the surface under it turns away from the box's +Y, with a smoothstep
from `AngleFade` up to halfway to 1, and over the last fifth of its depth either way, so a
box that pokes through a corner doesn't end in a hard line. Its strength is the material's
opacity (base colour alpha times the surface texture's alpha) times that fade. Base colour
is alpha-blended, by that strength times `Color`, into RT0, with metallic left alone.

RT1 is written whole, without blending, while RT0 blends, which needs the device feature
`independentBlend`. `VulkanDevice.RequireFeatures` checks it before the device is made
and names it when it's missing. A normal can't be blended as a colour:
the decal's normal map is laid over the normal underneath with reoriented normal mapping
(RNM), so the brick's bumps show through the damp. The pass must read the normal it
writes, and a colour attachment can't be sampled while it's drawn to, so `OpaqueStage.RecordDecals`
copies RT1 into `GBuffer.NormalCopy` with `CommandList.Copy` first and the shader reads the
copy. The RNM runs in the box's frame, set up the way a mesh's is: the
tangent is the box's +X, the way u rises, the bitangent its +Z, the way v falls, and the
normal its +Y. The bitangent comes from the box's own Z rather than a cross product, so a
mirrored box still reads its normal map the right way up. The result is mixed in by strength times `Normal`, roughness by strength times
`Roughness`, and RT1's w is copied through. The copy is skipped when a frame has no
decals. The pass samples depth, which the layer leaves resting ready to sample between passes.

`RenderEffects.Decals` (bit 14) works on the CPU and has no shader flag: `DecalMaterials`
hands over no decals and the renderer packs none, so the copy and the pass are both
skipped. With `RenderEffects.Materials` off, `decal.frag` discards every pixel, so the
plain clay stays plain.

Neither reflection probe captures nor light probe updates draw decals, so a decal shows in no
reflection probe and doesn't tint the bounced light.

What it doesn't do yet:

- Decals that overlap don't stack their normals and roughness: each reads the same copy
  of the G-buffer's normals, so the later one replaces the earlier one's where both draw.
  Their colours do stack.
- Metallic and emissive aren't blended. A decal can't make a surface metal or make it glow.
- Detail textures, height maps and world variation on the decal's surface are ignored.
- The angle fade uses the bumpy G-buffer normal, so a strongly bumped surface fades in
  specks near the limit.
- `NormalCopy` costs a full scene-size RGBA16F image, kept even in frames with no decals.
- The pass has no GPU timer mark of its own: it is recorded before the G-buffer's mark, so
  its time counts toward the G-buffer in the profiler.

## Particles

A particle is a plain 44-byte struct: middle, width, linear colour and opacity, a turn,
a variant that picks its lumpy outline and a glow, its own light as a share of its colour. `FrameView.Extras.Particles` hands the renderer
up to `Particle.MaxPerFrame` (32,768) a frame; more are dropped. `ParticlePass` sorts
them furthest first along the view direction on the CPU, into the frame's own
vertex buffer, one of `FrameBuffers`, with scratch arrays made once, so nothing allocates. Each
particle is one instance of a six-vertex square facing the camera. With `RenderEffects.Particles` off, `Upload` gets an
empty span, so none is drawn.

They're drawn after lighting, sorted together with glass (see Paint and glass), so
glass covers dust behind it and dust covers glass behind it. They aren't depth
tested by the pipeline. The fragment shader reads the depth buffer itself and
thins a puff over half its width as it nears the surface behind, so dust melts into the
ground instead of showing a hard line where it crosses it. It also thins puffs the
camera is about to pass through.

Lighting is cheap but matches the scene. Each corner of the square looks up the
shadow map in the vertex shader, five filtered taps, so a puff is shaded where a tree's
shadow falls on it without any per-pixel shadow cost. The fragment shader lights a
pseudo-sphere normal, bent toward the camera, with the sky's irradiance and wrapped
sunlight, so a puff is brighter on its sunny side but never dark like a solid ball.
Point and spot lights from the pixel's cluster are wrapped the same way, with no
shadows. A glowing puff adds its colour times its glow, which can go past 1 for bloom.
Fog, haze and the underwater fade are the same as for surfaces. Colour is premultiplied.

On the Super side, a `ParticleEmitter` is an immutable list of nodes, built like a
Unity or Unreal particle graph but always a chain, never a graph with branches. The
calls that add nodes are extension methods grouped by stage: `ParticleSpawning` for the
birth time and spawn shape, which an emitter keeps one of each in its `ParticleSettings`
with the count, lifetime and seed, `ParticleMotion` for speeds, forces and motions, and
`ParticleLooks` for looks. `ParticleChecks` holds the range checks they share.
`ParticleStages` sorts the nodes into stages and every particle runs through them in a
fixed order: birth time, spawn shape, start speeds (summed), forces, motions (in
turn), then looks (in turn, multiplying from one metre, white and solid). Every node
must be a closed-form function of the particle's age, because nothing is stepped
or kept between frames. That's why forces can't be arbitrary: drag, gravity and wind
fold into one drag `k` and one steady pull `g`, wind adding `k` times its speed, so
travel is `v(1 - e^-kt)/k` and the pull adds `g(t - that)/k`. A new force has to fit
that form; anything else goes in as a motion node that moves the finished position.

Randomness comes from an integer hash. The key and the emitter's place in its
`ParticleEffect` make a seed, mixed with the emitter's own `Seed` and the particle's
number. Each node rolls its own dice, salted by its place in the list, so adding a
node doesn't change what the nodes before it roll. An effect is a list of emitters,
each with a delay and an offset; the delay is taken off the age. Spawn shapes, speeds
and offsets go through the call's transform; the from/to call stretches only the x of
shapes and offsets, so speeds keep their size. A `ParticlePlacement` carries the
transform, offset and stretch to each emitter, with the middle and upright axis that
motions turn round. Gravity, wind, sizes and colours stay
in the world. An emitter drawn alone turns into an effect once and keeps it, so a
frame allocates nothing.

## Grass

`FrameView.Extras.Grass` holds a `GrassDraw` for each ground draw: the `DrawItem` it grows on,
its `GrassSettings` and an optional `GrassDensity` map. `GrassStage` owns everything else:
`GrassPlan` is the CPU side, `GrassPipelines` holds the pipelines and the layout of the grass's group, and `GrassTargets`
holds the buffers, the ground map and each slot's bind group, made the first frame with grass. Nothing about a blade is
kept from frame to frame. Every blade comes from a hash of its point on a lattice fixed to the world, so each frame grows the same blades and they never crawl as the
camera moves. The technique follows the usual GPU grass recipe (Ghost of Tsushima's talk is the
best reference): a compute pass scatters blades per frame into a buffer, and indirect draws,
one for each detail, draw them.

Each frame has three steps, recorded between the sky and the shadow maps, under the "Grass
scatter" GPU timer:

1. `Prepare`, on the CPU, checks every draw, gives each different look a kind (at most
   `GrassField.MaxKinds`, 8; a ninth throws), and plans the squares of the lattice the camera
   sees. `GrassField.Plan` walks the 4-metre squares inside the last ring, keeps the finest
   level each square's nearest point is inside, and culls each against the camera's five
   planes, taken as tall as the last ring round the camera's height and grown by 2 metres for
   a blade's reach, since the ground's height isn't known on the CPU. At most 16,384 squares are
   kept (`GrassField.MaxTiles`), row by row, and any past that are left bare.
2. The ground map. Each ground draw's mesh is drawn from straight above into a 1024² depth
   target and a 1024² RGBA8 target that cover the last ring plus a square, centred on the
   camera and snapped to whole texels so the heights don't shimmer as it moves. Depth is the
   height, 0 meaning no ground and the greater test keeping the highest surface; the colour's
   red is how thick the grass stands there, from the draw's `GrassSettings.Density` times its
   density map (bare outside the map), and green is its kind. Where two grounds overlap, the
   higher one's look wins. Both faces draw, so a mesh wound either way counts.
3. `grass_scatter.comp` runs one workgroup per square. Each of the square's 32² points of
   the finest lattice keeps a blade only if its level is at least the square's level: level L
   holds every 2^L-th point along both axes, so each ring keeps a quarter of the blades of the
   one inside it. A kept point is jittered within its own cell of its level, so a far blade
   doesn't move when the finer ones fade in round it. It reads the ground's height and density
   bilinearly, so the density's edges are slopes the blades' thresholds fray rather than steps a
   texel wide, and its kind from the nearest texel, and drops the point where any texel has no
   ground. The density is scaled by 0.75 to 1.2 by smooth noise six clumps across, so a field's
   edge wanders. It finds its clump as the nearest of the Voronoi middles scattered one per
   `ClumpSize` cell, and takes its lean, height and shade from the clump's shared hash.
   `bladeStands` decides whether the blade grows: where the density is 0.8 or more each blade's
   own hash is compared with it, and as the density falls toward 0.2 the comparison blends to
   the blade's squared distance from its clump's middle (over `GRASS_CLUMP_DISC`, the disc a
   clump covers), so thin grass keeps the blades near each clump's middle and grows in tufts,
   with about the same share standing either way. A tuft's blades are tallest in its middle and
   splay out from it. Blades shrink away over the last 30% of their ring
   (`GrassField.FadeShare`), and widen by 2 to the power of the summed fades of the rings
   they're past, so the width grows smoothly rather than stepping at each ring, but never past
   half their height, which keeps a short, fading blade from lying as a wide flake that catches
   the light. A last sphere test against the planes drops blades out of view.

Survivors are sorted into three details by their distance across the ground: drawn in full
inside `GrassField.FullDetailShare` (three quarters) of the first ring, with two rows to the
second ring, and as one triangle past it (`GrassField.DetailDistances`, in the `details`
uniform). Each detail has its own region of the blades buffer (`GrassField.DetailBlades`:
32,768, 131,072 and 131,072, starting at `DetailStart`, in the `regions` uniform) and its own
16 bytes of indirect args, and a blade is appended with an atomic on its detail's count; past
the region's room the add is undone and the blade dropped. `GrassStage.RecordBlades` makes one
indirect draw a detail, passing the detail in the push constants so `grass.vert` reads its
region and its vertex count.

Each blade is 48 bytes: root and height, the way it faces with its width and bend, the way out
from its clump's middle, its tint and its kind. The tint is `packUnorm4x8` of its brightness
(from the clump, the blade and the patch noise), its yellowing (from noise three clumps across
and the clump), its dryness (from thin grass) and the density round it. `grass.glsl` turns a
blade in full into seven points, two at each of three rows and the tip, drawn as five triangles
from 15 vertices with no vertex buffer; with two rows it is five points and three triangles
from 9 vertices, and with one, a single triangle (`grassRows`). The spine
is a quadratic curve from the root, up, to a tip bent over by `Bend` and swayed by the same
wind noise `wind.glsl` gives meshes, kept to the blade's length so the wind bends rather than
stretches it. Seen edge on, the ribbon turns toward the camera and widens by up to 30% so it
never thins to nothing, and further off it turns fully, as a far blade stands for the ground
round it. Its normal is rounded across it and leans out from the clump's middle, so a clump
shades as one tuft, and further off it leans further up, so far blades shade like a lawn rather
than glinting one by one. `grass.vert` works out the blade at this frame's time and at last
frame's for the motion vectors, so anti-aliasing keeps swaying grass steady.

`grass.frag` writes the G-buffer as surfaces do: the colour runs from `BaseColor` at the root to
`TipColor` at the tip, yellowed, faded toward straw by dryness and scaled by brightness from
the tint, with the top quarter brightened. The root's colour is darkened by up to
`GRASS_ROOT_DARK` and its occlusion lowered where the blades round it stand thick. The
translucency goes negated into the clearcoat channel through the same
`foliageChannel` foliage uses, from `gbuffer_marks.glsl`,
so the lighting lets a low sun behind the grass shine through it. For foliage, `lighting.frag`
adds a forward-scattering term to that, `FOLIAGE_SCATTER` times the view's alignment with the
sun to the power `FOLIAGE_SCATTER_POWER`, so leaves and blades seen against a low sun glow
most. The blades draw two-sided, in a pass of their own over the G-buffer right after its own
draws, loading what they left, so the ground is already in the depth buffer. The marks before
and after that pass time it as "Grass blades". After the sun's cascades are drawn,
`SunShadows.Finish` draws the blades of the two nearer details over cascades 0 and 1
(`GrassStage.ShadowDetails` and `ShadowCascades`), one pass for each that loads what the
casters left, timed as "Grass shadows". Further cascades and the one-triangle
blades cast none, as their shadows would be under a texel. Only blades in the camera's view
were scattered, so a blade just off screen casts no shadow.

The descriptor set holds the uniforms, the planned squares, the blades, the indirect args and
the two ground maps, written through `Descriptors`. The buffers and maps are made the first
frame with grass and kept. The uniforms and squares sit in one buffer the CPU writes per frame in
flight; the blades and args are one device buffer shared by the frames. `Record` resets the
args by copying them from `ArgsStart`, a small buffer holding each detail's vertex count and no
instances, since WebGPU can't write a buffer from inside a command encoder. The copy waits for
last frame's indirect draws, and the scatter's dispatch is waited on by this frame's, so the
grass places no barriers of its own.

The grass draws through the GPU layer. `GrassPipelines` makes its three draw pipelines through
the layer, with the frame's group, the materials' layout, adopted, and the grass's own group layout
made by the layer, and makes the scatter a `ComputePass` with the same. Each ring slot has a bind group
of its own, made from that layout once the ground map is made, and every grass pipeline sets groups 0 to 2 itself, since its constants differ from
the scene's and Vulkan won't keep sets bound across layouts that differ.
`GrassTargets` makes the blades, the args, `ArgsStart` and the two ground maps through the layer, which moves the maps
in and out of their passes and leaves them resting ready to sample. The ground map is a pass with both maps cleared first.

`RenderEffects.Grass` off, or no grass in the frame, leaves `Active` false and every step and
draw returns at once, so a frame without grass costs nothing. `RenderSettings.GrassDetail`, from
`MinGrassDetail` 0.25 to `MaxGrassDetail` 2, scales `GrassField.BaseRadii` (16, 36, 80 and 160
metres) and with them the detail distances. On the Super side, a `Grass` component reaches the view through `WorldFrame` as
`ModelOptions.Grass`, `DressedDraws` makes a `GrassDraw` for each shown part of the model, with
its `GrassMap`'s texture looked up on the GPU, and `FrameMaker` leaves them out when the switch is
off. The frame's buffers are reused, so grass allocates nothing per frame.

## Custom shaders

A surface shader is a game's own fragment shader for the G-buffer pass. It decides
what a surface is made of (colour, metalness, roughness, normal, glow), and lighting,
shadows and post-processing treat the result like any other surface. A shader can't
change how light behaves, which keeps every material consistent and keeps the benefit
of deferred rendering.

```glsl
#version 460
#extension GL_GOOGLE_include_directive : require
#include "surface.glsl"

void main() {
    Surface surface = materialSurface();
    surface.emissive += materials[draw.material].shaderParameters[0].rgb * sin(frame.time);
    writeSurface(surface);
}
```

`materialSurface()` gives the surface the material's textures and values describe, so
a shader only changes what it cares about. A shader can also read `inUv`, `inPosition`
and `frame`. Each material carries eight `vec4`s in `shaderParameters`, four textures
read with `shaderTexture(slot, uv)` and four texture arrays read with
`shaderLayer(slot, uv, layer)`, where a fractional layer blends two layers. Unset slots
read white. A texture array comes from `Renderer.Assets.CreateTextureArray`, which stacks
same-sized images with the same mip count. Terrain uses this: one array of ground
colours, one of their normal maps, a splat texture in a slot and thresholds in the
parameters, as `examples/Terrain/Shaders/terrain.frag` shows. A game compiles
the shader with `glslc`, with `src/Rendition/Shaders` on the include path, and passes
the result to `Renderer.Assets.CreateSurfaceShader`, then sets `Material.Custom.Shader`. Importing
`src/Shaders.targets` does the compiling. `src/Rendition.Sample/Shaders/glow_bands.frag`
is a working example, shown by `--glow`.

Each shader adds a pair of pipelines to the G-buffer pass, built while loading. Picking
one in `Render` is an array lookup, so it allocates nothing.

## Height and detail maps

`materialSurface()` moves the UV by the height map before it reads anything, using
parallax occlusion mapping: it steps along the view ray in tangent space until the ray
drops below the height field, then interpolates between the last two steps to find where
it crossed. Grazing views take more steps, from 8 looking straight on to 32 edge on, and
the view's slope is clamped at 0.1 so the slide can't run off to infinity at the horizon.
`HeightDepth` is in metres, so the shader turns it into UV units with the surface's UV
density, found from the screen derivatives of `inPosition` and `inUv` (`uvPerMetre` in
`surface.glsl`). A box and a plane built with the same `uvPerMetre` then sink the same
depth whatever their size. Every texture read after the shift uses `textureGrad` with the
derivatives of the original UV, because the shifted UV jumps at the edges of the grooves
and plain `texture` would pick the wrong mip there, which shows as a speckled outline.
The derivatives are taken before any branch, as GLSL needs them in uniform control flow.

The effect fades out between 15 and 25 metres from the camera: past that a groove is a
pixel or two and the normal map carries it, and the steps would cost a full-screen pass
of texture reads for nothing. A material without a height map gets white and a depth of
0, and returns at once.

A graph material's height map is its graph's own `Height`, `Depth` deep, so its mortar
and grooves sink in without a rule naming a texture. A detail graph is run like the main
one. Its normal map goes in as the detail normal, and its colour as a grey detail colour,
each pixel's linear brightness divided by the image's average and scaled to 128, which the
shader reads as 1. `DetailScale` defaults to the main graph's `Width` over the detail's.

## Mask bakes

`MaskBaker` in `Super.Cook.Models` bakes a material's wear and dirt masks while its model
cooks. The cooker gathers every triangle of the material, across all its meshes, into one
`MeshData`, laid out by the second UV set (`Vertex.Uv2`: the file's `TEXCOORD_1` when it's
fit for a lightmap, or one the cooker [unwrapped](#lightmap-uvs)), and bakes it into
one 1024-pixel RGBA texture, compressed as BC7. The first UV set can't hold masks, because
graph materials tile it in metres and many places share a texel.

Before baking, `MaskBaker.Problem` rasterizes the UV set and stops the cook at the first
texel two triangles cover, or a UV outside 0 to 1. A set that passed the lightmap check
passes this too, so it is a guard rather than a message a user sees. The check counts only texels well inside
a triangle, so neighbours that share an edge don't count as overlapping. The bake then
rasterizes again, and for each covered texel works out the point on the mesh and its face
normal, and traces rays against a `Bvh`, a median-split bounding volume hierarchy over the
triangles:

- Red is curvature. 16 rays run along the surface in every direction, once from 1 mm below
  it and once from 1 mm above. A ray from below that leaves through another face has found
  a convex edge, and one from above that meets another face a concave corner. Each hit
  counts more the closer it is, out to 2.5 cm, so a worn band is about 1 to 2 cm wide once
  the shader's threshold cuts its tail. How much the face turns counts from 20 degrees,
  fully at 45, so the shallow folds between a rough face's triangles, or a flat quad's
  diagonal, don't read as edges. The texel is 0.5 plus half of the strongest convex hit
  less the strongest concave one. This tells a stave's edge from its flat face whatever
  the mesh's normals are, where comparing vertex normals would miss a flat-shaded or split
  edge, or see every vertex of a smooth one alike.
- Green is the share of the sky the point sees: 64 cosine-weighted Hammersley rays, turned
  by a hash of the texel so neighbours don't band, out to 0.5 m against the material's
  meshes and the rest of the model. Only triangles of the rest whose bounds come within
  0.5 m of the material's bounds go into its `Bvh`, so a small material in a big model
  doesn't trace against all of it.
- Blue is the height above the lowest point of the texel's own mesh (the cooker's part,
  one node and material), over 0.3 m or the mesh's own height if that is less, up to 1. So
  each crate, stone and the barrel get dirt at their own foot, whatever stands lower in the
  same material, and a 10 cm stone darkens towards its base rather than all over.
- Alpha is the wear breakup: two octaves of value noise over the position, in cells of
  8 cm, pushed apart by a smoothstep from 0.35 to 0.65, so an edge is rubbed in patches
  and its two faces agree. It's baked rather than worked out in the shader, which has no
  object-space position.

Texels no triangle covers read as flat, open, high and fully broken up, (128, 255, 255, 255),
which is clean. Eight rings around each island take the average of their covered neighbours,
so bilinear filtering and the first mips at an island's edge read the island. The texture
is sampled with a clamp-to-edge sampler (the clamp sampler of the `BindlessSet` the table writes its slots into), so an island
at the border never filters in the opposite side. The sampler belongs to the texture, not the
material: `CreateModel` creates mask textures with `TextureEdges.Clamp`, and the slot's
descriptor is written once, so a texture another material tiles is never changed under it. Each texel is independent, so rows run
in parallel.

`applyLayers()` in `surface.glsl` runs inside `materialSurface()` after world variation, and
returns at once when `RenderEffects.WearAndDirt` is off. Wear is
`smoothstep(0.55, 0.8, red)` times alpha and its amount, and dirt is the larger of the
hollowness, `smoothstep(0.25, 0.75, 1 - green)`, and the nearness to the foot, `1 - blue`,
times its amount and `1 - wear`. The hollowness threshold keeps a face that only stands
beside a wall, such as the barrel's back, from greying all over. Each tints rather than covers: the colour mixes towards
`clamp(colour * layer * 2, 0, 1)`, with the layer colour turned from the rule's sRGB to
linear by the cook, so the grain under it stays, and its roughness mixes in unless that is
negative. A material without masks has amounts of 0 and returns before reading the
texture. The cook ignores `bakeMasks` on a transparent material, with a warning, since the
transparent pass doesn't apply the layers. The masks are in the model's `.rmodel` as
`MaterialMasks`, and in `GpuMaterial` as `MaskTexture`, `WearRoughness`, `DirtRoughness`,
`Wear` and `Dirt`, each layer a `vec4` of colour and amount. `Vertex` grew from 56 to 64 bytes for `Uv2`, which `gbuffer.vert` passes
on at location 4.

## Occlusion maps

A material's occlusion texture (`Material.Textures.Occlusion`) rides the channel the G-buffer
already had for it: the alpha of RT1, which `lighting.frag` multiplies into the screen-space
occlusion as `ao` before it darkens the environment, the probes and the bake and feeds
`specularOcclusion`. Before, every surface wrote 1 there, or `WATER_SIDE` for puddle water,
which still wins, since water lies open over the hollows. Direct light never reads it.

`materialSurface(uv)` reads the texture's red into the global `surfaceOcclusion`, as
`applyPuddles` sets `puddleWater`, and `waterSide()` in `writeSurface` writes it. A global
rather than a `Surface` field keeps every surface shader that builds its `Surface` by hand
(the Archer clearing, Terrain, and any game's) compiling and writing 1, where a new struct
field would be left undefined. With `MaterialFlags.OcclusionOnUv2` (bit 128,
`MATERIAL_OCCLUSION_UV2`) it reads `inUv2` with its own derivatives, which the height map
doesn't shift, since that layout isn't the colour's; otherwise it reads the parallax-moved
`uv` like the other textures. The flag comes from the draw's material, so the branch is
uniform and its derivatives are safe. With materials off the clay writes 1. A material
without a texture reads the white one, one extra fetch of a 1x1 texture.

`GpuMaterial.OcclusionTexture` goes after `dirt`, at byte 320, since the padding after
`MaskTexture` holds the glass's `softEdge`. std430 rounds the struct up to a whole 16 bytes,
so it grew from 320 to 336, and `GpuMaterial` pads the last 12 by hand (`EndPadding`). It's
the tenth of a material's own texture slots in `MaterialTable`, so destroying the material
frees it. On the C# side the first 48 bytes, the wear and dirt layers and the toon fields are
grouped as `GpuSurface`, `GpuLayers` and `GpuToon`; every field is four-byte aligned, so the
groups move no offset, which `GpuMaterialTests` checks field by field.

`ModelData.MaterialOcclusion` holds each material's occlusion texture, -1 for none, and is
empty when no material has one, like `MaterialShaders` and `MaterialMasks`. It isn't a field
of `ModelMaterial`, which the file writes as a raw array, and the file's version stays 14:
the occlusion is an optional section after the textures, a byte (`OcclusionSection`, 1) and
the array, which a model without occlusion leaves out. The reader takes one more byte after
the textures, and the end of the stream means there is none. A cooked model's bake id is the
hash of its file, so every model cooked before keeps its bytes, its ids and its bake. A
generated mesh's `BakeIdentity` likewise only hashes the occlusion texture when there is one.
`EdgesOf` clamps an occlusion texture on the second set, which is an atlas of islands like
the masks, and leaves one on the first set repeating.

The model cooker asks Assimp for a glTF material's occlusion as its `Lightmap` texture,
which is where Assimp's glTF importer files `occlusionTexture`, with the UV set from
`GetMaterialTexture`'s `uvindex`. `OcclusionWanted` settles the file, the set and a rule's
`occlusion`, `occlusionUv` and `noOcclusionMap` while the materials import, but the texture
is only added once `LightmapUvs.Make` has settled each material's second set. `LightmapUvs.Make` returns
the materials whose set it made (unwrapped or recalled), and `AddOcclusion` leaves out, with a
warning, an occlusion texture on the second set of one of those, so the image is never cooked
for nothing. `TextureCompression.Compress` takes the occlusion textures as BC4 in its `extra`
list, beside the masks as BC7, since they're named outside `ModelMaterial`.

A generated mesh's `WithLightmapUvs` throws rather than replace a `Uv2` its surface reads
occlusion through, which also covers `content.Mesh(..., isStatic: true)`.

## Toon shading and outlines

A toon or outlined pixel has to tell the deferred lighting which material it is, and the
G-buffer has no room for a shading-model id. Subsurface pixels already write their material's
index plus `SUBSURFACE_MARK` in RT2's alpha, so `writeSurface` marks toon (`MATERIAL_TOON`) and
outlined (`MATERIAL_OUTLINE`) materials the same way, and `lighting.frag` reads the flags of
the marked material: toon wins, and a pixel is subsurface only when the material has a radius
and subsurface isn't off. This is why a toon material loses clearcoat, foliage and
subsurface. `MATERIAL_TOON` is bit 16, set by `GpuMaterials` from `Material.Toon` rather than
from `MaterialFlags`, so a material can't be marked toon without its settings.

`GpuMaterial` grew from 336 to 352 bytes: `toonSteps`, `toonRamp` and a padding take the 12
bytes std430 left after `occlusionTexture`, and `toonRim` is a `vec4` after them. The ramp is
the tenth of a material's own texture slots. `toonSteps` is 0 when there is a ramp.

In the light loops the visibility (shadow map, contact shadow, mask) is worked out as before,
then `toonLight()` replaces `shade()`'s diffuse and specular with banded ones that already hold
it, and the visibility is set to 1 so it isn't applied twice. The bands are
`floor(k) - 1 + smoothstep(0, TOON_EDGE, fract(k))` with `k = arriving * steps + 1 -
TOON_FIRST_BAND`, so the first band starts just past the terminator and each edge is softened
over 4% of a band; a fixed softness, since derivatives aren't defined inside the light loops,
which `continue`. A ramp is read at `arriving`, kept half a texel inside its ends. The spot is
where GGX's distribution, scaled to 1 at its peak (`D * pi * alpha^2`), times the arriving
light passes 0.5, faded out between roughness 0.65 and 0.75. A toon pixel takes the
`Graphics.Lighting.Specular` off path (no environment reflection, metal drawn in its colour, f0 0), and
its soft light is read for the normal (0, 1, 0), so the environment adds one flat colour.

The outline is worked out in `lighting.frag` too, for marked pixels whose material has
`MATERIAL_OUTLINE`, before the underwater and fog code so both apply to it. `outlineCoverage`
looks at eight pixels `frame.outline.w` scene pixels away and draws the line where one is the
sky, lies more than 6% further from the camera, or has a normal more than about 41° off
(cosine 0.75). Distances come from each tap's position rebuilt through `inverseViewProjection`,
so it holds for any projection. Testing only further neighbours keeps the line on the
outlined surface's side of the silhouette. `Outlines.Pack` turns the view's thickness from the
picture's pixels to the scene's (`GBuffer.Extent.Width / FrameView.Width`). Reflection probe
captures draw no outlines. The two uniforms, `outline` and `outlineFade`, sit after
`flatReflection` in the frame block.

A cooked model keeps toon settings in a second optional section after the textures
(`ToonSection`, 2, after the occlusion's), an array of `(steps, ramp, rim)` with 0 steps for a
material that isn't toon, and its outline in `ModelMaterial.Flags`, so a model with neither
keeps its bytes and its bake ids. The reader reads sections until the stream ends. A generated
mesh's `BakeIdentity` hashes toon and outline only when the surface has them.

## Texture mips, roughness and compression

`TextureData.FromRgba` builds a texture's mips one level from the next with a separable
Kaiser-windowed sinc (radius 2 pixels of the smaller level, alpha 4), not a 2x2 box. A
box softens a little more at every level, so a distant wall blurs sooner than it needs to.
The filter wraps at the edges, as tiling textures do, filters colour in linear light, and
clamps the slight overshoot its negative lobes give at sharp steps. Normal maps are
renormalised after each level.

A cut-out's colour texture, and a surface texture its rule names, then keep their alpha
coverage (`CutoutCoverage.Keep`, after Castaño's coverage-preserving mipmaps, as in
The Witness). Filtering averages a thread a pixel wide with the clear pixels beside it, so a
few levels down its alpha is under the cutoff and it vanishes: a cobweb breaks into dots a
few metres away, and grass tips thin out. For each smaller level the cook scales alpha by
the factor that makes the share of pixels at or above the cutoff nearest the full-size
level's share. The share only grows with the factor, so a binary search over 0 to 255
(32 halvings) finds it, and the two ends it closes on are compared at the end, since the
share moves in whole pixels; 1 wins a tie. Counting goes through a 256-bin histogram of
the level's alpha bytes, with the same rounding the scaled bytes get, so the search is
cheap and the result deterministic. Each level is scaled from its filtered alpha, not from
the scaled level above, so the error doesn't build up. Colour and level 0 are left alone.

The cutoff a texture keeps is the material's cutoff over its colour's alpha
(`BaseColor.W`), since the shader cuts by the product. Only materials with an
`alphaCutoff`, from the rule or a glTF `MASK`, get it: blended, dithered and opaque
textures keep the filter's mips byte for byte, and a texture with no pixel past the cutoff,
or none below it, is left as it is. It's its own phase, `keep alpha coverage`, in
`--timings`. The cutoff is part of the shared-texture memo's key and of each model's
texture key, so one image cut at two cutoffs is two textures. The compressed-texture
step's key hashes every level's pixels, so a new cutoff misses it, and the model cooker's
version went to 16 so every model with a cutoff cooks again.

When the colour texture and the rule's surface texture both have alpha under 1 somewhere,
the shader cuts by their product, and each keeping its own coverage doesn't keep the
product's: over a surface alpha of 0.63 a thread the colour kept at just over a half falls
under a cutoff of a half. `ModelTextures.CutoutPartner` sees that both carry partial alpha,
and then only the colour is scaled, by the overload of `KeepAlphaCoverage` that takes a
partner, while the surface keeps the filter's mips. Its search is the same, but it counts
pixels whose product passes. For each partner byte p the least colour byte that passes is
`ceil(cutoff * 255 * 255 / p)`, and a 256 by 257 table of running counts, by colour byte
and by that threshold, answers how many pass at a scale with one look per colour byte. The
partner is read at the level that covers the same part of the surface, at the nearest
pixel, so the two may be different sizes. When either texture is opaque the product is the
other's alpha, and each keeping its own is exact, so that path is unchanged. The surface's
file hash is part of the colour's memo and texture keys, and the cooker's version went to 17.

![The cobweb in --leaves from about 6 m: left, filtered mips leave one dot of the web and thin the dry grass; right, mips that keep their coverage keep the threads and the grass](media/alpha-coverage-mips.webp)

The model cooker then widens each surface texture's roughness by its normal map
(`RoughnessWidening.Widen`, after Toksvig 2004 and the vMF form of Han et al. 2007).
Each level's normals are the plain average of the full-size normals they cover, left
unnormalised, and the shorter that average, the more the bumps under the pixel disagree.
The length gives a von Mises-Fisher sharpness `κ = (3r - r³) / (1 - r²)`, whose slope
variance `2/κ` adds to the GGX alpha squared. A distant wall keeps the broad highlight
its bumps gave it up close, instead of turning smooth and shiny as the normals average
flat. Level 0 is left as it is, and a surface texture used with two normal maps is
widened by the first.

Last of all, after the checks that read pixels, `TextureCompression` block-compresses
every texture a material points to: normal maps as BC5, height maps as BC4, and colour,
surface, glow, detail colour and baked masks as BC7. `TextureData.Format` carries
the format through `ModelData` (which gained it in version 9) and the shared `RTEX` objects
(version 2) to `GpuTexture`, which picks the Vulkan format (sRGB for BC7 colour) and sizes
each level by 4x4 blocks.

Before it compresses, `BlockSize.Fit` scales a texture whose width or height isn't a multiple
of 4 to the nearest one (halfway goes down, so 4098 is 4096, and nothing is under 4). Vulkan
takes any size, but WebGPU refuses a BC texture whose first level isn't whole blocks; the
texture then fails, the bind group holding it fails, and every frame's commands with it, so
the Reef drew black because of the tuna's 4098-pixel eye and normal maps. Each level is
scaled bilinearly from the level of the same number, not rebuilt from the first, so what was
done to the levels, such as a cut-out's kept coverage, carries over. The step cache's reads
check against the fitted size. Uncompressed textures keep their size and pixels. The scaling
is `PixelScale.Bilinear` in `Super`, which the game also uses: an interface image is laid out
at the cooked texture's `SourceWidth` and `SourceHeight`, and `DecodePixels` scales its
decoded pixels back to that size, so a 6 by 3 icon stays 6 by 3 on screen and in `ReadPixels`.

BC4 and BC5 go through BCnEncoder.NET at its `Fast` quality, which measured within 0.05 dB of
`Balanced` on the Courtyard's normal and height maps. BC7 goes through the cook's own
`Bc7Encoder`, since BCnEncoder.NET's BC7 searches every mode and ran at under half a million
pixels a second, about 90% of a cold Courtyard cook. `Bc7Encoder` tries each 4x4 block in mode 6,
one RGBA line with 16 steps: the endpoints start at the ends of the block's principal axis
(power iteration on the covariance), each endpoint's shared low bit is picked from the four
pairs, and two rounds of least squares refit the endpoints to the indices chosen. A block
whose alpha isn't all 255 is also tried in mode 5, with each of its four rotations, which
puts one channel on a line of its own, since a mask's four channels vary apart. The one
with less squared error is written. A fully opaque block keeps alpha 255 exactly. It
runs block rows in parallel and is deterministic. On the Courtyard it is about 1 dB below
BCnEncoder.NET's `Balanced` for colour and surface textures (51.2 against 52.2 dB on the
bricks), and up to 1.5 dB below on masks' colour and 3.5 dB on their alpha, at a hundred or
more times the speed.
`Bc7Encoder.Version` goes up whenever its output changes, which misses the step cache.

`TextureCompression` and `Bc7Encoder` live in `Super.Cook`, in `Textures/`, so the models
cooker, the material cooker (`Super.Cook.Materials`) and the plain `TextureCooker` share
them. `Super.Cook` is the one project all three reference; a project of its own would only
have added a reference. The material and texture cookers build the full mip chain with
`TextureData.FromPixels`, the same Kaiser filter in linear light the game used to run at load,
and compress each level: a graph's `#color` (sRGB) and `#surface` as BC7, `#normal` as BC5 and
`#height` as BC4, red only, and a texture as BC7, or BC5 for a normal map. Neither keeps cut-out
coverage nor widens roughness, as the models cooker does, since neither knows a cutoff or a
normal map to widen by. Their versions fold in `Bc7Encoder.Version`, and their
`compressTextures` setting is in the cook key like any other.

They write cooked texture (`STEX`) version 2: magic, version, width, height, kind, a
normal-map byte, the `TextureFormat`, the number of levels, then each level largest first,
sized by `TextureData.LevelSize`. Version 3 is the same sampled nearest. A texture scaled to
whole blocks (see `BlockSize` below) adds 2 to the version and puts the width and height of
the image it was cooked from after the level count, as `SourceWidth` and `SourceHeight`. Only
such a texture writes them, so every other cooked texture kept its bytes, and the light bakes
that hash a model's shader textures stayed fresh. An RGBA8 texture has exactly one level, and
`CookedTexture.ToTextureData` builds its mips with `FromPixels` when it loads, as before; a
compressed one has the whole chain and is handed to the renderer as it is. Reading the header
checks the version, the format, the level count and that the length is exactly what they add up to,
so a version 1 file, or a cut-short one, says `<name> is not a current cooked texture. Cook
again.` The readers on the CPU decode instead: `CookedTexture.DecodePixels` runs level 0
through BCnEncoder.NET's decoder (which `Super` now references), copies BC4's red to green
and blue, and rebuilds a BC5 normal map's blue from red and green as the shaders do.
`GameImage.ReadPixels` uses it, and so does `ItemReads.LoadImage`, because interface
images build alpha-weighted mips with `ImageMips` that the cooked mips don't have. So a
compressed image is smaller on disk only, and is uploaded as RGBA8. The cooker can't tell an
image from a texture, since which one a file is depends on the code that loads it, so UI
images aren't left uncompressed by default; a game turns `compressTextures` off for them
with a rule, as Crafting does for `icons/**`.

On the GPU a BC5 texture samples blue as 0 and a BC4 one green and blue as 0. The built-in
shaders read normals through `normalFrom` and heights from red, and a surface shader that
reads a cooked normal map must use `normalFrom` too; the Archer clearing's ground did
`.xyz * 2.0 - 1.0` and went dark until it did. The plain texture cooker can't keep cut-out
coverage, because a cutoff belongs to a model's material and a `Surface` has none.

Compression would undo a cut-out's kept coverage. A few levels down, the filter leaves much
of a thin cut-out's alpha just either side of the cutoff, and BC7 moves alpha by a few
steps, so before this a strand pattern at a cutoff of 0.3
went from 20% passing to none on its 8 by 8 level, and a grid lost a tenth of its pixels at
64 by 64. So `TextureCompression` hands each cut-out texture its cutoff, the material's
cutoff over `BaseColor.W` as above, and compresses every level but the full-size one
through `CutoutEncoder`. The encoder is told the alpha byte the cutoff falls on, and
picks between mode 6 and mode 5, and among mode 5's rotations, by how many pixels' decoded
alpha lands on the other side of it first and by squared error second, since mode 6 ties
alpha to the colour's line and a colour gradient across a block drags it across the
cutoff. The level is then decoded with BCnEncoder.NET's decoder and its passing pixels
counted. When the count is more than 1% of the level's pixels from the uncompressed count,
or more than one pixel on a level under 100 pixels, the alpha is stretched away from the
cutoff, 2, 4, 8 and then 16 times its distance from it in bytes, encoded again, and the
first stretch near enough is kept, else the nearest. The stretch is about the cutoff itself
and keeps each byte on its side of the threshold, so which pixels pass is unchanged, and
so is where the cut falls between two pixels as the sampler blends them, unless a byte
hits 0 or 255. Only how far each byte sits from the cutoff grows, past what BC7's error
can carry back. The full-size level is left as it was, and its drift measured under 0.5%.
`TextureCompressionTests` checks the strand pattern at cutoffs of 0.3 and 0.5 from 128 by
128 down to 4 by 4: each level's passing pixels stay within 1% of the uncompressed count,
or 2 pixels on the small levels. The cutoff is part of the compressed-texture memo's key and
the step cache's key, and the model cooker's version went to 18.

A material whose colour and surface both carry alpha (above) keeps its product's coverage
through compression too. `CoverageClaims` sees both textures' partial alpha,
leaves the surface whole, so its alpha is encoded plainly and never stretched, and hands
the colour the uncompressed surface as its partner. Each pixel of the colour's level then
has its own threshold, `ceil(cutoff * 255 * 255 / p)` over the partner byte p under it, read
as `KeepAlphaCoverage` reads it, and the stretch is about each pixel's own cutoff in bytes,
so it keeps which products pass. The encoder's hint knows one threshold only, so it's left
out over a partner. Stretching the surface about the cutoff, as before, moved the product:
at a cutoff of 0.5, a colour alpha of 0.8 over a surface of 0.6 fails (0.48), but the surface
stretched twice from the cutoff reads 0.7 and the product passes. The partner's pixels go
in the step cache's key, and the model cooker's version went to 19. When two cut-out
materials want different coverage from one texture, the first one's is kept and the cook
warns, since one compressed texture can keep only one. The models cooker gives each cutoff
its own texture, so only a hand-built `ModelData` can do it.

Compressing is memoised on the shared `TextureData` it starts from, so an atlas a kit shares
is compressed once per process and its compressed copy is written and hashed once. A failed
compression isn't kept, so a watch cook tries it again. The memo goes by object, so it
misses textures each model makes for itself: a surface texture `WidenRoughness` widened,
graph textures and baked masks. Those are compressed once per model. Copies that come out
the same are still stored once, since objects go by the hash of their bytes. BC5 keeps only red and green,
so shaders rebuild the normal's z from them (`normalFrom` in `surface.glsl`) for every
normal map, compressed or not.

While TAA is on, the frame block's `mipBias` (`FrameUniforms.CountBlock.MipBias`) is -0.75 and every material read is biased by
it: `textureGrad` derivatives are scaled by `exp2(mipBias)` in `surface.glsl`, and plain
`texture` reads in surface shaders and glass take it as the bias argument. Each frame
alone would shimmer at that level, but TAA's jittered blend settles it. While FSR draws the
picture it is FSR's own rule instead, log2(scene width / window width) - 1: -1 at a render
scale of 1 and about -1.58 at 0.67. Probe captures
and frames with anti-aliasing off use 0. The finish pass's sharpening is
contrast-adaptive (after AMD's CAS): each neighbour's negative weight is the post
`Sharpen` times 0.2 times `sqrt(min(low, 1 - high) / high)` per channel, where `low` and
`high` are the darkest and brightest of the cross, then the result is normalised and
clamped to that range. Faint detail is sharpened most, and strong edges hardly at all.

`MaterialFlags.WorldVariation` multiplies the colour by a blend from `(0.8, 0.77, 0.74)`
to `1.1`, and the roughness by 1.08 down to 0.94, by two octaves of value noise over
`inPosition` (about 3 m and 0.8 m), so the variation never repeats with the UVs.
`MaterialFlags.Dithered` discards G-buffer pixels whose opacity is at or below a per-pixel
interleaved gradient noise threshold that moves each frame, and `shadow.frag` does the
same against its 4x4 ordered pattern, so TAA and the shadow filter average both into a soft fade. A dithered
surface writes its own normal and roughness where it draws, so the surface behind loses its
bumps there. A projected [decal](#decals) blends into what's under it instead.

`MaterialFlags.Puddles` runs `applyPuddles` at the end of `materialSurface(uv)`, so custom
surface shaders that start from it get wet too. It does nothing unless `frame.puddles.z` is 1,
which the renderer writes only when the view set a level and `RenderEffects.Puddles` is on;
the shader also checks `OFF_PUDDLES`. The surface height is `inPosition.y + (height - 1) *
heightDepth`, with the height map read at the parallax-shifted uv (white when the material has
no `heightDepth`). With `below = level - surfaceHeight`, water is `saturate(below / 0.003)`, so
the shore is 3 mm soft, and damp is `saturate(1 + below / band)`. Damp mixes the colour towards
its square and the roughness towards half; water then mixes in roughness 0.03, metalness 0, the
colour towards a turbid near-black brown, `PUDDLE_TURBID` (0.01, 0.0085, 0.006), by `saturate(below / 0.04)`,
so deep water hides the ground under it and what it reflects reads on a dark sheet, and a rippled up normal. The
ripples are two layers of the same value noise `worldVariation` uses, over x, z and time, 0.3 m
across at 0.4 Hz and 0.11 m at 0.9 Hz, each drifting a wavelength a cycle, whose slopes come
from forward differences and are scaled to a 1 mm wave. In the lighting pass water's f0 is
`WATER_F0` (0.02, in `common.glsl`) rather than the dielectric 0.04, and its colour is multiplied
by `1 - fresnelSchlick(nDotV, f0)` before any light, so the body shows only through what the
reflection leaves. The direct light's own `1 - F(v·h)` then stands for the light getting in.
The reflection is only about a quarter of the light from a standing eye (nDotV near 0.25), so
the body has to be this dark: at the old 0.045 the sunlit silt outshone the mirror several times over
and the puddle read as a grey lid. `Passes/Puddles.cs` does the height and wetness sums and
`WaterFresnel` and `WaterBody` for the tests, and `PuddleTests` reads `surface.glsl`,
`common.glsl` and `lighting.frag` to check the shader's constants and sums match it. The G-buffer gets the wet surface, so screen-space reflections, the
reflection probes and the sky give the water its mirror with no extra pass. The depth buffer
holds the ground under the water, though, and a reflection traced from there runs straight into
the sides of its own hollow and comes back as dark wet mud. So a pixel that is at least half
water sets `puddleWater`, and `writeSurface` writes `WATER_SIDE` (2) in RT1's w, where 1 or -1
says which side faces the camera. The lighting pass reads w above 1.5 as water: it moves the
pixel's position up its view ray to the level (`onWaterSurface`, which unprojects a second,
nearer point at the same uv so it works under any projection), and takes the screen-space
occlusion and bent normal as open, since the occlusion pass also saw only the hollow. Shadows,
lights, the trace, the probe's parallax and fog then all work from the water's surface. With
`RenderEffects.Materials` off, `writeSurface` runs `applyPuddles` on the plain clay with no
height map, so the clay still gets wet.

Wind moves vertices, so it lives in `wind.glsl`, which `gbuffer.vert` and `shadow.vert` both
include: the shadows sway with the mesh because the same sum runs in both. The frame block's
`wind` holds the way the wind blows, flattened onto the ground and scaled by its strength, in
xyz, and the gustiness in w; `Passes/Wind.cs` packs it, and sends all zero with no wind, a
calm or `RenderEffects.Wind` (bit 17) off, and the shader also checks `OFF_WIND`. A draw's push
constants carry the material's sway share (`DrawConstants.WindSway`, at 48) and its part's
lowest point in model space (`WindBase`, at 44, from `PartDetail.MinY`, which `MeshDetail` keeps
from the part's bounds). `DrawConstants` is 52 bytes of fields rounded up to 64, so the vec4 the
probe capture adds after it starts where its shader's block puts it. A share of 0, which every material has
unless it asks, skips the sum. `windSwayPlaced` puts the vertex's x and z with the base's y
through the copy's model matrix to find the foot in the world, so a copy that is moved, turned about the vertical
or scaled sways from its own foot, and the height above it, clamped to 1 m, is `h`. It takes
this frame's time; `windSwayPlacedAt` takes any time, and `gbuffer.vert` asks it at
`frame.previousTime` too, for where the vertex was last frame. The lean is
`downwind * strength * share * h² * gust`, with `gust = 1 - 0.8g + 0.8g * noise`, where the noise
is the same value noise as above but hashed with a PCG step so the C# and GLSL agree bit for
bit, over 3 m cells of x and z that scroll downwind at 0.15 m/s. The flutter, `0.02 * h *
min(strength / 0.25, 1) * sin(2π * 0.4 * time + dot(p, (3.1, 2.3, 2.7)))`, runs along the
diagonal between downwind and up, so a leaf bobs as well as sways, and doesn't scale with the
share. The sway is worked out from the world position before it moves, so it doesn't feed back
into itself, and the normal isn't bent: at these leans the lighting can't tell. `Wind.cs` does
the same sums for `WindTests`, which also reads `wind.glsl` to check its constants and lines
match.

A vertex can move no further than `strength * share` at a gust's peak plus the 0.02 m of
flutter, so culling grows a swaying draw's ball by that much, in world metres after its scale
(`WindReach`, which the renderer makes each frame from `Wind.Strength`, 0 with the switch off,
and `MaterialTable.SwayOf`). `DrawBalls` adds it to the ball a view tests for being seen, and to
the shadow casters' balls, which are the same ones, but not to the radius that picks a simpler
version. The glass bounds in `TransparentPass` add it too.

The detail colour divides by 128/255, so mid grey is neutral and the detail can lighten as
well as darken. The detail normal is laid over the surface's normal with reoriented normal
mapping (`blendNormals`), which keeps the detail following the larger bumps instead of
averaging them flat. Unset detail textures are a mid grey built-in texture (`Grey` in
`MaterialDefaults`) and the flat normal, and a `DetailScale` of 0 on the GPU skips the reads.

Each material owns eight texture slots now: colour, normal, surface, emissive, height,
detail colour, detail normal and the [wear and dirt masks](#mask-bakes), then the shader textures. `GpuMaterial` grew to 320
bytes; `GpuMaterialTests` checks the offsets against the std430 layout of `Material`
in `material.glsl`, so the two can't drift. The `.rmodel` format and the model cook version
are the ones in the asset pipeline section above, so existing models cook again.

## Post-processing

Ambient occlusion is ground-truth ambient occlusion (GTAO, Jimenez et al., "Practical
Real-Time Strategies for Accurate Indirect Occlusion", 2016). Each pixel cuts the
hemisphere above it into two slices, turned by interleaved gradient noise that changes
every frame so anti-aliasing averages the grain. Along each slice it walks 8 steps each
way across the depth buffer, within `view.Indirect.AmbientOcclusion`'s radius, to find the highest
horizon on either side; surfaces fade out of the search over the last 40% of the
radius. The visible arc between the horizons is integrated against the cosine of the
projected normal, which gives the share of the soft light that reaches the point. The same
arcs give the bent normal, the average direction the point still sees the sky in. The
pass writes both to an RGBA8 target: the bent normal in view space, octahedral, in x and
y, and the visibility in z. Two slices a pixel leave grain, which is taken away in two
steps: an average over time, and then a narrow blur.

At `OcclusionResolution.Full` with the average over time running, each pixel walks one
slice a frame instead of two, pushed to the shader as `slices` with the scale (`AoSlices`
in `OcclusionStage.cs`). The noise turns the slice every frame, so the average of 8 frames still
sees 8 directions, as it saw 16, and the Crypt shot with one slice is hard to tell from the
one with two (45 dB PSNR, no edge stands out in the difference). That made the occlusion
pass about 28% cheaper in the Crypt at 1600 by 900. At `Half` each pixel already stands for
four, and with the history off nothing gathers the turning slices, so both keep two.

![The Crypt at Full occlusion: left, two slices a frame; right, one](media/crypt-ao-one-slice.webp)

`ao_temporal.frag` (`_aoSteadyPass`) averages the occlusion and the bounce over the last
frames. It writes `OcclusionTargets.AoSteady` (the G-buffer's `Occlusion`) and
`BounceSteady`, both RGBA16F at its `Extent`, which are copied to `AoHistory` and
`BounceHistory` for the next frame to read. The occlusion's alpha counts the frames in
the average as a share of `MAX_FRAMES`, 8, and the bounce's alpha holds the depth of the
pixel it was traced for. Each pixel finds where its surface was last frame as `taa.frag`
does: by the camera's reprojection, or by the motion vector where that differs from the
camera's own motion, and with the anti-aliasing shift taken out so a still camera reads
its own texel exactly. It reads the four history texels round that spot and keeps each
only if the depth stored with it puts it within a tolerance of the surface, measured along
the view by `gapBehind` in `screen_trace.glsl`, which works for both projections. The
tolerance is 5% of the occlusion's radius plus twice what the surface's distance changes
by from one occlusion pixel to the next. That slope is the smaller of the changes to
either side, so a pixel on an object's edge measures the object and not the drop behind
it, and it is capped at 2% of the distance, so something a pixel thin doesn't accept the
wall behind it. A pixel with no texel left starts over with a count of 1. Otherwise the
new frame goes in with a share of one over the count, which grows to 8 and stays there.
The remembered visibility is first clamped to what the nine pixels round it traced this
frame, give or take 0.1, so the floor a figure walked off lets go of its shade. The
history is never thrown out for disagreeing with the frame, since two rays say too little:
a first version did that, and it started over on plain grain. The bent normal is averaged
as a direction and the bounce as it is, with no clamp.

A pixel that isn't a number would stay in this history and leak into its neighbours every
frame, and bloom would ring it in white. So the pass takes a traced occlusion or bounce that
isn't finite as open and unlit, and skips a history texel that isn't finite as if it were
another surface. `ao.frag` counts a texel of last frame's picture that isn't a number as no
light to bounce, and `bloom_down.frag` counts one as black. `surfaceFrame` in `surface.glsl`
falls back to any direction across the surface when the tangent, once the normal is taken out
of it, has no length, so a heightfield's fixed +X on a sheer face lights as a number too.

The pass runs for a frame only, with the frame's `MotionHistory`. A probe's faces are
drawn once each, so theirs go straight to the blur. `OcclusionTargets.HistoryReady` is
false on new targets, after a frame with the occlusion or `RenderEffects.OcclusionHistory`
(bit 41, read on the CPU alone) off, and after a resize or a change of render scale or
`OcclusionResolution`, which all rebuild the targets, and the pass is then pushed
`historyValid` as 0. Last frame's view-projection and the motion vectors are kept up
while either this history or the picture's is ready, so the average works with
anti-aliasing off. The motion vectors are drawn with the G-buffer, before the occlusion.

`ao_blur.frag` then blurs along the surface. A tap counts by how near it lies to the plane
through the pixel, along the pixel's G-buffer normal (`PLANE_TOLERANCE`, 5% of the
radius, plus `PLANE_SLOPE` for each metre between the two, which forgives a normal map's
tilt and a curve), and by how alike the two normals are (`NORMAL_POWER`). The depth
comparison it replaced couldn't tell a stair's tread from its riser once the stair was
small on screen, which is what smeared the shade across small models. It decodes each
tap's bent normal and sums the directions, since averaging the octahedral form itself gives
a wrong direction where it folds, and averages the visibility as it is. The blur runs
twice, across into `OcclusionTargets.AoAcross` and then down into `AoBlurred`, with the step pushed
as a constant, and carries the frame count through in alpha. It reaches 3 pixels each way
while the count is below a quarter of `MAX_FRAMES`, as it does with the history off, 2
below three quarters and 1 after that. A pixel with nothing drawn in it is written as fully
visible without reading any taps.

In the Crypt at 1600 by 900 on an RTX 4060 Ti, the average and the blur together take
0.19 ms at `OcclusionResolution.Half` where the blur alone took 0.11, and about 1.2 ms at
`Full` where it took 0.32. The four extra targets are RGBA16F at `AoExtent`.

The history is checked by depth alone. After a cut to another scene, surfaces that happen
to lie where the old ones did keep the old occlusion for up to 8 frames, held near the new
by the clamp. The bent normal is stored in view space with no previous view to turn it by,
so it trails by a few frames while the camera turns fast. The bounce has no clamp, so a
light that goes out leaves its bounce for about 8 frames.

At `OcclusionResolution.Half`, the default, the three occlusion targets are
`OcclusionTargets.Extent`, half the scene's size each way, rounded up, and the pass works the
way the [traced reflections](#reflections) do at half resolution: each texel works out
the occlusion of one pixel of a 2 × 2 block, the one `tracedPixel` in `screen_trace.glsl`
picks from the frame number, with that pixel's own depth and normal. The pass is pushed
the scale, 1 or 2, and so are the average and the blur, which take the frame's set to
know the frame number and read the depth and normal of the pixels their texels were
worked out for. At half resolution the blur always reads 3 texels across, since each is
two pixels wide and the lighting spreads them once more: 7 there took a fifth of the
darkness out of a corner. Its two neighbours fall to half weight as the history fills.
`screenOcclusionAt` in `lighting.frag` reads its own texel at `Full`, which it
tells by comparing the target's size with the depth buffer's. At `Half` it blends the
four texels round the pixel by how near each one's worked-out pixel is and how close its
depth is (`OCCLUSION_DEPTH_FALLOFF`), summing the bent normals as directions as the blur
does, so occlusion doesn't spill across the edge of something in front. A texel averaged
over four frames or more has been worked out for every pixel of its block, so it belongs
to the block's middle and not to this frame's pixel: `screenOcclusionAt` reads the frame
count from the texture's alpha and slides where it takes the texels to sit from the one
to the other. Without that the shade of a crease moved by a pixel every frame. A block
that lies across the edge of something in front is traced for one surface in one frame
and the other in the next, and the depth check starts its history over each time, so it
keeps one frame's grain. In the Courtyard
at 1080p the occlusion pass went from 1.79 to about 0.5 ms, and at 4K in the Forest from
5.4 to 1.6 ms. A change of `Renderer.Settings.OcclusionResolution` rebuilds the targets as a
change of render scale does.

The overhead
occlusion, which reads the sun's first cascade to see what stands over a point, takes 8
taps over its disc. It took 16 until each was measured at about 0.07 ms in the Courtyard,
since taps scattered over a 4096 map rarely share a cache line; halving them changed the
picture by less than one part in a thousand.
`strength` mixes the visibility towards 1.

Lighting reads the environment's irradiance along the bent normal, mixed towards the
surface's own normal as far as the point is visible, so open surfaces keep their normal
map detail, which the blurred bent normal has lost. Environment, probe and the
untraced share of reflections are multiplied by Lagarde's specular occlusion,
`saturate(pow(NoV + ao, exp2(-16 * roughness - 1)) - 1 + ao)`, which dims the reflection
most on rough surfaces and at grazing angles. A traced reflection already
sees what's in the way and isn't occluded again. Visibility also stands in for the
direct lights that have no shadow map of their own. It only knows what the camera
sees, so it can't tell that a car's underside hangs over the floor. To cover that, the
same pass searches a wide area of the shadow map for anything above an upward-facing
point. The result is a soft shadow under and around objects, and it costs no extra
render pass. It works only inside the area the shadow map covers.

Occlusion on its own darkens a crease as if its walls were black. Real walls pass
some light on, so the lighting pass adds that bounced light back with Jimenez et al.'s
multi-bounce fit from their GTAO paper (2016). It uses the surface's base colour, so a
white crease darkens less and a red one takes on a red tint, while a dark crease keeps
the plain result. It applies to environment light only; the direct lights that use
occlusion in place of a shadow map keep the plain value.

The fit only guesses at the walls' light from the point's own colour. The screen bounce
reads it. It is screen-space indirect lighting with visibility bitmasks (Therrien et al.,
"Screen Space Indirect Lighting with Visibility Bitmask", 2023), found by `gatherBounce`
in `ao.frag` from the same slices as the occlusion. Each slice's half circle above the
point is cut into 32 sectors of a `uint`, spaced by `sin(angle) * 0.5 + 0.5` so each holds
the same share of the cosine. A surface the walk finds covers the sectors from its front
to a back guessed 0.4 m behind it (`BOUNCE_THICKNESS`), since the depth buffer holds only
fronts. The sectors it covers that nothing nearer covered already are the ones it lights
the point through: its light is the history texel it reprojects to with
`previousViewProjection`, clamped to 16 so one glint can't flash, times the share of
sectors, times how much it faces the point. The walk goes near to far, so a near surface
hides the one behind it, which the horizon search can't tell. Slices are weighted by
their projected length as the occlusion's are.

The occlusion's 8 steps cover its own radius; when the bounce's radius looks wider on
screen, 4 more steps go on from one to the other, and they only gather light. Surfaces
fade out over the last 40% of the bounce's radius. The pass writes the light, already
times the strength, to a second target, `OcclusionTargets.Bounce`, B10G11R11 at its `Extent`. The
average and the blur take it through the same steps with the occlusion's weights, into
`BounceSteady`, `BounceAcross` and `BounceBlurred`, and `screenOcclusionAt` blends it with the
occlusion's weights. Lighting adds `bounce * baseColor * (1 - metallic)` to the soft
light, scaled down by the bake weight, since a lightmap holds its own bounce, and not on
toon or water pixels.

`frame.occlusion` packs the occlusion's radius and strength in x and y and the bounce's
strength and radius in z and w. `Occlusion.Pack` sets z to 0 when `ScreenBounce` or
`AmbientOcclusion` is off, when there is no last frame to read and when a probe is being
photographed, and both shaders skip the bounce on 0. The frame flags had no bit left, so
the switch travels this way. History is the lit picture: the anti-aliased frame when
anti-aliasing is on, otherwise a copy of the HDR target, which is kept while reflections
or the bounce want it. The bounce reads the frame before glass and particles were
blended, except where anti-aliasing has blended them in, and it reads specular light as
if it were diffuse, which can carry a bright reflection onto a neighbour.

Its limits are those of the screen. A surface off screen or behind another gives
nothing, so the bounce changes at the screen's edges and behind a thin pole that moves
across. The thickness is a guess: a thin pole is taken as 0.4 m deep and hides more
than it should. Light travels one hop a frame, so two facing walls build up the bounce
between them over a few frames rather than at once, and nothing stops it growing
past what one bounce would give, apart from the walls' colour, which is below 1.
At 1920 by 1080 on an RTX 4060 Ti, with `OcclusionResolution.Half`, the bounce took the
occlusion pass in the Courtyard from 0.60 to 1.05 ms and the lighting from 2.38 to
2.54 ms, and the occlusion pass in the Shapes example from 0.72 to 1.22 ms. The blur
stayed at 0.04 ms. The extra reads of the history and the sample normals, and the four
steps past the occlusion's radius, are most of it.

Bloom has no brightness threshold. Every pixel gives away a small share of its
light, so only really bright things show a visible glow. That's physically closer
to how a lens scatters light, and nothing pops as a surface crosses a threshold.
`PostSettings.Bloom` adds to the share, which starts at 5%.

Tonemapping uses AgX by default and Stephen Hill's fit of the ACES film transform when
`PostSettings.Tonemapper` asks for `Aces`, and Khronos PBR Neutral for `Neutral`.
`PostGrade.Curve` fills `frame.curve` (after `colorMatrix`): x is 0 for AgX, 1 for ACES and 2
for Neutral, y and z are the AgX look's power and saturation, and w is how much of the artist's
table shows. The bake picks the curve with a branch that is the same for every cell, so there
is no second pipeline and no `RenderEffects` bit. AgX is Benjamin Wrensch's minimal form of
Blender 4's: an inset matrix pulls each colour a little towards white, log2 encodes it
between 2^-12.47 and 2^4.03 (about 10 stops below middle grey and 6.5 above), and a
sixth-order polynomial fits the contrast curve. The look then works on those display
values: luma is taken first, each channel is raised to the power, and the result is pushed
away from that luma by the saturation. `AgxLook.Punchy`, the default, is Wrensch's 1.35 and
1.4; `AgxLook.Base` is 1 and 1, which leaves the curve alone. Last, the outset matrix and a
2.2 power turn the result back into linear colour for the sRGB target. Middle grey 0.18
comes out at about 0.21 through ACES and the base look, so swapping those needs no exposure
change; Punchy's power takes it to about 0.12, near 0.8 of a stop darker. The ACES fit works
in ACES's own colour space, so very bright colours fade towards white instead of shifting
hue, and `ACES_EXPOSURE` in `tonemap.glsl` keeps the scene as bright as the lighting was
balanced for. PBR Neutral is written from the Khronos specification and keeps its Apache 2.0
notice: under a peak of 0.76 colours pass through with only a small offset in the darks, and
above it the peak rolls off towards 1 while the colour eases towards white.

White balance is a 3x3 matrix built on the CPU each frame by `PostGrade.WhiteBalance`. It is
multiplied with the channel mixer and the hue shift into one matrix, `frame.colorMatrix` (a
mat4, after `fog`), by `PostGrade.ColorMatrix`, in that order. The mixer is the identity plus
`ColorGrade`'s `RedFrom`, `GreenFrom` and `BlueFrom` as its columns, for System.Numerics' row vector on the
left; the hue shift is Rodrigues' rotation about the
grey axis, so grey stays grey and +120 degrees takes red to green. `Temperature` picks a black-body white from
4000 K at -1 through 6500 K at 0 to 12000 K at 1, evenly in mireds, from Krystek's fit of
the Planckian locus in CIE 1960 uv. `Tint` moves it up to 0.02 off the locus, square to it,
positive towards green. The matrix adapts that white to the 6500 K one by Bradford cone
scaling, wrapped in the Rec.709 to XYZ matrices, so it acts on linear Rec.709. A camera
balanced for bluer light than the scene's turns the picture warmer, so positive
`Temperature` warms and positive `Tint` pulls towards magenta. 0 and 0 give the identity.
Neutral is the 6500 K black body, which sits a little off D65, so it is not the sRGB white.
It is applied after exposure and before contrast, saturation and the curve. `view.Effects.Finish`
refuses values outside -1 to 1; `WhiteBalance` itself clamps them and counts NaN as 0, so
Rendition used alone never uploads a broken matrix. Probe captures never reach the tonemap,
so neither setting is in the lighting hashes.

### The grade's table

Everything between exposure and the finish is the same for every pixel, so `grade_lut.comp`
bakes it into a 64³ RGBA16F storage image, and `tonemap.frag` does one filtered read of it per
pixel after it has applied the exposure and the bloom. The bake runs, in order, the colour
matrix, contrast round middle grey, saturation, the curve, the gain and the lift, the tones and
split toning, and the artist's table. Linear light is too wide for 64 cells, so each axis is
log2 of the light plus 2^-10, from 2^-10, which is black, to 2^8 times white, past which the light
is held; `grade_lut.glsl` holds the shaper both shaders use. AgX's own encoding spans about
16.5 stops, so 18 stops in 63 steps leaves the curve's slope well sampled: the Hamlet, Courtyard,
Forest and Gallery shots moved by at most 6 steps of 255 against the old per-pixel tonemap.

`GradeLut.Take` packs what the bake reads into a `BakeKey`, from `PostGrade.Without`'s settings,
with the artist table's image view and the pipeline's handle so a shader reload bakes again. It
leaves out exposure, the vignette, grain, sharpening and bloom, which are worked out a pixel at a
time. `Record` compares the key's bytes with the last bake's and returns when they match, so a
frame with an unchanged grade records nothing; `Bakes` counts the bakes for the GPU tests.
There is one table, not one per frame in flight. The bake waits on the GPU for nothing: it runs
through the GPU layer, whose compute pass begins after everything recorded before it on the
queue, the last frame's tonemap among them, and whose barrier after the dispatch puts it before
this frame's. The key holds how many times `VulkanParts.ReloadShaders` built a pipeline again, plus one so
a key of 0 matches no wanted bake, so a live reload bakes the table again. Off Vulkan there is no live
reload, and the count stays 0.

The tones and split toning work on display colour put through a 2.2 power, where the eye
splits the picture into shadows, mid-tones and highlights: the shadows fade out between luma
0.05 and 0.45 and the highlights fade in between 0.55 and 0.95, and the mid-tones are what is
left. The tones scale each channel, so black stays black. Split toning adds its colour with its
own luma taken out, so it moves the hue and not the brightness, and `SplitBalance` moves the
turn from 0.5 to between 0.1 and 0.9. `frame.look.y` is 1 only when one of the five is set, so
an ungraded picture skips them.

An artist's table is a `CellVolume`, a 3D RGBA16F image of its own cells, which the bake reads
with a linear sampler over sRGB-encoded colour, as grading tools make them. Only 0 to 1 goes
through it: the part of the colour past either end is added back after, so a neutral table gives
back what came in, which the GPU test checks within a step. Without a table, or at a blend of 0,
`Without` drops it and the bake reads a 2-cell neutral one, so the descriptor is never empty.
Each bake points its frame slot's set at the table it reads, which is free to change since that
slot's last frame is done. `ColorLuts` keeps the tables and the neutral one. `Destroy` hands a
table's volume to the retired slot of the last frame submitted, as other resources go, and puts
its index on a free list the next `Create` takes from; the grade forgets its last bake then, so a
new table whose view reuses the old handle still bakes. `RendererLuts.Create` waits for the upload,
so a Super game makes them while content loads. Super cooks `.cube` files and `.lut.png` strips
with `LutCooker` into `ColorLutData`'s own little format, `RLUT` and a version before the halves.

### Screen effects

`ScreenEffects` lives in `PostSettings.Screen` rather than in a pass or a setting of its own, and
Super adds a component of the same type on top. Kept in the finish, the effects blend with every
other part of a look through `PostSettings.Lerp`, a level can carry a paper texture as part of its
look, and Rendition used alone needs nothing new. A game's hit flash and hurt edge change every
frame and come from game code that doesn't own the level's look, so the component (or
`view.Effects.Screen`) is laid over the finish's own with `ScreenEffects.Over`: each effect that
isn't zero there wins, the rest keep the finish's. `Newest` tracks the component, so the entity
added or changed last wins, as with the other single-entity settings. A pass of its own would
have needed a target and a copy; these all fit into the two passes the picture already takes.

None of it reaches `GradeLut.Take`'s `BakeKey`, so changing the effects never bakes the table
again, which the GPU test counts with `GradeLut.Bakes`. `FrameUniformWriter` packs them with
`PostGrade.Screen` into `FrameScreenBlock`, seven vec4s at the end of the frame block (`screenLens`,
`screenFlash`, `screenFade`, `edgeTint`, `secondEdgeTint`, `screenCanvas` and the retro pixels' `screenRetro` in `common.glsl`),
with every amount clamped to 0 to 1 and a white flash for a zero colour. Field names across the
`Frame*` blocks are unique, since the std140 offset test finds them by name.

The fringes and the speed blur are in `tonemap.frag`, on the scene's light before exposure and the
grade's table, so a lamp's streak keeps its brightness. `scene()` takes 16 taps from the pixel
towards the blur's centre, a quarter of the way at 1, starting at frame noise so the steps come
out as fine grain that anti-aliasing doesn't see (it runs before) but the finish's dither hides.
Each tap goes through `fringed()`, which reads red and blue displaced by the distance from the
middle cubed and green in place, so both together cost up to 48 reads a pixel. To read between
pixels the HDR and bloom targets are now bound with the linear sampler; at a pixel's centre that
reads the same as the nearest one did. `glowing()` reads them with `textureLod` at level 0, since
the noisy tap positions would make implicit derivatives pick a blurred level. At 0 both skip
their loops, and the Crypt at 1080p measured the tonemap and the finish at 0.06 and 0.05 ms with
and without the change. With the blur on, Cannonball's flight at 1080p measured the tonemap at
1.1 to 2.2 ms against 0.04 to 0.3 ms with `Picture.SpeedBlur` off, but that was with another
program busy on the GPU, and 4 taps measured no less than 16, so the cost while it shows still
needs measuring on an idle GPU.

The soft blur behind a pause menu, `ScreenEffects.Blur`, borrows bloom's work rather than
blurring again. Bloom's chain already ends in a wide blur of the scene's light, so `softened()`
in `tonemap.frag` reads that texture at the pixel, counted twice, and at eight points on a ring
`SOFTEN_REACH` (3) of its texels away, and `glowing()` mixes the sharp scene towards it by the
amount. The amount rides in `screenRetro.w`, which the retro pixels leave free:
`PostGrade.Screen` clamps it there, and `FrameUniformWriter` keeps it when it writes the retro
settings over the same vec4. Since the blur needs bloom's texture, `PostStage` records bloom
while the blur is above 0 even when `RenderEffects.Bloom` is off; the tonemap still adds no
glow then, because the bloom mix reads its own switch. `PostGrade.Without` clears the blur with
the other screen effects under `RenderEffects.ScreenEffects`.

The interface asks for the blur without touching the world. A `Backdrop` wraps its cover in a
`BlurModifier`, which writes the largest amount laid out this frame into `UiWorld.Blur`, reset
at the start of each `UiTree.Layout`. `UiWorld.Present` then sets it on the view's look for the frame
when it's above the finish's own `Screen.Blur`, so taking the backdrop off the interface takes
the blur away on the next frame, and a game's own blur is never lowered.

The rest is `screenEffects()` in `finish.frag`, after the vignette and before the dither and grain,
on linear colour: the paper, the loss of colour (Rec. 709 luma), the two edge tints, the flash as
a screen blend (`1 - (1 - c)(1 - flash)`, so it never passes white) and the fade as a mix. The
edge mask is a rounded square, `smoothstep(0.35, 1.1, r) * 1.5` of the fourth-power distance,
clamped after the strength, so strength 1 covers the edges and a half strength still reaches
three quarters at the corners. The paper comes from the bindless table: the finish pass binds
`ResourceTable.GroupFor` as group 2 and reads `textures[slot]` at `gl_FragCoord / tile`, so it stays
put on screen. `screenCanvas.w` is the slot or -1, and `FrameUniformWriter` sends -1 when the
texture is gone, so a destroyed paper never reads a freed slot. Super names the paper by its
content index (`TextureRef` turns into a `TextureHandle`), and `FrameMaker.WithRendererItems`
swaps in the renderer's handle, as it does for the colour table.

### Lens flare

The lens flare (`Passes/LensFlarePass.cs`) is split in three. `LensFlareFrame` works on the CPU
before the frame is recorded, with nothing allocated. It finds the lights that flare: the sun, when
`SkyModel.SunIndex` gives one that isn't the moon and it lies in front of the camera, then the
view's named lights while they fit, up to `LensFlareSettings.MaxSources` (4). Each becomes a
`FlareSource`: its uv from the top left, the depth something must lie beyond to leave it seen (0
for the sun, which only the sky leaves seen), how far round it to look, and its colour. The colour
is dimmed by the height fog from `Fog.Pack`, taking the sun as 10 km away, and faded to nothing
over the last 8% of the screen towards each edge. Then it writes one `FlareQuad` per element per
light, at most 64, each placed on the line from the light through the middle and coloured by its
light and the settings' intensity.

`LensFlareVisibility` works out how much of each light is seen, on the GPU, so nothing is read
back. `lens_flare_visibility.comp` runs one group per light, each of its 64 threads reading the
depth at one point of a Vogel disc round the light, at least 3 pixels across and at most 0.05
screen heights in radius. Points off screen count as covered. The share seen goes into a ring of
four frames in a small storage buffer, along with the value the flare is drawn with: the most of
the four under TAA, or this frame's alone without it. The ring starts afresh when there is no
history, after a frame with no flare, when the number of lights changes and when a light's uv
moves more than 0.1 in a frame, as on a cut. The set (the buffer, which compute and vertex shaders
read, the depth and the clouds' picture) is a bind group the layer makes, as is the exposure meter's.
The set's binding 2 is the clouds' half-size picture (see "Clouds" above). For a light as far off
as the sun, `skyTransmittance` counts each point of the disc that sees the sky as the picture's
alpha there, so the clouds dim the flare as they cover the light and a thick one hides it; without
clouds the stand-in texel lets everything through.

`LensFlareDraw` copies the quads into the ring slot's buffer and draws them as instanced quads into
a half-size target in the HDR format, adding onto black. `lens_flare.vert` reads the light's
visibility from the buffer and folds a quad with none to a point. A frame that skips the flare
clears the target once, and later skipped frames leave it alone. The tonemap reads the target at
set 1, binding 2, and adds it to the scene and bloom before exposure, outside the speed blur and
the fringes, since it is light in the lens and shouldn't move with the scene. That set is laid
out from `tonemap.frag` through the GPU layer (see "GPU layer"). The flare
is recorded inside bloom's `GpuTimer` span, so the stats panel counts it as bloom. `PostStage`
reads the exposure step from `ExposureClock.Step` instead of keeping a copy of its own.

In Super, `FrameMaker` copies `ViewLights.LensFlareSettings` into `FrameView.Picture.LensFlare`.
The API lives on `ViewLights` (`LensFlare` and `FlareLight`) through `ViewLensFlare`, which joins
the named lights to the settings' own in one array, because `ViewEffects` is at Roe's member
limit. `WorldLights` reads the newest `LensFlareSettings` component.

### Paint

The oil-paint look (`Passes/PaintPass.cs`) is an anisotropic Kuwahara filter with polynomial sector
weights, written from Kyprianidis, Kang and Döllner (2009) and Kyprianidis, Semmo, Kang and Döllner
(2010). It runs in `PostStage` after bloom, which reads the picture unpainted, and before the
exposure meter and the tonemap, in HDR on the picture the tonemap reads: the resolved image under
anti-aliasing, or the HDR target without it. It paints that picture in place, in two steps.

`paint_filter.comp`, which `Passes/PaintFilter.cs` dispatches, paints a half-size picture in `GBuffer.HdrFormat`, made the first time a frame
paints, so a game that never paints never holds it. Each 16 x 16 group first asks whether any of
its pixels will be painted, taking the farthest of the four scene pixels each covers, since paint
only grows with distance. A group with none writes the picture as it is, unfiltered, and skips the
tile, since the composite won't show it there. Otherwise it loads
the half-size picture round it into shared memory once, with an apron of 11 pixels on every side
(`REACH`, which must match `PaintConstants.MaxReach`). Each half-size pixel is the mean of the four
it covers, read with one linear tap. Colours are exposed with this frame's exposure, squashed into
0 to 1 by dividing by one plus the largest channel, which keeps the hue, so the sun doesn't drown
every sector's variance, and stored as halves.
A group whose steepest gradient is below `FLAT`, such as clear sky, writes the picture as it is.

The group then works out the structure tensor from Sobel gradients summed over the colour
channels, smooths it over 5 x 5, and from its eigenvalues gives each pixel an ellipse along the
edge it sits on: the radius times one plus the anisotropy along it, capped at the apron, and divided
by the same across it, so a clear edge gets a stroke up to twice as long and half as wide. The ellipse is
cut into eight overlapping sectors with the polynomial weights of the 2010 paper. Each tap, on a
grid over the unit disc, adds to the sectors it falls in. A sector's mean colour is weighed by
`1 / (1 + (hardness * variance)^4)`, so a flat sector counts far more than one across an edge, and
the pixel is the weighed mean of the eight, unsquashed and divided back by the exposure.
`Hardness` is 200 at sharpness 0 and 30 times that at 1.

`paint_composite.frag` lays the half-size result over the full-size picture with premultiplied
blending, as much as `paintMask` in `paint.glsl` gives each pixel: the amount, or the amount times
a smoothstep from near to far along the view, with depth 0, the sky, counting as far. Below
`PAINT_CUT` (0.02) it discards, so the pixel stays bit for bit as it was. Bloom reads the picture
before the paint, so the glow keeps its shape; the meter reads it after.

`PaintConstants.For` turns `PaintSettings` into the push constants on the CPU, with nothing
allocated. The brush is given in pixels of a picture 1080 tall and scaled by the display height,
not the render size, then halved for the half-size picture and capped at the 11 pixels the tile
holds, so the largest brush is smaller than asked for past about 1485 pixels tall, and strokes
along an edge stop stretching sooner. It clamps what
Super would refuse, since Rendition used alone doesn't check: the amount to 1 and near to just
short of far. The filter and composite sets are written once with `Descriptors.ImageWrite`, again
when the source changes, and the half-size target is dropped on a resize. `GpuTimer` reports the
two steps as "Paint", between "Bloom" and "Tonemap".

At 1080p on an RTX 4060 Ti, with the whole of Terrain painted, paint took 12 to 16% of the GPU
frame. Those runs shared the GPU with another program, so every pass was several times slower than
it is alone, and the absolute time, 4 to 7 ms, overstates it; alone it should be near 1 ms. Most of
it goes to loading the tile and working out the tensor, not to the taps: halving the taps barely
moved it, which is still to be explained. A frame that paints nothing costs nothing.

In Super, `ViewEffects.Paint` checks the settings with `PaintChecks` and keeps them in `ViewLook`,
which holds the finish, the screen effects and the paint together, because `ViewEffects` is at
Roe's member limit. `WorldLights` reads the newest `PaintSettings` component, and `FrameMaker`
copies `ViewLook.Paint` into `FrameView.Picture.Paint`.

Auto exposure meters the frame on the GPU and never reads it back. Before the tonemap,
`exposure_histogram.comp` reads the image the tonemap and bloom read (resolved, or HDR
without anti-aliasing), so it sees the lit frame before bloom. It puts each pixel's
luminance into one of 64 bins spanning -8 to +16 EV. A pixel adds a whole-number weight
rather than 1, so the bins stay exact integers: `1 + round(centre * 15 * (1 - 2|uv - 0.5|^2))`,
which is 1 at the corners and anywhere at a centre weight of 0, and up to 16 in the middle.
At 4K that is at most 133 million a bin, well inside a `uint`. Each 16 x 16 group counts into shared
memory first, then adds its bins to a storage buffer. Black, negative and NaN pixels go to
the first bin and anything past the top, such as a sun disc of 30000, to the last, so
nothing overflows or falls outside. `exposure_adapt.comp` then runs as one group of 64.
It reads and empties the bins, takes the mean bin centre of the 40th to 95th percentile,
clamps it to `MeteringSettings.Darkest` and `Brightest`, and moves the stored EV towards it by
at most the rise or fall it is pushed. Both passes read one push constant block (`Metering` in
`exposure.glsl`, `MeteringConstants` in `ExposureMeter`), which each pass sets as it runs, since
they are two compute passes on the GPU layer. The tonemap reads the EV
from the same buffer as a third descriptor set (`ExposureMeter.Set`) and multiplies by
`0.18 * 2^-EV`, which puts the metered brightness at middle grey, on top of
`PostSettings.Exposure`, which then works as compensation. The buffer is
`uint bins[64]; float adaptedEv; float pad` (`exposure.glsl`), a layer buffer zeroed once at start by a `WriteBuffer`.
`Passes/Exposure.cs` does the same sums on the CPU for the tests. The time the two passes
take counts towards the tonemap's in `GpuTimer`.

The CPU only keeps time (`ExposureClock`). `Exposure.Aim` turns the settings into an
`ExposureAim`, and each frame's `ExposureStep` carries it with the change in `FrameView.Time`
since the last metered frame: the rise is `AdaptationSpeed` times that and the fall
`Metering.DarkSpeed` times it. `Exposure.Speed` turns a speed of 0, and any speed that isn't
finite and above 0, into the default (2 into the light, 1 into the dark), because a negative step
would flip the shader's clamp. `Aim` also holds the centre weight to 0 to 1 and drops a limit
that isn't a number or a darkest past the brightest, which would make GLSL's `clamp` undefined;
missing limits are `±float.MaxValue`. `view.Effects.Finish` refuses all of those instead, in
`FinishChecks.Metering`, so only Rendition used alone relies on the fallbacks. The first metered frame snaps to the target,
as does the first after metering was off and the first after time went backwards, such as
a restart. Super's screenshots and recordings step `Time` by a fixed tick and settle at a
fixed moment, where the step is 0, so the same seed and ticks give the same bytes. The
interactive loop uses real time, so it adapts at the same speed whatever the frame rate.
Metering runs only when `PostSettings.AutoExposure` asks and `RenderEffects.AutoExposure`
isn't in `Off`. Otherwise `Renderer.Render` adds the bit to the shaders' `frame.off`, the
passes aren't recorded and the tonemap multiplies by the fixed exposure alone, exactly as
before. Probe captures never reach the tonemap, so exposure isn't in the lighting hashes.

Anti-aliasing is temporal. The camera shifts by less than a pixel each frame, and each
pixel blends with where that surface was last frame, so many samples build up per
pixel. It also smooths the grain from soft shadows, ambient occlusion and rough
reflections. Colours are blended in a squeezed range so bright pixels don't dominate,
and history is pulled back into the range of nearby colours so old images don't trail
behind. It runs before bloom and tonemapping, on HDR colour. It replaced FXAA, which
couldn't remove shimmer.

History is found from depth and the camera, as before, unless the motion vector disagrees.
`taa.frag` takes the nearest depth of the 3x3 around the pixel, works out the camera's
motion at that texel, and compares it with the motion target there. When they differ by
more than 0.01 px plus 1/512 of the camera's motion (the target's 16-bit precision), the
surface moved on its own, and history is read where its motion vector points. Otherwise
the camera path runs exactly as it did, so still scenes look the same as before motion
vectors existed.

Depth of field (`Passes/DepthOfFieldPass.cs`) runs after anti-aliasing and before bloom, on
the image bloom and the tonemap read: resolved, or HDR without anti-aliasing. It comes after
the copy to history, so TAA and screen-space reflections keep a sharp history, and it blends
in place over that image, so bloom, the exposure meter and the tonemap need no new inputs.
The CPU works out one number per frame with `ThinLens`: the circle of confusion of a point
at the horizon, (f/N) * f / (S1 - f) on a 36 mm sensor, in pixels of the scene's width
(`DepthOfFieldConstants.For`), so render scale changes it with no code of its own. The
shaders scale it by |d - S1| / d for each pixel's view distance d, signed so near is
negative, and clamp it at 16 pixels in radius (32 across). `dof_coc.frag` halves the frame, keeping the circle of
the nearest of each four pixels so a blurred thing in front keeps its edge. `dof_blur.frag`
gathers two layers from a 48-tap golden-angle disc, both premultiplied: the far layer over
this pixel's own circle, from taps whose circles reach it, so sharp things in front never
smear into the background; and the near layer, whose taps spread their colour over their
own circle's area, so it covers past its edges and its alpha says how much. `dof_combine.frag`
blends them back at full size: the far layer by the pixel's own full-size circle, so edges
stay crisp, and the near layer from the strongest of five taps 2 pixels apart. Circles under
a quarter of a pixel blend nothing. The pass runs only when `PostSettings.Lens.Aperture` is above
0, the lens is valid and `RenderEffects.DepthOfField` isn't in `Off`; a lens `view.Effects.Finish`
would refuse simply gives no blur in Rendition alone. Probe captures only record the scene,
never this pass, and `PostSettings` isn't in the lighting hashes, so focusing never captures
a probe again. `GpuTimer` reports it as "Depth of field". Its three half-size RGBA16F layers
take 6 bytes per scene pixel, about 12 MB at 1920 x 1080, so they are made the first time a
frame draws depth of field, not at start. A resize or render scale change frees them, and the
next frame that draws it makes them again at the new size. `ThinLens.IsValid` answers what
`Check` would, without throwing, so the frame asks it every time.

`FrameView.Picture.Post` holds the look of the image: bloom, exposure, white balance, contrast and saturation,
then lift and gain after the curve, in the tonemap pass, then sharpening, vignette and film grain in the finish pass. Grain and
dither also hide the steps an 8-bit screen would show in slow gradients.

Transitions happen in the finish pass too, so they work on the display picture and not
on HDR light. `FrameView.Picture.Transition` carries a style, an amount from 0 to 1, a colour, a
wipe direction, an iris centre, a softness and a hold number, and the pass gets all but
the hold as 48 bytes of push constants (`TransitionConstants`). A fade mixes towards
the colour. A dissolve, wipe or iris mixes from the `Held` target, a copy of the last
picture, to the new one. A wipe measures along its direction with the screen's aspect,
so it crosses corner to corner. An iris measures the distance from its centre against the
furthest corner. Both soften the edge with a smoothstep. Vignette and dither come after the
mix, so they don't move.

The Super side (`Transitions`) raises the hold number each time a transition that needs
the old picture starts. When the renderer sees a new number, it copies the LDR target,
which still holds the last frame, into `Held` before drawing the new one. `Held` is cleared
to black when there is no last frame yet, such as on the first frame or after a resize. WebGPU
clears a texture only as a render pass begins, so that clear is a pass that draws nothing.
A blend never reaches the renderer: Super moves the camera between the last camera shown
and the one `Draw` sets.

### Looks

A look never reaches Rendition as such. `ViewLook.Style` holds the `ArtLook` for one frame and is
cleared with the rest of the view. `ArtStyle` is a singleton `IDrawHook` that `HostServices`
registers, and its `AfterDraw` sets the style after the game's own `Draw`, so the game can still
read it but a look set by hand in `Draw` is overwritten while `ArtStyle` is in use. A blend keeps
three looks: the one it started from, the one it goes to and the one last shown. `Use` makes the
last one shown the new start, so a blend begun partway through another carries on from the
picture on screen with no jump. The blend's share is `view.SecondsSince(start) / seconds`, eased
with a smoothstep, and `SecondsSince` counts real ticks plus the frame's blend between them, so
slow motion doesn't stretch it and it moves smoothly between ticks. `ArtLook.Lerp` mixes each number
and switches the name and the colour table at the halfway mark. Paint and retro pixels mix
through `LookMix`, because their zeros mean none: paint mixed with none keeps the brush and grows
only its amount, and retro pixels grow from 1 and thin from 256 shades, taking the dither of the
side that has one.

`FrameMaker.Create` lays the look over what the game set for the frame with `LookLayer`. Every
number is added to the game's and held to its range, so `Looks.Natural`, whose numbers are all
zero, is exactly the game's picture. The finish adds to `PostSettings` field by field and keeps
the game's tonemapper and lens. Paint goes from the game's to the look's by the look's amount, through `LookMix.Paint`, so it
eases from whatever the game painted and is the look's alone at an amount of 1. A sun's
colour is tinted towards warm or cold, divided by the tint's luminance so it keeps its brightness,
then scaled by `2^Sun`. The sky's brightness and the flare's intensity are scaled in stops, the
fog's density is added and the clouds' cover is added, with fair-weather clouds for a sky that has
none, whose cirrus grows with the cover up to fair weather's at its cover so they ease in from a clear
sky, and nothing for a view without a sky. Since these only change `FrameView`, the graphics
switches still win: a look can't turn on fog, clouds, paint or a flare the player has switched
off. Nothing here allocates; it copies structs.

A changed sun colour changes the bake's key, so `AnimatedLights` lights the sun live while a
blend moves it and goes back to the bake once it has held still for a second. A held look with a
different sun keeps the sun live, and the bake's bounce keeps the game's colour.

### Retro pixels

Retro pixels cost a few instructions in `finish.frag` and no pass of their own.
`RetroSettings.Pack` puts them in `screenRetro` in the frame's screen block: x is a pixel's height
as a share of the picture's, from a size given for a picture 1080 tall and capped at
`MaxPixelSize`, y is the number of steps between black and white (levels minus one), and z is the
dither. It packs zero, which the shader reads as none, when `RenderEffects.Retro` is off.

The shader snaps the UV to the centre of a square block before it samples, so the sharpening,
the transition's fade and the vignette all see the block's colour; a dissolve's held picture is
read unsnapped. After grain is added in display (square root) space, each channel snaps to
`floor(display * steps + threshold) / steps`. The threshold is 0.5 without dither and a 4 x 4
Bayer value per block with it, so the blocks, not the screen's pixels, carry the pattern. Doing it
after grain lets the grain choose between neighbouring steps, which softens banding in VHS. A
debug view skips both. The interface is drawn after the finish pass, so it stays sharp.

## Upscaling

`Upscaler.Fsr` hands anti-aliasing to AMD FSR 3.1 (`Passes/FsrPass.cs`, `Vulkan/Fsr.cs`).
FSR comes as AMD's prebuilt FidelityFX SDK 1.1.4 library, `amd_fidelityfx_vk.dll`, kept in
`third_party/fidelityfx` with its licence and copied next to every game. `Fsr` reaches it
through P/Invoke on the four calls of the FidelityFX API (`ffxCreateContext`,
`ffxDestroyContext`, `ffxDispatch`, `ffxQuery`), with its chained descriptor structs
written out by hand. The library is looked for once; when it can't be loaded,
`Upscale.Choose` falls back to TAA and says so once on the error stream, and when the
context can't be made, `FrameTargets.Rebuild` does the same. The library reports the provider it
picked, version 3.1.4 here, and `Renderer.Stats.UpscalerVersion` returns it as "3.1.4".

FSR draws only while anti-aliasing is on and the render scale is 1 or less. It then owns
both TAA's job and the finish pass's stretch: the G-buffer, HDR and depth stay at the scene
size, and `PictureTargets.Display` (the G-buffer's `Picture`), the window's size, sizes `Resolved`, the LDR target and
`Held`, so depth of field, bloom, the exposure meter, the tonemap and the finish pass all
run at the window's size and the finish pass reads one window pixel per pixel. `Resolved`
is always made with storage use, since FSR writes it from compute. Starting or stopping
FSR, a resize or a render scale change rebuilds the targets, which makes a new FSR context
for the new sizes, and the first frame after has `Reset` set, as does any frame after the
history was lost.

Each frame the camera is shifted by `Upscale.Jitter`, the Halton (2, 3) point FSR's own
query would give, in scene pixels with y down, from a cycle of ceil(8 / scale²) frames
(`Upscale.JitterPhaseCount`): 8 at a render scale of 1 and 18 at 0.67. TAA keeps its 16.
FSR gets the same shift, with the same sign: a shift of +x moves the picture right and +y
moves it down, as FSR's samples do. Flipping the sign blurs the picture, and the edge
count of a Courtyard shot at 0.67 drops by a fifth.

Two fragment passes get FSR's inputs ready. `fsr_motion.frag` copies the motion target and
fills in the sky, which no draw writes, with the camera's own motion, worked out as
`taa.frag` does, since FSR would smear a turning sky it was told stood still. The motion is
already in scene pixels from now back to then, which is what FSR reads, so the motion
scale is (1, 1). `fsr_exposure.frag` writes the tonemap's exposure into a 1 x 1 R32F image.
The meter runs after FSR, so this is last frame's adapted exposure, which moves too slowly
for the difference to show. FSR is told the picture is HDR and the depth reversed and
infinite. Its depth maths takes the smaller and the larger of `CameraNear` and `CameraFar`
and picks the transform from those flags, so their order doesn't change the picture, and
only the smaller, the camera's near plane, is used. `CameraNear` is the largest float and
`CameraFar` the camera's near plane only because FSR's debug checker, with inverted,
infinite depth, warns unless `CameraNear` is the largest float and no smaller than
`CameraFar`. The near plane comes from the projection's M43. An orthographic view has no near plane or field of view, so it gets
stand-ins of 0.1 and 60 degrees.

The HDR image is copied to the reflection history every FSR frame, since FSR keeps its own
history at the window's size and screen-space reflections read the lit scene.

FSR's Vulkan backend chooses its shaders from what the GPU supports, not from what the
device turned on, so `VulkanDevice.Create` turns on, where the GPU has them, 16-bit floats and
ints in shaders and storage, non-uniform indexing of storage buffers, and subgroup size
control with full subgroups. FSR's backend also looks up `vkGetBufferMemoryRequirements2KHR`
by its KHR name whenever the GPU offers dedicated allocations, and calls it without
checking, so the device turns on `VK_KHR_get_memory_requirements2` where it exists; without
it, making the context crashes.

`VulkanDevice.Create` also turns on ray queries when `RayTracingSupport.Missing` finds nothing
missing: the three extensions in `RayTracingSupport.Extensions`, and the `bufferDeviceAddress`,
`accelerationStructure` and `rayQuery` features, checked on the same `GetPhysicalDeviceFeatures2`
chain as the others. The last two feature structs belong to their extensions, so
`RayTracingSupport.CanAskForFeatures` puts them on the chain only where the GPU lists both
`VK_KHR_acceleration_structure` and `VK_KHR_ray_query`; elsewhere the query is the one it was
before tracing and they read as false. `VulkanContext.CanTrace` says whether they are on and
`DeviceAbilities.NoTraceReason` says what was missing, such as `no VK_KHR_ray_query`, or `turned off with --no-trace` for
`RendererOptions.DisableRayTracing`. When anything is missing the device is made exactly as
it was before, so a GPU without ray queries loses nothing.

AMD's prebuilt shaders declare FSR's luma history storage image as Rgba8, though FSR makes
that image RGBA16F. The validation layer reports it on every FSR dispatch, and it is a real
bug in AMD's shader, not a harmless message: Vulkan says a storage image's declared format
must match the view's, and when it doesn't, what the shader reads and writes there is
undefined. The luma history is FSR's own record of how bright each pixel was over the last
frames, which it uses to tell a steady thin detail from flicker, so on a driver that takes
the declared format at its word, FSR could mis-judge those pixels and shimmer or smear
them. `VulkanValidation.IsFsrLumaHistoryFormat` matches that one message, by the variable and
both formats, and prints a note once instead of counting it, so any other message, from FSR
or anything else, still counts and a screenshot run can still demand 0 messages.

We accept it because it is inside `amd_fidelityfx_vk.dll`, in an image FSR makes and only
FSR touches, so nothing we do can fix it short of rebuilding AMD's shaders ourselves; the
pictures we've checked show nothing wrong; and TAA, the default, never runs it. If FSR
shimmers or smears on some GPU and TAA doesn't, this is the first thing to suspect, and a
newer FidelityFX release that fixes the declaration should replace the DLL and the matcher.

DLSS is not supported: it runs only on NVIDIA's RTX cards and would need NVIDIA's own
library beside AMD's, while FSR runs on every GPU.

## Verification without a window

`--check`, `--screenshot` and `--record` create the GLFW window hidden, so they never
take focus.
Vulkan still renders and presents to it. `Renderer.Capture` copies the finished
frame into a CPU-readable buffer made for that frame, so `Render` pays nothing but a
null check for the feature; see "Presenting" under "GPU layer".

Videos are built from those same frames. `GameCapture` pipes them as raw RGBA to an
ffmpeg process, and the game steps a fixed `1 / fps` per frame while recording, so
the output doesn't depend on how fast the machine is. Waiting on the GPU for each
frame is slow, but it's only paid while capturing.

`--validate` doesn't check synchronization, which is slow. To check it too, set
`VK_LAYER_ENABLES=VK_VALIDATION_FEATURE_ENABLE_SYNCHRONIZATION_VALIDATION_EXT` for the run. A
Courtyard screenshot reports no hazards. The last two it found were the decals loading the
normals before their change of layout had landed, and presenting before the swapchain image's
change to the present layout, since the frame signalled it was done after colour output only.

On a Mac the GPU tests make no window: macOS only lets the main thread open one, and xunit makes
fixtures on a pool thread, where GLFW waits forever. `ITestSurface` gives them `RendererSurface.Headless`
instead, a surface from `VK_EXT_headless_surface` whose swapchain takes the size asked for and
shows nothing.

## macOS

A Mac has no Vulkan driver, so the renderer runs on MoltenVK, which turns Vulkan into Metal.
`Portability` asks for `VK_KHR_portability_enumeration` on the instance, since the loader only
lists a driver that isn't fully conformant to an instance that asks, and turns on
`VK_KHR_portability_subset` and its features on the device.

`VulkanLibrary` picks what to load, once. Elsewhere it's the system's loader, found by name. On a
Mac it's `libvulkan.1.dylib` from `$VULKAN_SDK/lib`, `/opt/homebrew/lib` or `/usr/local/lib`, since
only a loader brings the validation layer, and otherwise the `libMoltenVK.dylib` that
`Rendition.csproj` copies beside the game from `Silk.NET.MoltenVK.Native` (the package's iOS and
tvOS libraries, about 70 MB, are left out). None of those folders is one macOS searches, so the
library is loaded by its full path, and GLFW is pointed at it with `glfwInitVulkanLoader` before
`glfwInit`. A loader installed that way doesn't look for layers beside itself, and Homebrew's layer
manifest names its library with no folder, which macOS only finds with `DYLD_LIBRARY_PATH`. So
`LayerManifests` writes copies with full paths to a temp folder and adds it to `VK_ADD_LAYER_PATH`
with libc's `setenv`, since .NET's own doesn't reach native code on Unix.

MoltenVK's ordinary descriptor limits are low: 16 samplers a stage and 1212 descriptors a set. The
texture table and the lighting group, which with the frame group's five samples 24 textures, are made
update-after-bind (`Descriptors.CreateSetLayout` with `updateAfterBind`, and the layer's layouts of more than 16 images), which counts them against
the far higher update-after-bind limits, so the device needs
`descriptorBindingSampledImageUpdateAfterBind`. The table sizes itself from `maxPerSetDescriptors`
(`ResourceTable.TexturesFor`): 1024 textures where it fits, 955 on MoltenVK.

A hidden window asks GLFW for no Retina framebuffer, so a picture has the pixels asked for, and in
a shown one `Game` multiplies the interface scale by `GameWindow.PixelsPerPoint`.

## GPU priority

When `RendererOptions.GpuPriority` is `High`, `VulkanContext` raises the process's GPU scheduling
class on Windows with `D3DKMTSetProcessSchedulingPriorityClass`, in `GpuProcessPriority`, which
needs no rights. `VulkanDevice` then makes its one queue at high global priority where the driver
lists the extension. A driver may refuse that with `VK_ERROR_NOT_PERMITTED` or
`VK_ERROR_INITIALIZATION_FAILED`, so the device is made again without it.

## GPU layer

The renderer is moving onto a small GPU layer in `src/Rendition/Gpu`, shaped like WebGPU, so
a browser backend can stand in for Vulkan. The plan is
`docs/superpowers/plans/2026-11-27-browser-target.md`. Passes move one at a time, and a pass
that has moved shares the frame with passes that haven't.

Everything the layer makes is an id, a small struct around an int where 0 means none, so the
browser backend can hand ids to JavaScript as they are. `GpuDevice` makes samplers, shaders,
render pipelines and bind groups. Drawing is recorded into a `CommandList`, an int array kept
between frames, and a backend plays it. Push constants are `SetConstants`, which Vulkan plays as
push constants and WebGPU will play through a uniform ring. It takes a byte offset, a whole
number of words, so a pass can set the constants after the draw constants without writing them
again; the words are the offset, the byte count, then the bytes.

The device's `Queue` runs the frames and the work between them, as WebGPU's `device.queue` does. `WaitFrame`, `BeginFrame` and
`SubmitFrame` wait for a frame slot, hand out the command list it records into, and submit it to
draw into the image the surface acquired; on Vulkan they go to `VulkanFrames`. `SubmitNow` records
work outside a frame, such as the sky drawn at load, and submits it at once, after the writes made
before it and before anything submitted later. Vulkan waits for it too, which ends the reads it
asked for; the browser can't wait, so code that reads back what it made must not count on that.
`WaitIdle` waits for everything, before what the GPU uses is remade. `Abilities` says what a backend
can do that another might not: trace rays (with `NoTraceReason` when it can't), draw with multiview,
and keep every material in one table (`MaterialTable`, which only Vulkan's bindless descriptors
allow), and `HalfFloatPairs`, the format compute keeps two half floats a texel in, if any. `Abilities.Info` is the GPU's name,
kind and memory. `Flush` runs every waiting write now and waits for it, and `DropWrites` drops the waiting writes of
a texture or buffer about to go.

The renderer builds on `SceneStores.Gpu`, a `GpuDevice`. The work only Vulkan does, baking, tracing, FSR, the
GPU's memory and waits, validation and live shader reload, goes through `SceneStores.Vulkan`, a `VulkanParts`,
which is null on any other backend. `VulkanFenceTests` keeps it that way: outside the files listed as Vulkan-only,
only `SceneStores.cs` and `VulkanParts.cs` may name `VulkanGpu` or `VulkanContext`, and the Vulkan-only files reach
the context by casting the device and asking its `Bridge.Context`. A mesh's Vulkan buffers, for tracing, come from
the `MeshBuffers` extensions.

The renderer can run on a device made outside it, which is how the browser's WebGPU device reaches
it. `RendererSurface.On` takes a `GpuStart`: the device, a function that makes the surface, and the
largest image side. `SceneStores` then makes no `VulkanParts` and no `RayTracing`, so what only
Vulkan does is left out. Nothing is baked: `RendererBaking.Background` is null, `AutoBake` is
ignored, `Progress` stays null and `Bake` and `BakeChunk` throw. Bakes are still read and drawn,
since `ChunkBakePool` makes its pages on any device. `FrameStages.FsrPass` is null and TAA draws
instead. The probe test hooks need Vulkan and are only made when a test asks for them.

The `ResourceTable` keeps its slots, defaults and materials' buffer the same way on every device.
On Vulkan it writes each slot into a `BindlessSet`, the descriptor set shaders index directly, and
`GroupFor` hands that one set to every pipeline. Without one, `GroupFor(pipeline, group)` makes a
bind group by name for each pipeline and group, once, with the materials' buffer as `Materials`,
white in the colour slots, flat in the normal slots and the white array in the array slots. A
pipeline only gets the names its shaders declare. `NoVulkanTests` runs the renderer on a
`CountingGpu`, which draws nothing and keeps the words of the last frame, and checks the frames
reach the surface with their draws.

A bind group is filled by name. `CreateShader` reads the shader's `<name>.layout.spv`, which
keeps the names the optimized `.spv` loses, and `ShaderLayout` finds each binding's group,
number and kind in it. A name the shaders lack, or one in another group, throws with the
shader's name in the message. `VulkanGpu` lays out each group's descriptor set from what the
shaders declare, with the stages that declare each binding, and gives each bind group a pool
of its own sized to it, so destroying a group frees it at once.

`VulkanPlayer` plays a list into the frame's command buffer. Images rest in
`ShaderReadOnlyOptimal` between passes, as the renderer's other passes leave them, so a render
pass moves its targets to `ColorAttachmentOptimal` as it begins (from `Undefined` unless it
loads them) and back as it ends, and every image in a bind group is already readable. Both
moves wait for, and make the image ready for, compute shaders as well as fragment shaders,
since the exposure meter and paint's filter read the picture from compute. The
viewport and render area are the first target's size, or the depth target's in a pass that
draws depth alone, as a shadow map does. Bind groups are bound at the next draw,
so they can be set before or after the pipeline, as in WebGPU. On the web `WebWords` sends a
draw's groups only when the pass, the pipeline or a group has changed since the last draw, since
most draws change only the constants. `WebPipelines` finds the WebGPU bind group made for a
pipeline's group by one `long` key, as an AOT build looked up a tuple key through slow shared
generic code. `gpu.js` keeps one constants layout per kind of pipeline and sets the constants'
group again only when they changed. A writable depth target moves
to `DepthAttachmentOptimal` as the pass begins (from `Undefined` unless it loads) and back to
`ShaderReadOnlyOptimal` as it ends, waiting for and readying the depth tests as well as the
shaders. A read-only depth target must load, moves to `DepthReadOnlyOptimal` instead, so shaders
may sample it in the same pass, and stores nothing. A held one is left in that layout by its
caller. A pass that loads a held target begins with a barrier from
drawn colour and depth, since no move orders it after the pass that drew there. A view of
several layers draws them all at once with multiview: the pass's view mask has a bit for each
of its targets' layers, and they must all have the same count. `GpuDevice.Abilities.Multiview` says
whether the device can; without it a pass over such a view throws, so the reflection captures
make a view a layer and draw a pass a face, as WebGPU must, and the light probes draw every face
into one atlas with a viewport each and copy them into their layers. `RendererOptions.DisableMultiview` turns it
off on Vulkan, for the tests. The list has
no debug labels yet; they come back when a backend plays them.

Two bridges last until every pass has moved. `VulkanGpu.Bridge.Adopt` takes an image view or a
descriptor set made outside the layer and gives it an id. A raw set layout is adopted the same
way, as a `GroupLayoutId`, so a pipeline whose group binds a set an old pass makes is given
that set's layout, since a layout built from the shader wouldn't match it. `VulkanGpu.Bridge.Play` records into a command buffer the old passes
also record into. A view only shaders read can be adopted without its image, and drawing to
one throws. `Release` lets go of an adopted view. Adopting the same descriptor set again gives
the same id, so a pass can adopt a set it writes by hand every frame without the table growing. `Bridge.HandleOf`
goes the other way, from a group to its raw set, for the ray-traced passes that still bind raw sets.

The tonemap was the first pass to move. `TonemapPass` draws through `FullscreenPass`'s layer
constructor: its own group, the picture, bloom and the flare, is a bind group made by name,
and the frame's, the meter's and the grade's sets are adopted beside it. It makes that group
again whenever `PostStage.WriteSets` runs, which only happens while the GPU is idle, and draws
to Ldr's own id, as Ldr is a texture the layer made. Recording and playing it allocates nothing,
and the `GpuLayerGpuTests` check that.

Passes that have moved share two helpers in `Rendition.Gpu.Vulkan`. `AdoptedTarget` is a held
target a pass draws to but doesn't own, such as the window's image, adopted again only when
the target is remade. A render target the layer made needs neither: the pass draws to its
`Id` (see "Textures the layer makes" below).
`ImageGroup` is a bind group of layer views, each named as its shader names
it, read through the group's sampler or one given per image, and made again whenever its
images change. Depth that glass and particles sample while it is attached read-only is named with
`GroupImageUse.Depth`, which sets `ReadOnlyDepth`, so the group samples it in `DepthReadOnlyOptimal`. Bloom, depth of field and
paint's composite draw this way: a pass drawn several times a frame, such as bloom's nine
steps or depth of field's three, records every draw into one `CommandList` and plays it once.
Paint's filter is compute and moved in stage 1c (see below).

TAA, FSR's two input passes (motion and exposure) and the finish draw this way too. The
anti-aliased image now rests ready to sample after TAA, so the history copy reads it from
`ShaderReadOnlyOptimal` as it does the lit image. The finish draws into the window's image,
which the layer must not move, because the marks and the overlay draw into it after and
the surface then moves it to present or copies it out. So `VulkanSurface` adopts each
swapchain image as a `Held` `AdoptedView` (`AdoptedTarget.ForHeld`), one `AdoptedTarget` per
image, and the player leaves a held target's layout to its caller, colour or depth:
The finish calls the surface's `Begin` and `End` on its command list: `VulkanSurface.Begin` moves it to
`ColorAttachmentOptimal` before the pass and `End` on after the overlay, and a WebGPU surface needs neither.
The window's format is a `GpuFormat`: `Swapchain.Formats` lists the ones it can pick, in the order it wants them,
`Bgra8UnormSrgb` then `Rgba8UnormSrgb`, and `Swapchain.Pick` takes the first the display offers in the sRGB colour
space, mapping each to Vulkan through `VulkanFormats`, the one place formats cross. Both are sRGB because the finish
pass writes linear colour and leaves the encoding to the image. `Bgra8Unorm` is a layer format too, for a browser
canvas, which prefers it, but the window never picks it. A capture reads the image's bytes in its own order, so
`SurfaceReadback` swaps red and blue only for a BGRA window.

An image's size is a `GpuExtent` too, a width and a height as WebGPU's `GPUExtent3D` gives them for one layer.
`RenderTarget.Extent`, an adopted view's size, the window's size and the passes' targets all carry one, and
`VulkanExtents` turns it into Vulkan's `Extent2D` and back where the two meet: the player's render area, FSR's
context, the swapchain and the bakers' raw targets.

Every target's format is a `GpuFormat` as well. `RenderTarget.Format` holds one, and the constants the passes share,
such as `GBuffer.NormalFormat`, `PictureTargets.HdrFormat`, `OcclusionTargets.BounceFormat` and the bakers'
`BakeGpu.PositionFormat`, name the layer's formats. A render target is a depth target when its format is
`Depth32Float`. The code that still talks to Vulkan turns them into Vulkan's formats with `VulkanFormats.Of`: the bakers' raw
targets, and the mip and cube views made by hand.

Ambient occlusion, reflections, lighting and the spread of skin and wax draw this way as
well, each to its targets' own ids. The occlusion trace, average and blur, the reflections and the two spread
blurs each read a group of their own made by name. The lighting pass is given the kit's lighting
group layout, because the probe debug view's spheres read that group too, and the material
table's, whose set it adopts. The lighting pass writes Hdr and the scatter in one pass with
two targets, and the downward spread blends back onto Hdr with `LoadOp.Load`. Hdr now rests
ready to sample after lighting, so `BlendStage` moves it to `ColorAttachmentOptimal` from
`ShaderReadOnlyOptimal`. The occlusion average rests ready to sample too. `HistoryCopier` copies a frame into
its history with `CommandList.Copy` between two textures, and the layer moves both out of their resting
layouts and back.

Every fullscreen pass now draws through the layer, so `FullscreenPass` has only its layer
constructor, and the descriptor kit keeps only the layouts several pipelines share: the
frame's, the lighting group's and the one-texture layout. What waits is the rest of the frame.

Group layouts are shared as WebGPU's `createBindGroupLayout` shares them.
`GpuDevice.CreateGroupLayout(entries)` makes one from `GroupEntry`s, each a name, a binding, a
`ResourceKind`, a count and the stages that see it, and `CreateBindGroup(layout, binds)` fills a
group of it by name, which any pipeline given that layout binds. A pipeline takes its layouts by
group in `RenderPipelineDescription.Groups` or `ComputePipelineDescription.Groups`, and so do
`FullscreenPass` and `ComputePass` as `layouts`; a default id is laid out from the shaders as
before. When a pipeline is made, every binding its shaders declare in a given layout's group must
be there, of the same kind and at least as many, or it throws, naming the shader, the binding and
the group. Which stages see an entry isn't checked: `ShaderLayout` lists every binding a shader
declares, and its includes declare bindings it never uses, such as the fog's injection, which
declares the shadow atlas's depth but reads only its compare view. Vulkan's validation reports a
binding used from a stage that can't see it, and the WebGPU backend, whose limits are counted per
stage, will need to know which bindings are used. A layout adopted from outside the layer isn't
checked at all, and adopting one the layer made gives back its own id, so it stays checked. A
layout of more than 16 sampled images, all images, is made to be updated after binding, as the
lighting group's 19 need on MoltenVK, and its groups come from pools that allow that.

The descriptor kit's three layouts are made this way, and its samplers are the device's,
asked for by description, so the kit and the layer share one sampler for each description. A
`SamplerDescription` with `Compare` compares depth with `GreaterOrEqual`, for reversed-Z shadow
maps: a point is lit where its depth is at least the map's. The frame's set
is still written outside the layer, from the kit's pool.

Every image a group binds is a `ViewId`. Owners such as the environment map, the probe volume,
the reflection probes, the colour LUTs and the sky's tables hand out `ViewId`s, not image views. A
group is made only once all its images are known, and `ImageGroup.Make` can take a shared
`GroupLayoutId` in place of a pipeline's group. An image a group reads as depth or stores into is
aliased in the table with that use, so the same view can be sampled by one group and written by
another. A view made outside the layer, such as a baking target or the reflection cube's faces, is
adopted by its owner with no image, so the layer never moves it.
Sets still written by hand get raw handles from `KitHandles.Raw`, for a view or a sampler, until they move too. Baking stays outside
the layer and reads the sky through `PreparedBakers.Sky`. The artist LUT the grade bakes from is
keyed by its view's id.

#### Groups in place of hand-written sets

The sets passes wrote by hand outside the layer are layer groups now, each made whole by an
`ImageGroup` whenever one of its images changes, and only while the GPU is idle, as
`TargetDescriptors.Write` and the reflection probes' growth are. The grade's table, the light
capture's set that the reflection capture and the mirror share (`LitCaptureGroup`), glass's
environment, the particles' images, the lighting pass's textures and the volumetric fog's two
sets moved this way, and `ImageSets` and the kit's lighting pool went with them. The kit's
samplers stand in for the ones the sets held: `Shadow` compares the sun's cascades, `Mip` reads
the environment's cubes with the same description as `EnvironmentMap.Sampler`, so the layer, which keeps one sampler per description, hands both the same one, and `Linear` reads the probe atlases,
which rest in `General` and so are bound as `Stored`. Glass keeps the images of its group, so a
change to the reflection probes' cubes makes it again with the rest, which is why
`WriteProbes` now comes before `WriteDescriptors` when the cube array grows. The mirror's
picture is a view of a layer texture (`MirrorTargets.Id`).

The fog's groups need both its sources and its volumes. `FogGroups` keeps each half as it is
given and makes both groups once it has the two: group i writes injected volume i, reads the
other as history and writes the sum, and binds the fog volumes' buffer i by its block's name.
When the fog is switched off its volumes go, and `Forget` lets go of the groups with them, so a
new source can't name a volume that no longer exists.

The frame's group moved in stage 1g5d. Each slot of `FrameSlots` has one, made by name over
the slot's buffers and five things every slot shares: the local lights' shadow atlas, the sky's
projection, the volumetric fog's sum and the clouds' shadow and picture. The scene's lighting hands
each over as it is made (`WriteAtlas`, `WriteSkySh`, `WriteVolumetric`, `WriteClouds`), and no
group is made until all five are known. A WebGPU group can't be changed, so each hand-over makes
every slot's group again, which is safe since they come from `TargetDescriptors.Write`, while the
GPU is idle. A slot's instance buffers grow after its own fence, so `ResetInstances` makes only
that slot's group again. The atlas was a raw target that `LightShadowTiles` moved by hand, adopted
resting in `ShaderReadOnly`, until stage 1g5e made it on the layer. The cluster lists became a
layer buffer, and the kit's descriptor pool, which only ever held the frame's sets, went with
them. The probe tracer and the trace debug view still bind raw sets, so they take the frame's
with `Bridge.HandleOf` and keep `KitHandles.FrameSetLayout`.

Still written by hand: the grass's sets, the material table, the flare's visibility set, and the
ray-traced and baking passes' sets.

`VulkanFenceTests` in `Super.Tests` keeps `Silk.NET.Vulkan` inside the files that stay Vulkan
for good: the layer's Vulkan backend, the context, device and swapchain, ray tracing and its
structures, baking, FSR and the bindless table. Files that still use Vulkan because they haven't
moved yet are listed apart, and that list only shrinks: a listed file that no longer uses
Vulkan fails the test too, so it comes off. `FullscreenPass` and `ComputePass` came off it here.
In stage 1g5e the shadow passes, `SunShadows`, `LightShadowTiles`, `CellVolume` and `FogGrid`
came off it, once the shadow maps were made on the layer and a cleared volume was written
instead of cleared.
In stage 1g5f `ProbeVolumeAtlases` came off it: the atlases, staging slots and ids are made on the
layer, a clear writes zeros into every layer of both atlases, and each frame writes its batch's ids
in place into a buffer of its own, one for each frame in flight, with a blend group for each.
In stage 1g5g `HeldPicture`, `HistoryCopier`, `OcclusionStage` and `ResolveStage` came off it, once
the layer could copy one texture into another. The occlusion targets no longer move to be read
before anything draws them, since layer targets rest ready to sample from the start.
In stage 1g5h `FinishPass`, `CubeCentres`, `CubeShader`, `EnvironmentCube` and `ReflectionProbes` came
off it, once the layer moved storage views round each dispatch. `MipDraws` can draw the mips of a
layer texture, which the environment's cubes use, and the finish pass takes the window's resource
table instead of its raw set.
In stage 1g5i `ReflectionCaptureCube` came off it: the capture cube and its depth are layer textures,
drawn through views from `CubeViews.Of` as the light probes' faces are, so the layer moves them
to drawing, round the sky fill and through the mips, and the cube no longer moves them by hand.
In stage 1g5j `MirrorTargets` came off it: the mirror's picture and depth are layer textures, which
rest ready to sample from the start, so a frame without a mirror no longer lays them out by hand.
In stage 1g5k `MipDraws`, `TransparentPass`, `TransparentTargets` and `ProbeDebugPass` came off it:
glass and the probe spheres draw straight to Hdr and depth, which the layer moves, and glass's copy
of Hdr is drawn from Hdr's layer view, so `MipDraws` only draws layer textures now.
In stage 1g5l `SkySh`, `ProbeFaces`, `LitCaptureGroup` and `DescriptorKit` came off it: they only
named Vulkan for raw handles no pass of theirs needed. The kit's raw handles moved to `KitHandles`,
which stays Vulkan for the probe tracer, the trace debug view and the probe test hooks, and the baker
finds the probe faces' image from `ProbeFaces.Color` itself.
In stage 1g5m `GpuTexture` came off it: it no longer keeps its image and view handles, and the
bindless table, the one reader of them, takes the view's handle from the bridge.
In stage 1g5n `SceneList` and `SceneDraws` came off it: the probe captures' multiview pipeline is
made by the layer, with `RenderPipelineDescription.Views`, so the list no longer builds one by hand,
and the bakers' texel draw turns `SceneDraws.Reading` into Vulkan's vertex input itself.
In stage 1g5o `RenderTarget` came off it: it is a texture of the layer alone, the bakers and the grass
make their images as a `RawTarget`, and the stages that still move a target by hand fetch its image
and view handles through `TargetHandles`, which stays Vulkan-only.
In stage 1g5p `LightingStage`, `BloomPass`, `PaintPass` and `ProbeSunShadow` came off it: each moved a
target it might skip into the layout to sample, which the layer already does when it makes a target.
In stage 1g5q `OpaqueStage` came off it: the G-buffer's draws, the decals and the grass blades draw
to the targets' own ids, so the layer moves them in and back out to sampling for each pass, and the
normals are copied for the decals with `CommandList.Copy`.
In stage 1g5r `BlendStage` and `FrameRecorder` came off it: depth no longer goes back to read-only after glass
(or after the traced view), since only the groups glass and particles sample inside their pass name
`GroupImageUse.Depth`, and every pass after samples depth where the layer leaves it resting, FSR included.
In stage 1g5s `GrassPipelines` and `GrassTargets` came off it: the grass's group is a layout and bind groups of the layer,
and its ground maps are textures of the layer, so nothing of the grass names Vulkan. `PassStages`, which nothing used, is gone.
In stage 1g5t `SkyAtmosphere` and `EnvironmentMap` came off it: the sky's tables no longer go to `General` by hand, since the layer
rests a texture only compute writes there when it makes it, and the environment's sampler is the layer's, so the bakers and the
probes take its raw handle through the bridge and the kit.
In stage 1g5u `ProbeCubes` came off it: the array is made with `TextureUsage.Sampled`, so it rests ready to sample with no
raw layout, and it grows by a layer copy recorded like a frame.
In stage 1g5v `ProbeVolume` came off it: the work the ray-traced probes and the bake record with raw command buffers, the
barrier before the traces, the bake's fold and the staging read-back, moved to `ProbeVolumeTraces`, which stays Vulkan-only.
`LightProbes` came off it last: it points the trace pass at the atlases and records the traces through the same
file. With that the list was empty, so it is gone, and every file outside the Vulkan-only ones uses the layer.
Compute passes moved in stage 1c, below. Passes with vertex input moved in stage 1d, below,
and passes with scene geometry, such as the G-buffer, shadows and glass, follow them with the
draw-data buffer and material binding. FSR itself is AMD's code and stays outside the layer.

Meshes draw through the layer as WebGPU draws them. A `RenderPipelineDescription` gives each
colour target as a `ColorTargetState`, with its format, an optional `BlendState` and the
`ColorWrites` it may change, so a decal can leave alpha alone. `Vertices` lists one
`VertexLayout` per vertex buffer slot, with its stride, whether it steps per instance, and its
attributes' locations, formats and offsets. `Depth` sets the depth format, compare and whether
the pass writes depth, and `Cull` picks the faces to drop. Every state is given, so none of
`PipelineFactory`'s own guesses apply. `Overrides` are the shader's specialization constants by
id; with none the shader keeps its own defaults, as WebGPU does, and when there are some they
go on both stages. A list sets vertex and index buffers (32-bit indices only), draws indexed,
and sets a viewport and scissor inside a render pass; until it does, both cover the first
target. Clip space is Vulkan's: y points down and counter-clockwise faces are the front, so
the WebGPU backend flips y and the front face to match. Depth is reversed, cleared to 0 and
tested with `Greater`.

The instanced passes draw this way: the debug lines, the grid overlays, the overlay's quads,
decals, the probe debug view's spheres and the lens flare's quads. Each keeps its instances in
`FrameBuffers`, one buffer the CPU writes for each frame in flight (see "Buffers the CPU writes
every frame"), which the lines grow when a frame draws more than fit. Their own images are bind groups made by name.
The bindless resource table and the flare's visibility set are made outside the layer, so
their layouts and sets are adopted. Decals draw into
the G-buffer's base colour and normals while `OpaqueStage` still moves those layouts by hand,
so those targets are adopted held. The probe spheres draw into Hdr and writable depth through
the layer's own views. Particles draw inside glass's pass, in one back-to-front order with it, so they move with
glass.

Scene draws record into a `CommandList` too. Each `Mesh` adopts its vertex and index buffers
as `VertexBuffer` and `IndexBuffer` and releases them when it's destroyed. `SceneTarget` is
the list and a `MaterialBinding`, which gives the bind group a draw's material reads through as
group 1. `GlobalMaterialBinding` asks the table's `GroupFor` for the draw's pipeline: on Vulkan
that's the one bindless set adopted once, and on any other device a group of the default textures
and the materials' buffer, made by name once for each pipeline (see "GPU layer").

The layer makes the scene's pipelines. Each scene pass keeps a `SceneList`: the groups its
pipelines share, the frame's at 0, the materials' at 1 and one of the pass's own at 2 if it has
one, its `SceneTarget`, and the `PipelineVariants` it made, a culled and a two-sided id, which it
destroys when disposed. `SceneList.Make` makes both from one `RenderPipelineDescription`, or
only the two-sided one when the pass doesn't cull. Surface shaders are compiled at run time, so
the G-buffer makes each one's fragment shader from its bytes with `CreateShader(code, ...)`, and
its solid and depth-drawn variants are the same shader with `Overrides = [0]`, turning
`CUT_OUTS` off, and the depth-drawn one tests `Equal` without writing. Every scene draw sets
`SceneDraws.ConstantsSize` bytes of constants, more than some shaders read, such as the
shadows' or the mirror's, so a list gives that size as the description's `ConstantsSize`, which
sizes the pipeline's constants to at least that; Vulkan would reject a push past them. The
probe captures add 16 bytes for the probe. The layer builds its pipelines through
`PipelineFactory`, so live shader reload still reaches them. The captures' multiview pipeline, which draws six faces at once, is
made by the layer too: `RenderPipelineDescription.Views` says how many layers each draw renders
to, which becomes the pipeline's view mask on Vulkan. WebGPU has no multiview, so without it, as
in the browser, the captures make a face-a-pass pipeline with `Views` of 1. Particles' pipeline is made by the layer too, testing depth with `Always` since a puff
fades near surfaces itself. `PipelineFactory` is otherwise left to baking and tracing.

The shadows begin and end their passes through the layer, depth alone. The cascades' maps, the
atlas and the light probes' sun map are made by the layer, so it moves each pass's target to
drawing and leaves it ready to sample: each cascade draws into its layer's view, cleared, and the
grass loads it again, and the atlas is loaded so the tiles not drawn again keep their depths.
When no sun casts, or no tile is drawn again, nothing is moved, since they rest ready to sample
from when they were made. Until stage 1g5e they were adopted held and `SunShadows` and
`LightShadowTiles` moved them by hand. The atlas is one pass:
each redrawn tile sets its viewport and scissor and is cleared by drawing `depth_clear.vert`, a
fullscreen triangle at the far plane with compare `Always`, since WebGPU has no way to clear
part of a target. The grass's blades begin their own pass over each of the nearer
cascades, loading it, through `ShadowPass.Cascade`. A pass that loads a held target begins
with a barrier from drawn colour and depth to the attachments' reads and writes, since a held
target gets no moves that would order it after the pass that drew it, and WebGPU orders them.
The mirror begins its pass through the layer
too. Its two layers and its depth are layer textures, and the pass moves just the first mip of
each layer it draws, so two views of one texture are drawn at once, and then `MipDraws` halves
them. Glass and particles begin their pass through the layer over Hdr and
read-only depth, the layer's own views, which it moves to drawing and back, with one list for each run between the copies of the scene, which
`MipDraws` draws between plays. Their layouts differ, so each sets every group it reads through the layer
whenever the kind of draw changes, and glass forgets the pipeline, mesh and materials it had
bound. The G-buffer begins its pass through the layer over its targets' own ids, in
`GBufferTargets`, and the blades and the decals begin theirs over the same targets, keeping what
they hold. The light and reflection probes' captures begin their passes through the layer too,
in `CubeCapture`: one pass a cube with multiview or one a face without, each setting its
pipeline, its frame and lights groups and its probe constants again, since a WebGPU pass begins
with nothing set. The light probes' faces and depth are layer textures, a view a cube or a
face; the reflection cube keeps its images raw, with its views adopted held, since it moves them
itself for the sky fill and the mips.

Compute runs through `ComputePass`, which makes a compute pipeline from one shader and can
be given shared group layouts as `FullscreenPass` can. Each `Record` is a compute pass of its own with
one dispatch, the way WebGPU passes are cheap to open. `CommandList.SetBindGroups` sets each
non-zero group at its index, for passes that bind several. Vulkan has no compute pass to
begin, so after every dispatch the player puts one memory barrier from compute writes to
everything that may read them next: compute, vertex and fragment shaders, indirect draws and
transfers. A second dispatch therefore sees what the first wrote, as WebGPU promises, and a
test makes the second read from the far end of the first's buffer so it fails without the
barrier. An image compute writes is adopted with `Storage` set on its `AdoptedView` and rests
in `General` between passes; a group samples it in that layout, and a render pass refuses to
draw to it. Buffers made outside the layer are adopted with `VulkanGpu.Bridge.Adopt(buffer, size)`
and bound with `Bind.Buffer`, and storage images with `Bind.StorageImage`.
`CommandList.ClearBuffer` zeroes part of a buffer, only between passes, as WebGPU allows, and
waits for and is waited on by the same stages as a dispatch.

A compute pass also begins with a barrier, from everything an older pass on the queue may have
done, drawn targets, depth, storage and transfer writes and shader reads, to the compute
shader's reads and writes. So a pass that moves needs no barriers of its own: the exposure
meter's histogram and adapt, paint's filter, the grade's bake, the lens flare's visibility
taps and the light clusters run this way, and the barriers they placed are gone. The clusters
gained a barrier before them they didn't have, which costs little at one dispatch a frame.
`GroupImage` says how a group uses each image with a `GroupImageUse`: `Sampled`, `Depth` for
read-only depth, `Stored` for an image that rests in `General` and is sampled there, and
`Written` for a storage image the shader writes. A `Written` view is bound as it is, with no alias. When the
layer made its texture to rest anywhere but `General`, such as a cube a compute shader fills and
later passes sample, the bind group records the view, and each dispatch that sets the group moves
that mip and those layers to `General` before it and back after it, keeping what they hold. So
`CubeShader`, the environment cubes and the reflection probes' blur place no moves of their own. A
view adopted without its image is bound as `General`, and its owner moves it. Paint's half-size picture rests in `General`
from the moment it is made, so the filter writes it and the composite samples it without a
move. The exposure meter's buffer and the flare's are made by the layer, and so are their groups,
which the tonemap, FSR and the flare's draw bind beside their own.

The sky, the clouds and the fog moved next. `SkyAtmosphere`'s three tables rest in `General`
from the moment they are made, so each table's pass writes it and the next table's samples it
without a move, and the cube shaders' sky-view binding and the clouds read it in `General` too.
`SkySh` binds the sky cube and its buffer, made by the layer, in a group made by name; its test
read, `Project`, copies the projection into a buffer the CPU reads (see "Buffers read back").
`CloudNoise` bakes its three volumes through one pass. The clouds' three passes
each have two groups, one for each history the resolve writes in turn, since a group made from
one pipeline's layout can't be bound to another in WebGPU. A sampler can repeat past the edges
now, with `SamplerDescription.Address`, which the cloud noise needs. The volumetric fog's
inject and integrate run as two `ComputePass`es, and their own two groups, one for each
injected volume, are made by `FogGroups` from a layout of its own (see "Groups in place of
hand-written sets" below).
Losing `BeginHistoryCompute`'s barrier costs nothing: a compute pass's opening barrier waits
for last frame's fragment reads of the history and the sum as that one did.

The environment's filters, the reflection probes' blur and sky fill, and the light probes' fold,
blend and invalidate moved after them. A sampler can read between mips now, with
`SamplerDescription.Mipmapped`, which the environment filter and the reflection blur need, and
`ImageGroup.Make` takes buffers too, by their block's name, so the probe passes bind the staging
slots and ids `ProbeVolumeAtlases` makes. The sky fill and the fold read only the sky's sharpest
level, so they use a plain linear sampler. Their own barriers are gone, but three stay:
`ProbeVolumeTraces.BeginTraces` before `ProbeTracePass`, which still records outside the layer and
writes the staging slots, the barrier before `RecordBlend` updates the ids with
`CmdUpdateBuffer`, and the one before the baker copies the staging slots back. Stage 1g5f
retired the second: the ids are written in place now, into the frame's own buffer. The reflection
capture's layout moves stay hand-recorded: it is drawn into as six layers at once and filled
in `General` by compute, then handed to `MipDraws` resting. `probe_sample.comp` and the
probe test hooks stay on Vulkan, as only tests run them.

That leaves `PipelineFactory.CreateCompute` with the compute passes that stay on Vulkan, each
for a reason. The ray-traced passes, `ProbeTracePass` and `TraceDebugPass`, and the baker's
passes (`BakeComputePass`, `BakeFilter`, `TileResolve`) read acceleration structures, which
WebGPU doesn't have, so the browser lights from baked data and the raster probes. The grass
scatter moved with the blades' draws, as they share one set and layout. `VulkanGpu.CreateComputePipeline` calls `CreateCompute` too, so the
layer and the passes that stay make their pipelines the same way.

### Textures the layer makes

`GpuDevice.CreateTexture` makes a texture from a `TextureDescription`: its size, format,
`TextureUsage` (WebGPU's usages: sampled, render target, storage, copy source and destination),
layers, mips and whether it is a cube. There is no sample count, since nothing draws
multisampled. `CreateView` gives a `ViewId` for a range of its mips and layers, sized as its
first mip, and `Destroy(TextureId)` destroys the texture with all its views. Binding or
drawing to one of them afterwards throws only until the id is given out again, since ids are
reused, so a pass reads `target.Id` each frame instead of keeping it. On Vulkan,
`VulkanImages` makes them, and puts each view in the same table as the adopted ones, so a pass
can't tell the two apart.

A render target or storage texture is moved to its resting layout as it is made, with
`SubmitAndWait`, so a pass can sample one nothing has drawn to yet: `ShaderReadOnlyOptimal`, or
`General` when it is storage but neither a render target nor `TextureUsage.Sampled`. `Sampled` is for a
storage texture that shaders mostly sample, such as the reflection probes' cubes, which the blur writes a level of at a
time: it rests ready to sample, and a group that writes it moves it to `General` and back. The wait is its own submit, so depth of
field can still make its layers while a frame is being recorded. Any other texture is only ever
filled by writes, and waiting would stall a game that makes textures during play, so its first
move waits in `VulkanWrites` and rides the next recording, ahead of its writes.
`VulkanGpu.Bridge.ImageOf` and `HandleOf` give Vulkan-only code, such as FSR, the history copies
and raw layout moves, the handles behind an id. A view made with `ViewDescription.Cube` is a
cube view, and needs a texture made as a cube and a whole number of cubes, six layers each. A
cube view of more than six layers is a cube array, as the reflection probes' `ProbeCubes` reads.

A texture made with `TextureDescription.Volume` is a 3D texture whose `Layers` are its slices,
as WebGPU's `3d` dimension is: the volumetric fog's grids, the clouds' noise and the colour
tables (`CellVolume`). Its one view is all of it, so a view that picks slices or asks for an
array or a cube throws. A `TextureWrite`'s `Layer` is the slice it fills, and a `TextureCopy`'s
`FirstLayer` and `Layers` are the slices it copies out. A `CellVolume` made cleared takes its
colour as a `Vector4`, like a pass's `ColorTarget.Clear`, and is cleared by writing that colour
into every slice, since WebGPU can only clear a texture by drawing into it. Its `Texture` can be
copied out of, which is how its test reads the cells back. The volumetric fog's `FogGrid.Result`
is the view of the volume the frame reads.

`Bridge.CreateTexture(description, rests)` makes a texture that rests in a layout other than
its usage gives, and places it at once. The reflection probes' cube array is storage, which the
filter writes, but rests ready to sample, since the frame reads it far more than the filter
writes it, and the light probe atlases rest in `General` when the device can't store into
them. WebGPU has no layouts, so the browser needs no such call.

### Writing textures

`GpuDevice.WriteTexture(id, TextureWrite, bytes)` fills one mip of one layer, or a band of a
single-mip texture's rows from `FirstRow`, as WebGPU's `writeTexture` does. The bytes are copied
into a staging buffer of their own at once, so the caller may reuse them. The copy lands on the
next frame. Each frame slot of `VulkanFrames` (`Bridge.Frames`) has a second command buffer for the
writes, which it submits just before the frame's own in the same `QueueSubmit2`. `Begin` records
the writes into it as the frame begins and `Submit` again once the frame is recorded. Each call records the waiting buffer writes (see "Buffers the layer makes") and then
every waiting move and copy in the order they were asked for, each copy moving its mip and layer
to `TransferDstOptimal` and back, and hands the staging buffers to the frame's retire list. So a
write made while the frame is recorded, such as the environment's uniforms when the sky changes,
lands before any of the frame's commands run, as WebGPU's `writeBuffer` lands before the next
submit. The first call still matters: what the frame records next, such as a mesh's acceleration
structure, may count on the writes made before it. The copy waits only for the vertex, fragment, compute and copy stages before it,
and only those wait for it, so a frame that writes still overlaps the one before it.
`Queue.Flush` runs them now and waits, for code that fills a texture and uses it at once:
`GpuTexture`'s constructors that take `TextureData`, and settling before a bake. It runs only
between frames, since a texture placed by the frame being recorded already counts as placed.
`GpuFormats.BlockRows` and `Size` give a band's row unit and bytes. A copy-destination texture
that is never written, such as the picture's history, is placed the same way, which is fine
because the frame resizes it before it records the copies into it.

A bake page let go in the frame its bake was read has its placement dropped too, since the
frame that would record it runs after the page is freed.

### Buffers the layer makes

`GpuDevice.CreateBuffer(BufferDescription)` makes a buffer in the GPU's own memory from a size and
`BufferUsage` flags. It goes into the same table as adopted buffers, so bind groups and the player
find it by id the same way. `Bridge.CreateBuffer(description, extra)` adds Vulkan usage the layer
has no word for, such as being read by an acceleration structure build, and `Bridge.BufferOf`
hands baking and tracing the `GpuBuffer` behind the id. `Destroy(BufferId)` frees it at once, so
the caller waits for the frames that used it, as with textures.

`GpuDevice.WriteBuffer(id, offset, bytes)` works like WebGPU's `writeBuffer`: the bytes go into a
staging buffer of their own at once, and the copy lands at the start of the next frame, ahead of
the texture writes. The buffer must be made with `CopyDestination`, and the offset and length must
be whole 4-byte words that fit, which Vulkan doesn't need but WebGPU does, so a write that would
fail in the browser fails on the desktop too. The copies sit between two barriers. The first
waits for everything that reads or writes buffers in the frames before, so a write into a buffer
the last frame drew from, or a compute shader filled, doesn't land under that work. The second
makes the bytes visible to the same users, shaders that write the buffer next included. Where the
device can trace, they include the acceleration structure build and the trace stages. A second
write into a buffer in the same recording waits for the first, so where the two overlap the later
one lands, as in WebGPU. `Bridge.Writing(id)` says whether a write still waits, and `Queue.DropWrites(id)` drops
the waiting writes of a buffer that is about to go, such as a destroyed mesh's.

A mesh is two such buffers, `Mesh.VertexBuffer` and `Mesh.IndexBuffer`, and its `Dispose`
destroys them, so the meshes are freed before the layer.

The buffers written once, or only now and then, are layer buffers too. The material table's buffer
takes each material through `WriteBuffer`, so `UpdateMaterial` lands before the next frame runs and
a frame already on the GPU keeps the old values. The sky's uniforms are written the same way: a
frame that redraws the sky writes them while it records, and the write goes into the frame's
`Writes` command buffer ahead of the draws (see "Writing textures"). `SubmitNow` draws
the sky outside a frame: on Vulkan it lends the frame's command list to the redraw through `VulkanFrames.RecordInto`, so
the sky records onto a list there as it does in a frame, and `SubmitLikeAFrame` flushes the write and then
submits the draws. The exposure meter's state
starts as a write of zeros, and the grass's blades, indirect arguments and the arguments each frame
starts from are made by the layer, the last filled with a write.

### Buffers the CPU writes every frame

A buffer made with `BufferUsage.CpuWrites` is written in place each frame, as a frame's slot of a
ring: the frame slot's uniforms, bones, local lights, shadow tiles, reflection probes and chunks,
the copies' matrices, last positions and lightmaps (`InstanceBuffer`), the instanced passes' and
particles' vertices (`FrameBuffers`), the grass's uniforms and squares, and the fog volumes.
`GpuDevice.Mapped(id)` hands out the bytes to write, and `MarkWritten(id, offset, length)` says
which bytes were written, in whole 4-byte words that fit, or it throws. The marked bytes are sent
as they stand at the next submit, so marking before writing is fine, as the frame's uniforms do:
they are marked whole every frame, and then filled. On Vulkan the buffer sits in host-visible
memory and the CPU writes the mapping, and on the web the marked ranges go with
`queue.writeBuffer`. With validation on, the CPU writes a copy of its own and only the marked
bytes reach the mapping, as on the web, so a writer that forgets to mark what it wrote shows it on
the desktop too. Both backends keep their marks in a `MarkedRanges`: a mark that starts inside
or just after one of the last four ranges marked in the same buffer grows that range. Before it,
the web kept every mark, and a Reef frame sent thousands of `writeBuffer` calls, one per copy
per buffer. `InstanceBuffer.AddCopies` and `AddPlacings` write a batch's copies in one run and
mark each of the three buffers once for it.

`CpuBuffer` holds such a buffer with its device and size: `Write` copies items in and marks them,
and `Items` hands out a span to fill, which the caller marks with `Mark` for what it filled, such
as the bones, which mark only the last frame's bones `Motion.Begin` wrote. The ring slots stay
safe to write because the frame waits on its fence before it writes its slot. The frame slots are
disposed before the layer, since they hold its buffers. Tracing's instance buffers and geometry
tables, the bakes' buffers and their readbacks are still Vulkan buffers.

### Buffers read back

A buffer made with `BufferUsage.CpuReads` is one the CPU reads, and it is made with
`CopyDestination` and nothing else, as WebGPU's `MAP_READ` goes only with `COPY_DST`. Work copies
into it with `CommandList.Copy`, from a buffer or from a `TextureCopy` (a texture's mip, a
rectangle and a run of layers) with `bytesPerRow`, which must be a multiple of 256 for more than
one row, as `copyTextureToBuffer` asks. `GpuDevice.Read(id, bytes)` asks for the bytes as
they are once the frame being recorded has run and returns false; later calls return false until
they are there, then true with the bytes, which ends the read. A copy into the buffer in the frame
that asked is fine, but once that frame is submitted, a copy into it throws until the read ends,
since on the web the buffer is being mapped. Each copy's barrier makes the bytes visible to the
host too.

Work copies one texture into another with `CommandList.Copy(source, destination)`, two
`TextureCopy`s of the same size, as `copyTextureToTexture` does. On Vulkan both move out of their
resting layouts for the copy and back. Volumes can't be copied this way yet.

On Vulkan the buffer is mapped for its whole life, and `VulkanReads` keeps the reads. The frame's
submit calls `Bridge.Submitted(slot, fence)`, which tags the reads asked for with that frame's slot
and fence. A read ends once its fence is signalled, asked without waiting, so it is there as soon
as the GPU is done, like a WebGPU map; or when `Acquire` waits on that slot's fence and calls
`Bridge.Finished(slot)`. A fence is reset only after that wait, so a running read's fence is its
own. Work outside a frame ends its reads with `Bridge.FinishReads()`, which waits for the queue
only when a read is waiting; `SubmitLikeAFrame` calls it.

The environment's flat colours are the frame path's only read. `EnvironmentFlat` copies the
middle of each face of the irradiance and the roughest reflections (`CubeCentres`) into one read
buffer when the environment is redrawn, and takes the means once the read ends. While a read is
out it can't copy, so it owes the copy, and `EnvironmentMap.RecordFrame` makes an owed copy even on
a frame with nothing else to draw, so the flat colours never trail a sky that has settled.
`SkySh.Project`, which only tests use, copies the projection into a read buffer it makes for the
call. Exposure and the lens flare's visibility never reach the CPU, and `ProbeTestHooks` stays on
Vulkan with the traced passes.

Vulkan frees a destroyed texture only once the frames in flight are done, so `TextureAssets`
and the bake pool call `Queue.DropWrites` (through `GpuTexture.DropWrites`) as they mark one
dying, so no later frame copies into it. WebGPU needs no such call: its `destroy` is already
deferred, and drops what was queued for it.

`GpuTexture` holds a layer texture and its whole view, and no Vulkan handles: the bindless
table asks the bridge for the view's handle when it writes a slot.

`RenderTarget` is made this way from a `TextureUsage`, and holds only layer ids:
`Texture`, `Id`, the whole view, and `LayerIds`, one per layer. The
G-buffer's, the occlusion's and the picture's targets, bloom's chain, depth of field's layers,
FSR's inputs, the flare's target and the probes' sun shadow are made through the layer, and
each pass draws to the target's id at the view's own size. The baker's targets are a `RawTarget`
instead, because bakes run on background threads and the layer's tables aren't safe
to share between threads. So is the grass, until its pass moves.
`Renderer.Dispose` lets go of the frame's targets before the layer, which
destroys any texture still alive.

### Mips by drawing

WebGPU has no blits, so every mip chain outside baking is drawn instead, by `MipDraws`. It
makes one 2D view of each mip of each layer of a layer texture, and each pass draws a mip with `mip_down.frag`,
which samples the mip above it linearly at the pixel's centre. That weighs the texels exactly
as a linear blit does: at even sizes the sample lands between four texels and averages them,
and at odd sizes it leans the same way the blit does (a 5×3 chain matches the blit within one
step of 8 bits).
A view covers one mip and layer, and a pass moves only those, so one pass draws a mip while
the mip above rests ready to be sampled. Given a view to copy from,
`MipDraws` first draws that into the first mip with a nearest sampler, which keeps every texel,
as the glass copy of HDR does from Hdr's own view. The glass copy, the environment cubes, the
reflection capture and the mirror are all layer textures, and the layer leaves their sharpest mip ready to sample after the
pass or dispatch that wrote it.

`CreateSampler` hands back the sampler it made before for the same description. The layer has
no way to destroy a sampler, and the glass copy's `MipDraws` is made again each resize.

### Timestamps

`GpuTimer` marks the passes with `CommandList.WriteTimestamp` into a query set from
`CreateQuerySet`, one set per frame slot, and reads them with `Read` in nanoseconds
once that frame's fence is done. A mark goes on the frame's command list, the one `Begin` was given, between
passes; a `WriteTimestamp` recorded inside a layer pass throws, and one played
inside a raw Vulkan render pass is a validation error, since resetting a query isn't allowed
there. A frame that left a mark out isn't read, since that query still holds an older frame's
time. WebGPU writes timestamps only at the
beginning or end of a pass, through `timestampWrites`, so the browser backend will write a mark
as the next pass's beginning, or the last pass's end when none follows, and several marks with
no pass between them read the same time. That is the time the old marks gave too, since a
skipped pass records nothing between its marks. On Vulkan the player resets the one query just
before writing it, so lists need no reset command. The set remembers which queries were ever
written, since Vulkan can't read one that was never reset, and `Read` is false until
all of them were. Ticks become nanoseconds in `decimal`, as ticks since the GPU started can
pass the 53 bits a `double` holds exactly. `CreateQuerySet` gives no set (an id of 0) where the
GPU can't time both drawing and compute, which is what `GpuTimer.IsSupported` reads.

WebGPU has no pipeline statistics, so `GpuWorkCounter` stays on Vulkan: the timer still
begins and ends its queries at the same marks, on the frame's command list, whose command buffer it asks `Native` for,
and the browser will have pass times but no shader counts. The background bake's own timer has no counter, so it
marks any list.

### Presenting

What the frame is drawn into is a `GpuSurface`: its format and size, `Configure` to make it
again at a new size or vsync, `Acquire`, which gives this frame's image as a view or false when
the surface is out of date, and `Present`, false when it must be configured again. A game names
the surface with the public `RendererSurface`, a GLFW window or `Headless`, and
`WindowSurfaces` makes the Vulkan surface for it, so `RendererOptions` has no Vulkan types.
Rendition takes Silk.NET.GLFW for that, since GLFW makes a window's surface.

`VulkanSurface` is the Vulkan one. It keeps one acquire semaphore per frame slot, a
`HeldSwapchain` (the swapchain and its adopted images, made again together) and a
`SurfaceReadback` (the captures copied but not yet read), and adds what only Vulkan needs: the semaphores the frame's submit
waits on and signals, and `Begin` and `End`, which move the image into drawing and on to
present. A browser canvas has no swapchain, no acquire semaphore and no present call: the
page takes the canvas's texture each frame and the browser shows it.

A capture is a request the surface completes later, because the browser reads a texture back
with `mapAsync`, which finishes on a later turn of its loop. `RequestCapture` gives a
`FrameCapture`; the next frame's `End` copies its image into a buffer the CPU can read and tags
the capture with that frame slot. When a later frame waits on that slot's fence,
`FramePresenter` calls `Collect`, which turns the BGRA bytes to RGBA, opaque, and makes the
capture ready. `Renderer.Capture` is the same request, then `WaitIdle` and `Collect`. If the
window changed size during that frame, so nothing was drawn, it throws.

### Shaders for the web

The browser runs WGSL, so the same GLSL shaders are built a second time for it. `src/Shaders.targets`
compiles each one with `glslc` for Vulkan 1.1 with `SUPER_WEB` defined, splits its combined image
samplers with `spirv-opt --split-combined-image-sampler`, as WGSL keeps textures and samplers
apart, numbers the bindings, optimizes it with `spirv-opt -O`, and turns the SPIR-V into WGSL with
naga. The numbering is the same in every shader, so two stages of one pipeline agree: binding n
becomes 2n, and a sampler split from it 2n + 1. `--resolve-binding-conflicts` numbered each shader
on its own instead, which gave `particle.vert`'s `shadowCompareTexture_image` and
`particle.frag`'s `depthTexture_sampler` the same number in one group. The `.wgsl` files land in `obj/shaders/web`. Every fragment shader starts with `diagnostic(off, derivative_uniformity);`,
because browsers refuse a derivative or an implicit-lod sample after a branch that isn't uniform, and
Vulkan allows it.

Every step of the build, desktop and web, runs through the `RunShaderCommands` task in
`Shaders.targets` rather than `Exec`. It runs one shader's command per core at once, which took a
full rebuild of Rendition's shaders from about 62 seconds to 14 on 16 cores. glslc writes its errors
as `file:line: error:`, which MSBuild doesn't read as an error, so the task logs each one as an
error at that file and line. The web pass is still two runs with `MoveSplitSamplers` between them,
since that task needs every split shader written.

The split renames a combined sampler, so `hdrTexture` becomes `hdrTexture_image` and
`hdrTexture_sampler`, and numbers the bindings again, so the web binds in other places than Vulkan
does. glslc compiles without optimizing so the split SPIR-V keeps every name. Optimizing after the
split keeps the numbers and the names and drops only the bindings the code never reads, and its
output, which naga turns into WGSL, is kept beside the WGSL as `<shader>.layout.spv`, the web layout
`ShaderLayout` reads. The layout can't come from before the optimizing: the split can number an
unused binding the same as a used one, as it did when `probe_capture.frag`'s unused `shadowAtlasDepth`
sat right after `shadowAtlasCompare` and landed on the binding of its sampler, and WebGPU refuses
two bindings at one number.

A shader that declares samplers of its own beside combined ones trips a bug in the split: it gives
the new variables the pointer types the shader's own samplers made, which glslang wrote further
down, so the result uses ids before it defines them and naga rejects it. The `MoveSplitSamplers`
task in `Shaders.targets` moves each such variable to just before the first function, which
changes no binding or name.

`WebShaderLayoutTests` checks every web layout against WebGPU's default limits, which every
browser gives: 4 groups, and a stage may bind 16 sampled textures, 16 samplers, 8 storage buffers,
4 storage textures and 12 uniform buffers and write 8 colour targets. WebGPU has no arrays of
bindings, images bound with their sampler or acceleration structures either. Where naga isn't
installed there are no web layouts and the test checks nothing.

`lighting.frag` reads every image of the frame at once, 26 sampled textures, so the test lets it
bind up to 32 (`WebLimits.RaisedSampledImages`), which the web device has to ask the browser for.
Desktop browsers give 48 or more; a phone that gives only 16 can't light a frame. Samplers stay at
16 everywhere, so on the web `lighting.frag` shares three: `nearestSampler`, `mipSampler` and
`shadowSampler`, declared at set 1, bindings 19 to 21 before the split numbers them again, like the kit's `Nearest`, `Mip` and `Shadow`. Each
texture read straight from `main` or its own helpers is declared as `<name>_image` and a `#define`
builds its sampler where it's read, as `sampler2D(baseColorMetallicTexture_image, nearestSampler)`.
A texture handed to a shared function stays combined, because GLSL only takes a built sampler at
the point of use, so those the split pulls apart: 15 samplers in all. The toon ramps are layers of
one `texture2DArray` at set 2, binding 0 on the web, rather than entries of the material table,
and the drawn bake's two probe atlases sit at set 2, bindings 2 and 3, which the includer names
with `BAKED_PROBE_SET`, `BAKED_PROBE_BINDING` and `BAKED_PROBE_SAMPLER` before `soft_light.glsl`.

On the desktop the shaders that draw with a material read its textures from the material set, one
bindless array of every material's textures. On the web, group 1 holds one material's textures
instead, so a draw binds the group of the material it draws, and draws with different materials,
decals included, can't share one call. `material_textures.glsl` declares them, a `texture2D` for
each slot named for it (`baseColorTexture`, `normalTexture` and on to the four `shaderTexture`s,
bindings 2 to 14), the four shader texture arrays at 15 to 18, and `MATERIAL_TEXTURE(m, slot)`
reads `textures[m.slot]` on the desktop and the slot's own texture on the web. The slots share
three samplers, at 19 to 21, as 13 of their own would leave a stage almost none: `materialSampler`
repeats, as every slot but the mask and occlusion does on the desktop, and the arrays read with it
too; `maskSampler` clamps, as a mask is an atlas of islands; and `occlusionSampler` is the
material's own, clamping for occlusion on the second UV set and repeating otherwise. The desktop
picks clamp per texture rather than per slot, so a texture used both as a mask and as a colour
clamps everywhere there and repeats as a colour on the web. The material table stays at binding 1.
A material's 17 textures plus a pass's own would go past 16, but no shader reads all of them, and
the optimizing drops the ones it doesn't, so only the lighting pass takes the raised 32.

The bake's lightmap pages sit in the material set on the desktop too. On the web they are layers
of two `texture2DArray`s at set 2, one per page format, as every page is `LightmapLayout.PageSize`
a side: `lightmapHalfPages` at binding 0 holds the half-float pages (irradiance and the four sky
and sun transfers), `lightmapBytePages` at binding 1 the byte pages (direction, tint and shadow
mask), and `lightmapSampler` at binding 2 reads both. `mirror.frag` and `reflection_capture.frag`
take the drawn bake's probe atlases at set 2, bindings 16 and 17, with `bakedProbeSampler` at 18.
The three passes that read one texture of the set each bind it alone on the web: `finish.frag`
its paper as `paperTexture`, `grass_ground.frag` its density map as `densityTexture`, and
`overlay.frag` the image a draw shows as `imageTexture`, so the web's overlay breaks a batch where
its image changes.


In this repository the pass runs where naga is installed (`cargo install naga-cli`), or with
`-p:SuperWebShaders=true`, and a shader that stops converting fails the build with naga's message.
A game built from the Super package leaves it off, as games can't run in a browser yet. Windows CI installs naga, so a
shader change that breaks the web fails there. `DesktopOnlyShader` in `Rendition.csproj` lists the
shaders a browser never runs: light is baked on the desktop and ships with the game, so every
`bake_` shader stays there, the traced probes need ray queries, and
`probe_capture.vert` draws all six faces at once with multiview, where the web captures with
`probe_capture_face.vert`. Every other shader converts. `WebShaderUnoptimized` lists the
ones the web takes without `-O`: optimized, `probe_fold.comp` reads a value outside the block that
makes it, which naga rejects.

The shared shaders are written so both targets take them:

- `numbers.glsl` tests for NaN and infinity by the float's bits, since WGSL has no `isnan` or
  `isinf`.
- Storage buffers are never `writeonly`, as WGSL storage is read or read-write.
- Matrices go between stages and into vertex input as four `vec4` columns, as in `decal.vert`.
- `findLSB` takes an `int`, because naga gives `findLSB` of a `uint` a `uint`, which an `int`
  can't be added to.
- `cloud_noise.glsl` writes out the remainder that wraps a cell, because naga turns a signed `%`
  into a float `floor`, which WGSL rejects for integers.
- Constants are declared `layout(CONSTANTS) uniform` with `constants.glsl` included. That is
  push constants on the desktop and a uniform block at group 3, binding 0 on the web
  (`ShaderLayout.WebConstantsGroup`), as WebGPU has no push constants. The block lays out by
  std140 on the web and std430 on the desktop, which differ only for arrays of scalars or `vec2`s,
  so constants hold none. `WebConstantsTests` checks that every web block puts each member where
  the desktop's push constants do, so the same bytes fill both.
- Every invocation of a workgroup reaches every `barrier()`, as WGSL only allows a barrier in
  uniform control flow, and browsers count a branch on a built-in such as `gl_WorkGroupID` or on a
  shared value as not uniform. A shader that has nothing to do keeps going to its last barrier
  with its work guarded, then returns, as `paint_filter.comp` and `probe_blend.comp` do.

### Bind groups on the web

In the browser the GPU layer is `WebGpu`, and the WebGPU device lives in the page's `gpu.js`. The
C# side gives every texture, buffer, sampler, shader, pipeline and group an id, and gpu.js keeps
the WebGPU object under it. A frame's command words go to the page in one call, `run`, which plays
them into one command encoder. Small calls, such as making a texture, go one by one.

A web shader's layout holds only the bindings it reads, after the optimizing drops the rest (see
above), so a group's layout belongs to the pipeline it is drawn with, not to the group. `WebGpu` therefore keeps a bind group as the binds
it was made with. `WebWords` rewrites the frame's words before they go: it holds each
`SetBindGroup` back. At each draw or dispatch it sets, for each group the pipeline's shaders
read, the WebGPU group made for that pipeline from those binds. It sends a group again only when
it changes within a pass. `WebPipelines.Resolve` makes that group the first time a
(pipeline, group, bind group) is asked for. `WebBindings` turns the names into the pipeline's
numbers. A name bound as `X` fills both `X_image` and `X_sampler`, and a sampler a web shader
shares, such as `nearestSampler` or `materialSampler`, is one the device made once by that name.
A name the pipeline doesn't declare in that group is left out, as a group made from a
`GroupLayoutId` serves pipelines that each read part of it. A binding the pipeline declares that
no bind fills throws "Nothing fills…", naming it, as WebGPU would refuse the group. So the defaults
every scene group gets (`ResourceTable.DefaultBinds`) include the drawn bake's probe atlases,
`bakedIrradianceAtlas` and `bakedDepthAtlas`, white until a bake is drawn, and the G-buffer pass binds
the lightmap pages at group 2, where `gbuffer.frag` declares them on the web. `ResourceTable.Baked`,
a `BakeBinds` (`src/Rendition/Vulkan/BakeBinds.cs`) that only a device without the bindless table
has, names the loaded space bake's page arrays and probe atlases, white until a bake shows its own
(see "Drawing a bake"). Its `Version` moves on each time they change, and a group that holds them,
the G-buffer's pages or a capture's atlases, is made again when it has. The lighting group's
names are the shaders' own, as the web binds by them: `probeIrradianceAtlas` and `probeDepthAtlas`
for the light probes, and the tonemap reads the grade's table as `gradeTable`
(`DescriptorKit.GradeGroup`).

Without the bindless table a shader can't pick a material's textures by index, so each scene
draw binds a group of its material's own at group 1. `MaterialGroups`
(`src/Rendition/Passes/MaterialGroups.cs`), which `SceneList` uses when `ResourceTable.Bindless`
is null, makes one per (pipeline, material) the first time it is drawn. It starts from
`DefaultBinds` and binds the material's slots by the web shaders' names (`baseColorTexture` to
`occlusionTexture`, `shaderTexture0`–`3` and `shaderArray0`–`3`), with the plain textures
`GpuMaterials` gives on Vulkan where it names none: flat for the normals, grey for the detail
colour, white for the rest and the white array. The `Materials` buffer stays bound with them,
indexed by the material as on the desktop. Draws are grouped by material, so a group is set once
per run of draws. A group is kept while the material's count of writes
(`MaterialSlots.WritesOf`) and the `BindlessSlots.Changes` of the textures and arrays stay as they
were. When one moves the group is checked again, and made again, with the old one destroyed, only
when the views it binds differ. A freed slot reads the slots'
fallback, white, as its bindless descriptor does. The toon ramp isn't in the material's group:
the lighting pass reads it, and on the web that is still the white array. The shared
`materialSampler` repeats, so a texture made with clamped edges repeats in the browser.

`DecalPass` keeps a `MaterialGroups` of its own on the web. The decals keep their order, as a
later one blends over an earlier one, so it draws them in runs of one material each, binding that
material's group 1 before each run and starting the run's draw at its first instance. Decals that
alternate materials cost a draw each.

Since a binding's web number is twice its desktop one, and a split sampler's the odd one after,
no two names of one pipeline share a number, and `WebBindings`, which throws when they do, finds
each by its name. `WebShaderLayoutTests` checks that every web sampler sits at an odd number and
everything else at an even one. A bind's name has to be the shader's: the variable's, or its
block's when the variable has none.

A pipeline with colour targets but no fragment shader, such as the G-buffer's depth-only
pre-pass, gets an empty fragment stage on the web. WebGPU checks a pipeline's targets against the
pass's attachments, and a pipeline without a fragment stage declares no targets, so the pass
would refuse it.

WebGPU can't read and write `rg16float` storage in a shader, which the probe blend does with the
depth atlas. It can with `rgba16float` under `texture-formats-tier2`, so `GpuAbilities.HalfFloatPairs`
names the format a compute shader keeps two half floats a texel in: `Rg16Float` on Vulkan with
`shaderStorageImageExtendedFormats`, `Rgba16Float` on the web, or none, where the probes are off.
The depth atlas is made in that format, and `probe_blend.comp` declares it `rgba16f` under
`SUPER_WEB`, using only the first two channels.

gpu.js makes each layout from the WGSL itself. It reads each shader's `@group @binding`
declarations, and a binding's visibility is every stage that declares it. A depth texture is
`unfilterable-float` and a non-filtering sampler pairs with it. A pipeline is made lazily for the
layouts of the groups it is drawn with, so the same pipeline drawn with groups of other layouts
gets another variant. A group below the last one a pipeline reads that it doesn't read itself
gets an empty group. WebGPU makes a variant the first time it draws, which makes that draw slower.

WebGPU has no push constants, so the constants are group 3, binding 0 on the web. `SetConstants`
writes its bytes into the next 256-byte block of a 64 KB ring in gpu.js, and the draw sets group 3
with that block's dynamic offset. A run writes every block it filled with one `writeBuffer` a
segment before it submits. A draw whose constants didn't change keeps the block before it.

WebGPU has no "don't care" load, so `LoadOp.DontCare` clears. A capture copies the canvas to a
buffer with rows padded to 256 bytes, and `takeCapture` repacks them and swaps BGRA to RGBA. A
`Read` of a buffer asks gpu.js to copy it to a staging buffer at the end of the next run and map
it. `takeRead` returns the bytes once they are there, a frame or more later, as on the desktop.
Timestamps need WebGPU's `timestamp-query`, which the page doesn't ask for, so the web times
nothing.

## Resource lifetime

Meshes and textures are made during play, so neither creating nor destroying one
may wait for the GPU.

Uploads ride the next frame. `Renderer.Assets` (`RendererAssets`) hands meshes to `MeshAssets`, textures
and the overlay's atlas to `TextureAssets`, and materials and surface shaders to `MaterialAssets`, which checks
each material with `MaterialChecks`. `CreateMesh`, `CreateDrawItem`, `CreateTexture` and
`CreateTextureArray` copy their bytes into a staging buffer and queue the copy: a mesh's with
`GpuDevice.WriteBuffer` (see "Buffers the layer makes"), a texture's with `GpuDevice.WriteTexture`
(see "Writing textures"). The next
`Render` records every queued copy, with its layout transitions, at the start of its command
buffer, so a resource made before a `Render` is drawable in that same frame. The staging buffer is retired through the
destroy queue below. `SetEnvironment` rides the next frame too (see "Environment
lighting"), and so do reflection probe captures. `SetOverlayAtlas` doesn't wait either, since a game's text
grows its atlas as it meets new characters: an atlas of the same size and format is written over the old one by the
next frame's copy, whose barrier waits on the frames that read it, and one of another size is made new while the old
image and its bind group go to the destroy queue below. `CreateSurfaceShader` still waits, and says so: it's for
loading screens.

Destroying returns at once. The resource is added to the destroy slot of the frame
most recently submitted (`RetiredResources`, `src/Rendition/RetiredResources.cs`), and released when a later `Render`
has waited on that frame's fence, so no frame in flight can still read it. Destroying something whose
upload is still queued cancels the copy first, so the copy never runs into freed
memory. A released texture's descriptor slot is rewritten to the white texture, so
whatever takes the slot next starts from something harmless; a material that still
names a destroyed texture must not be drawn, which Super's `Content` enforces by
refusing to unload a texture that a live mesh names.

Handles are recycled through a free list per kind, and each kind remembers which
slots are on their way out, so destroying a handle twice fails rather than freeing
whatever reused the slot. Nothing here allocates once the lists have grown.

Super's `SceneRenderer` (`src/Super/Rendering/SceneRenderer.cs`) owns the `Renderer` and makes each frame from
small parts, each in its own file next to it. `ItemReads` reads a content item's files on a background thread;
`UploadedItems` keeps what each item became on the GPU, by its index, and `ItemUploads` makes and frees it on the
main thread. `DressedDraws` copies the parts each draw shows and dresses them, with `PoseSkinning` for the bones,
`DecalMaterials` makes the decals, `OverlayUpkeep` keeps the interface's atlas and images, and `FrameMaker` turns
the view into the `FrameView`, with `ViewSky` for the sky, water and fog. `ReflectionProbeUpdater` asks for
reflection probe pictures, and `SceneBakes` connects the bake store, the bake cache and the background bake. The
renderer's own settings and counters are read on `SceneRenderer.Renderer`.

The built-in shapes live outside `Content`. The cube is index 0, slot 0 of the
`ContentLoader`, and content items count up from 1. The other shapes take negative
indices, so adding one never moves an index a game already holds. `UploadedItems`
builds them from `Shapes.BuiltIn` once, with the shared white material, and keeps them
for its whole life; `Content` treats any index of 0 or below as always ready and never
unloadable, and `View.Model` refuses a negative index with no shape behind it.

Models, textures and interface images reuse the slots of unloaded ones (`ContentItems.AddReusable`), so a game that
streams chunks for hours keeps `ContentItems`, `ItemProgress` and the `ContentLoader` lists bounded. A slot goes on
the free list only once nothing on the GPU can still come from it: at once if the loader never walked it
(`ItemSlots.Seen`, which the loader sets each frame), or else after `ItemUploads.UnloadPending` has taken and
destroyed what it made (`ItemSlots.ReleasePendingUnloads`). The slot bookkeeping lives in `ItemSlots`
(`src/Super/Data/ItemSlots.cs`), reached as `ContentItems.Slots`. Each slot keeps a generation that moves on as it's
given back, and `ModelRef`, `TextureRef` and `GameImage` carry the generation they were made with, so
`ItemSlots.IsGone` tells a stale ref from the item now in its slot; `ItemChecks`, `View.Model` and
`UploadedItems.Require` ask it. A slot the loader had walked goes on `ItemSlots.Retaken` when it's taken again, and
the loader's next `Update` starts
preparing the new item there. `ItemProgress` counts named and loaded items as running totals, so a slot taken again
counts as a new item. Colour tables are Rendition's `ColorLut`, which has no room for a generation, so they, shaders,
texture arrays and skies keep their slot for good. A `MeshMask` remembers only its model's index, not its
generation.

Generated meshes share materials. `ItemUploads` keeps one material per surface in
`SharedMaterials`, counting the meshes that use it, and destroys it when the last of them is
unloaded or fails to upload. Surfaces are compared by value, with their arrays compared item
by item, and the cache keeps its own copy of each surface's arrays, so a game changing one in
place can't change a key under the dictionary. A mesh with its own `GeneratedTexture` names
that texture in its material, so it gets one of its own and destroys it with the mesh.

Device memory is sub-allocated from 64 MB blocks in `GpuMemory`, one set of pools
per memory type, kept apart for buffers and images and for host-visible memory.
Anything larger than a block gets its own allocation. `UsedBytes` adds up what every
block's arena has handed out and the allocations of their own, and `ReservedBytes` counts
every block whole, for the stats panel's GPU memory. Both walk the pools, which number a
handful, so they are read once a frame at most.

Where `VulkanContext.CanTrace` is true, every device memory allocation, block or dedicated,
carries `MemoryAllocateFlagsInfo` with `DeviceAddressBit`, so any buffer made later can have a
device address. A `GpuBuffer` made with `ShaderDeviceAddressBit` reads its address once after
binding and keeps it in `Address`; it is 0 for any other buffer. `GpuBuffer.TraceInput` gives the
usage flags a buffer needs to feed an acceleration structure build (its own address, and being a
read-only build input), and `CreateMesh` adds them to the vertex and index buffers. On a device
that can't trace, `TraceInput` is empty and nothing is chained onto the allocation, so those
buffers are created exactly as before.

`tests/Rendition.Gpu.Tests` runs the renderer on a real GPU. `GpuFixture` opens a hidden 256 by 256
window the way `GameWindow` does and makes one `Renderer` with validation on, which every test
shares; the tests run one at a time and carry `[Trait("Speed", "Slow")]` and
`[Trait("Needs", "GPU")]`. CI runs on machines without a GPU, so it filters them out with
`--filter "Needs!=GPU"`; run them locally before merging rendering work. The other test projects
use the same `Speed` trait for any test that takes more than about half a second on its own, so
`--filter "Speed!=Slow&Needs!=GPU"` is the [fast run](testing.md#a-fast-run) for working, and CI
still runs every test that needs no GPU. Tests of an example whose models aren't in the repository, such
as Cannonball's Mixamo stuntman, carry `[Trait("Needs", "Assets")]`. CI has no `assets` folder, so it runs
`--filter "Needs!=GPU&Needs!=Assets"`; run them locally once you have the assets. A test that needs tracing fails with a message saying so on a GPU that
can't trace, rather than passing without checking anything. `GpuFixture.Matte` is a plain opaque
material for tests to draw or trace with, and `RenderOneFrame` renders one frame, empty or of the draws given,
which also runs every queued upload; `CaptureOneFrame` does the same through `Capture` and returns the pixels. A test can make a fixture of its own, such as one whose device can't
trace, or one with a larger window, as `PaintGpuTests` does so its brush spans enough pixels to tell strokes from a blur; GLFW is only terminated when the last fixture goes, since that closes every window.

## Bake ids

A bake stores light per static draw, so each one needs a name that is the same in every run,
on every machine, whatever order the draws come in. `DrawItem.BakeId` is that name. Zero means
the draw isn't static, so every existing draw stays out of any bake. Only a `ModelDraw` with
`Static` set, from `view.Model(..., new ModelOptions { Static = true })` or the `Static` component, gets one.
The check below and the [freshness check](#each-frames-bakes) read it.

`StableHasher` (`src/Rendition/Baking/StableHasher.cs`) makes the hashes. It feeds
little-endian bytes to XxHash64 with seed 0, from the `System.IO.Hashing` package. `HashCode`
and `string.GetHashCode` are seeded per process, so they can't be used for anything kept
between runs. A float is divided by `StableHasher.Step`, a tenth of a millimetre, rounded to
the nearest whole number in double precision, and that number is hashed. Floats are never
hashed as text, so culture can't change a hash. Rounding makes negative zero hash as zero,
and values a hair apart, such as a transform read back from a file, hash the same. Two values
just either side of a rounding boundary still hash differently; that is accepted, since it
only costs a rebake. Values past about ±9e14 saturate, and every NaN hashes alike.
Nothing marks a value's type or where it ends, so a caller must feed the same sequence of
values for each kind of thing it hashes. A `Vector3` is its three floats and a `Matrix4x4` its sixteen, row by
row. A string is its UTF-8 length and then its bytes, so `"ab"` then `"c"` differs from `"a"`
then `"bc"`. Bytes, such as pixels, are their length and then themselves, unrounded. `Reset`
starts a hasher again from nothing, so a frame hashes every static draw with one hasher.

`BakeIds.Of(instanceHash, part)` (`src/Rendition/Baking/BakeIds.cs`) turns an instance's hash
and a part number into an id. It sets bit 63, so an id is never zero, and puts the part in
the low 12 bits. `BakeIds.Instance` clears those bits, giving the same value for every part of
one instance, and `BakeIds.Part` reads them back. A part runs from 0 to `BakeIds.MaxParts`,
4095, and `Of` throws `ArgumentOutOfRangeException` past that.

A static draw is held where it stands by its bake, so it can't move on its own. `Render`, and
`Capture` through it, throw `ArgumentException` for a draw with a bake id and bones, or one
with a bake id and a swim of nonzero amplitude, naming the draw and its id. The check runs
next to the decal check, before the frame waits on its fence or records anything, so the
renderer is left ready for the next frame. `Capture` clears its read-back buffer in a
`finally`, so a frame that throws doesn't leave the next one copying into a freed buffer. It reads one field per draw when no draw is static.

## Who owns a draw

A frame's baked areas are its `Baked.Space` and its `Baked.Chunks`. `BakeAreas`
(`src/Rendition/Baking/BakeAreas.cs`) decides which one owns a static draw or a light, and
returns `BakeAreas.Space` (-1), a chunk's index in the frame, or `BakeAreas.None` (-2). It is
pure and allocates nothing, since it runs once per static draw and once per light each frame.
A static model uses `OwnerOfModel`, and `BakeResolver` gives each Mixed or Baked
light an owner with `OwnerOfLight`.

`OwnerOfDraw` takes the draw's sphere in world space. The space owns the draw if the sphere
touches its box at all: the centre is clamped into the box and the draw counts when that point
is within the radius. The space is asked first, so a draw in both the space and a chunk belongs
to the space. Otherwise the first chunk whose box holds the sphere's centre owns it, so a draw
that only reaches into a chunk isn't in it, and one in two overlapping chunks belongs to the
earlier one. `OwnerOfLight` is the same with a point: the space if its box holds the light's
position, else the first chunk holding it. Box faces count as inside.

`OwnerOfModel` takes every shown part's sphere in world space, in part order, and is
`OwnerOfDraw` of their `Union`, so a whole model always goes to one area even when its parts
straddle a chunk's edge. It is the one rule for a model's owner: Super gives the bake ids by it
and `BakeResolver` files those ids by it, both from the same spheres in the same
order, so they always agree.

A chunk's box is in its own space, so the point is moved into chunk space first with
`BakeAreas.IntoChunk`. The transform is rigid (`BakeFiles.IsRigid`), so its inverse is the
translation taken off and then the transpose of the rotation: each chunk-space coordinate is
the dot product of the offset with one of the transform's first three rows. This is done in
doubles, so a chunk hundreds of metres from the origin keeps its edges to well under a
millimetre. `IntoChunk` is the one inverse every bake uses: for the owner checks, a chunk's
bake ids and its lights' hashes.

A draw's sphere comes from `Renderer.Assets.BoundsOf(detail)`, the sphere `MeshDetail` found around
the part in the model's units; a part without detail is the point at its origin, radius 0.
`BakeAreas.Transform` moves it into the world: the centre goes through the transform and the
radius grows by its largest axis scale, the same as culling does. `BakeAreas.Union` grows one
sphere to hold several, such as every part of a model. Each step keeps the bigger sphere when
it already holds the other, or else spans from the far side of one to the far side of the
other, so the result holds every part but isn't always the tightest sphere.

## A static draw's ids

`DressedDraws.Fill` copies a model's shown parts into the frame's draws, and
`DressedDraws.Dress` then sets each copy's transform, tint and the rest. For a static draw it
also calls `BakeIdentity.Assign` (`src/Super/Rendering/BakeIdentity.cs`) with a `BakeIdDraw` (the
model's identity, tint and transform) and the frame's `BakeIdAreas` (its baked space and chunks, and the
`BakeIdScratch` the ids are worked out in). `Dress` is static and takes the part spheres as an argument, so
tests run it without a GPU; `DressedDraws` reads the spheres from `Renderer.Assets.BoundsOf` into a buffer it keeps.

`Assign` moves the sphere of each shown part into the world and asks `OwnerOfModel` which
baked area owns the model. When a chunk owns it, the draw's transform is made relative to the
chunk: each row goes through `BakeAreas.IntoChunk`, the translation row as a point and the
others as directions. So every placed copy of a
chunk gives its draws the same numbers to well under the hash's tenth of a millimetre, even
hundreds of metres out. A draw in the space or in no area keeps its world transform.

The instance hash is the model's identity, then, for a draw a chunk owns, the chunk's name, then
1 and the tint or 0 for none, then that transform. The renderer finds a copy's lightmap by its id
alone, so without the name the same door at the same spot in a cottage and a barn would share an
id and the barn would read the cottage's page. A draw in the space or in no area adds no name, so
its id is as it was. Each shown part's id is `BakeIds.Of(instance, part)`, where `part` is the part's
number in the whole model, not among the shown ones, so a mask doesn't renumber the parts it
keeps. The model's identity already fixes every part's mesh and material, so the part number
is all a part adds. A static model of more than `BakeIds.MaxParts` parts throws when drawn.
`View.Model` throws, through `ModelOptions`' check, for a static draw with a swim or a pose, so the renderer's own check
below never sees one from a view.

`ContentItems.IdentityOf(model)`, through `ModelIdentities`, hashes what the model is, once, on its first static draw, and keeps
it until the model is unloaded or the content reloads. It starts with a kind:

- 0, a built-in shape: its name, such as `cube` or `sphere`.
- 1, a cooked model: `IContentFiles.HashOf(name)`, the SHA-256 of its cooked bytes.
  `CookedFolder` gives the hash the manifest already keeps, without reading the file; other
  `IContentFiles` hash `Read(name)`. The model is read once more (`ModelFile.Read`, with its
  by-hash textures left undecoded) for what it names rather than holds: each material shader's
  name, the SHA-256 of its SPIR-V, and each shader texture's name and `HashOf`. A texture the
  model keeps by hash is already in the model file's bytes.
- 2, a mesh made in code: its vertices with every field, its indices, whether it simplifies,
  its own texture's pixels, every surface field, each texture (a cooked one by `HashOf`, a
  generated one by its size, pixels, kind and normal-map flag), the shader's name and the
  SHA-256 of its SPIR-V, parameters, shader textures and array layers.

A shader's hash comes from `ModelIdentities.ShaderHash`, which is `ItemReads.ShaderHash` unless a
test swaps it, so editing a shader changes the ids of every static draw that uses it. On the
desktop it hashes the SPIR-V in the `shaders` folder beside the program. The browser has only the
web build, whose bytes differ, so `Shaders.targets` (`HashDesktopShaders`) writes each fragment
shader's desktop hash beside it as `shaders/web/name.frag.spv.sha256`, and the browser reads that:
a bake made on the desktop has the same ids there and is drawn rather than seen as stale. A game
that draws nothing static never hashes a model.

A mesh made in code gets its lightmap UVs once, in `Content.Mesh(mesh, isStatic: true)`, through
`GeneratedMesh.WithLightmapUvs`, before it's added. The stored mesh is then both what the window
uploads and what `IdentityOf` hashes, so the identity covers the second UVs and the same
`GeneratedMesh` made with and without the flag hashes differently when the unwrap changed it.
Unwrapping on the first static draw instead would upload the mesh again mid-game and change its
identity under its bake. `Content` keeps the indices of code meshes made without the flag in a
set, dropped from it when one is unloaded, and `DressedDraws.Dress` throws for a static draw of
one, after its `Static` check, so a dynamic draw costs nothing more. Built-in shapes and cooked
models always have lightmap UVs, so they are never in the set.

## Is the bake fresh?

A bake is kept with the hash of what it was made from, so a frame can tell whether it still
fits. `BakeInputHash` (`src/Rendition/Baking/BakeInputHash.cs`) makes a `BakeInputs`
(`src/Rendition/Baking/BakeInputs.cs`) of four hashes, and `BakeInputs.Combined` hashes those
four in order. `BakeInputs.Changes(before)` names the parts that differ, always in the order
`draws`, `lights`, `environment`, `settings`, so a stale bake can say why. Each frame with a
baked area calls these through `BakeResolver` (see [each frame's bakes](#each-frames-bakes)).

`Draws` is the count of the area's static draws and then their `BakeId`s in ascending order.
For a space it then holds the count and, in ascending order, a `BakeInputHash.PlacedChunk`
hash for each chunk that owns static draws: the chunk's transform, rounded like every float,
and that chunk's own `Draws`. The ids of a chunk's draws are relative to the chunk, so without
this, moving a chunk, or swapping where two chunks stand, would leave the space's hash as it
was though its light now falls differently.
`Lights` is the count and the light hashes in ascending order, and for a space then 1 and the
sun's hash, or 0 when it has no sun. For a space it comes from `BakeInputHash.SpaceLights(lights,
sun)`, which the caller hands to `BakeInputHash.Space`. Sorting makes the hash the same whatever order the draws
and lights come in. It sorts a copy, on the stack for up to 256 values and in an array from
`ArrayPool<ulong>.Shared` past that, so the caller's spans are untouched and a warm frame
allocates nothing. Hashing uses one `StableHasher` per thread, `StableHasher.ForThread`.

`BakeInputHash.Light(light, area)` hashes a Mixed or Baked light; Realtime lights are never
part of a bake, so they are never passed in. `area` is where the light's baked area stands:
the identity for a space, the chunk's own transform for a chunk. The light is taken into the
area with `BakeAreas.IntoChunk`, in doubles, so every placed copy of a chunk gives the same hash
even hundreds of metres out. The hash holds the mode, the position, the range, the radius (one
that is 0 or less, or not a finite number, counted as `LocalLight.DefaultRadius`, as
`LocalLights.RadiusOf` draws it), whether it casts a
shadow, and for a spot 1, its direction and both angles, or 0 for a point light, whose
direction is unused. Its radiance goes in only for a Baked light, since a Mixed light's direct
light stays live and a change of colour doesn't need a new bake. `Key` only follows a shadow
from frame to frame and `Volumetric` only lights the fog, so neither goes in.
`BakeInputHash.Sun(sun)` is the same for a `DirectionalLight`: its mode, direction and whether
it casts a shadow, and its radiance when Baked.

`Environment` is `Renderer.EnvironmentHash` for a space and zero for a chunk, whose sky and sun
are applied live. `EnvironmentHash` hashes the bands and panels from the last `SetEnvironment`,
kept as a hash when it's called, then the clear sky's turbidity as drawn (0 when off) and the
`Environment.Intensity` of the last frame. It follows what they hold, not the version count the
light probes use, so setting the same environment again gives the same hash.

`Settings` is 0 for a space or 1 for a chunk, the area's own `TexelsPerMetre` (from
`BakedSpace.TexelsPerMetre` or `BakedChunk.TexelsPerMetre`, so two areas in one frame can differ) and
`BakeInputHash.BakerVersion`, then for a space its probe spacing, and the area's box. `Quality`
is not hashed: it decides how long a bake runs, not what it shows, so a Preview bake counts
as fresh (the file header records which quality made it). A bigger
box means a different bake, so it counts as a setting. A chunk's box is in its own space and
its name is in the bake's path, not its inputs, so neither where a chunk stands nor what it's
called changes its hash. Raising `BakerVersion` makes every saved bake stale.

### Animated lights

`AnimatedLights` (`src/Rendition/Baking/AnimatedLights.cs`) is fed each frame the key and bake
hash of every Mixed or Baked light, plus the frame's game time. A `LightKey` is a flag for sun
and a number, which is `LocalLight.Key` or the sun's index, so a sun and a point light with
the same number are apart. It keeps a small class per key (last hash, when it last changed,
whether it was logged) in a `Dictionary`, and drops any key not seen this frame. A key seen
for the first time is not animated. A hash that differs from the last frame's marks the key
animated and restarts its timer, and it clears when `time - changedAt >= SettleSeconds`. A key
seen twice in one frame is pinned animated with its timer restarted. A clock that goes back
clears everything, logged flags included. The renderer keeps one, logging to `Console.Error`,
and feeds it from `BakeResolver` on each frame that names a baked area.

`Settled` turns true once the frame time is `SettleSeconds` past the first frame the tracker saw,
or past the frame where the clock went back. Until then a light that moves may not have been
seen moving yet: on a game's first frame the swinging lantern is still in the bake's inputs, and
only the second frame shows it moving. The resolver asks the store quietly until then, so a bake
made from `--bake`'s two seconds of play isn't reported stale on frame 1.

A steady frame allocates nothing: the dictionary and a scratch list for dropped keys are
reused. It allocates only when a key first appears or a light is logged. The log needs a light's
kind, which `LightKey` doesn't carry, so there is an `Update` overload taking a third tuple
item, `Spot`, and the plain one calls every local light a point light.

### Each frame's bakes

`BakeResolver.Resolve` (`src/Rendition/Baking/BakeResolver.cs`) decides, once a frame, which
bakes are fresh and which lights they take over. `Renderer.Render` calls it after the bake id
and chunk checks and after `EnvironmentSky.Follow`, since `EnvironmentHash` reads the sky and intensity
`EnvironmentSky.Follow` sets. `Capture` goes through `Render`, so it does the same. A frame that names no
space and no chunks returns the shared `BakeFrame.None` at once, before hashing, asking the
store or feeding the tracker, so a game without baked areas does no work and allocates
nothing. The renderer then sets `Baking.LastFrame` to null.

Otherwise it runs in this order:

1. Each Mixed or Baked light gets its world-space hash, `Light(light, Matrix4x4.Identity)` or
   `Sun(sun)`, and all of them go to `AnimatedLights.Update` with the frame's time, before any
   area is hashed. Realtime lights are skipped: they are never in a bake, so they are neither
   tracked nor hashed.
2. Each local light that is Mixed or Baked and not animated is given an owner with
   `BakeAreas.OwnerOfLight`: the space, a chunk, or none. One owned by a chunk is hashed again
   with `Light(light, chunk.Transform)`, so every copy of the chunk gives the same hash. An
   animated light is in no area's hash and stays live.
3. Each static draw (nonzero `BakeId`) counts in the space, whatever owns it, since every
   static draw blocks and bounces the space's light. When there are chunks, the draws are
   taken a model at a time: the static draws are sorted by (`BakeIds.Instance`, transform, draw
   order), so a model's parts form a run even when other models' draws came between them.
   Each part's bounds are moved into the world with `BakeAreas.Transform` and
   `BakeAreas.OwnerOfModel` picks the model's owner, exactly as `BakeIdentity.Assign` did, so
   every part's id goes to the area that gave it. The transform check keeps two copies of a
   chunk apart, since their draws share an instance hash. Only a chunk's own draws go in that
   chunk's hash, and a draw the space owns is never in a chunk's. One pass over the draws and
   one over the lights fill a list per chunk, so the work is the number of draws, not draws
   times chunks. The chunks are hashed before the space, so the space can add each owning
   chunk's `PlacedChunk` hash.
4. The space's suns are every sun in the bake. No sun gives a null sun hash, one gives its own
   hash, and several give one hash of their count and their sorted hashes. Suns never belong to
   a chunk.
5. `IBakeStore.IsFresh(file, inputs)` is asked about each area, or `IsFreshQuietly` while
   `AnimatedLights.Settled` is false, which gives the same answer without reporting a stale bake,
   with `BakeFiles.Space(name)` or
   `BakeFiles.Chunk(name, inputs.Combined)`. The store is `Renderer.Baking.Bakes`, `NoBakes.Instance`
   by default, which answers false for everything, or `NoBakes.Instance` whatever `Bakes` is
   when the view has `RenderEffects.BakedLighting` in `Off`.
6. A light whose area is fresh keeps its mode in `BakeFrame.ModeOf`, and every other light
   reads as Realtime. A fresh area's Baked lights are listed in `DroppedLocalLights` or
   `DroppedSuns`, by their index in the frame's lists, once its bake has faded all the way in
   (step 7). Until then they are listed in `FadingLocalLights` or `FadingSuns` with the area's
   fade. The frame keeps these lists in a `FrameLightUse` (`BakeFrame.LightUse`), and each
   chunk's inputs, file and state in a `FrameChunkBakes` (`BakeFrame.ChunkBakes`); its public
   members read from them. A fresh chunk never frees the space's lights, and the space's freshness never frees a
   chunk's.
7. Each area's fade comes from `BakeArrivals.Arrive`, which keeps an `Arrival` per file name:
   whether the area was drawn live last frame, and when its bake arrived. The first frame that
   names a file gives 1 when it is fresh, so a level load or a screenshot never fades. A file that
   was live (not fresh, and not a chunk whose fresh bake is still pending in the pool) and is
   fresh now starts a fade at `FrameView.Time`, which runs `smoothstep(0, FadeSeconds, Time - At)`
   and ends at 1. A pending chunk gives 0 without counting as live, so a saved bake that only has
   to reach the GPU shows at once. Time that goes back, or `FadeSeconds` of 0, ends the fade. A
   file no frame named is pruned at the end of `Resolve`, so the next frame that names it is its
   first again, and a frame with no area clears them all (`ForgetArrivals`). The renderer keeps
   one resolver, so a game that draws an extra view naming no area every frame, between frames
   that do, never sees a bake fade. `BakeFrame.SpaceFade` and `ChunkFade(i)` give the result, 0
   for a stale area. `Renderer.Baking.FadeSeconds` sets the resolver's `FadeSeconds`, 0.5 by default; a resolver
   made on its own, as the tests make, starts at 0 and never fades. Super's
   `SceneRenderer` sets it to 0 when it is made, so a screenshot, recording, profile or bake never
   catches a bake half faded in, and `WindowPlay.Run` sets 0.5 for play.

When something was dropped, `Render` draws a copy of the frame view whose `Lights` and
`LocalLights` leave those lights out, by calling itself once more with a flag set so the second
pass doesn't resolve again. `BakeFreshness.Without` copies the kept lights into an array the
renderer keeps, grown only when a frame has more lights, and returns the frame's own span
untouched when nothing is dropped. Its overload with a fading list and a `dim` function also
keeps each fading light, with `Radiance` scaled by 1 − fade, so the live light hands over to
the bake as it comes in and the area never goes darker than either end. Light probes see the
scaled light too, but they never freeze: each change of a light's radiance marks the probes in
its range dirty, and settled probes keep being refreshed. A reflection capture made mid-fade
would keep the half-faded picture, so `Reflections.LightingHash` holds whether any bake drawn is
still fading. It changes once more when the fade ends, and the capture after it matches one made
when the level loads with the bake saved (`BakeFadeGpuTests`). With no fresh bake nothing is
dropped, so frames look exactly as they would without baked areas, to the byte
(`NoBakeGpuTests`). A fresh space's
lightmaps take a dropped light's place; see "Drawing a bake". So do a relit chunk's, once its
pages are resident in the pool; see "Chunk bakes on the GPU" and "Relighting a chunk".

### The bake store

`LightBakeStore` (`src/Rendition/Baking/LightBakeStore.cs`) is the `IBakeStore` a Super game
uses. It reads files through a `Func<string, byte[]?>`, so Rendition doesn't know where content
lives; `SceneBakes` gives it `ContentItems.Files.Read` for names whose kind is `ContentKind.Data`,
so it sees the cooked bakes, and logs to `Console.Error`. `Saved(file)` and `SavedQuality(file)`
read a file's header with `LightBakeFile.ReadInputsAndQuality` the first time either is asked about
and keep its inputs and quality in a `Dictionary`, null for a missing file or one that can't be read: a header
that throws `InvalidDataException`, or a read that throws `IOException` or
`UnauthorizedAccessException`, such as while a cook replaces the file. That is logged once with
its message and kept until `Forget`, so the file is tried again after the content reloads rather
than every frame. The read gives the whole file for its header, once per file. The store's
header cache isn't thread-safe, so `IsFresh`, `Saved`, `SavedQuality` and `Forget` are called from the render
thread only; `Load` keeps nothing and only calls the read function, so the chunk pool calls it
from a worker thread while the render thread goes on (`CookedFolder.Read` is `File.ReadAllBytes`
on a volatile manifest, safe to call alongside). `IsFresh` compares the kept
inputs with the frame's by value. When they differ it logs once per file, kept in a
`HashSet<string>`, joining `BakeInputs.Changes` into "draws, lights and environment". A missing
file isn't logged. `IsFreshQuietly` makes the same comparison and logs nothing, so it doesn't use
up a file's one report either. So once every area's file has been asked about, a frame reads nothing and
allocates nothing, the stale path included, which `LightBakeStoreTests` checks with
`GC.GetAllocatedBytesForCurrentThread`.

`Forget` clears both, so the next frame reads the headers again and logs again. `SceneBakes`
calls it in `Follow` when `ContentItems.Files` is a different object or `ContentReader.Reloads` has moved
since the last frame; `ContentReader.Reload` counts up right after it refreshes the files. `Load`
reads a whole file with `LightBakeFile.Read` and keeps nothing; it is for drawing a fresh bake.
`Forget` also counts up `Reloads`, so the renderer reads the bake it holds again. `Forget(file)` drops one file's header and its stale report instead, and does not count `Reloads` up, since that would make the renderer let go of every chunk bake on the GPU and upload them all again. It records the file for `IBakeStore.TakeForgotten`, which the renderer drains in `FrameBakes.TryResolve`: it takes that file off its unreadable set and calls `ChunkBakePool.Forget`, which touches just that entry (see [Chunk bakes on the GPU](#chunk-bakes-on-the-gpu)). That reads no file and waits for nothing, so the other chunk bakes stay resident. `Load`, `Reloads` and `TakeForgotten` are on
`IBakeStore` with defaults (`Load` gives null, `Reloads` stays 0, `TakeForgotten` gives none, and `SavedQuality` gives null,
so a background bake counts a fresh area as done), so a store that only answers
`IsFresh` still works and its areas count as baked with live soft light. A store with a `Load` of
its own, `LightBakeStore` among them, has no such excuse: when its `Load` gives null for a file
it called fresh, the file went after its header was read, such as when it is removed without a
reload calling `Forget`, and the renderer treats it as unreadable (see "Drawing a bake").
`ReadableBakes.GivesLightmaps` tells the two apart from the store type's interface map, once a type.
`WindowBakes.BakeCheck` asks the same store's `Saved` and prints what `Changes` names, so
`--bake-check` judges the bake the game would draw with.

Each area's texel density is on the area (`BakedSpace.TexelsPerMetre`, `BakedChunk.TexelsPerMetre`),
not passed to the resolver, since it is part of what the scene asks for, like probe spacing.
`Renderer.Baking.Bake` throws when its `BakeSettings.TexelsPerMetre` isn't the space's, since the bake
it made would never be fresh.

The work is done by a `BakeResolver` (`src/Rendition/Baking/BakeResolver.cs`), which the
renderer keeps one of; tests and tools make one of their own. The resolver hands its parts of the work to helpers it keeps in
`src/Rendition/Baking`: `BakeLightOwners` hashes the lights, gives each an owner and hands the
lights of fresh bakes over (steps 1, 2, 4 and 6), `ModelOwners` files the static draws a model at
a time (step 3), `SpaceDraws` gathers the space's draws and placed chunks, `BakeFileNames` caches
the file names and `BakeArrivals` keeps the fades (step 7). Together they keep every array, list
and dictionary they need and only grow them (`ReusedArrays`), the resolver keeps the
`BakeFrame` it fills, and each file name is cached by (name, hash) so
`BakeFiles.Chunk` and `BakeFiles.Space` run once for each distinct key (the cache is cleared
if it passes 1024 names). The model sort uses one cached `Comparison<int>`: sorting with an
`IComparer` makes a delegate on every call, and a struct comparer is boxed. So a steady frame
allocates nothing, which `BakeResolverTests` checks with chunks, static draws and dropped
lights. Because the frame is reused, **the `BakeFrame` a call returns is valid only until the
next call** (`Baking.LastFrame` included): keep what you need from it, not the frame. The only
other garbage is from a store that allocates in `IsFresh`, which is the store's own. The
resolver expects the chunks to have passed `BakeFiles.IsRigid`, which `Render` checks first.
The sky is worked out once, from the original view: the second pass skips `EnvironmentSky.Follow`, and
`FrameUniformWriter.Write` reads the `SkySun` that `EnvironmentSky.Follow` stored rather than `SkyModel.Sun` of the view
it draws. So a dropped Baked sun keeps lighting the sky and keeps its disc, and the sky isn't
baked again without it each frame (`BakedSunGpuTests`).

### Drawing a bake

When a frame's space is fresh, `FrameBakes.TryResolve` (`src/Rendition/FrameBakes.cs`) makes sure its bake is on the GPU
(`SpaceBake.Load`). The loaded bake is keyed by its file, its combined inputs, the store and the
store's `Reloads`, so a frame that matches reads nothing. Otherwise the old pages are destroyed,
`IBakeStore.Load` reads the file, and `BakePages.CheckSpace` checks that the page counts agree, that each
page's bytes fit its size and format (`TextureData.LevelSize`) and that every draw's page
exists. `CheckProbes` checks the probes: the two atlases and the grid come all or none, the
grid's spacing and corners are finite and the spacing above 0, it holds at most
`BakeFiles.MaxSpaceProbes`, and each atlas is as wide as the bake's 64 columns of tiles
(`BakedProbeAtlas.IrradianceAtlasSize`, `DepthAtlasSize`) and tall enough for a row of tiles per 64
probes, so `bakedProbeIrradiance` in `soft_light.glsl` finds every probe's tile. Each page becomes a one-level linear texture with clamped edges, three a page
(irradiance, direction, mask, a missing mask as -1), and each draw's `LightmapRect` becomes a
`GpuLightmapRect` keyed by bake id: the rect's scale and offset and the three texture indices. The instance buffer
adds the copy's relit chunk, or -1 (see [Relighting a chunk](#relighting-a-chunk)).
`Rgba16f` irradiance from an uncooked bake goes up as `TextureFormat.Rgba16f`
(`R16G16B16A16_SFLOAT`, eight bytes a pixel), a format only these pages use; `CookedTexture`
rejects it, since a cook never writes it. The bake stays loaded through frames that don't draw
it, so turning `BakedLighting` back on reads nothing.

A file that throws `InvalidDataException`, `IOException` or `UnauthorizedAccessException` while
it is loaded or checked is logged once to `Console.Error` and added to the unreadable set of
`ReadableBakes`, the wrapper the resolver asks instead of `Renderer.Baking.Bakes`. So is a file whose
store has its own `Load` but gives null for it ("The file is gone, though its header was read as
fresh."). It answers not fresh for that file, so the frame is resolved again and the space's
Baked lights come back. The set is cleared when `Bakes` is another object or its `Reloads`
moves. Anything else thrown while the pages are made, such as a full texture table or running
out of device memory, destroys the pages made so far through the same deferred path and is
rethrown, since it isn't the file's fault. Chunks are loaded by the pool below, which drops a
chunk bake the full table refuses rather than throw.

A device without the bindless table, as in the browser, can't read a page from a table slot, so
`AssetsAndBakes` gives `SpaceBake` a `LayeredPages` there. The irradiance pages become the layers
of one texture array, and the direction pages followed by the mask pages the layers of another,
and `BakeBinds.ShowPages` shows both to the shaders as `lightmapHalfPages` and
`lightmapBytePages`. `BakePages.LayerRects` gives each draw's rect layer numbers instead of table
slots: page p's irradiance and direction are layer p of their arrays, its mask layer count + p.
An array's layers are one size and one format, so `BakePages.CheckLayers` turns away a bake that
mixes them, which then is unreadable like any other, and its area is lit live. The probe atlases
stay textures of the table, which `ShowAtlases` names for the captures and the lighting pass.
Unloading destroys the arrays and puts `BakeBinds` back to white. The chunk pool's pages are table
slots, which those shaders can't read either, so there `FrameBakes` is made with `drawsChunks`
off. Its resolver then answers every chunk as never resident, so a baked chunk stays pending
forever and is drawn with its lights live, as a chunk whose bake hasn't arrived is.

### Chunk bakes on the GPU

A chunk's bake goes through `ChunkBakePool` (`src/Rendition/Baking/ChunkBakePool.cs`), which
the renderer keeps one of. The resolver asks it through `BakeResolver.ChunkResident`, a hook
called only for a chunk whose file is stored and fresh. When the store has no `Load` of its own
(`GivesLightmaps`) the hook answers true at once, as before. Otherwise `ChunkResidency`
calls `ChunkBakePool.Use(file, store)`, which marks the file used this frame and answers whether
its pages are all on the GPU. A file asked about for the first time gets an entry and a
`Task.Run` that calls `IBakeStore.Load` and `ChunkBakeCheck.CheckPages`, which checks the five
transfer pages (sky red, green and blue and sun as `Rgba16f`, sun tint as `Rgba8`, all one size,
at least 1x1), at most one irradiance page and one mask page, as many direction pages as
irradiance ones, each plain page's size,
each page's bytes against `TextureData.LevelSize`, and that every rect is on page 0. Its result,
the bake or the exception's message, comes back through a `ConcurrentQueue`. A chunk that isn't
resident is added to the frame with `FrameChunkBakes.Add` and a `ChunkBakeState` that says pending: it counts in
`ChunkPending`, not `ChunkFresh`, and its Baked lights stay live, so a frame never draws half a
bake. `Render` never waits on the worker.

`ChunkBakePool.EndFrame` runs once a frame right after the first `Bridge.RecordWrites`. It takes what the workers finished: a failure removes the entry and goes to
`Renderer.ChunkUnreadable`, which logs it like a space's and adds the file to the unreadable set,
so the chunk is lit live until a reload. A loaded bake gets one empty one-level linear texture
per page. Then it lets go of every entry no chunk named this frame: a page already in the
resource table is marked dying and its slot added to the frame's `_destroyed` list, and a page
still going up is disposed through the same list, so nothing is freed before the frames that
used it have finished on the GPU. Then it uploads through its `ChunkPageUploader`: it plans one band of rows per page, in order,
until `UploadBudget` is spent (`ChunkUploadBudget`, 8 MB, unless a test sets less), always at
least one `GpuTexture.RowUnit` (4 rows for block-compressed pages) so a page bigger than the
budget still moves, hands each band to `GpuTexture.WriteRows` (`GpuDevice.WriteTexture` with
`FirstRow` and `Rows`). The frame's second `Bridge.RecordWrites` records them ahead of the frame,
and its retire list frees their staging. The page is placed on the first recording and each band
moves it to `TransferDstOptimal` and back, and a page is sampled only once its last band has landed
and it has joined the table. A finished page goes into the resource table with clamped edges. When a bake's last
page is in, its rects become `GpuLightmapRect`s with its irradiance and direction slots, a mask
of -1 (fully lit) until the mask is wired up, and the bake's bytes are let go.

Before a page's last band is recorded, the pool asks the table's `Textures.HasRoom` (a `BindlessSlots`). A full
table would free the texture it refuses at once, while this frame's and older frames' copies may
still be writing it, so the band isn't recorded. The bake is refused instead: at the end of
`Record` it is let go the deferred way, pages already in the table included, removed, and
reported through `ChunkUnreadable` ("The bake … can't go on the GPU, so its area is lit live: the
material table has no room for its sun transfer page, since the renderer holds at most 1024
textures.", or 955 on MoltenVK). The chunk is then lit live until a reload,
and nothing escapes `Render`.

The pool counts frames by calls to `Record`, and lets a bake go when `Record` runs with no `Use`
of it since the last one. That holds because the renderer draws one view a frame: each `Render`
presents one image and calls `Record` once, and reflection and light probe captures neither
resolve bakes nor call `Use` or `Record`. Super never draws two views in one frame. Camera
transitions show a held picture of the outgoing shot, not a second view, and there is no split
screen. A renderer that drew two views a frame, each with its own `Record`, would let go of the
first view's chunks on the second view's `Record` and read them again on the next frame, so it
would need to count presented frames instead.

A chunk's rects are never merged with the space's or another chunk's. Copies of one chunk name
can hold different bakes, one per set of inputs, whose rects share bake ids, so a merged
dictionary would hand a pending copy a resident copy's rect. `InstanceBuffer.Lightmaps` holds
the space's rects alone, and `InstanceBuffer.ChunkLightmaps` holds each relit chunk's entry rects
by chunk index (`ChunkRelight.Lightmaps`, filled in `ChunkRelight.Find`). `Add` looks a copy up
in its own chunk's rects when `Chunks` gives it one, and in the space's otherwise. A copy whose
chunk isn't relit, being pending, stale or unowned, gets chunk -1 and finds nothing among the
space's rects, so it is lit live. A frame with no chunk draws exactly as before. A hash of the
named files goes into `Reflections.LightingHash`, so reflection probes are taken again when a chunk
bake arrives or goes. A change of store or `Reloads` calls `ChunkBakePool.Clear`, which lets go
of every entry the same deferred way, while a file the store forgot by itself (`TakeForgotten`) goes
through `ChunkBakePool.Forget`, which touches that entry alone. A forgotten entry that isn't resident
yet is let go the way eviction does (its textures retire after the frames using them, and its read's
result is ignored). A resident one is only marked stale and keeps drawing: the next `Use` starts a
replacement read into a second map, and the replacement goes up like any new bake. Inside the pool,
`HeldBakes` keeps the entries and their replacements by file, and `PageUploads` keeps the bakes going
up, counts the resident ones and lets a bake's pages go. At
the end of the `Record` where its last page goes up, it takes the old entry's place and the old one
is released, so a bake written over, such as a Final over a Preview, never flickers to live light.
A replacement that can't be read or put on the GPU is dropped with the old one, and the chunk is lit
live as any unreadable chunk is. Forgetting again while a replacement is read drops that
replacement, and a frame that names neither lets both go. `Pending` counts replacements too. The
sky and sun transfer pages are read as described in
[Relighting a chunk](#relighting-a-chunk).

While the G-buffer pass records, `InstanceBuffer.Lightmaps` holds the loaded rects, and `Add`
writes each copy's `GpuLightmapRect` into a buffer at set 0 binding 10, 48 bytes a copy, beside
the instance matrices: the draw's `BakeId` looked up, or all -1 for a copy with no bake id or
none in the bake. Reflection and light probe captures draw the G-buffer the same way, so they see
the space's baked light the camera does. They set no `Chunks`, so they draw a chunk's surfaces
lit live, though without the `Baked` lights a fresh resident chunk takes out of the frame's
light list; the shadow passes see no rects.
`gbuffer.vert` reads it by `gl_InstanceIndex` and passes on the lightmap uv, `Uv2` times the
scale plus the offset, at location 7 and the three texture indices, flat, at location 8, with
the copy's chunk in w.
`writeBaked` in `surface.glsl` samples the pages at level 0 and writes G-buffer target 4:
irradiance over pi, turned by `(n·d * 0.5 + 0.5) / max(0.5, v·d * 0.5 + 0.5)`, where `n` is the
shaded normal, `v` the vertex normal and `d` the direction page unpacked to -1..1, so a normal map
still shows under baked light and an even sky (`d` near 0) leaves it unchanged. The floor,
`LIGHTMAP_LEAST_SHARE`, is the share a `d` the baker made in front of `v` always has, so such a
texel is unchanged by it; a `d` behind `v`, which a gutter texel or a smooth-shaded edge can give,
would otherwise divide by nearly 0, and with it the light is turned up at most twice. Alpha is 1. Target 5 gets the mask
page, or 1. A copy without a lightmap, and a ghost, writes 0 and a mask of 1.

Target 6 stores the reflection-source mask in `R8Unorm`. The pass clears it to 0. Opaque shaders
write 1 for visible geometry that opts in through `MATERIAL_REFLECTION_SOURCE` and 0 otherwise.
Custom transparent shaders sample the mask at set 2 binding 6 through `transparentReflectionSource`.

`lighting.frag` reads target 4 at set 1 binding 13 and target 5 at binding 14. A pixel with
alpha above 0.5 takes `baked.rgb` times its diffuse colour in place of the soft light from the
sky or probes, keeps its translucency, and its diffuse occlusion is the material's AO times
`mix(1, screen AO, 0.5)` (`LIGHTMAP_OCCLUSION`), since the bake already holds the shade;
specular occlusion is unchanged. `Reflections.LightingHash` adds the
loaded bake's inputs while lightmaps or the bake's probes are drawn, so the probes are captured
again when the bake changes. With no bake, every pixel's alpha is 0 and the frame is the same to the byte.

The bake's probes light what has no lightmap. `SpaceBake.Load` puts the two probe atlases in the
material table beside the pages, as one-level linear textures with clamped edges, and adds them
to `Pages`, so they are destroyed with them; `LoadedBake.Probes` keeps the grid and the two
texture indices. `FrameBakes.SpaceProbes` gives them while the space is fresh, which also
means `BakedLighting` is on, and clears it otherwise. The frame uniforms then carry the grid in
`bakedProbeMin` and `bakedProbeCounts` (w is 1 while they are drawn), and the box in
`bakedSpaceMin` and `bakedSpaceMax`, whose w components hold the irradiance and depth atlases'
indices. They are all 0 with no fresh bake. `bakedFade.x` holds the space's fade from
`BakeFrame.SpaceFade` while its lightmaps or probes are drawn, and 1 otherwise; `bakedProbeWeight`
multiplies by it, and so does the alpha `writeBaked` gives a space's lightmapped pixel, so a
space's bake fades in as a whole (see "Each frame's bakes"). The bake's atlases are read through the material
table (set 2 binding 0, which the lighting pass binds for the materials) rather than new lighting
group bindings, because the lighting group is made again only while the GPU is idle, and a bake
loaded or dropped would have to wait for the GPU to remake it.

`soft_light.glsl`'s `bakedProbeIrradiance` reads a bake's atlases with the same weights as the live
`probeSum` (facing, visibility from the depth moments, trilinear, and no probe inside a wall), but
from 2D textures laid out in `BakedProbeAtlas.Columns` (64) columns rather than the live atlas
layers. It reads at level 0 with `textureLod`: the material table's sampler filters
anisotropically, and neighbouring pixels can read different tiles, so derivatives would pick a
wrong level. In `lighting.frag`, `softLight` first reads the bake's probes when the unbiased point
is inside the space's box (`bakedProbeWeight` above 0). Where they give -1, because no probe of the
bake sees the point, it falls through to `liveSoftLight`: `probeIrradiance`, which tries the view's
fixed grid (`view.Indirect.LightProbes(...)`) and then the camera's cascades, and then the sky. The box test
matters: the lookup clamps to the grid, so a point within a spacing past the last probe still
weighs it (`BakedProbeGpuTests`, which also checks the fall through to live probes inside the
box). Near the box's faces the two are blended; see [Edge bands](#edge-bands).
Transparent surfaces and particles don't read probes at all, so they are unchanged.

The mask shadows Mixed lights. `SpaceBake.Load` keeps the file's `Channels` as a key-to-channel
dictionary in `LoadedBake`. While `FrameBakes.SpaceLightmaps` is set (the space fresh, `BakedLighting`
on, rects loaded) or a chunk is relit, `ChunkRelight.AssignMaskSlots` works out the frame's slots in `FrameMaskSlots` (see
[Shadow mask channels](#shadow-mask-channels) for how chunks share them). For the space, the first sun that
`BakeFrame.ModeOf` calls Mixed takes channel 0, the same rule `ShadowMaskChannels.Assign`
followed at bake time over the suns the bake held (Mixed and not moving), so nothing more is
stored for it. Its index is moved down past the Baked suns before it, since the frame drawn
leaves those out. A local light takes its listed channel while `ModeOf` still calls it Mixed.
Every other frame clears both. Each of these is a frame slot, which for the space is its
channel. The sun's slot goes in `GpuLight.Radiance.w` and a local
light's in `GpuLocalLight.Fade.w` (`LocalLights.Prepare`'s `maskChannels`), packed beside the shadow flag as `castsShadow + 2 * (channel + 1)`, so -1 for none packs as 0 and `localMaskChannel` in `light_data.glsl` unpacks it.
Two Mixed suns that swap places in the frame keep the bake fresh, because the sun hashes are
sorted, so the new first sun reads the other's channel. Storing the sun's hash beside channel 0
would close that, at the cost of a file version.

`lighting.frag` samples the mask once per pixel, only when it is lightmapped, and
`maskedVisibility` changes a light's visibility only when the pixel is lightmapped and the light
has a channel. The mask's unused channels hold 0, so the -1 is what keeps a light without one
from going dark. A light with a shadow map takes `min(mask, real-time)`. Past the last cascade
`shadowVisibility` gives 1, so there the mask alone shadows the sun, and a moving object's
real-time shadow still falls inside the cascades. A light with no shadow map or no tile takes
the mask in place of the screen AO it would use. A pixel without a lightmap writes a mask of 1
and keeps what it had (`ShadowMaskGpuTests`).

### Shadow mask channels

`ShadowMaskChannels.Assign` (`src/Rendition/Baking/ShadowMaskChannels.cs`) says which of a
space's four mask channels each Mixed light writes, and returns them as a `SpaceMaskChannels`:
one channel for each sun and each local light, in the order given, where -1 means no channel. The first Mixed sun takes channel 0, and any other sun gets none. A local light is
a member when it is Mixed and `BakeAreas.OwnerOfLight` says the space holds its position, the
same rule that puts it in the space's hash, so a light the bake doesn't hold has no mask. This
covers lights that cast shadows and lights with no shadow tile alike, since a light with no
tile is shadowed by the mask alone. Members are sorted by (`Key`, index in the frame) and
coloured greedily: each takes the lowest channel, from 1 when a sun has 0, that no earlier
member with an overlapping range has taken. Two ranges overlap when the distance between the
lights is less than the sum of their ranges. A member with no channel left is skipped by the
lights after it, and its `Key` goes in `Unassigned` (in ascending order) for the bake report. Keys make the result the same whatever order the frame lists the lights
in; two lights sharing a key are told apart by index, which is the one case where order shows.

`ShadowMaskChannels.AssignChunk` does the same for a chunk, with three differences. A chunk has
no sun channel, so the first Mixed light takes channel 0. A light belongs to the chunk when it
is Mixed and its position, taken into the chunk's own space with `BakeAreas.IntoChunk`, is
inside the chunk's box (edges count), since a chunk's box is not the world's. And the colouring
runs in chunk space: members are sorted by (`BakeInputHash.Light` with the chunk's transform,
index in the frame) and not by `Key`, and overlap is measured between their chunk-space
positions. Every placed copy of a chunk gives its lights other keys but the same hash, so each
light gets the same channel in every copy, which the one chunk bake relies on. A light left
without a channel has its `Key` added to `unassigned` in ascending order, and two lights with
one hash (the same light twice) are told apart by index.

Those are bake channels, one set of four per bake. A frame draws the space's bake and any
number of chunk bakes, and the lighting pass reads one mask per pixel, so it works in four
frame slots instead. `MaskSlots.Assign` (`src/Rendition/Baking/MaskSlots.cs`) hands them out
each frame, from `FrameMaskSlots.Assign`, without allocating. The space keeps its channels as
its slots: the Mixed sun, when drawn, holds slot 0 and each Mixed local light in the file's
`Channels` its channel, and those slots count as held everywhere, since the space's lights
carry no position there. Then every Mixed local light owned by a relit chunk
(`BakeResolver.LightOwners`) whose chunk-space hash (`BakeResolver.LightChunkHashes`) is in its
bake's `ChunkChannels` (kept on the pool's `ChunkBakePool.Entry.Channels`) takes a slot
greedily, smallest `Key` first: the lowest one neither the space, nor an earlier light of the
same placed chunk, nor an earlier chunk light whose world range overlaps it holds. The chunk's
index rides in the `chunkLights` tuple for that. One placed chunk has one table, which can name
only one of its channels per slot, so its lights never share a slot however far apart, and the
chunk bake gives channels in chunk-space hash order while the frame goes by key, so the
overlap test alone could pair them. So two copies of one chunk side by side, whose lights are
both channel 0 in the one bake, take two slots, and lights far apart, from different placed
chunks, share one. A light left
with none keeps its real-time shadow only and its key goes in `BakeFrame.UnslottedLights`
(ascending).

A light's channel in the lighting pass (`GpuLocalLight.Fade.w`, `_maskChannels`) is its frame
slot. Each bake's surfaces translate when they write the G-buffer: `writeBaked` writes
`outShadowMask[s]` from the bake's channel `table[s]`, or 1 where the table is -1
(`frameMaskSlots` in `surface.glsl`). A chunk's table is `ChunkData.maskSlots` (`GpuChunk.Mask0`
to `Mask3`) and its mask page `ChunkData.pages.y`. The space's table is `spaceSlots` in the
chunk buffer's header: the identity, with -1 in each slot a chunk light took, so a space
surface never reads its own channel for another bake's light. The 1 matters: a surface that
a neighbouring chunk's lamp reaches has nothing for that lamp in its own bake, and 1 leaves it
the lamp's real-time shadow (`ShadowMaskGpuTests`). With no chunk relit, the slots are the
space's channels and `spaceSlots` is the identity, so a space-only frame writes the same mask
as before. A chunk's copy in a reflection or light probe capture has no rect at all, so it is
lit live and writes 1 in every slot.

### The bake cache

`BakeCache` (`src/Super/Rendering/BakeCache.cs`) keeps the chunk bakes made on this machine, which a
player's machine can't get from cooked content. Files go in `BakeCache.FolderFor(gameId)`, in the
game's local app data and not the roaming folder (`LOCALAPPDATA\{id}\Bakes` on Windows,
`~/Library/Caches/{id}/Bakes` on macOS, `$XDG_CACHE_HOME/{id}/bakes` or `~/.cache/{id}/bakes` on
Linux), under the same names as the content's bakes, which hold the input hash. `BakeCache.PlayFolder` picks
the folder for live play: `Bakes` inside `--user-data` when it is given, otherwise `FolderFor`, and none, with one
line saying why, when `FolderFor` finds no folder in the environment. `Game.Run` looks up the player's user-data folder
only when it uses it, so `--user-data` runs where the environment names none. `SceneBakes.BakeCache`
is null by default, and `ReadBake` asks it only for a name the cooked content doesn't have as data,
so a cooked bake always wins. A bake is read where `ReadBake` already runs, which can be on the
render thread (see the known limit below).

A file's last-write time is when it was last used: `Read` and `Write` set it from a `TimeProvider`, so
tests drive it with a `FakeTimeProvider`. `Write` puts the bytes in a `.tmp` file next to the target
and moves it over the target, so a reader never sees half a bake and a crash leaves the old one (the
`.tmp` files are left out of the size and of reads). Then it deletes the files used longest ago, by
time and then by name, until the total is at most the capacity, which is 512 MB unless the constructor
is given another. The file just written is never deleted, even on a tie, and a delete that fails
(the file is in use) is left for a later write. A file larger than the capacity isn't kept, and the
one of that name is deleted, or left for a later write when a reader holds it open. Names are keyed
with forward slashes, so `lighting\a.lightbake` and `lighting/a.lightbake` are the same bake. The cache never raises `Reloads`: a bake written over a damaged one calls
`LightBakeStore.Forget(file)` (see [The bake store](#the-bake-store)).

Writes come from the thread pool and reads from the render thread, so a read never waits for file
work in another thread. One lock guards a small map in memory and is never held across file I/O. A
write goes to a temp file of its own name (`{name}.{guid}.tmp`), so two writes never share one, and is
moved in outside the lock. Trimming runs under a second lock that only writes take, and deletes
outside the map's lock. A read opens the file with `FileShare.Delete`, so a move can replace it
meanwhile. The last four bakes written are also held in memory until each is read once, so the
re-read after `Forget(file)` touches no disk; a read from memory is written onto the file's use time
by the next trim. The held bakes are also bounded by bytes, 64 MB unless the constructor is given
another: the oldest go first, and a bake larger than the bound is kept on disk only. A problem
setting a use time never fails a read or a write. A file that can't be opened or read (locked by
another handle, a folder in its place, no access) counts as not kept, so the chunk is baked again.
The first write of a session sweeps `.tmp` files last written over an hour before the `TimeProvider`'s
now, left by a crash. It goes by the last-write time, since not every file system keeps a creation time.
`BakeCache` hands the work to three parts: `HeldBakes` holds the bakes in memory under its lock, `CachedBakeFiles`
does the file work in the folder, and `BakeCacheTrimmer` sweeps and trims under the second lock.

Known limit: a bake cached in an earlier session isn't in memory, so the first time its name is asked
for it is read from disk, synchronously, on the thread that asks, which can be the render thread.
It is one file read per chunk, once. Moving it off the render thread would need a read-ahead, which
isn't built.

Known limit: the trim doesn't tell the bake store what it deleted. A chunk whose header the store read
before its file was trimmed fails when its bake is next loaded, counts as unreadable, and, since the bake
queue remembers it finished, may not be baked again in that session, so it can stay lit live until the game restarts. It takes a world whose chunk
bakes pass the capacity. Telling the store would need a callback from the trim that forgets the
header without letting go of a bake that is already on the GPU, which `LightBakeStore.Forget(file)`
does today.

### Baking on arrival

Super turns the renderer's [background bake](#baking-in-the-background) on in play only. `Game.Run`
makes the `BakeCache` just before `GameWindow.Run`, from the game's id, and hands it to `SceneBakes.BakeCache`
through `GameWindow.BakeCache`, so the other runs neither bake nor read the cache. `WindowPlay.Run` turns baking on after the
game goes live by calling `AutoBakeSwitch.TurnOn` (`src/Super/Rendering/AutoBakeSwitch.cs`), and `ApplyAutoBake`,
called again before each frame is shown, works out the plan only when `AutoBakeSwitch.Changed` says
`Graphics.Baking.BakeOnArrival` or `Graphics.Baking.BakeBudget` changed, since setting `Renderer.Baking.AutoBake` restarts the running bake.
Every other run leaves the switch off. The switch is tested on its own; that only `Run` turns it on, and that
`SceneRenderer` starts `Renderer.Baking.FadeSeconds` at 0 while `Run` sets 0.5, need a window and aren't tested.
`AutoBakePolicy.For` (`src/Super/Rendering/AutoBakePolicy.cs`) makes the plan: null when the switch is off or the GPU
can't trace; from source, where `CookedFolder.Dev` has roots, spaces and chunks at Preview then Final, 4 ms, with the
first root as the space folder; published, chunks only at Preview, 2 ms, and no space folder.
`SceneBakes.BakeOnArrival` sets `Renderer.Baking.AutoBake` with `BakeSaver.Done` as its `Done`.

`BakeSaver` (`src/Super/Rendering/BakeSaver.cs`) gets each finished file on the render thread and chains its work onto
the last bake's task on the thread pool, so files are kept in the order they finished and a Final never loses to a
Preview finished before it. It reads the file's header first, to log the bake's time and so a file that doesn't read
back is never kept. A space's file (`done.File` equals `BakeFiles.Space(done.Name)`) is written into the space folder
through a `{name}.{guid}.tmp` file and a move; the watch cook then cooks it and the content reload reads it again.
That reload calls `LightBakeStore.Forget()`, which lets go of every chunk bake too, so in a scene with both a space and
chunks the chunks are lit live for a moment and their headers are read again on the render thread; no example has
both yet. Forgetting only the space's file would need the reload to say which files changed, which it doesn't. A
chunk's goes to `BakeCache.Write`, and its name goes to `WrittenBakes.Written`, a `ConcurrentQueue` that
`SceneBakes.Follow` drains on the render thread with `WrittenBakes.ForgetIn` into `LightBakeStore.Forget(file)`, so the store reads the new file, from the cache's memory, on the next
frame. Every exception is caught and logged as one line, since nothing else would hear of it, and the area stays lit
live. `SceneRenderer.Dispose` waits up to 10 seconds for the saver after the renderer has gone, so a bake that finished
just before the window closed is still kept. A new saver is made only when the space folder or the cache changes,
after waiting for the old one.

`WindowPlay.PlayFrame` hands `Renderer.Baking.Progress` to `LoopDraw.BakeProgress` (through `GameLoop.DrawSteps`) before `Draw`, and in play
(`LoopDraw.ShowsBakes`) `LoopDraw.Interface` puts the game's interface in a `ZStack` with `BakeOverlay`'s line. The
game's view is always the first child, and the line's place is null when nothing bakes, so the root's type never
changes and the game's interface keeps its state as the line comes and goes. The stats
panel (`StatsOverlay`, shown while `GameStats.Shown` is on) takes the third place in the same
`ZStack`, null while hidden, for the same reason.

### The stats panel

While `GameStats.Shown` is on, `WindowFrames.Show` has `RenderStatsFeed` turn on `Renderer.Settings.MeasureGpu`,
unless a `--profile` run is measuring, and after each frame hands `GameStats.AddRender` the GPU's pass
times, the wait for the GPU and the display, and the frame's counts. The pass times arrive a
frame or two late and are empty on frames the GPU didn't time, so GPU time is averaged over
the frames that had times and the wait over every rendered frame. `EndFrame` takes the
averages and the five slowest passes into `FrameStats.Render` twice a second.

Draw calls come from `DrawCallCount.Issued`, a static counter that `SceneDraws.Record` bumps with
`Interlocked.Increment` after each `CmdDrawIndexed`, since the scene's draws are recorded on
several threads. `FrameRecorder.Record` reads it before and after recording the frame and keeps
the difference in `Renderer.Stats.DrawCalls`, which is 0 while the renderer isn't measured. Triangles and
shadow tiles are the counters the renderer already keeps for `--profile`, and GPU memory is
`GpuMemory.UsedBytes` and `ReservedBytes`.

`WindowInputFeed`'s key callback hands every mapped key to `GameStats.TakeKey` first, which flips
`Shown` on a press of `ToggleKey` (F3 by default, null for none) and says the key was taken,
so it isn't forwarded to `Input`. The callback reads `ToggleKey` on each key, so a change
while playing takes effect at once. A `--stats`
screenshot calls `GameStats.Restart` after the probes settle and then renders until the first
update with the renderer measured, up to 600 frames, so the shot's panel shows the scene as
captured and not the settling frames.

Where the GPU can't trace, `SceneBakes.SaysWhyNotBaking` is set from source, and after `Render` the first frame
with a space that isn't fresh, or a chunk that is neither fresh nor pending, logs `Not baking {name}: {reason}` once.
`NotBakingNotice` (`src/Super/Rendering/NotBakingNotice.cs`) makes that decision from the frame's `BakeFrame`, and
says nothing while baked lighting is switched off.

### The .lightbake file

`LightBakeFile` (`src/Rendition/Baking/LightBakeFile.cs`) is a baked space or chunk on disk.
`ToBytes` writes it and `Read` reads it, all little-endian. Light keys are `int`, as
`LocalLight.Key` is. The layout, in order:

- Header, 41 bytes, never compressed: magic `0x4B41424C` ("LBAK") as a `uint`, version (3) as an
  `int`, the four `BakeInputs` hashes (draws, lights, environment, settings) as `ulong`s, and the
  `BakeQuality` as a byte. Quality sits here and not in the hashes because a bake made at another
  quality is not stale. `ReadInputs` reads only this, so a freshness check never inflates a page.
- The packing (version 3), a `LightBakePacking` byte that says how every page's pixels are
  compressed: 0 Brotli, 1 Deflate. The baker writes Brotli, which packs smaller. `LightBakeCooker`
  writes Deflate when it cooks for the web, since .NET in the browser has no Brotli and throws
  `PlatformNotSupportedException` unpacking it. Versions 1 and 2 have no packing byte and are Brotli.
- Draws: a count, then for each the `ulong` bake id and its `LightmapRect` (page `int`, scale x and
  y, offset x and y as `float`s).
- A flags byte: 1 probe irradiance, 2 probe depth, 4 probe settings, 8 transfer, 16 plain light.
  In version 1 it sat after the mask pages and every file had a plain light.
- If 16 is set, the irradiance pages and then the direction pages, each a count and then the pages. A
  chunk with no Baked or Mixed light and no glowing surface has no plain light, so it stores neither
  and `Irradiance` and `Direction` read as null. Most Hamlet cottages are like that. A space always
  has them, and `SpaceBake.Load` rejects one without, naming the file.
- Mask pages: a count, then the pages.
- The probe atlases (flags 1 and 2) and then the probe settings (flag 4), when set. The probe
  settings are `Min` xyz, `Max` xyz and `Spacing`, all `float`s.
- If 8 is set, the transfer: five pages, `SkyRed`, `SkyGreen`, `SkyBlue` and `Sun` as `Rgba16f`
  holding the four L1 coefficients of [Chunk transfer](#chunk-transfer) in RGBA, and `SunTint` as
  `Rgba8`. The tint is the sun's colour per texel divided by its largest channel, and `Sun` holds
  that channel's share, so one set of coefficients serves all three colours. Only a chunk has it.
- Channels: a count, then (light key, channel) as two `int`s each, for a space.
- Chunk channels (version 2): a count, then (light hash `ulong`, channel `int`). A chunk keys its
  mask channels by the light's chunk-space hash, `BakeInputHash.Light(light, chunkTransform)`,
  because every copy of a chunk gives its lights different keys and the hash is the same for all.
- The report: a count and the keys of the Mixed lights that found no channel, the invalid texel
  share (`float`), the samples (`int`) and the time as `long` ticks.

A page is width, height (`int`s), its `LightBakePageFormat` (a byte: 0 `Rgba16f`, 1 `Rgba8`,
2 `Bc6h`, 3 `Bc7`), the raw pixel length, the compressed length (`int`s), then the pixels
compressed as the packing says. `LightBakeCooker` (`src/Super.Cook/Cookers/LightBakeCooker.cs`) rewrites pages as
BC6H or BC7 into the same container through the format byte: `Rgba16f` irradiance to `Bc6h`,
`Rgba8` direction and mask to `Bc7`, with the header untouched so `ReadInputs` gives the same
hashes. Probe atlases, transfer pages and pages with a side that isn't a multiple of 4 are kept
(signed BC6H could carry the transfer pages later; it is not done). `Bc7Encoder`
does BC7. BC6H goes through BCnEncoder.Net at `Balanced` quality, and `Bc6hEncoder` first writes
all-zero 4x4 blocks as a black block without encoding them, then packs the rest into one strip
to encode in parallel. Channels are floored at 0.0001 because that encoder writes exact zeros
beside small values as 65504 at the Fast and Balanced qualities. The cooker's version folds in
`Bc7Encoder.Version` and `Bc6hEncoder.Version`. `TextureFormat.Bc6h` maps to `BC6HUfloatBlock`.

A wrong magic throws `InvalidDataException` giving the value found and the value expected. `Read`
takes versions 1 to 3, so a space's committed version 1 or 2 bake still reads, a version 1 one
with `Transfer` null and no chunk channels; any other version throws naming the version found and
the ones it reads. A packing byte other than 0 or 1 throws naming it.
`BakeInputHash.BakerVersion` stays 2, since a space's bake is made from the same inputs, so that
bake stays fresh. Bytes that end early, or a count or length that is more than the bytes left,
throw `InvalidDataException` too ("cut off"), so a damaged count can't ask for gigabytes.

A page's raw length must equal what its size and format take: width x height x 8 bytes for
`Rgba16f`, x 4 for `Rgba8`, and ceil(width / 4) x ceil(height / 4) x 16 for `Bc6h` and `Bc7`. A
negative width or height, a raw length that differs, or pixels that inflate to more than the raw
length throw `InvalidDataException`, and the buffer is only allocated after the length checks.
So is a page larger than any bake makes, naming its size and the limit: a lightmap page over
`LightmapLayout.PageSize` (2048) a side, a probe irradiance atlas over
`BakedProbeAtlas.IrradianceAtlasSize` (640) or a depth atlas over `DepthAtlasSize` (1152), the sizes
that hold `BakeFiles.MaxSpaceProbes`. That bounds the buffer at 32 MB, so a damaged size can't
take the game down with an out-of-memory error, which nothing catches.
`ReadInputs` copies only the 41 header bytes.

## Chunk transfer

A baked chunk stores how light from outside reaches its surfaces as L1 spherical harmonics (SH): four numbers per
colour. `ShL1` (`src/Rendition/Baking/ShL1.cs`) is the one place that defines them, with CPU tests that don't need the
GPU. The shaders mirror this file.

The basis is `Y0 = 1 / (2 sqrt(pi)) = 0.282094792` for the constant band, and `Y1 = sqrt(3) / (2 sqrt(pi)) = 0.488602512`
times a unit direction's component for the linear band. The slot order is (y, z, x): `C0` is the constant, `C1` goes
with y, `C2` with z and `C3` with x. A function's value in a direction is `C0 Y0 + Y1 (C1 y + C2 z + C3 x)`.

`Direction(d, L)` projects a delta of radiance `L` from `d`, and `Uniform(L)` projects a sky of the same radiance
everywhere, which is only `C0 = 4 pi Y0 L`. `Dot(a, b)` sums `a * b` over the four slots, which is the integral of the
product of the two functions. The transfer already holds the cosine, so its `Dot` with the sky's projection is the
irradiance, with no further weighting: a cosine lobe about +y has transfer (pi Y0, 2/3 pi Y1, 0, 0), and its `Dot` with
`Uniform(1)` is `pi`, the irradiance of a unit sky over a plane.

`Rotate(rotation)` turns a chunk's transfer by the chunk's transform. (`C3`, `C1`, `C2`) turn as the vector (x, y, z)
does, with `Vector3.TransformNormal` (System.Numerics uses row vectors), so a direction `d` moves to `d R` and the
turned function's value there is the original's value at `d`. A quarter turn about y sends +x to -z. It uses the upper
3x3 of a rigid transform and throws `ArgumentException` for anything `BakeFiles.IsRigid` rejects, since a scale would
scale the coefficients without turning them.

### Baking a chunk

`Renderer.Baking.BakeChunk` and `Baking.Bake` both run a `BakeJob` (see "Baking as a job"), made from an `AreaJob`: the
draws and lights in the area's own space, whether it is a chunk, its layout, the sky's intensity, whether the plain
light is kept, and a space's probes. The lights carry their mask channels. The job sets up the texels, which builds
its top-level structure from the area's draws, traces, then filters and dilates each page, and `Finish` encodes them.
A space's job is its frame as it stands, and traces the space's probes after the pages.

A chunk's job holds only the static draws `BakeResolver.ChunkIds` files under it, the same ones its inputs hash, each
moved by `BakeAreas.Relative` into the chunk's space, so a chunk's bake is the same wherever it stands and nothing
outside it blocks or bounces its light. Copies of a chunk share ids, so a draw is taken only when
`BakeResolver.Owners` also gives it to the chosen copy: a frame that places the chunk many times bakes the same file
from any one of them (`BakeChunkGpuTests`). Its layout is `LightmapLayout.BuildSingle`: draws share rectangles as in
`Build`, and the rectangles go on one page with `Single`. The baker works on 2048-texel pages, so the page is baked at
the top left of one (`LightmapLayout.OnFullPage`) and every page the file stores is cut to the layout's `PageSide`
after encoding (`BakeEncoding.Crop`). Its lights are its own local `Baked` and `Mixed` lights that hold still, the ones
`BakeAreas.OwnerOfLight` gives the chunk, with position and direction moved by `BakeAreas.IntoChunk`. Mask channels
come from `ShadowMaskChannels.AssignChunk`, with every other light counted as `Realtime`, and are listed in
`ChunkChannels` by `BakeInputHash.Light` under the chunk's transform. A chunk has no sun channel. The plain light has
no sky (`skyIntensity` 0) and no suns, and its irradiance and direction pages are kept only when the chunk has a light
or a glowing static surface (`MaterialFacts.Glows`, any emissive channel above 0). That counts a surface with no
lightmap of its own, such as a swaying one: it is still traced, so its glow still lights the chunk's other surfaces.
There are no probes.

For a chunk, `bake_trace.comp` sets `chunk` in its push constants and `bake_paths.glsl`, compiled
with `BAKE_TRANSFER` there and without it for the probes, sums the transfer into five more `rgba32f` sums alongside the
plain light. A space binds 1 x 1 images there that are never written, and its random numbers are drawn exactly as
before, so a space's bake doesn't change. The rules, in the chunk's space:

- Sky. A path that misses everything adds `throughput * Y(w)` to the red, green and blue coefficients, where `w` is the
  direction it left in, at any bounce including the first. The first direction is drawn by the cosine, so the stored
  value is `pi` times the mean, and a lone plane under a unit sky has `Dot` with `Uniform(1)` of `pi` (C0 = `pi Y0`).
- Sun. At each surface the path reaches after leaving the texel, one ray goes out in a direction `w_s` drawn uniformly
  over the sphere, as next-event estimation for a sun from `w_s`. If it reaches `BAKE_SUN_DISTANCE` it adds
  `throughput * albedo / pi * max(0, n . w_s) * 4 pi * Y(w_s)`, times `pi` as the sky is. The sum is by luminance, one
  set of coefficients for all colours, and the light's colour is summed apart. The texel's own view of the sun is
  left out, since the sun's direct light stays live, so a lone plane has no sun transfer.

The two extra random numbers are drawn at every surface the path reaches, whether the ray goes or not.

The transfer is dilated as the plain light is, with `bake_dilate.comp`'s rings run twice over ten floats at a time
through the page's own filter run (`BakeEncoding.TransferRun` uploads each half, `BakeEncoding.ReadTransferRun` takes it back). First a NaN becomes 0 and anything past a half's range is clamped to it. The transfer isn't
smoothed, so at Preview, 64 paths a texel, its bounce is grainy where the plain light would be smooth.
`BakeEncoding.EncodeTransfer` then writes the sky's and sun's coefficients in RGBA16F and the sun's colour in RGBA8 as
`SunTint`, divided by its largest channel. The sun's coefficients are scaled by that channel over the
colour's luminance, so `SunTint * Sun` is each colour's transfer. A texel no rectangle or dilation reaches holds no
transfer and a white tint.

### Relighting a chunk

Every copy of a chunk reads the one bake, and the frame's sky and suns are turned into each copy's space, so the same
house can face north or south, at noon or at dusk, from one bake.

The sky is projected by `SkySh` (`src/Rendition/Passes/SkySh.cs`) and `sky_sh.comp`, one group of 256 threads, into a
64-byte buffer at set 0 binding 12: four `vec4`s, coefficient k's red, green and blue and its luminance, unscaled by the
environment's intensity. It reads the 64² sky cube as its 16² mip would be, without one: each thread takes one cell of
a 16 x 16 grid on every face and reads it as four bilinear taps at the centres of 2 x 2 texel blocks, so a cell is the
mean of its 4 x 4 texels, and each tap is weighted by its block's exact solid angle. A sky of the same radiance
everywhere gives `C0 = 4 pi Y0 L` to well within 1%. It is recorded before the G-buffer pass, after the sky cube is
updated, only on frames that draw a relit chunk, so a sky change shows the very next frame.

The frame's chunks are at set 0 binding 11 (`chunks.glsl`): first an 80-byte header (`ChunkHeaderBytes`) of the suns
and the space's mask table, then a `ChunkData` per placed chunk, up to 256 (`BakeFiles.MaxChunks`), 128 bytes each and
matching `GpuChunk` in `GpuChunk.cs`:

- `sun[4]`: every `Mixed` and `Baked` sun summed as deltas, each its radiance times `Y` towards it, in world space.
  A sun that moves is still counted, so a chunk's bounce follows a moving sun.
- `spaceSlots`, in the header: for each frame mask slot, the space bake's channel that holds it, or -1 where a chunk's
  light took it. Written every frame, chunks or none (see [Shadow mask channels](#shadow-mask-channels)).
- `intoChunk`, a `mat3x4`: from the world into the chunk's space, the transpose of the rigid transform's 3x3 with
  `-dot(t, row)` in w, so `vec4(world, 1) * intoChunk` is the point and `vec4(direction, 0) * intoChunk` the direction.
- `min` and `max`, the chunk's box in its own space. `min.w` is the chunk's `EdgeBlend` in metres (see
  [Edge bands](#edge-bands)), and `max.w` how far its bake has faded in, from 0 to 1.
- `maskSlots`: for each frame mask slot, the channel of the chunk bake's mask that holds it, or -1 where none of this
  copy's lights holds the slot.
- `transfer`, the bindless slots of the sky's red, green and blue transfer pages and the sun's, and `pages`: `x` the
  sun tint page's slot and `y` the shadow mask page's, or -1. These go beyond the plan's struct, since a chunk's transfer pages are read through it, not through the
  copy's `GpuLightmapRect`.

`ChunkRelight.Find` fills these after the resolver runs. A chunk is relit when its bake is fresh, resident in
the pool and has transfer pages. `BakeResolver.Owners` gives each draw's owning chunk, from the same filing as its
ids, and a draw owned by a relit chunk gets that chunk's index. `DrawSelection.Select` reports each kept draw's index
among the frame's draws, and `InstanceBuffer.Add` writes the chunk into `GpuLightmapRect.Chunk` for a copy that has a
lightmap, looked up in that chunk's own rects. Only the camera's G-buffer pass sets it; reflection and light probe
captures draw a chunk's surfaces lit live. `gbuffer.vert` passes the chunk in w of the flat `ivec4` at location 8 rather than as an `int` of its own,
since `transparent.frag` shares the vertex shader and a lone unread `int` output draws a validation warning. The
chunk-space position goes out at location 9, for the [edge band](#edge-bands); the mask is read at the copy's lightmap UV, which
is already the chunk's.

`writeBaked` adds `chunkLight`. Each colour's sky set is turned into the chunk's space by `intoChunkSh`, whose vector
part (`C3`, `C1`, `C2`) turns as (x, y, z) does, and dotted with that colour's transfer, times the environment's
intensity. The summed suns are turned the same way and dotted with the sun page, times the tint. The plain page's
light, if any, is added to that. With no plain page, `d` is the luminance transfer's vector part weighted by the
turned sky's, and either way it is turned back to the world by `outOfChunkDirection`, the transpose.

That `d` can point behind the surface. The transfer's vector part leans the way its paths escaped, not the way their
light came in: light that bounced off a ceiling and left through a window below it leans down, and a sky brighter
below the horizon leans down too. A `d` behind the surface takes `turned`, `(n·d / 2 + 1/2) / max(1/2, v·d / 2 + 1/2)`,
towards 0 and turns the light off, which showed in the Hamlet as crisp holes in a blanket's light where the live blue
sky's reflection was all that was left. A space bake's `d` comes from the first, cosine-sampled bounce and is always in
front. So with no plain page, the part of `d` behind the vertex normal is taken off, `d -= min(d·v, 0) v`, which leaves
`turned` at 1 without a normal map and still lets a normal map shade by the part along the surface.
`ChunkRelightGpuTests.Chunk_floor_under_a_sky_brighter_below_is_lit_like_a_space_bake` lights an open floor under a
sky brighter below: its chunk read 0 against the space's 84 before, and reads 76.6, 7.52 steps away, after.

Multiplying the two vectors axis by axis doesn't give the product's own lean either, which would be `t0 l + l0 t`,
and doesn't turn with the chunk. It only picks the way a normal map shades, so it is kept for now.

`ChunkBakeCheck.CheckPages` takes a chunk lit only by the sky and suns: it has a mask page but no irradiance or
direction page, which it used to refuse.

L1 keeps only the sky's broad shape. It is exact for an even sky, but a sky much brighter at the horizon than
overhead is smeared over the zenith, so an open floor reads too bright. Under a clear `AnalyticSky` at turbidity 3, a
chunk's floor is 18.97 steps of 255 on average from a space baked under the same sky, whose hazy horizon is bright
against its zenith; under an even sky it is about 1.
`ChunkRelightGpuTests.Chunk_stays_near_a_space_bake` holds it to 21. Turning is checked apart, against a chunk baked
with its wall where the turn puts it, which is L1 too: 2.5 to 2.7 steps, held to 6.

`glow.frag` and any other custom surface shader includes `surface.glsl`, and a static model's identity hashes its
shaders' compiled bytes, so any change to `surface.glsl` changes those models' bake ids and makes a space bake that
draws them stale until it is baked again.

### Edge bands

A chunk's bake sees only the chunk, and a space's probes only the space, so each meets the live light at its edge with
a step. Both are blended into the live light near the edge instead, each frame, so neither is in a bake's hash: a
chunk's `EdgeBlend` can change and its bake stays fresh.

A chunk's band runs `EdgeBlend` metres (0.5 by default, `BakedChunk.DefaultEdgeBlend`) in from its box's ±x and ±z
sides; the top and bottom have none, since floors and roofs don't meet the world there. `surface.glsl`'s
`chunkEdgeWeight` takes the pixel's chunk-space position (location 9), the distance to the nearest of the four sides,
and `smoothstep(0, EdgeBlend, distance)`; `EdgeBlend` 0 gives 1 everywhere. `writeBaked` puts it in `outBaked.a`,
leaving the rgb unweighted. A space's lightmap and every pixel of a chunk with no relight write exactly 1 once their bake has faded in, and a pixel
with no lightmap 0. `lighting.frag` treats `a > 0` as lightmapped. At 1 it takes the baked rule alone, with the same
code as before the band, so a space-lightmapped pixel is drawn bit for bit as without it; so is an unlightmapped one,
unless it is inside a space's probe band, below, whose blend changes its soft light. In between
it takes `mix(softLight, baked.rgb, a)` for the diffuse light, mixes the live ambient occlusion with the lightmap's by
`a`, and `maskedVisibility` moves the mask's visibility towards the live shadow's by the same weight: a shadowed
light takes `min(mix(1, mask, a), live)`, an unshadowed one `mix(live, mask, a)`. The weight is per pixel, so a light
is counted once across the band, never by both sides (`EdgeBandGpuTests.Edge_band_keeps_a_light_counted_once`).
A bake fading in uses the same blend: `writeBaked` multiplies a chunk pixel's weight by the chunk's fade, which
`ChunkRelight.Find` puts in `ChunkData.max.w` from `BakeFrame.ChunkFade`, and a space's lightmapped pixel writes
`frame.bakedFade.x` instead of 1. So a fade at 1 draws bit for bit as before, and one at 0 as live.
`BakeFiles.CheckEdgeBlend` throws for a negative or NaN blend, or one over half the box's smaller side across x and
z, where opposite bands would overlap.

A space's probe band runs one `probeSpacing` in from all six faces of its box. `bakedProbeWeight` is the product of
the three axes' `smoothstep(0, spacing, distance in from the nearer face)`, and `softLight` returns
`mix(liveSoftLight, bakedProbeIrradiance, weight)`; where the bake's probes give -1 the weight is 0, and at 1 the
bake's probes are returned alone. `frame.bakedProbeCounts.w` is 1 for the band, 0 with no fresh space bake, and 2
for a hard box, which only `FrameUniformWriter.BakedProbeBand`, an internal test hook, asks for. Either way the weight is then
multiplied by `frame.bakedFade.x`, the space's fade. The space's lightmap has no
band, as the space's static surfaces end inside its box.

Both bands are a smoothstep over a fixed width W, whose steepest slope is 1.5 / W, so across a gap D between the two
lights a step s changes the picture by at most about 1.5 * D * s / W: a darker bake against a brighter live light, or a
narrower band, shows a steeper one. `EdgeBandGpuTests` measures D from the two plateaus and holds each band to that,
plus 2 for rounding and the bake's own noise. A floor running out of a chunk's alley into the open, a gap of 89 of
255, steps by 5 between neighbouring pixels with the band (bound 6) and 85 without; a quad moving out of a space's box
in 10 cm steps, a gap of 59, changes by 5 with the band (bound 7) and 58 at the face without. The bake's own light
near the edge adds to the band's slope: walls that end at a chunk's side let its bake see the sky open up there, and
its floor brightens over the last few tenths of a metre on top of the band.

## Ray tracing

Device setup is in `VulkanDevice.Create` (see above): ray queries are on only where nothing is
missing, `Renderer.Gpu.CanTrace` says so, and `Renderer.NoTraceReason` says what was missing. Super
prints nothing at start about it: the reason is only shown when something that needs tracing is
asked for, which today is `--debug-view trace`, whose start-up error carries it. Nothing else
needs it, so a GPU that can't trace plays as before.

`SceneStores.Tracing` is a `RayTracing`, made only where `VulkanContext.CanTrace` is true; it is
null everywhere else, and nothing below runs. Its `StructureBuilder` loads `KhrAccelerationStructure`
from the device once, reads `minAccelerationStructureScratchOffsetAlignment` from the device's properties
and keeps the shared scratch buffer; `BottomLevels` keeps the bottom-level structures and `TopLevelPool`
the top-level ones.

Bottom-level structures are built the first time something traces a mesh.
`BottomLevel(cmd, mesh, parts)` returns the structure's device address. The first call for a mesh
and a part list records the build into `cmd`; after that the same address comes back and nothing is
recorded. The key is the mesh and its `TracePart` list together, because the same mesh can be drawn
with different index ranges. Each part becomes one triangle geometry over the mesh's own vertex and
index buffers: `R32G32B32Sfloat` positions at `Vertex.Position` with a stride of `sizeof(Vertex)`,
`Uint32` indices, and the part's first index as the range's byte offset. A geometry is `Opaque`,
so rays skip the any-hit check, unless its material has cut-outs or is `Transparent`. Builds use
`PreferFastTrace` and are not compacted yet.

Every build shares one scratch buffer, which grows when a build needs more. Its address is rounded
up to the device's scratch alignment, so the buffer is made that much bigger. An outgrown scratch
buffer is retired into the destroy slot of the frame being recorded, because the command buffer
being recorded may still use it. A barrier follows each build, from the build's writes to
acceleration structure reads and writes at the build stage. That covers the next build reusing the
scratch buffer and the top-level build that reads the structure.

A mesh's bytes arrive through `GpuDevice.WriteBuffer`. Where the device can trace, the write barrier also
covers the acceleration structure build stage, so a build later in the same command buffer reads
the uploaded bytes, not what was in the buffer before. It also covers storage reads in the stages
that trace (`RayTracing.TraceStages`, compute for now), because a hit fetches its triangle's
indices and vertices through the buffers' addresses. A texture's upload likewise ends its layout
transition with those stages among the sampled readers, so a mesh or texture created this frame can
be traced this frame. Where the device can't trace, both barriers name only the raster stages. `BottomLevel` throws if the mesh's vertex
or index copy is still waiting (`Bridge.Writing`), rather than caching a
structure built from empty memory. Inside `Render` that never happens, because the frame's uploads
are the first thing recorded. A caller that builds in its own `SubmitAndWait` straight after
`CreateMesh` has to render a frame or call `Queue.Flush` first.

`DestroyMesh` calls `Forget`, which drops the mesh's structures at once, since its handle may be
handed to another mesh. The structures and their buffers are added to the same destroy slot as the
mesh's own buffers, so they are released once no frame in flight can read them.

Each part's opaque flag is baked into the structure when it is built. So `UpdateMaterial` calls
`ForgetMaterial` when a change makes the material start or stop having cut-outs or being
`Transparent`, and destroying a material always does, because material handles are slot numbers
and the slot may come back as a material with a different flag. `ForgetMaterial` drops every
structure with a part in that material and releases it the same way as `Forget`; the next trace
rebuilds it. A background bake holds its top-level structure over many frames, so both paths stop
it first when it traces that material (see "Background bakes").

### What rays can hit, and the top-level structure

`TraceScene.Collect(draws)` turns a frame's draws into `TraceInstance`s: one per distinct mesh and
transform, in the order they are first drawn, with that placement's parts in draw order. The
renderer keeps one `TraceScene`, made with its material flags, and each call reuses its instance
list and part array, so the result is valid until the next call; an instance's `Parts` is a slice
of that array.
It leaves out ghosts (previews, not things), skinned draws and swimming draws (their structure is
the bind pose, which they move away from), and draws with no indices. An instance's `TraceFlags`
are the union of its parts': `Cutout` when a material has cut-outs, `SeeThrough` when it is
`Transparent`.

`TraceScene.ToVulkan` turns a transform into Vulkan's 3×4. System.Numerics multiplies row vectors
with the translation in `M41..M43`, while Vulkan's matrix is row-major and acts on column vectors,
so it is the transpose: row r of the result is column r of the transform.

`TopLevel(cmd, instances)` builds each instance's bottom-level structure if it isn't built yet, then
records a build of the whole top-level structure, rebuilt from scratch every call with
`PreferFastTrace` and no refitting. `TraceEncoding.Pack` writes the instances: an instance's custom
index is where its first part sits in the geometry table, which lists every instance's parts in
order, so a hit's entry is `gl_InstanceCustomIndexEXT + gl_GeometryIndexEXT`. The mask is `0xFF`,
with bit `0x02` clear on see-through instances so later features can skip them with a cull mask.
The custom index has 24 bits, so a frame can trace at most 16,777,216 parts; more throws.

Each call takes a top-level structure, its host-visible instance buffer and its geometry table from
a pool, sized for a power of two of instances, at least 16. They go back to the pool through the
destroy slot of the frame being recorded, so a frame in flight never has its structure or instances
rewritten, however many builds a frame makes. When no free one is big enough, the free ones are
freed and a bigger one is made. The build uses the shared scratch buffer and is followed by the
same barrier as a bottom-level build.

The build has to come after the frame's uploads, which `BottomLevel` insists on. Inside `Render` it
does, so a mesh made this frame is traced this frame; nothing is skipped. Nothing may destroy a
material or change whether it is opaque to rays between a `TopLevel` call and the frame's submit,
because `ForgetMaterial` frees into the slot of the frame submitted before. Nothing in `Render` does.

The renderer builds a top-level structure only when something traces: the trace debug view
(`FrameView.Picture.DebugView = DebugView.Trace`), or a frame with light probes to update on a GPU that
can trace. It is built once in that frame and shared by both, before the GPU timer's first mark,
so its build counts in no pass's time. A frame with neither builds nothing.

### The geometry table

`TopLevel` fills the geometry table in the same call that builds the structure, so the two always
describe the same scene. The table is a host-visible storage buffer of `GpuTraceGeometry`, one
entry per part, 32 bytes each in std430: the mesh's vertex buffer address, its index buffer
address (both `ulong`), the part's first index, its material's slot, and its draw's `Tint` (white
when it has none) as three half floats in two words, which `traceTint` unpacks with
`unpackHalf2x16`. `TraceScene.Collect` keeps each part's tint beside it in `TraceInstance.Tints`;
tints stay out of `TracePart`, which keys the cached bottom-level structures, so a tint that
changes never rebuilds one. Shaders read the addresses
as `uvec2` through `GL_EXT_buffer_reference_uvec2`, so they need no 64-bit integers.
`TopLevelStructure` carries the table and its entry count; `ReadGeometries()` reads it back for
tests. The table grows with the structure it belongs to and goes back to the pool with it.
`TraceGeometryLayoutTests` pins the layout and `Vertex`'s offsets against what the shader reads.

A build ends with a barrier for the next build, at the build stage. Before a shader reads a
structure, `RayTracing.ReadyToTrace(cmd)` records one more, from the build's writes to
acceleration structure reads in the tracing stages. It covers only the structures; the mesh and
texture bytes a hit reads are made visible by their own upload barriers (see above).

### Tracing from shaders: trace.glsl

`Shaders/trace.glsl` is what any shader that traces includes, after `common.glsl`. The including
shader defines `TRACE_GEOMETRY_SET` and `TRACE_GEOMETRY_BINDING` (where the geometry table is
bound) and `TRACE_RESOURCE_SET` (the resource table: textures at binding 0, materials at 1). The
resource table's bindings are visible to compute shaders for this.

`traceVisible(scene, origin, direction, maxDistance)` is a shadow ray: it ends at the first
confirmed hit and says whether there was none. Both it and `traceClosest` take an optional
`skipSeeThrough`, which passes through every `Transparent` material, as the light probes need.

`traceClosest(scene, origin, direction, maxDistance, out hit)` runs a ray query. Opaque geometry
is hit outright. A non-opaque candidate looks up its table entry, reads its three indices at
`firstIndex + 3 × primitive` and their vertices' UVs through the buffer addresses, and is
confirmed only when it passes the same cut-out test as the shadow pass: base colour alpha times
the base colour and surface textures' alpha against `alphaCutoff`, sampled at mip 0. So a ray
passes through the holes in leaves and fences. `TraceHit` holds the world position, the
interpolated normal (taken to world space by the world-to-object matrix and turned to face the
ray), the UV, the material, the draw's tint and whether the ray hit the front face.
`hitAlbedo(hit)` is the base colour factor times the base colour texture times the tint, as
probe_capture.frag colours a rasterized probe's faces, with no surface shader, variation, wear,
dirt or puddles. Later features include this file instead of copying it.

### The trace debug view

`FrameView.Picture.DebugView = DebugView.Trace` shows what the acceleration structures hold. `Render`
collects the draws, builds the top-level structure after the uploads, and `TraceDebugPass` runs
`trace_debug.comp` in place of the lighting, subsurface and transparent passes. It sends one ray
per pixel from the near plane, through `inverseViewProjection`, and writes the hit's albedo, or
`(0.25, 0.35, 0.55)` for a miss, into `Hdr` as a storage image. `Hdr` has storage use only where
the device can trace. The pass keeps one descriptor set per frame in flight and leaves `Hdr` ready
to sample and `Depth` read-only, as the passes it replaces would.

The colours reach the screen unchanged. The view turns off anti-aliasing (and so FSR), bloom,
depth of field and auto exposure, and sets bit 30 of `frame.off` (`OFF_DEBUG_VIEW`, not a
`RenderEffects` bit), under which `tonemap.frag` writes the clamped linear colour with no
exposure, grade, curve or screen effects, and `finish.frag` skips sharpening, the vignette, the
screen effects and grain, keeping only the dither. Asking for it where the device can't trace throws an `InvalidOperationException`
that names `NoTraceReason`. Puddles and surface shaders aren't geometry, so the view doesn't show
them. Super sets it from `--debug-view trace` through `SceneRenderer.DebugView`. Before anything
plays, `Game` asks `GameArguments.DebugViewError` whether the view can be shown; where `CanTrace`
is false it prints its own sentence to stderr, `--debug-view trace needs a GPU that can trace
rays, and this one can't (reason).` with `NoTraceReason` as the reason, and exits with code 1, so
the renderer's exception is never reached.

A game can set the view too, with `Graphics.DebugView`. `WindowFrames.RendererSettings` picks what
`ApplyGraphics` gives `SceneRenderer.DebugView` each frame: the command line's view when it named
one (set through `GameWindow.DebugView`), else the game's, except that a game's Trace is turned to None
where `CanTrace` is false. That is ignored rather than refused, because the renderer would throw
and a game can't know its player's GPU.

### What a hit skips, and what is known to be rough

A hit is the geometry the structures hold, not everything drawn, and it is deliberately cheap:

- Skinned and swimming draws and ghosts aren't in the structures, since their built shape isn't where
  they are drawn. Skinned characters are missing from the view.
- Wind-swayed parts are traced at rest, because the structures are built from the mesh as stored.
- A hit's colour is the base colour factor times the base colour texture times the draw's tint
  only: no surface shader, variation, wear, dirt, puddles or lighting. Anything whose colour comes from a surface shader
  shows its plain factor instead. Draws with the default white material, such as the Crypt's candles,
  show white.
- Textures are sampled at mip 0, since a ray has no derivatives, so fine textures such as burlap
  alias into noise in the view.
- Glass and other `Transparent` geometry is hit as if solid; rays aren't tinted by it yet.
- The structures are rebuilt from scratch every frame that traces, with no refitting or compaction.

On synchronisation: the upload barriers add the tracing stages (`RayTracing.TraceStages`) only on
devices that can trace. Synchronisation validation doesn't fire on SDK 1.4.363, so those barriers,
and `ReadyToTrace`, are checked by review and by the GPU tests, not by the validation layer.

## The NuGet package

The engine is published as one package, Super. `packaging/nuget/Super.Package.csproj` packs it
and has no code of its own: it references the nine libraries with `PrivateAssets="all"`, so
none of them is listed as a package Super depends on, and puts their assemblies, symbols and
XML comments in `lib/net10.0` itself. One package means a game can't get two versions of the
engine's parts that don't fit, and has one thing to add. It costs every game a dependency on
xUnit, through `Super.Testing`, and on the C# compiler, through `Super.Cook.Materials`.

NuGet only lists a project's own package references, so a target before
`CollectPackageReferences` asks each library for its references and adds them to the
packaging project's. No version is written twice, and a library that gets a new dependency
needs no change to the packaging.

`src/Directory.Build.props` turns XML documentation files on for the libraries, with the
warnings for a missing comment off. A wrong `cref` is still an error.

The package also holds what a game's build needs, so a game's project file has nothing in it
but the package reference:

- `buildTransitive/Super.targets`, which NuGet imports into the game and into any project
  that references the game, such as its tests. `build/Super.targets` imports the same file for
  a NuGet that doesn't know `buildTransitive`. It imports the two files the examples import,
  packed unchanged: `src/Super.Build/Super.targets` as `Super.Cook.targets`, and
  `src/Shaders.targets`, only when the project has a `Shaders` folder.
- `tools/super-cook`, the cook tool as it was built, without the other platforms' native
  libraries and without shaders, which it never draws with. The package's targets set
  `SuperCookPrebuilt` to it, and `Super.Cook.targets` then leaves out its project references
  to the tool and to `Super.Materials`, and runs that tool. Its files keep the folders they
  were built in, such as `runtimes/win-x64/native/Assimp64.dll`, since the tool's `deps.json`
  looks for its native libraries there. NuGet adds a wildcard file's folder to its
  `PackagePath` by itself, so the packaging names only `tools/super-cook/`; naming the folder
  too packed every one of them twice over in 1.0.0, and no model could be cooked.
- `shaders/*.spv`, Rendition's compiled shaders, which the targets copy to the game's
  `shaders` output folder. The `*.layout.spv` files among them are the same shaders
  compiled without optimizing, for the binding names the GPU layer reads. The shader includes are in `buildTransitive/Rendition/Shaders`,
  where `Shaders.targets` looks for them beside itself, as it does in `src`.
- `runtimes/win-x64/native/amd_fidelityfx_vk.dll`, which .NET finds there through the game's
  `deps.json`.

`packaging/nuget/smoke` is a small game and its tests that use the package and nothing else
from the repository. `.github/scripts/test-package.ps1` copies it outside the repository,
where no `Directory.Build.props` reaches it, builds it against a `.nupkg` and runs its tests.
The game loads a JSON file and a model and uses its own shader, so a package that can't cook,
import a model with the tool's Assimp, or compile fails there. The script also checks that
every native library for the machine it runs on, Windows or a Mac, that the tool's
`super-cook.deps.json` names is at that path in the package. It first deletes that version from NuGet's global packages folder, since NuGet
never unpacks a version twice. CI runs it on every pull request, and the release runs it
before publishing.

Releases are made by Release Please (`.github/workflows/release.yml`, the same shape as
Roe's). On each push to `main` it keeps a pull request open that raises `version.txt` and
writes `CHANGELOG.md` from the conventional commits since the last release. Merging that pull
request makes the tag, such as `v1.0.0`, and a GitHub release, and then the workflow packs
that tag with `-p:Version` on Windows, checks the package there and on a Mac, and pushes it to nuget.org. It signs in with
trusted publishing: `NuGet/login` trades the run's OIDC token for a key that lasts an hour, so
the repository holds no API key. The policy on nuget.org names this repository and
`release.yml`. Running the workflow by hand with a tag publishes that tag again, for a release
that was tagged but not published. Before 1.0 a `feat:` raises the minor version and a breaking
change does too.

## Known simplifications to revisit

- The grade's table is 64 cells a side, so a grade that bends sharply between cells, such as
  a hard posterise in an artist's table, is softened. An artist's table sees only colours from
  0 to 1, and the vignette, grain and sharpening come after it. Tables can't be freed before
  the renderer is, and there is one table, so two views with different grades in a frame would
  bake twice. The tones and split toning use a 2.2 power for display colour, not the sRGB curve.
- Only cooked models' textures are block-compressed. Textures loaded on their own, graph
  textures cooked by themselves and generated shapes' textures stay RGBA8.
- The table holds at most 1024 textures (955 on MoltenVK), 1024 materials and 256 texture arrays.
- Only the occlusion texture can pick its UV set; the detail mask, in the surface texture's
  blue, is read through the first set. An occlusion texture on a second set the cook makes
  again is left out, where it could be baked across onto the new set. glTF's occlusion
  `strength` is ignored, and the transparent pass ignores occlusion. A vertex holds two UV
  sets and stays 64 bytes; a third set would need another vertex stream.
- Toon shading lives in the lighting pass, so the transparent pass, reflection probes and the
  light probes' captures still shade toon materials the physically based way, and a bake's
  lightmaps hold physically based soft light. Outlines are drawn only on the outlined surface,
  inside its silhouette, so a line is as thick as the setting at most and thins where the
  surface itself is thinner; a line outside the silhouette would need its own pass after
  lighting. Outlines and toon both turn off with `--no-materials`.
- Glass is sorted by the middle of each draw, not per triangle, so two panes that cross
  or a pane inside a bigger one can blend in the wrong order. There's no way to set a
  draw's order by hand. Bending is one refraction at the near side, followed at most
  half a metre, not traced through the glass, and a frame makes at most four copies
  of the scene for glass to see. Glass shadows are the same grey for any colour.
- Particles cast no shadow, don't show in probes or reflections, and give no motion
  vectors, so fast puffs can smear slightly under temporal anti-aliasing. Underwater
  they fade with distance but miss the shafts of light. Glass in the same place as dust
  is sorted against the whole puff run by its middle, so a big pane reaching through a
  cloud can't be partly in front and partly behind.
- The car's surface map channels are an educated guess, because the model has no
  documentation. The paint's metalness is set to 0.2 by eye. Its normal maps were
  measured: they use the green direction the renderer expects.
- The adventurer model doesn't use its normal map. The map creases the skin, most
  visibly on the face, whichever way up it's read, and adds almost nothing to the
  clothing, so its sidecar sets `noNormalMap`.
- The model cooker reads glTF's `MASK` cut-outs, but not its emissive maps, glass or
  two-sided flags yet. Set those in the sidecar.
- Height maps move the UV only. The depth buffer stays flat (writing `gl_FragDepth`
  would turn off early depth testing for every G-buffer draw), the grooves cast no
  shadow of their own, and the surface's outline and its shadow map stay flat.
  Transparent materials and the shadow pass ignore height and detail maps.
- `uvPerMetre` in `surface.glsl` assumes UVs stretch the same both ways. On a texture
  stretched more one way, the depth is right along one axis only.
- `DetailMask` reads the surface texture's blue channel, which glTF conversion leaves
  holding the metalness. A glTF model that wants a detail mask needs a surface texture
  made for it.
- The distance where height maps fade out, 15 to 25 metres, is fixed in `surface.glsl`.
- Foliage, clearcoat and subsurface exclude one another, since they share a G-buffer
  channel, and a foliage translucency of 0 is written as 1/1024 so the pixel still reads as
  foliage.
- Wind bends a part from its lowest point, so a plant has to be its own part in the model,
  standing on its own foot. Ivy or a crown that is one part with its wall or trunk bends from
  the lowest point of the whole part, so it gets a small share instead. Normals don't bend
  with the sway. Motion vectors follow the sway, but normals and lighting don't, so a fast
  flutter can still soften a little.
- Wind measures height up the world's y from a foot found through the copy's matrix, so a
  copy that is tipped over, rather than only turned about the vertical, sways from the wrong
  height: its foot is no longer below it.
- Subsurface blurs the lit diffuse light, colour included, so a skin texture softens a
  little along with the light. Transmission uses the shadow map like foliage does, not
  the real thickness, and under water the light isn't spread.
- Clips are sampled at 30 frames a second when cooked and blended linearly between
  frames. Root motion turns only the clips named as turning, and only about the up axis.
- The adventurer model has 929,000 triangles, which suits a showcase more than a game. A
  game character would need a reduced version and levels of detail.
- A caster can stretch a shadow cascade's reach towards the sun to at most six of its
  radii. Very long shadows from far-off things, like a distant ridge in a low sun, can be
  missing in front of the camera. Draws without bounds don't stretch it at all.
- Cascades split three times wider each, with no setting to blend between linear and
  logarithmic spacing.
- Contact shadows only see the screen: a blocker out of frame or behind another object
  casts none, and a ray passing behind something thicker than 0.15 m counts it as in front.
  Thin cut-out leaves that aren't marked as foliage can still shadow each other on screen.
  Only the sun with the shadow has them, not point or spot lights.
- Only one sun casts shadows, so the others shine through objects, held back only
  by ambient occlusion. Point and spot lights without shadows are the same.
- The clear sky's sun disc takes `LightAngle` as its diameter, but the soft shadows use it as
  the filter's radius (`penumbra = d * lightAngle`), so their penumbrae are twice as wide as
  that disc would cast.
- Glass and particles get no shadows from point and spot lights. A light's cluster list holds 256, so a spot
  reached by more drops the rest.
- Point light shadows are six tiles of the atlas, not a cube map, so a filter near a
  face's edge can't see past it. The tiles are widened by three texels to hide it.
- The environment is treated as infinitely far away, and ambient occlusion is all
  that blocks it.
- Ambient occlusion has one radius for the whole frame, so a radius that suits a room
  is too small for the space under a far-off bridge.
- Motion vectors need a `DrawItem.Key`. A draw without one, or two draws that share a key
  but stand in different places, move with the camera alone and rely on the colour clamp.
  The motion target stores what draws wrote, so the sky holds 0, not the camera's motion.
  Custom shaders that move vertices, if they come, would need to move them for last frame
  too.
- Screen-space reflections only know what is on screen, and read last frame's image.
  Glass reflects probes and the studio, not traced rays.
- Reflection probes are captured one a frame, so a probe added or changed shows a frame or more
  late, and when every probe changes at once the last waits as many frames as there are probes.
  `OnChange` follows a light appearing or going, not one moving or dimming, and nothing follows
  moving things but `Always`. A capture has diffuse light only: no shine, no surface shaders,
  decals, glass, particles, fog or skinned things, nothing past 100 m, one-sided surfaces from the
  front only, and the sun's shadow only within twice its box's half-diagonal. A frame gets at most
  64 probes, and growing the array past 8, 16 or 32 waits for the GPU once. A pixel blends at most four, and a cluster marks a probe when its box touches the box round
  the cluster's piece of the view, so a cluster at a slant can try a probe it misses.
- Where the GPU traces, light probes update 256, 512 or 1,024 a frame, so the two finest
  cascades settle within a few dozen frames at High and every probe is redone every 64 frames
  for the first 12 refreshes after a change, then every 256. Each update adds one more bounce,
  so in the white test room the light bounced between walls gets to half in about 4 seconds at
  60 fps and to 80% in about 12, inside that window. The rest comes in at the quarter budget,
  and changes within the noise move a probe only a quarter of the way, so 90% takes about a
  minute and the last few percent close to two: a lamp turned on in a white room is mostly lit
  within seconds and keeps brightening slightly for a minute or two.
- Where it doesn't, light probes are rasterized a few a frame (8, 16 or 32), so after a load, a
  teleport or a change of sun they take a while to settle: about a thousand frames for the two
  finest cascades at High. Courtyard takes longer than a screenshot's 2,048-frame wait to settle
  at High, so its shots can still be filling in. A rasterized capture takes a point or spot
  light's shadow from its shadow tile, and only lights that reach the view get tiles, so a lamp
  out of view, or left out of a full atlas, lights the probes through walls. In a test room a
  light behind a closed wall reached 92% of the floor's open-room reading. Giving every shadow
  caster near the frame's probes a tile would draw up to six more shadow faces a light a frame,
  and leaving those lights out of the probes would drop their bounce whenever the camera looks
  away, which is worse in an open scene, so the leak stays on GPUs that can't trace.
- On either path, moving things don't mark probes dirty; the oldest probes are redone in turn, so
  a moved object's bounce catches up within about probes ÷ budget frames. A sun that turns every
  frame keeps every probe dirty, and so does a light that changes every frame, like a flickering
  lantern, for the probes in its range. Dirty probes go nearest first, ahead of clean ones, so
  while such a light flickers near the camera, dirty probes further off and the clean probes'
  refreshes wait for it.
- The traced and rasterized probes agree only where a rasterized capture gets the same light. In
  the test's white room lit by one point light they read within 1% of each other, at 80 traced
  rounds and at 400, and the test allows 5%. Where a light's shadow tile is missing they part, as
  the rasterized capture then lights through walls (above). The capture's near plane is 1 mm;
  at 5 cm the room's outer probes, which sit 5 cm from the walls, floor and ceiling, saw through
  them into the black sky, and the rasterized readings were 10 to 15% lower.
- Volumetric fog is a froxel grid of one cell per 8×8 scene pixels by default
  (`VolumetricFogCellSize`, 4 to 32, and `VolumetricFogSlices`, 16 to 128), so light bleeds a
  cell across silhouettes, a shaft narrower than a cell blurs, and its history smears a
  moving light or a fast camera for a few frames. Past `VolumetricDistance` (under water,
  `ShaftDistance`) the fog is the plain height fog again, and fog volumes are cut off there.
  The soft light in the fog comes from the live probes where they reach and the sky where they
  don't, with no blend between, and it is found once for each 2×2 cells. Baked probes don't
  light the fog.
- Decals that overlap don't stack their normals and roughness, only their colours, and a
  decal can't make a surface metal or make it glow. See [Decals](#decals).
- Puddles have one flat level per view. Water doesn't run, rise in one hollow and not
  another, ripple under rain or bend what lies under it, and with materials off the clay
  is wet at its mesh's height, since there is no height map to sink it.
- Wear and dirt masks are baked once, when the model cooks, from its own meshes: a crate
  moved against a wall in the game doesn't gather dirt where it now stands, and a graph
  can't read the masks. They share each material's lightmap UV set, and transparent materials
  ignore them.
- Keeping alpha coverage in the mips scales only alpha, so a far cut-out keeps its
  outline but its colour is the plain filtered average, and it is done only for materials
  with an `alphaCutoff`.
- Custom shaders replace only the G-buffer fragment shader. Shadows still use the
  material's standard cut-out, so a shader that discards extra pixels leaves the full
  shadow. Glass can't use one, and vertices can't be moved by one yet.
