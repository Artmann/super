# The Clearing

A 17-second film made in Super.
Erika, an archer, shoots a straw dummy, dodges, runs and leaps onto a boulder, shoots another in slow motion, dives off and puts two arrows in a third.
The whole thing is one [cutscene](../../docs/cutscenes.md): `Film.cs` is the storyboard, and the game only moves her, the arrows and the dummies.
R plays it again.

The look is a forest clearing in golden-hour light.
A low warm sun comes from the side, with a soft warm fill and a blue sky overhead, and a dark wall of firs stands round a bright meadow under a gentle grade.
Auto exposure follows the film from wide shots to close-ups, a little under the meter to keep the evening mood.
The second shot [pulls focus](../../docs/cutscenes.md#focus) from Erika to the dummy as she draws.
The sprint for the boulder [opens the shutter](../../docs/cutscenes.md#motion-blur) to 360 degrees, so the meadow smears past as the camera pans with her, and the fast cuts at the end close it to 90 for a crisp, jittery look.

```
dotnet run -c Release --project examples/Archer
dotnet run -c Release --project examples/Archer -- --record out/clearing.mp4 --seconds 18
```

| File | What's in it |
| --- | --- |
| `Film.cs` | Every shot and every moment, in seconds from the start, played on an `IArcherStage`, which `ArcherGame` is |
| `ArcherGame.cs` | Loading, the sky and light and the grade, and the entities for her, the dummies and the arrows |
| `Erika.cs` | Where she stands, root motion, leaps and drops |
| `Targets.cs` | The dummies and the arrows |
| `Clearing.cs` | The ground, the boulder, the forest, the scattered plants and the breeze that sways them |
| `Pond.cs` | The pond: its hollow in the ground, the finer ground round it that keeps the shoreline round, and its water |
| `Shaders/clearing.frag` | The ground's surface shader, blending grass, forest floor and leaves, with a wet mud bank round the pond |
| `Shaders/pond.frag`, `pond.surface.vert` | The pond's water: the vertex part lifts it into a slow swell, and the fragment part tilts the light to match, adds wind ripples in gusts and shows the bed in the shallows. The swell and the depth come from `pond_waves.glsl` |
| `models/build.py` | Builds the firs, the dummy and the arrow in Blender |

## Getting the assets

Erika, the plants, the rocks, the firs, the dummy and the arrow come from the shared `assets` folder, which the build cooks.
All of them are in git but Erika and her animations, whose Mixamo licence doesn't let us share the files.
[assets/README.md](../../assets/README.md#archer) says where to download her and the name to save her under.
It also explains `models/build.py`, which builds the firs, the dummy and the arrow in Blender.

### The ground

The ground is these Poly Haven textures at 1k, their diffuse JPEG and OpenGL normal map, in `content/textures` inside this folder:

| Saved as | Poly Haven texture |
| --- | --- |
| `grass-ground.jpg`, `grass-ground-normal.jpg` | [grass_ground](https://polyhaven.com/a/grass_ground) |
| `forest-floor.jpg`, `forest-floor-normal.jpg` | [forrest_ground_03](https://polyhaven.com/a/forrest_ground_03) |
| `leaves.jpg`, `leaves-normal.jpg` | [forest_leaves_04](https://polyhaven.com/a/forest_leaves_04) |

The three share one texture array, so they must be the same size.
`content/cook.json` cooks the `-normal` files as normal maps.

See [CREDITS.md](../../CREDITS.md) for who made what.
