# Shared assets

The source models for the examples live here.
Archer, Cannonball, Crypt, Fox, Reef, Showroom and Troupe list this folder as a content root, so their build cooks whatever is in it (see [Content](../docs/content.md) and [Rendering](../docs/rendering.md#models)).

`cook.json` says what isn't cooked, and one `<file>.cook.json` sidecar beside each model sets its size, fixes its materials and lists its animations or parts.
A game names a model by its path in this folder, such as `fox/fox.glb`.

The Fox, the Reef's fish and corals, the Showroom's car, the Troupe's characters and animations, and the Poly Haven plants, rocks and props are in git, under CC0 or CC BY (see [CREDITS.md](../CREDITS.md)).
They were made smaller to fit in git:

- The JPEGs are saved again at about quality 90, a third of their download size, and look the same.
- The tuna's 4K PNGs are 1K JPEGs, its eyes 256 pixels, and the soft corals' PNGs are JPEGs, so their sidecars name the `.jpg` files.
- The Poly Haven sets keep only the pieces their sidecars pick, so `#a` and `#b` are the whole of the dandelions, for example.
  Download the set again to use another piece.

The Mixamo characters and their animations, the Adventurer and the Ford GT stay out of git, because their licences don't let us share them, or because of their size.
Download them and save them under the names below.
A missing model only gives a warning when the examples build.

A `cook.json` in a subfolder is ignored by git, so local exclusions stay local, such as a `{ "rules": [{ "match": "**", "cook": false }] }` in a folder of models you've downloaded but no example uses.

See [CREDITS.md](../CREDITS.md) for who made what.

## Fox

`fox/fox.glb` is the Khronos [Fox.glb](https://github.com/KhronosGroup/glTF-Sample-Assets/tree/main/Models/Fox).

## Troupe

These are all CC0 and in git:

| Saved as | Source |
| --- | --- |
| `ual/ual.glb` | `UAL1_Standard.glb` from the `Unreal-Godot` folder of Quaternius' [Universal Animation Library](https://quaternius.com/packs/universalanimationlibrary.html), Standard set: a mannequin and 43 clips |
| `knight/knight.glb` | `Characters/gltf/Knight.glb` from the [KayKit Character Pack: Adventurers](https://github.com/KayKit-Game-Assets/KayKit-Character-Pack-Adventures-1.0) |
| `xcvg/person.fbx` | `person_animated.fbx` from XCVG's [rigged and animated humanoid](https://opengameart.org/content/rigged-and-animated-humanoid) |

The knight's and the person's sidecars list `../ual/ual.glb`, so the cook retargets the library's clips onto them as `ual/Walk_Loop` and the rest; see [Clips from another skeleton](../docs/animation.md#clips-from-another-skeleton).

## Reef

These come from Sketchfab, each with its textures in its own folder:

| Saved as | Sketchfab model |
| --- | --- |
| `reef/tuna/tuna.fbx` | ["Tuna Fish"](https://skfb.ly/ovCAZ), the FBX, with its textures beside it |
| `reef/tilapia/tilapia.glb` | ["Tillapia Buttikoferi fish"](https://skfb.ly/XLqG) |
| `reef/coral/coral.glb` | ["coral"](https://skfb.ly/6TRUD) |
| `reef/softcoral/softcoral.fbx` | ["Soft Coral Set"](https://skfb.ly/oWStC), the FBX, with its textures beside it |

## Archer

### Erika

Download "Erika Archer With Bow Arrow" from [Mixamo](https://www.mixamo.com) as FBX with skin, and save it as `archer/erika.fbx`.
Download these animations without skin, from the Pro Longbow Pack unless noted, into `archer/animations`:

| File | Mixamo animation |
| --- | --- |
| `idle.fbx` | standing idle 01 |
| `look.fbx` | standing idle 02 looking |
| `walk.fbx` | standing walk forward |
| `run.fbx` | standing run forward |
| `runstop.fbx` | standing run forward stop |
| `draw.fbx` | standing draw arrow |
| `aim.fbx` | standing aim overdraw |
| `recoil.fbx` | standing aim recoil |
| `dodge.fbx` | standing dodge right |
| `dive.fbx` | standing dive forward |
| `fall.fbx` | fall a loop |
| `land.fbx` | fall a land to standing idle 01 |
| `jump.fbx` | jumping up, from the Action Adventure Pack |
| `cocky.fbx` | being cocky, from the Gestures Pack Basic |

The animations are cooked into Erika's model, not on their own.

### Plants and rocks

These are [Poly Haven](https://polyhaven.com/models) models as 1k glTF, each in its own folder under `props`, such as `props/fern_02/fern_02.gltf`, with the file names Poly Haven gives them:

| Model name | Poly Haven model |
| --- | --- |
| `props/dead_tree_trunk/dead_tree_trunk.gltf` | dead_tree_trunk |
| `props/tree_stump_01/tree_stump_01.gltf` | tree_stump_01 |
| `props/tree_stump_02/tree_stump_02_1k.gltf` | tree_stump_02 |
| `props/rock_moss_set_01/rock_moss_set_01_1k.gltf#a` and `#b` | rock_moss_set_01 |
| `props/dry_branches_medium_01/dry_branches_medium_01_1k.gltf` | dry_branches_medium_01 |
| `props/fern_02/fern_02.gltf` | fern_02 |
| `props/shrub_02/shrub_02.gltf` | shrub_02 |
| `props/nettle_plant/nettle_plant_1k.gltf` | nettle_plant |
| `props/grass_medium_01/grass_medium_01.gltf#tall` and `#large` | grass_medium_01 |
| `props/dandelion_01/dandelion_01_1k.gltf#a` and `#b` | dandelion_01 |
| `props/periwinkle_plant/periwinkle_plant_1k.gltf#a` and `#b` | periwinkle_plant |

Models that come in sets, like the rocks and the dandelions, are cooked in parts, and the sidecar's `parts` pick the pieces by node.

### Firs, the dummy and the arrow

`examples/Archer/models/build.py` builds these in Blender 4.3 or later.
The models it built are in git, with their textures saved again as JPEGs at quality 90, but its inputs aren't, because the fir sapling alone is 75 MB.
To build them again, download these inputs, which aren't cooked themselves:

- Poly Haven's fir_sapling_medium as 1k glTF, in `props/fir_sapling_medium`, for its twigs and bark.
- These Poly Haven textures at 1k, each unzipped into its own folder under `textures`, such as `textures/hessian_230/textures/hessian_230_diff_1k.jpg`: hessian_230, thatch_roof_angled and brown_planks_04.

Run it from the repository root, and it writes `firs.glb`, `dummy.glb` and `arrow.glb` to `archer-props`, along with the PNGs they use.
The next build cooks them:

```
blender -b --python examples/Archer/models/build.py
```

The three firs are parts of one file: `archer-props/firs.glb#tall`, `#broad` and `#young`.

The ground textures are the Archer example's own; see its [README](../examples/Archer/README.md#getting-the-assets).

## Cannonball

Download the character Ch20 from [Mixamo](https://www.mixamo.com) as FBX with skin, and save it as `cannonball/stuntman.fbx`.
Download these animations without skin into `cannonball/animations`:

| File | Mixamo animation |
| --- | --- |
| `idle.fbx` | idle, from the Locomotion Pack |
| `flail.fbx` | falling idle, from the Action Adventure Pack |
| `landing.fbx` | hard landing, from the Action Adventure Pack |
| `standup.fbx` | zombie stand up, from the Not So Scary Zombie Pack |
| `standup-front.fbx` | standing up, the one that starts lying face down |
| `rallying.fbx` | rallying, cooked in place so they don't step back |

The animations are cooked into the stuntman's model, not on their own.
The model must be cooked with its mesh, because the ragdoll fits its bodies to it.

## Crypt

These are [Poly Haven](https://polyhaven.com/models) models as 1k glTF, each in its own folder under `props`, with Poly Haven's file names:

| Model name | Poly Haven model |
| --- | --- |
| `props/gothic_statue/gothic_statue_1k.gltf` | gothic_statue |
| `props/treasure_chest/treasure_chest_1k.gltf` | treasure_chest |
| `props/wine_barrel_01/wine_barrel_01_1k.gltf` | wine_barrel_01 |
| `props/Lantern_01/Lantern_01_1k.gltf` | Lantern_01 |
| `props/brass_candleholders/brass_candleholders_1k.gltf#seven`, `#three` and `#one` | brass_candleholders |

The candleholders' sidecar makes their flames glow and splits the set into its three holders.
The lantern's makes its glass clear and lit from inside.

The stone textures are the Crypt example's own; see its [README](../examples/Crypt/README.md#the-assets).

## Showroom

The Showroom's car is `concept-car/concept-car.glb`, Unity Fan's [FREE Concept Car 004](https://sketchfab.com/unityfan777) under CC0, and it's in git.
It came as an FBX, and `concept-car/convert.py` turned it into the GLB in Blender 4.3, because the cooker reads material values only from glTF:

```
blender -b --factory-startup --python convert.py -- FC_04.fbx concept-car.glb
```

The script keeps the rig and the five clips that open the doors and panels, named `LeftDoor`, `Boot`, `RightDoor`, `Bonnet` and `Roof`, and drops the file's other takes.
It adds a still `Parked` clip of the car shut, taken from the first frame of a take, since the struts that hold the panels up don't rest straight.
It takes out the flat ground shadow under the car, which the renderer's shadows replace.
It also drops the tyres' sidewall normal map, because it spells out a real tyre maker's brand.

## Rendition sample

The sample views one cooked model at a time (see [src/Rendition/README.md](../src/Rendition/README.md#run)).

| Saved as | Model |
| --- | --- |
| `adventurer/adventurer.glb` | ["Adventurer"](https://sketchfab.com/3d-models/592c2f0cfaf4407bab3ef40dfc095eb1) by Otto Rossi |
| `ford-gt/ford-gt.fbx` | A Ford GT, with its PNG textures beside it. Its author isn't recorded yet |
