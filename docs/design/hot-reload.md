# Hot reload design

How code and shaders reload while a game runs.

## Hot reload

Super doesn't reload code itself.
`dotnet watch` or an IDE applies the change through the runtime, and Super only reacts to it.
See [the user guide](../hot-reload.md).

### Hearing about a change

`[assembly: MetadataUpdateHandler(typeof(Super.HotReload))]` makes the runtime call `HotReload.UpdateApplication` after each update, from its own thread.
All it does is increment a counter.
Each game's `LoopHalts` remembers the count it last saw, and at the start of a tick, after the content reload, it calls `IGame.CodeReloaded` if the count moved.
So the game hears about the change on its own thread, between ticks, the same way content reload works.

`ClearCache` is empty.
Hot reload keeps type identity, so the ECS component ids keyed by `Type` stay right.
System.Text.Json clears its own reflection cache, so a property added to a content record is read on the next reload.

### Knowing whether a change is in

The runtime calls `UpdateApplication` when an update is applied and says nothing when one fails, so the game can't ask.
Instead it watches its own sources, and what was saved with no update after it is what waits.
The code is in `src/Super/Reloading`, and `LiveReloads` starts it for a window that plays a game from source.

`ProgramSources` reads the PDBs of the program and the libraries beside it, which name every source file and the checksum of what was built.
So no list has to be written by the build, and a file saved between the build and the start is noticed.
`SourceFiles` decides which files count: those that were built, and new ones in the same projects outside `bin`, `obj` and folders whose name starts with a dot.
Generated `.material.cs` files don't count.
`SourceWatch` watches the projects' folders on other threads and waits until files are quiet for 100 ms, as `ShaderWatch` does.
Each save keeps the time it was first heard of, because an update can land before its file is read.

`SourceSaves` keeps two hashes for each file, of the code that runs and the code on disk, and the file waits while they differ.
An update names types and not files, so `HotReload.Applied` moves every save made before it over to running.
That also makes undoing an edit clear the line without an update.
`CodeText` leaves comments and layout out of the hash.
It is a small scanner and not Roslyn, which would add megabytes to every game.

`ReloadStatus` turns all of this into one line, worded by `ReloadWords`, with what needs the user first.
Nothing marks an update as failed, so a save that waited five seconds is called not applied, and it still turns to up to date if the update lands later.
Ages go in steps of ten seconds, then minutes and hours, so a window that [rests](engine.md) draws a frame for the line only that often.

Shaders and content already know when they fail.
`ShaderWatch.Results.Failing` lists the shaders that didn't compile, and `LiveReloads` adds those the GPU refused.
A fixed shader is handed out before it leaves `Failing`, and `LiveReloads` reads the two in the other order, so the line never says up to date before the shader is in.
`ContentLive.Failing` joins a reload that found mistakes with a cook that failed.
The cook is another process, so the game reads the line each cook ends with, and `CookLines` holds those texts for both sides.
The cook that starts with the game writes the manifest again even when nothing changed, so `ContentLive.GoodReloads` counts only reloads whose manifest differs from the last one read.

`LoopInterface` gives the line to [`BakeOverlay.Over`](bakes.md), and leaves it out while `GameCapture` wants the frame.

### Stopping instead of closing

`GameHost.KeepsRunningAfterErrors` is set only by the window, and only when `MetadataUpdater.IsSupported` is true and nothing is being captured.
`GameHost` builds the services (`HostServices`) and derives from `GameLoop`, which runs a tick through `LoopTick` and a frame through `LoopDraw`.
Both catch exceptions and tell `LoopHalts`, which holds what stopped the game.
It keeps the first error only and reports it once.
It also sets `Input.Tick.Readable` back to false, since Update may have thrown with input still open.

A stopped `Tick` returns without doing anything, so `Time.Tick` doesn't move, until the change counter moves or `ContentLive.ReloadWanted` is set.
Then it clears the stop and runs the tick, which delivers the reload and `CodeReloaded` before `Update`.

When `Update` stopped the game, `Draw` still runs the game's `Draw`, and only the interface is swapped for `StoppedPanel`.
When `Draw` or `Ui` threw, `LoopHalts` holds a `DrawHalt` and later frames run `LoopDraw.RunStopped` instead.
It begins an empty view, ends the audio frame and shows the panel, and the line about reloads, without calling any of the game's code, so a broken Draw isn't hit every frame.
Both paths end with `StateChanges.Open` set to true again, because a Draw that threw never reached the line that opens it.

The tick that threw isn't undone.
Rolling back would mean copying the whole game every tick, and a hot reload session is for development, where carrying on from a half-finished tick is good enough.

### Keeping the seed across restarts

A rude edit makes `dotnet watch` kill the process and start it again.
It sets `DOTNET_WATCH_ITERATION` to 1 for its first run and counts up for each restart.
`RestartSeed.Pick` writes the seed to `super-restart-seed.txt` beside the program on the first run, and reads it back on later ones.
Without the variable it writes nothing, so plain runs and published games are unaffected.
The seed is written with the invariant culture: under a culture such as `sv-SE`, a negative number is written with U+2212 for the minus sign, which an invariant parse rejects.

## Live shaders

A saved shader is compiled and swapped into the running game.
It doesn't go through `dotnet watch`, which would restart the game for a file it can't apply.
There are three parts.

`src/Shaders.targets` writes a `<Project>.sources` file into the `shaders` output folder of every project that compiles shaders.
It has four lines, the path to `glslc`, the flags, the include folder and the project's `Shaders` folder, then a `mirrors=` and a `shadows=` line that list the shaders with a mirror part and a shadow part.
So the running game compiles a shader exactly as the build did, and finds the sources without guessing where the repository is.
The file isn't published, and a folder it names that doesn't exist is ignored, so a copied build or a published game watches nothing.

`ShaderWatch` in Rendition reads those files and watches the folders.
A save starts a 100 ms timer, since editors write a file in several steps.
Then it compiles each stage file that was saved, plus every stage file whose includes reach a saved file.
It follows `#include` lines itself, beside the file first and then in the include folder.
`glslc` writes to `<name>.spv.new`, which is moved over the old file only when the compile succeeded, so a broken shader leaves the old one in place.
A second `glslc` runs beside it without `-O`, writing `<name>.layout.spv`, which keeps the binding names the GPU layer reads, as the build does.
Both are swapped in only when both compiled; if a swap fails, the log says so and the next save puts the pair together again.
A save that reaches several stages, such as one of an include, compiles half as many at once as the machine has cores, and hands them out in order.
All of this is on the timer's thread.
The game's thread calls `TakeChanged` before each frame, from `LiveReloads.Poll`, which returns the names compiled since the last call, and is one lock and a count when there are none.

A pull changes the shaders under a running game, and swapping them in pairs new shaders with the old C# that fills their bindings, which can lose the GPU device.
So `SourceCheckouts` reads which commit each watched folder's checkout is on when the watch opens, once for each checkout.
It reads git's own files, `HEAD` and the branch it names, because starting git for every shader takes far longer.
A worktree's `.git` file and branches packed into `packed-refs` are followed too.
After each shader compiles, and before it is handed out, it reads again, and when a checkout has moved the compile stops and the log says to restart.
It reads after compiling because git writes the files first and moves to the new commit last, which can come after the 100 ms timer fires.
A folder outside git is never seen as moved, and neither is a repository that keeps its branches in git's newer reftable format, which it can't read.
A checkout whose commit can no longer be read counts as moved.

A game compute kernel is made again from both files, so it binds what the saved shader now declares.
A pass on the GPU layer made once at start keeps the bindings it was made with until the game starts again.

`RendererOptions.LiveShaders` makes the renderer able to rebuild pipelines.
Every pipeline is a `LivePipeline`, which holds the handle and converts to it, so passes bind it like a plain handle.
With the option on, it also keeps a function that builds the pipeline again from its shader files, and the context lists every live pipeline.
`Renderer.Assets.ReloadShaders` rebuilds the ones that use a named shader, waits for the device to be idle, and destroys the old handles.
A surface shader is made from bytes, so `CreateSurfaceShader` takes the name of its compiled file as well, and a rebuild reads the file again.
A pipeline whose first build is still waiting or running has that one dropped or waited for, so nothing is left behind.
Without the option nothing is kept once it is built, or listed, which is how screenshots, tests and published games run.
`GameWindow` turns it on for a shown window whose shader folder has sources, on Vulkan.
Direct3D 12 runs the DXIL the build made with `dxc`, which the running game can't make, so it turns nothing on and logs one line saying so.

A rebuilt pipeline keeps its layout.
A shader whose bindings, push constants or outputs changed no longer matches the layout or the C# that fills it, and the validation layers say so.
That needs a restart.
