# Banners

Three things made of [cloth](../../docs/physics.md#cloth) in a closed, light grey room lit from the ceiling, in a gusty wind, each hung a different way, so you can see how the cloth moves and how it looks.

On the left a galvanised drying rack, modelled realistically with rusty metal, holds a terry towel pegged along its top and a linen sheet pegged by its corners.
In the middle a torn wine-red wool banner with a pointed tail hangs from three iron rings on a carved wooden post.
It has more cloth across than between the rings, so its top scallops between them, and its holes and ragged hem are cut out where its painted colour is clear.
On the right a canvas hammock is sewn on all round, to the spreader bars between two carved posts and to a rope down each side that moves with the canvas.
It is gathered across, so the canvas falls between the side ropes in the middle.
Wooden stairs climb the right wall to a landing.

![A drying rack with a towel and a sheet, a torn red and gold banner on three rings of a wooden post, and a blue hammock between two posts, in a light grey room, with tennis balls flying past the banner](../../docs/media/banners.webp)

```
dotnet run -c Release --project examples/Banners
dotnet test tests/Banners.Tests -c Release
```

You walk round the room in first person.
Click in the room to take the mouse, move it to look round, and press Esc to give it back for the sliders.
WASD walks, Space jumps, and a left click throws a tennis ball where you look, a little upwards so it flies in an arc.
The balls bounce off the walls and push the cloth aside, though a fast one can slip through.
You walk up the stairs, and slide along a wall you walk into at an angle.

The stairs, rack, post and hammock are solid in their [models' own shapes](../../docs/physics.md#model-shapes), cooked beside them.
A ray from your eyes finds the one you look at, and a label at the bottom says which it is and how far away, so you can check that you see between the posts of the stairs' rail.
Throwing sweeps a ball from your eyes to your hand, so one thrown close to a wall doesn't start inside it.
The cloth hangs on simpler shapes, boxes and capsules on a layer of their own.

Two sliders in the top left corner set the wind's strength and direction, and C calms it and lets it blow again.
For screenshots, `--script calm` calms it from the start, `--script throw` throws four balls at the banner just before tick 300, and `--script climb` walks up the stairs.

| File | What's in it |
| --- | --- |
| `BannersGame.cs` | The room, the rack, the post, the hammock, their cloth and the stairs |
| `Player.cs` | Walking in first person, naming what you look at and throwing tennis balls |
| `WindControls.cs` | The wind, its two sliders and the calm that C toggles |
| `Program.cs` | Starts the game with physics |
| `content/` | The models and textures the cooker cooks |
| `art/` | The Blender scripts that build the models and paint the cloth, and `tennis_ball.py`, which paints the ball |

The models were made in Blender by the scripts in `art/`, which also carve grain, cracks and dents into the wood.
The rack's rusty metal comes from Poly Haven's `rusty_metal_04`, and the towel and sheet from `terry_cloth` and `rough_linen`, all CC0.
The banner's emblem is our own.
