# Rainy alley

Run `dotnet run --project examples/Alley` from the repository root. The camera starts still. Press **P** to glide forward over 12 seconds and press it again to ease back. The `push` input script triggers the same move for recordings.

```powershell
dotnet run --project examples/Alley -- --seed 1 --script push --record "$env:TEMP/Alley.mp4" --seconds 12 --fps 30
$env:ALLEY_4K = '1'
dotnet run --project examples/Alley -- --seed 1 --ticks 240 --screenshot "$env:TEMP/Alley.png"
Remove-Item Env:ALLEY_4K
```

## Graphics

The everyday view uses a 1600×900 window and renders the scene at 1200×675. It keeps planar reflections, animated rain, cloth, the sun shadow and the main lantern shadow. Screen-space reflections on the fittings, smaller fog cells in the full-quality view, denser cloth, parallax, extra local shadows and higher probe quality cost more GPU time.

Set `ALLEY_SSR=1` to also test screen-space reflections at everyday resolution if the profile allows them.
For the full-quality view at 1600×900, run `dotnet run -c Release --project examples/Alley -- --graphics high`. The 4K mode also defaults to full quality. Custom profiles with shadow maps at least 2048 pixels wide enable the extra local shadows and denser cloth when the scene loads.

## Testing off-screen reflections

Run `dotnet run -c Release --project examples/Alley -- --mirrors` and press **R** to switch hardware reflection fallback on and off.
The white rotating tile and two rows of coloured strips are behind the camera.
On Vulkan hardware with ray queries, look for them in the upright mirror and the two chrome spheres.
The two strips beside the mirror stay visible either way.
Use `--no-trace` to check the portable fallback.

Set `ALLEY_RAYS=0` or `ALLEY_RAYS=1` to force the setting at startup for a matched capture.
The mirror room requests rays by default.
In the usual alley view, use `--graphics high` for both captures to keep screen reflections on.

## Editing the scene

Open `art/Alley.blend` in Blender 4.3. The meshes use metres, with +Y down the street. Super supplies the final lighting, material graphs, cloth and weather. The paper windows use painted transmission maps for the shelves and bottles.

Run the export in a disposable background session. It separates the lanterns and impeller, removes static cloth proxies and prepares UVs in memory.

```powershell
blender -b examples/Alley/art/Alley.blend --python-exit-code 1 -P examples/Alley/art/export.py
```

The generated textures are included. To regenerate the print, window and steam maps on Windows, run `python -X utf8 examples/Alley/art/prints.py` with Pillow, NumPy and Yu Gothic Bold installed. The curtain and lanterns share brush strokes from `art/lanterns.py`.

The two fans share a mesh. If a housing moves, update its pivot in `Program.cs` to match the corresponding Fan impeller object in Blender.

## Comparing renders

Capture the same shot or scripted push twice with the commands above, changing only the output name and the renderer under test.
Keep the GPU, graphics profile, seed, size, tick count and frame rate fixed.
With Python 3, NumPy, FFmpeg and ffprobe installed, run `python examples/Alley/compare.py before.mp4 after.mp4` or pass two PNGs.
The script reports average absolute RGB differences in 8-bit values and the worst frame (counting from one).
For recordings it also compares consecutive frame changes, so a constant colour offset cancels out.
These numbers locate changes for inspection, including animation and compression differences.
A lower value means closer to the baseline, which may itself contain flicker.

## Performance checks

The game export batches nearby meshes by distance, side of the street and height. Keep `keepMeshes` enabled in `content/alley.glb.cook.json` so lights can cull batches independently. The export simplifies bevels for the alley camera and reduces the circumference resolution of the two distant lanterns. Revisit those thresholds for a walk-through camera.

The cook rules exclude model-only graphs and images from standalone packaging. The models still use those sources at their configured resolutions. The two curtain surfaces and weather textures load directly at runtime.

For a repeatable comparison, run `dotnet run -c Release --project examples/Alley -- --seed 1 --ticks 300 --profile "$env:TEMP/Alley.txt" --frames 720` at the default resolution. Compare shadow triangles, CPU and GPU timings. Count unique objects referenced by the content manifest for packaged size, since the build directory also retains older versions.
