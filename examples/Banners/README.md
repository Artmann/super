# Banners

Three things made of [cloth](../../docs/physics.md#cloth) on a plain grey floor in a gusty wind, each hung a different way, so you can see how the cloth moves and how it looks.

On the left a galvanised drying rack, modelled realistically with rusty metal, holds a terry towel thrown over its two top rails and a linen sheet pegged by its corners.
In the middle a thick wool banner with a pointed tail hangs by its top edge from a hand-cut wooden post.
On the right a canvas hammock is sewn on at both ends to the spreader bars between two stylized posts, with a rope down each side that moves with the canvas.

![A drying rack with a towel and a sheet, a red banner on a wooden post and a blue hammock between two posts, on a grey floor](../../docs/media/banners.webp)

```
dotnet run -c Release --project examples/Banners
dotnet test tests/Banners.Tests -c Release
```

W calms the wind and lets it blow again.
For screenshots, `--script calm` calms it from the start.

| File | What's in it |
| --- | --- |
| `BannersGame.cs` | The floor, the rack, the post, the hammock, their cloth and the wind |
| `Program.cs` | Starts the game with physics |
| `content/` | The models and textures the cooker cooks |
| `art/` | The Blender scripts that build the models and paint the cloth |

The models were made in Blender by the scripts in `art/`.
The rack's rusty metal comes from Poly Haven's `rusty_metal_04`, and the towel and sheet from `terry_cloth` and `rough_linen`, all CC0.
The banner's emblem is our own.
