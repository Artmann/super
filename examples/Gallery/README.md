# Gallery

Plaster rooms along one corridor, to show how each kind of light adds to the picture.
They're lit by a sun, the sky, [light probes](../../docs/rendering.md#bounced-light), [reflection probes](../../docs/rendering.md#reflections) and point lights, and by a [bake](../../docs/rendering.md#baked-lighting) of all of them that ships with the example.
Keys 1, 2 and 3 switch between live lighting, the bake and direct light alone, so you can see what each adds.
L puts the chapel's lantern out and lights it again, and C dims the sky.
The reflection probes then take new pictures over the next few frames, without stopping the game.

```
dotnet run -c Release --project examples/Gallery
```

![The entrance hall, the colour room's bust, the bronze whale and the chapel](../../docs/media/gallery.webp)

The entrance hall has a long skylight, and a colonnade throws its shadows down a 42 m corridor, further than the sun's last shadow cascade reaches.
Off the corridor are four rooms:

- A colour room, with a red wall, a blue wall and a white floor, where sun from a high window falls on a marble bust on a plinth.
- A whale room, with a bronze whale under a skylight.
- A dark lamp room, with a strip of glowing floor panels, three hanging lamps with large soft lights, and a brass sphere rolling back and forth under them.
- A chapel, lit by a lantern swinging on its chain and a row of flickering candles on the altar.

At the end of the corridor a tinted glass screen closes off an open courtyard.

## How it's built

Everything except the two statues is built in code from boxes, cylinders and spheres.
The files split the work like this:

| File | What's in it |
| --- | --- |
| `Building.cs` | The building's shapes |
| `GalleryShapes.cs` | Spawns those shapes as entities |
| `PlasterNoise.cs` | The faint noise on the light-grey plaster |
| `GalleryPlan.cs` | Where the sun is, and where the openings, the statues and the lamps stand |
| `LampRoom.cs`, `Chapel.cs` | What moves in those rooms, spawned and moved each tick |
| `ReflectionProbes.cs` | One reflection probe for each room, the corridor and the courtyard, boxed to its walls |
| `Tour.cs` | The camera's tour |
| `GalleryCamera.cs` | Switching between the tour and flying the camera yourself, with Super's `FlyCamera` |
| `LiveChanges.cs` | The lantern and sky keys, and the scripts that press them |

The materials are flat and matte: light-grey plaster and a few strong colours.
The glowing discs and panels use a small surface shader, `Shaders/glow.frag`, because a `Surface` has no emissive colour of its own.
The glow doesn't light anything, and the point lights under the lamps do that.
Reflection probes run no surface shader, so the discs don't glow in them, though the light under each does.

The camera walks a slow, fixed tour, worked out from time alone, so the same tick always gives the same picture.
Press F to fly it yourself: W, A, S and D move, E and Q go up and down, and the mouse looks around.
Press F again to go back to the tour.

## Baked lighting

The Gallery is a baked space named `gallery`, over the same box as its light probes.
The building's boxes, cylinders and spheres are entities with `Static`, so they get lightmap UVs.
The statues, the rolling sphere, the lantern and the candles stay dynamic.
Its bake is `content/lighting/gallery.lightbake`, made at the final quality.

![The Gallery from above, before and after baking](../../docs/media/gallery-baked-before-after.webp)

![The colour room before and after baking](../../docs/media/gallery-colour-room-baked.webp)

The current lighting shows in the bottom-left corner.
The keys switch between:

| Key | Lighting | What's on |
| --- | --- | --- |
| 1 | Live lighting | Every light live, and bounced light from the live light probes, as if nothing were baked (`Graphics.Baking.BakedLighting` off) |
| 2 | Baked lighting | The bake: lightmaps on the building and its probes for everything else. The default |
| 3 | Direct light only | No bake and no bounced light (`BakedLighting` and `LightProbes` off) |

The keys and their panel come from `examples/Shared/LightingSwitch.cs`, which Hamlet shares.

Each light has the mode that suits it:

| Light | Mode | Shadows |
| --- | --- | --- |
| Sun through the skylight | Mixed | Real-time cascades, and the bake's mask past the last one |
| Lamp room, lamps 1 and 2 | Mixed | Real-time, so the sphere shades the floor, and the bake's mask for the building |
| Lamp room, lamp 3 | Baked | Soft and baked, so the rolling sphere casts none from it |
| Chapel lantern, which swings | Mixed | Real-time. It moves, so it's never baked, and if you make it `Baked` the bake logs it as moving |
| Chapel candles, which flicker | Mixed | No shadow tiles. The first three have the bake's mask, and the other four have no shadows |

The bake's shadow mask has four channels, and the sun takes one.
Lights whose ranges don't overlap can share a channel, so the chapel's candles reuse the lamps' channels.
The seven candles sit close together and overlap each other, so only the first three find a channel.
The bake reports the other four, and they light the altar with no shadows at all.

The glow pieces are static too.
Their surface shader is part of the bake's identity, hashed from `shaders/glow.frag.spv` beside the program.

### Rebaking

Bake again after changing the building, a light, the sky or the light modes:

```
dotnet run -c Release --project examples/Gallery -- --bake
dotnet run -c Release --project examples/Gallery -- --bake-check
```

`--bake` writes `content/lighting/gallery.lightbake` and prints a report, including the lights that found no shadow mask channel.
`--bake-check` builds first, so it reads the new bake, and prints `fresh`.
A stale bake isn't drawn: the Gallery is lit live, as with key 1, and the log says what changed.
`--bake-quality preview` is much quicker but looks blotchy.

## Shots

Each room's hold is halfway through at these ticks, which make repeatable shots:

| Room | `--ticks` |
| --- | --- |
| Overview from above | 150 |
| Entrance hall | 660 |
| Colour room | 1065 |
| Whale room | 1515 |
| Lamp room | 1965 |
| Chapel | 2415 |
| Courtyard, through the glass | 2820 |

```
dotnet run -c Release --project examples/Gallery -- --seed 1 --ticks 1065 --size 1280x720 --screenshot colour.png
```

Two scripts press a key 30 frames into a profile from a room's tick, to measure the reflection probes catching up during play.
`dim` dims the sky in the colour room, which photographs every probe again, and `lantern` puts the chapel's lantern out.

```
dotnet run -c Release --project examples/Gallery -- --seed 1 --script dim --ticks 1065 --frames 120 --profile dim.txt
dotnet run -c Release --project examples/Gallery -- --seed 1 --script lantern --ticks 2415 --frames 120 --profile lantern.txt
```

## Models

The marble bust and the bronze whale are Poly Haven models, kept in `content/models` with their textures, at their real sizes of about 0.5 m and 1.1 m.
See [CREDITS.md](../../CREDITS.md).
