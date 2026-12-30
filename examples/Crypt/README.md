# Crypt

A stone hall lit only by fire and two beams, with about 150 lights a frame.
Four torches cast shadows, five brass candelabras stand on the altar, 126 loose candles sit on the floor, a lantern swings over a chest, and a cold beam falls from a grate.
The air is faintly dusty, a [volumetric fog](../../docs/rendering.md#volumetric-fog) of 0.008, so the torches glow in it.

```
dotnet run -c Release --project examples/Crypt
```

![The Crypt example](../../docs/media/crypt.webp)

## Where things are placed

The crypt is half code and half [scene file](../../docs/ecs.md#scenes-in-files).
`content/scenes/crypt.scene` places what a level designer would move: the camera, the four torches, the barrels, the chest, the statue, the altar's glow and the cold beam.
A torch is `content/prefabs/props/torch.prefab`, placed four times: its bracket, its cup, its light and its `Flicker`.
The two on the left wall lean the other way and each torch flickers at its own beat, which the placing entity writes over the torch's own values.
A torch in the file only says it burns, with a `torchFire` component of the game's own; the game adds the flame's particles, which are written in code.
`CryptGame.cs` makes the rest: the stone, which is built from shapes, the candelabras' flames, the loose candles scattered at random, and the lantern that swings.

## The assets

Everything the Crypt uses is in git.
The statue, the chest, the barrels, the lantern and the candelabras come from the shared `assets` folder, which the build cooks.
[assets/README.md](../../assets/README.md#crypt) says where each one comes from.

The stone is this example's own, these Poly Haven textures in `content/textures` inside this folder:

| Saved as | Poly Haven texture |
| --- | --- |
| `floor.jpg`, `floor-normal.jpg`, `floor-surface.png` | [monastery_stone_floor](https://polyhaven.com/a/monastery_stone_floor) at 2k |
| `wall.jpg`, `wall-normal.jpg`, `wall-surface.png` | [old_stone_wall](https://polyhaven.com/a/old_stone_wall) at 2k |
| `blocks.jpg`, `blocks-normal.jpg`, `blocks-surface.png` | [large_sandstone_blocks](https://polyhaven.com/a/large_sandstone_blocks) at 1k |

The `.jpg` is the diffuse JPEG and `-normal.jpg` the OpenGL normal map, both saved again at about quality 90 to fit in git.
The `-surface.png` is the roughness map, put into the green channel with no metal and full opacity, at 1k for every stone:

```
ffmpeg -i floor-rough.jpg -vf "format=gray,geq=r=0:g='p(X,Y)':b=0:a=255,format=rgba" floor-surface.png
```

`content/cook.json` cooks the `-normal` files as normal maps and the `-surface` files as linear data.

See [CREDITS.md](../../CREDITS.md) for who made what.

## Baked lighting

The hall is a baked space named `crypt`, in a box a little larger than the walls and the vault, with probes 0.8 m apart.
Everything that stands still is an entity with `Static`: the floor, walls, vault, pillars, altar, statue, chest, barrels, candelabras, the loose candles and the torches' sticks.
The shapes made in code are made static too, so they get lightmap UVs.
The lantern and its chain swing, so they stay dynamic, and the probes light them as they move.
The bake is `content/lighting/crypt.lightbake`, at the default 20 texels a metre.

![The Crypt by the right torch, lit live (left) and with its bake (right): the wall and pillar beside the torch are a little dimmer in the bake, and the two look nearly the same otherwise](../../docs/media/crypt-baked-before-after.webp)

The two look nearly the same.
What the bake gains is cost, because the bounced light is no longer traced every frame.

The fire stays real-time and flickers, so each flame is a `Mixed` light.
A `Baked` light is drawn from the lightmap alone and can't flicker, and a `Realtime` one would lose the bounce:

| Light | Mode | Why | Shadows |
| --- | --- | --- | --- |
| The four torches | Mixed | They flicker, so the flame must stay live, and the bake adds the bounce | Real-time shadow tiles, and the bake's mask for the rest of the hall |
| Grate beam | Mixed | It's steady and could be `Baked`, but its beam is narrow, and a lightmap at 20 texels a metre would blur the edge that real-time shadows keep sharp | Real-time shadow tiles |
| Altar glow and the altar's candelabra flames | Mixed | They're fire and flicker like the torches | The glow has real-time tiles, and the 15 flames have none |
| Loose candles | Mixed | They're fire and flicker | None, so they light the floor with no shadows |
| Lantern spot and flame | Mixed | They swing, so the bake can't hold their light | Real-time, and the bake leaves them out and logs it |

The bake's shadow mask has four channels, and the four torches take them.
Every other `Mixed` light gets no channel, and the bake lists those 143 lights by their entity ids.
They keep their real-time shadows, or have none.

### Rebaking

Bake again after changing the hall, a light, the sky or the light modes:

```
dotnet run -c Release --project examples/Crypt -- --bake
dotnet run -c Release --project examples/Crypt -- --bake-check
```

`--bake-check` prints `fresh` and exits 0 when the bake matches the hall.
A stale bake isn't drawn, and the hall is lit live instead.
