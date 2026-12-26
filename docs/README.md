# Super documentation

Each page covers one part of Super, with examples.
Everything works today, except code marked as planned.

## Start here

| Page | What it covers |
| --- | --- |
| [Getting started](getting-started.md) | Requirements, a first game, the game loop and where your code goes |
| [Guides](guides/README.md) | Build a whole game step by step: a tower defense and a 3D platformer |
| [Working with coding agents](agents.md) | How an agent builds, runs, tests and sees a Super game |

## Making a game

| Page | What it covers |
| --- | --- |
| [The world](ecs.md) | Entities and components, queries, scenes in code and in JSON files, systems and entities that belong to a state |
| [Cameras and clicking](cameras.md) | Cameras, the camera helpers and clicking on things |
| [Input](input.md) | Actions, bindings and reading keys, the mouse and gamepads |
| [Game states](states.md) | Menus, levels and loading screens with `States<T>` |
| [Interfaces](interfaces.md) | Menus, HUDs and controls with `Super.Ui` |
| [JSON content](content.md) | Game data in JSON, cooking and shipping content |
| [Random numbers](random.md) | Seeded random numbers with `GameRandom` |
| [Audio](audio.md) | Sounds, music, channel volumes and ambiences |
| [Physics](physics.md) | Bodies that fall and collide, characters, triggers and rays |
| [Grids](grids.md) | Square and hex grids for building, tiles and tactics maps |
| [User data](user-data.md) | Settings and progress kept per player |
| [Saved games](saves.md) | Slots of JSON for the game's saved games |

## Looks and motion

| Page | What it covers |
| --- | --- |
| [Rendering](rendering.md) | Graphics settings, lights, shadows, the sky, water, post-processing, models and surface shaders |
| [Material graphs](materials.md) | Materials written in C# from noises, tiles and filters, cooked into textures |
| [Drawing by hand](views.md) | `Draw` for what isn't an entity, particles, decals and fog volumes |
| [Animation](animation.md) | Rigged models, clips, blends, masks, root motion and joints |
| [Tweens and curves](tweens.md) | Easings, curves and tweens |
| [Splines](splines.md) | Paths for rails, roads and patrols, and meshes along them |
| [Cutscenes](cutscenes.md) | Shots, moments, slow motion and the `Director` |
| [Transitions](transitions.md) | Fades, dissolves, wipes, irises and camera blends |
| [Split screen](split-screen.md) | A second camera beside the game's own, sliding in and out |
| [Inner games](inner-games.md) | A second game running inside yours, drawn into a picture for the interface or a surface |

## Running, testing and shipping

| Page | What it covers |
| --- | --- |
| [Testing](testing.md) | Headless runs, seeds, invariants, played input and checking the screen |
| [The command line](command-line.md) | Screenshots, videos, scripted input, the cook tool and capturing from code |
| [Change code while the game runs](hot-reload.md) | Hot reload with `dotnet watch` |
| [Debug drawing](debugging.md) | Lines, shapes and labels drawn into the world, and `--debug` |
| [Looking inside a running game](game-link.md) | `--link`: its log, entities and components for another program, which can also pause and step it |
| [Profiling](profiling.md) | `--profile` and reading its report |
| [Playing in a browser](web.md) | Publishing a game for the web and what works there so far |
| [What's not here yet](roadmap.md) | Known gaps, so you can plan around them |

## Background reading

- [design.md](design.md) records why the engine and renderer are built the way they are, with one file per area in [design/](design/).
- [The Rendition README](../src/Rendition/README.md) covers using the renderer on its own.
