# Web Examples Fixes Plan

> **For agentic workers:** work the tasks in order, one at a time in the main checkout. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every example in the web gallery loads and draws in Chrome with no errors in the console, the ones that look wrong in the browser look like the desktop, and the slow ones get faster. A browser test checks all of them so a broken example shows up before the user finds it.

**Source:** the user's pass through the gallery on 2026-12-03.

| Example | What the user saw | Kind |
| --- | --- | --- |
| Fox, Glass, Crypt, Gallery, Dust | `'particle.frag' has 'shadowCompareTexture_image' and 'depthTexture_sampler' at binding 1 of group 1` | fails to start |
| Terrain | `Nothing fills 'grass' in group 2 of 'grass_ground.frag'` | fails to start |
| Plots | Flicker around the table border and the green object on the terrain | looks wrong |
| Archer | Much darker than it should be, and laggy | looks wrong, slow |
| ColorCube | 50–70 fps for one cube; the panel shows 195 draw calls and 15.8 ms of CPU | slow |
| Shapes | About 40 fps; 1,759 draw calls, 24 ms of CPU | slow |
| Reef | 1–2 fps | slow |
| Crafting | Dragging items lags | slow (input) |

## Order

The browser test comes first. It shows all six start failures at once, every fix after it is checked by it, and it records each example's frame times so the speed work has a baseline. Then the failures, since they hide whatever else is wrong in five examples. Then what looks wrong, then speed.

## Global Constraints

- The desktop must not change. Shapes, Hamlet, Courtyard and Reef shots match `main` with the same `--seed`, `--ticks` and `--size`, and `--validate` reports no new messages.
- Measure speed in an AOT build (`--aot`) as well as the gallery's default. The gallery runs without AOT, so its numbers are the interpreter's; a fix that only helps the interpreter is still worth it, since that's what the gallery shows, but say which build each number is from.
- A running frame allocates nothing.
- Braces on every control statement. Docs change in the same commit as the code (`web.md` for what a game maker sees, `design.md` for internals). `dotnet roe` clean before each commit. Conventional commits, no Claude author.
- Every new test is proven able to fail.
- One PR for everything, on fix/web-examples. One review at the end, and before-and-after shots for the visual fixes at the end.

---

## Task 1: a browser test that plays every example

Today `BrowserShotTests` publishes one game at a time and compares a picture. The gallery tool (`tools/Super.WebExamples`) already publishes all 25 examples in one shared-trim build in about a minute after an engine change. The new test reuses that build.

- [ ] Add a check page script, served by the test next to each example, that hooks before the runtime starts (the runtime captures `console.log` at startup):
  - `console.error`, `console.warn`, `window.onerror` and `unhandledrejection`;
  - the WebGPU device's `uncapturederror` and `lost`;
  - the loader's own error cover (the red text the user saw).
- [ ] After the game has played a fixed number of frames (or a timeout), the page posts a report: every error and warning, the frames drawn, the median and 95th percentile frame time, and whether the canvas is blank (one color everywhere).
- [ ] `WebExamplesTests` in `Super.Build.Tests`, traits `Needs=Browser`, `Needs=GPU`, `Speed=Slow`: publishes the gallery once per run (a class fixture), then one `[Theory]` row per example so a failure names it. Each row asserts no errors, at least N frames, and a canvas that isn't blank. It uses Chrome's real GPU adapter, not SwiftShader, which lacks the storage formats the renderer needs.
- [ ] Each row writes its frame times to the test output and to `publish/examples/check.json`. Frame times don't fail the test yet: that's the later "renders efficiently" step. The JSON gives it a baseline.
- [ ] Use a threading HTTP server with a deep request queue (python's `http.server` drops requests), and set `MSBUILDDISABLENODEREUSE=1` for the publish.
- [ ] Add `--check` to the gallery tool, which runs the same check from the command line and prints a table of example, result, errors and fps, so the user can run it without the test runner.
- [ ] Document it in `docs/web.md` and `docs/testing.md`.
- [ ] Prove it fails: on today's `main` it must fail the six examples above with their messages, and pass the rest. Record which others fail, if any; they join this plan.

## Task 2: particle.frag's binding collision (Fox, Glass, Crypt, Gallery, Dust)

The web shader pass splits each combined image sampler into `X_image` and `X_sampler` and renumbers the bindings, one shader at a time (`--split-combined-image-sampler --resolve-binding-conflicts`, then `MoveSplitSamplers`). `particle.vert` has `shadowCompareTexture` at binding 1 of set 1 and `particle.frag` has `depthTexture` at binding 0. Split and renumbered separately, the fragment's `depthTexture_sampler` lands on 1, where the vertex's `shadowCompareTexture_image` is, and `WebBindings.Declared` refuses the pipeline. Any pipeline whose two stages read different textures in the same group can do this.

- [ ] Number the split halves the same way in every shader, from the original binding alone, so two stages that agree on the GLSL numbers agree on the web numbers. The simplest rule is image at `2n`, sampler at `2n + 1`, keeping plain buffers and storage images at `2n`; check that the highest number stays under WebGPU's `maxBindingsPerBindGroup` (1000). Look at what `MoveSplitSamplers` does with samplers it moves to shared ones first.
- [ ] A CPU test that reads every web `.layout.spv` (or the layout the build writes beside it) and checks that, within each group, one GLSL binding always maps to the same web numbers. Prove it fails on today's numbering with particle.
- [ ] Bump whatever stamps the web shaders, so bake ids that read `shaders/web/*.sha256` stay right.
- [ ] `docs/design.md`, "Bind groups on the web": the numbering rule.

## Task 3: Terrain's grass group (Terrain)

`grass_ground` declares the grass's own uniforms (`GrassField`, from `grass.glsl`) in group 2 on the web, and the bind group the ground draw gets doesn't fill a name the web layout calls `grass`. Likely the uniform block's instance name rather than its block name, or the ground pipeline being given the frame's group where the blades get the grass group.

- [ ] Read the web layout of `grass_ground.vert` and `.frag` to see which binding is called `grass` and why the desktop never needed it.
- [ ] Fix where the group is filled (`GrassPipelines.Groups`, `GrassTargets`) or what the layout names it, whichever is wrong.
- [ ] Task 1's test covers it; add a unit test only if the fix is in name matching (`WebBindings`).

## Task 4: Plots flickers

The user saw flicker around the table's border and around the green object on the terrain, in the browser.

- [ ] Compare Plots on the desktop and in the browser at the same seed and ticks, and record a few seconds of each (`--record` on the desktop, frames from the check page in the browser) to see whether the desktop flickers too.
- [ ] Likely causes, to check in this order: depth fighting where the table's border meets the ground (the web's depth format or reversed-Z clear differs), TAA history or motion vectors reset each frame on the web, shadow acne from a different depth bias, or a pass the web skips that the desktop resolves with.
- [ ] Fix, and add a before-and-after pair.

## Task 5: Archer is dark

- [ ] Compare a browser shot with the desktop's at the same seed, ticks and size. Check what the browser skips for Archer: the memory notes say the web has no chunk bakes, and Archer's look may lean on a bake, probes or a bright exposure the web doesn't get.
- [ ] Check the console for anything the check page catches (Task 1) and for textures the cooker scaled.
- [ ] Fix what's missing, or if it's a whole feature the web lacks, say so in `docs/web.md` and pick the nearest look the web can draw.

## Task 6: per-frame cost for small scenes (ColorCube, Shapes)

ColorCube draws 12 triangles with 195 draw calls and spends 15.8 ms of CPU a frame; Shapes makes 1,759 draw calls. Both are CPU-bound. The cost is the passes the renderer runs whatever the scene holds (probes, shadows, post) and the JavaScript call for each `setBindGroup`, `draw` and pass.

- [ ] Profile ColorCube in Chrome's performance panel, without and with AOT, and list where the 15.8 ms goes: C# per frame, interop calls, or waiting.
- [ ] Count the calls a frame by kind (passes, pipelines, bind groups, draws, writes) and find which come from features ColorCube doesn't use: probe faces for an empty scene, shadow cascades for one cube, post passes that are off.
- [ ] Cut calls from the web backend: batch the frame's commands into one buffer that JavaScript replays (one interop call a frame instead of one per command), if profiling shows interop is the cost. This is the biggest lever if it is.
- [ ] Per-draw constants into a storage buffer indexed by instance, which PR #335 found was the largest cost in Reef too (~1,600 `setBindGroup` on group 3 a frame).
- [ ] Targets: ColorCube at the display's refresh rate with CPU under 4 ms in an AOT build; Shapes under 8 ms. Record before and after in `check.json`.

## Task 7: Reef at 1–2 fps

PR #335 measured Reef at about 46 fps idle and 15 fps on a busy machine. The user's 1–2 fps is far below both.

- [ ] Reproduce with the gallery build on this machine through Task 1's check. If it's fast here, the difference is the build (AOT, trimming, the shared trim), the browser or the GPU; compare `chrome://gpu` and the adapter the page picked.
- [ ] If it's slow here too, profile: a GPU queue that runs behind (`gpu.behind()`), a Load that never finishes, or a bake the web makes each frame.
- [ ] Task 6's command batching and per-draw storage buffer help here as well.

## Task 8: Archer and Crafting lag

- [ ] Archer: profile after Task 5's fix, since a missing bake may also be why it's slow.
- [ ] Crafting's drag: measure the delay between a pointer move and the item moving on screen. Suspects: the loader skips a tick while two frames are in flight, so input waits a frame; pointer moves coalesced to one per frame; or the frame itself is slow. A dragged item should follow the latest pointer position at draw time, not the one from the tick before.

## Task 9: frame time budgets (later)

- [ ] Once Tasks 6–8 land, turn the frame times in `check.json` into budgets per example in Task 1's test, with slack for a busy machine, so a slow example fails like a broken one.

---

## Review at the end

- Task 1's test passes on every example, and fails when one breaks (prove it by breaking one shader on purpose).
- The desktop shots haven't changed.
- Before-and-after pairs for Plots and Archer; fps before and after for ColorCube, Shapes, Reef and Archer, from the same build type.
