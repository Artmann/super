# Showroom

A bright car showroom, to show off physically based materials and lighting.
A red concept car turns slowly on a rubber-topped turntable with a brushed steel rim in the middle, and the camera drifts round it.
One after another, the car opens its left door, its rear clamshell, its right door, its front clamshell and its canopy, and shuts them again.

```
dotnet run -c Release --project examples/Showroom
```

![The car on its turntable with its canopy raised, and the chequer floor mirroring the room](../../docs/media/showroom.webp)

The walls and ceiling are white stucco, the pillars are dark granite tiles, the floor is polished marble in a grey and white chequer that mirrors the room, and frosted windows run down the west wall.
A lowered band of ceiling goes round the edge with a glowing strip along its inner face, and 45 downlights stand in a grid over the middle.
Behind the reception counter, the north wall is faced with oak slats.

## How it's built

Everything but the car is built in code from boxes, cylinders and planes.
The stage those stand on is a [scene file](../../docs/ecs.md#scenes-in-files), `content/scenes/stage.scene`: the sun and sky, the shadows, the baked space, the reflection capture and the look of the picture, so they can be tuned while the game runs.
The car is Unity Fan's CC0 concept car, in `assets/concept-car` (see [the assets README](../../assets/README.md#showroom)).
Its sidecar makes the paint a metallic one under a clearcoat, makes the glass see-through and lights the tail lights.
The paint is mostly metal, at 0.8, because a flat paint seen head-on shows little but its own colour, which made the nose look flat; metallic paint mirrors the hall in red and keeps the curves showing from every side.
The car comes with a rig and a clip for each part that opens, so it's drawn with `Animated`, and its controller has one action per part over a still `Parked` state.
The game plays the next part every 13 seconds, by the clock, so a shot at a given `--ticks` always catches the same part.
The marble floor, the stucco, the granite, the oak and the turntable's rubber top are photographed PBR textures from Poly Haven.
The brushed steel of the turntable's rim is a grain made for this example; the glass and the trim are plain surface values.

| File | What's in it |
| --- | --- |
| `Plan.cs` | Where everything stands, in metres |
| `Hall.cs` | The floor, walls, windows, ceiling, pillars and counter |
| `ShowroomGame.cs` | The downlights, the turntable, the car and the camera |
| `content/scenes/stage.scene` | The sun and sky, the shadows, the bake, the reflection capture and the finish |
| `content/textures` | The floor, stucco, granite, oak, rubber and steel textures |

## The textures

These Poly Haven textures, all CC0, are in `content/textures`:

| Saved as | Poly Haven texture |
| --- | --- |
| `floor.jpg`, `floor-normal.jpg`, `floor-surface.png` | [floor_tiles_06](https://polyhaven.com/a/floor_tiles_06) at 2k |
| `stucco.jpg`, `stucco-normal.jpg`, `stucco-surface.png` | [white_stucco](https://polyhaven.com/a/white_stucco) at 2k, scaled to 1k |
| `granite.jpg`, `granite-normal.jpg`, `granite-surface.png` | [granite_tile](https://polyhaven.com/a/granite_tile) at 2k |
| `oak.jpg`, `oak-normal.jpg`, `oak-surface.png` | [oak_veneer_01](https://polyhaven.com/a/oak_veneer_01) at 1k |
| `turntable.jpg`, `turntable-normal.jpg`, `turntable-surface.png` | [rubberized_track](https://polyhaven.com/a/rubberized_track) at 1k |

The `-normal.jpg` is the OpenGL normal map, and every `-surface.png` is 1k, with roughness in green, no metal and full opacity.
The code sets each texture's width in metres from Poly Haven's real size, except the floor, which is drawn at 4.8 m so its tiles are 1.2 m and line up with the hall.

The rubber was red, and was made a dark grey, with its roughness taken down a little so it isn't dead flat:

```
ffmpeg -i rubberized_track_diff_1k.jpg -vf "hue=s=0,lutrgb=r='val*0.74':g='val*0.75':b='val*0.8'" -q:v 3 turntable.jpg
ffmpeg -i rubberized_track_rough_1k.jpg -vf "format=gray,geq=r=0:g='p(X,Y)*0.85':b=0:a=255,format=rgba" turntable-surface.png
```

The steel's `steel-normal.jpg` and `steel-surface.png` were made from noise stretched sideways into fine streaks.
The surface map has full metal in red and roughness about 0.36 in green, and the normal map tilts across the streaks.
A cylinder's textures wrap round its side, so the grain runs round the rim:

```
ffmpeg -f lavfi -i "color=c=gray:s=1024x1024" -vf "noise=alls=100:allf=u,format=gray" -frames:v 1 noise.png
ffmpeg -i noise.png -vf "scale=24:1024:flags=area,scale=1024:1024:flags=bicubic,normalize=blackpt=black:whitept=white,format=rgb24" streaks.png
ffmpeg -i streaks.png -vf "format=rgba,geq=r=255:g='92+(g(X,Y)-128)*0.3':b=0:a=255" steel-surface.png
ffmpeg -i streaks.png -vf "geq=r=128:g='clip(128+(g(X,Y-1)-g(X,Y+1))*0.3,0,255)':b=255" -q:v 3 steel-normal.jpg
```

The colours were made lighter to suit a bright showroom.
The floor's marble was made a cool, light grey:

```
ffmpeg -i floor_tiles_06_diff_2k.jpg -vf "hue=s=0.3,lutrgb=r='clip(50+val*1.1,0,255)':g='clip(52+val*1.1,0,255)':b='clip(58+val*1.1,0,255)'" -q:v 3 floor.jpg
```

The stucco is white already, so it only lost most of its colour cast, and its normal map was shrunk to match:

```
ffmpeg -i white_stucco_diff_2k.jpg -vf "scale=1024:1024:flags=area,hue=s=0.2" -q:v 3 stucco.jpg
ffmpeg -i white_stucco_nor_gl_2k.jpg -vf "scale=1024:1024:flags=area" -q:v 3 stucco-normal.jpg
```

The granite kept its size, since the pillars are seen up close, and lost a little of its colour:

```
ffmpeg -i granite_tile_diff_2k.jpg -vf "hue=s=0.3" -q:v 3 granite.jpg
ffmpeg -i granite_tile_nor_gl_2k.jpg -q:v 3 granite-normal.jpg
```

The granite is honed, so its roughness was taken down to about 0.33 for a soft sheen:

```
ffmpeg -i granite_tile_rough_2k.jpg -vf "scale=1024:1024,format=gray,geq=r=0:g='p(X,Y)*0.6':b=0:a=255,format=rgba" granite-surface.png
```

The floor is polished, so its roughness was scaled down until it mirrors the room:

```
ffmpeg -i floor_tiles_06_rough_2k.jpg -vf "scale=1024:1024,format=gray,geq=r=0:g='6+p(X,Y)*0.1':b=0:a=255,format=rgba" floor-surface.png
```

The stucco and oak keep their roughness as it is, with `g='p(X,Y)'`.
`content/cook.json` cooks the `-normal` files as normal maps and the `-surface` files as linear data.
See [CREDITS.md](../../CREDITS.md) for who made what.

## The lighting

The hall is static and [baked](../../docs/rendering.md#baked-lighting), so the light on its walls is soft and clean.
The bake ships with the example in `content/lighting/showroom.lightbake`.
After changing the hall or its lights, bake it again and rebuild:

```
dotnet run -c Release --project examples/Showroom -- --bake --bake-quality final
dotnet build -c Release examples/Showroom
```

A bake that no longer matches the hall says so on start, and the hall is lit live until it's baked again.

The downlights over the car are Mixed, so they stay live on the paint and the turning car casts their shadows.
The rest are Baked: they look the same on the walls and floor, and there are far too many for the bake's four shadow channels.
The car takes its light from the bake's probes, and a reflection probe boxed to the room puts it in the paint.
