# Banners

Three things made of [cloth](../../docs/physics.md#cloth) in a closed, light grey room lit from the ceiling, in a gusty wind, each hung a different way, so you can see how the cloth moves and how it looks.

On the left a galvanised drying rack, modelled realistically with rusty metal, holds a terry towel thrown over its two top rails and a linen sheet pegged by its corners.
In the middle a torn wine-red wool banner with a pointed tail hangs from three iron rings on a carved wooden post.
It has more cloth across than between the rings, so its top scallops between them, and its holes and ragged hem are cut out where its painted colour is clear.
On the right a canvas hammock is sewn on all round, to the spreader bars between two carved posts and to a rope down each side that moves with the canvas.
It is gathered across, so the canvas falls between the side ropes in the middle.

![A drying rack with a towel and a sheet, a torn red and gold banner on three rings of a wooden post, and a blue hammock between two posts, in a light grey room](../../docs/media/banners.webp)

```
dotnet run -c Release --project examples/Banners
dotnet test tests/Banners.Tests -c Release
```

Two sliders in the top left corner set the wind's strength and direction, and W calms it and lets it blow again.
For screenshots, `--script calm` calms it from the start.

| File | What's in it |
| --- | --- |
| `BannersGame.cs` | The room, the rack, the post, the hammock and their cloth |
| `WindControls.cs` | The wind, its two sliders and the calm that W toggles |
| `Program.cs` | Starts the game with physics |
| `content/` | The models and textures the cooker cooks |
| `art/` | The Blender scripts that build the models and paint the cloth |

The models were made in Blender by the scripts in `art/`, which also carve grain, cracks and dents into the wood.
The rack's rusty metal comes from Poly Haven's `rusty_metal_04`, and the towel and sheet from `terry_cloth` and `rough_linen`, all CC0.
The banner's emblem is our own.
