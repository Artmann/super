# Looking inside a running game

A script, a tool or a coding agent can look inside a game while it plays: what it prints, which entities there are and what their components hold.
It can also pause the game, step it a tick at a time, change a component's values, take in scenes that were just saved, hold an entity still and take the whole world away as a scene file.
Start the game with `--link` and a path, and it listens there for another program on the same machine:

```
dotnet run --project MyGame -- --link /tmp/my-game
```

The path is a file the game makes, a Unix domain socket, which Windows 10 and later have too.
Nothing is opened on the network.
There must be no other file at the path, the folder must be there, and the whole path can be at most about 100 letters.
The game takes the file away when it ends.
One that was killed, as with Ctrl+C, leaves it behind, and the next game at that path takes it over.
Games that run at the same time each need a path of their own.

Both sides send lines of text, so a few lines of Python are enough:

```python
import socket

game = socket.socket(socket.AF_UNIX)
game.connect("/tmp/my-game")
game.sendall(b"pause\nwatch entities\n")
for line in game.makefile(encoding="utf-8"):
    print(line, end="")
```

```
super-link 1
game "My game" 60
playing
paused
ok 1
ok 2
spawn #0.0 yard "big door" opened
spawn #1.0
set #0.0 transform {"position":[1,2,3],"rotation":[0,90,0],"scale":2}
set #1.0 health {"amount":4}
tick 312
```

Python has `AF_UNIX` on macOS and Linux, and .NET and Node have such sockets on Windows too.

## Who may call

The link works in a game with content that's run from source and plays in a window.
The build writes `content.dev.json` beside such a game and never publishes it, so a published game stops at `--link` with a message, whoever starts it.

On macOS and Linux only the user who started the game can open the file.
On Windows the rights of the folder it's in decide, so put it in a folder of the user's own, such as the one in `%TEMP%`.

One program is on the link at a time.
A second is told `refused 0 "Another program is on this game's link."` and let go.

Keep your side of the line open for as long as you want to be told things.
A program that closes only its sending side still gets the answers to what it asked, and the entities once if it asked for those, and then the game hangs up.

## What to ask

| Line | What it does |
| --- | --- |
| `watch log` | Sends what the game prints from now on |
| `watch entities` | Sends every entity with its components, and from then on what changes. Asking again says `destroy` for every entity it told of before, and sends everything again |
| `unwatch log`, `unwatch entities` | Stops that |
| `pause` | Stops the game's ticks. It still draws, and its sounds wait |
| `step`, `step 10` | Plays one tick, or as many as it says, up to 10,000, and stays paused after them |
| `resume` | Has the game go on |
| `set #12.0 health {"amount":4}` | Changes a component's values, or gives the entity that component. See [Changing a component](#changing-a-component) |
| `files {"scenes/yard.scene":"…"}` | Takes in scenes and prefabs as they were just saved. See [Sending scenes that were saved](#sending-scenes-that-were-saved) |
| `hold #12.0`, `release #12.0` | Has physics leave an entity alone, and lets go of it again. See [Holding an entity](#holding-an-entity) |
| `capture`, `capture #12.0` | Sends the game's entities, or one with what's under it, as a scene file. See [Taking the world away as a scene](#taking-the-world-away-as-a-scene) |

Every request is answered with `ok` or with `refused` and why, and with its number: 1 for the first line sent, 2 for the next.
The game does what's asked between two frames, and all that came in at once in one go, unless it takes long: then the rest waits for the next frame.
After an `ok` to `watch entities` or `unwatch entities`, nothing more comes of what was watched before it.

When an error stopped the game and it waits for a change to its code, as with hot reload, `step` is refused and says so.

## Changing a component

`set` takes an entity, a component's name and its fields as JSON:

```
set #12.0 health {"amount":4}
set #12.0 transform {"position":[0,1,0]}
set #12.0 parent {"value":"#3.0"}
```

Only the fields that are there change, also those inside another field's struct.
A list, a text or any other object is replaced as a whole.
The game uses the new value from its next tick, and a program that watches the entities is told of it at once, also while the game is paused.
Nothing is saved: the change is gone with the entity, or as soon as the game's own code sets the value.

Values are written as in a [scene file](ecs.md#scenes-in-files) and checked by the same rules, so an angle is in degrees and a `[Range]` holds.
Only entities are named as everywhere on the link, such as `#3.0`.
What doesn't fit is refused and changes nothing:

```
refused 4 "health.amount must be a whole number"
```

An entity that doesn't have the component gets it, with the defaults for what the line leaves out, if it's one that scene files can write.
Any other component can only be changed on an entity that has it.

Some fields that the link shows are refused, as a file has no such field: a value the component keeps to itself.
A parent is set by its entity here, as `{"value":"#3.0"}`, though a scene file shows it by where the entity sits.
A component that has one still takes its other fields, and that one stays as it is.

## Sending scenes that were saved

A game run from source takes in a [scene file](ecs.md#scenes-in-files) that's saved, but only once it's cooked, and not while it's paused.
A program that writes such files can send the game their text as well, and then the change is there at once:

```
files {"scenes/yard.scene":"{ \"entities\": { … } }","prefabs/torch.prefab":"…"}
```

Each file goes by its path in the content folder, with its whole text.
The game changes what's in the world as it does [when a file is saved](ecs.md#scenes-in-files): only what the file changed is touched.
Send files that belong together in one line, such as a new prefab and the scene that places it.
With a mistake in any of them the answer is `refused` with what's wrong, and the game keeps all of them as they were.
A model or a texture that isn't cooked yet is such a mistake.

Save the files too, as the game doesn't.
Until they're cooked, the game goes by what was sent last, and a cook of an older text changes nothing.
When something else saves the file in the meantime, that wins.

Only scenes and prefabs can be sent.
All the scenes the game has asked for are read again each time, on the game's own thread.
That takes a few milliseconds for a thousand entities, and with 5,000 it can take long enough to see.

## Holding an entity

A [dynamic body](physics.md#moving-dynamic-bodies) falls and keeps its speed while `set` moves its transform.
So take hold of it first, such as for as long as someone drags it:

```
hold #12.0
set #12.0 transform {"position":[0,3,0]}
release #12.0
```

While it's held it stays where its transform puts it.
It jumps to each new place and flings nothing on its way, but what it ends up inside of is pushed out.
The game's own code can still move its transform, but pushing it or setting its velocity does nothing.

`release` lets go of it with no speed and no spin, so it falls from there.
To throw it, say how fast, in metres and radians per second along the world's axes, either or both:

```
release #12.0 {"velocity":[3,4,0],"spin":[0,2,0]}
```

Holding and letting go take effect in the game's next tick, also when all three lines come at once or the game is paused.
What a program still holds when it leaves is let go of with no speed.
Any entity can be held, but it only makes a difference for one with a dynamic body.

## Taking the world away as a scene

`capture` sends every entity as a [scene file](ecs.md#scenes-in-files), such as to look into a bug later from the moment it happened, or to keep a level that was built by playing:

```
left-out health 3 "is not a component scene files can write. Mark the struct Health with [SceneComponent] first"
left-out model.texture 1 "was made in code, and a file can only name what was cooked"
scene {"entities":{"big door":{"transform":{"position":[1,2,3]}},"torch 2":{"model":{"value":"props/torch.glb"}}}}
ok 5
```

The text after `scene` is the file, on one line.
Save it as `content/scenes/<name>.scene`, and `scenes.Go` opens it.

- Every entity is in it, whether a scene or the world spawned it, except those with nothing a file can hold.
- An entity from a scene file keeps its name. Any other is called after its model or one of its components, with a number when there are more.
- Copies of other scene files are written out entity by entity, and don't follow those files any more.
- Fields at their default are left out.
- A material, a particle effect, a sky, a colour table, a picture or a shader is written by the name content gave it out by. One that was made or changed in code is left out, as it has no name.
- A built-in shape is written by its name, such as `sphere`.
- A model's `meshes` are left out, as a mask doesn't keep the names it was made from.
- An `animated`, a `ragdoll` with parts of its own, a `cloth` of a fabric with numbers of its own and a `tweened` that follows a curve or repeats a counted number of times are left out, as only code makes those.
- A `following` and a `tweened` start again from where they are, and a tweened rotation is written as the turns it goes between.

Each `left-out` line has a component or one of its fields, how many entities it was left out of, and why.
The game reads each component back before it sends it, so a value that would come back as another is among those lines.
What isn't in a component, such as a game's own fields or a [state](states.md), isn't in the scene and isn't told of.

With an entity, such as `capture #12.0`, only that one is sent, with everything under it:

```
scene #12.0 {"entities":{"goblin":{"model":{"value":"goblin.glb"},"transform":{"position":[4,0,1]}}}}
ok 6
```

- It's the one entity at the top of the file, also when it's under another in the game. Its `transform` still counts from that one.
- It's there even when a file can hold nothing of it.
- A field that names an entity outside it is left out, as the file doesn't have that one.
- A game made with an older Super doesn't know this and sends every entity, without the `#12.0` after `scene`.

The game stands still while it writes.

## What the game says

| Line | What it means |
| --- | --- |
| `super-link 1` | The first line, with the version |
| `game "My game" 60` | The game's title and its ticks a second |
| `playing`, `paused` | Which of the two it is, at the start and whenever that changes |
| `ok 3`, `refused 3 "why"` | The answer to the third request |
| `log "text"`, `error "text"` | A line the game printed to its output or its error output |
| `spawn #12.0` | There's a new entity |
| `spawn #12.0 yard "big door/handle" opened` | The same, for one from a [scene file](ecs.md#scenes-in-files): the scene's name, the entity's path in it, and whether the game went to that scene, `opened`, or its code placed a copy, `placed`. A [prefab](ecs.md#prefabs) that code placed has `.prefab` after its name |
| `set #12.0 health {"amount":4}` | A component is new or has another value |
| `unset #12.0 health` | A component was taken away |
| `destroy #12.0` | The entity is gone, with its components |
| `tick 312` | The lines about entities before it are all there is to say up to the end of that tick. It comes again for the same tick after a `set`, and after an error stopped the game, with what those changed |
| `scene {"entities":{…}}` | The answer to `capture`, before its `ok`. After `capture #12.0` it's `scene #12.0 {"entities":{…}}` |
| `left-out health 3 "why"` | What the scene after it doesn't have, and on how many entities |
| `dropped 40` | The program was too slow, and this many `log` and `error` lines were left out here. Other lines never are |

Words have a space between them.
One with a space, a quote or a control character in it is written as a JSON string.
A component's value is JSON and always the rest of the line.

An entity's name is `#`, its ID, a dot and which user of that ID it is, so an entity is never mistaken for one that had its ID before.
Its place in the tree is in its `parent` component, as `{"value":"#0.0"}`.

Components have the names and mostly the values they have in a scene file: `transform` has its rotation in degrees, and models, textures, sounds and ambiences go by their names.
A `body` and a `collider` have the fields a file has for their kind and shape.
Some values are only a text:

- A record from a catalog is its `Id`.
- Any other object is its type, such as `"<Inventory>"`, since the game may be changing it at that moment.
- A number that isn't one is `"NaN"` or `"Infinity"`.
- A component that can't be written says why.

A property that only works something out is left out, unless it's all a component shows.
One that just returns a private field is kept, as nothing else would show that value.

Components the engine keeps for itself aren't sent.

## What it costs the game

The game never waits for the other program.
Once a frame it copies its components, and another thread finds what changed and sends it.
While that one is busy, the game goes on, and the next copy has everything that changed since.
So a slow program misses values in between but always ends up with the last ones.
Copying the 5,000 entities of a test, which all move, takes about 0.2 ms.

With nobody on the link, a game started with `--link` plays as it does without.
A paused game goes on when the program that paused it leaves, and what it held is let go of.

## Versions

The version goes up only when a program made for the one before couldn't follow any more.
Skip lines that start with a word you don't know, and words after the ones you do: later versions of Super may add them.
The game refuses a request it doesn't know and goes on.

Not yet:

- Telling the game with `files` that a scene or a prefab was deleted. It finds out from the next cook.
- Holding a ragdoll or a character.
- Taking a component or an entity away, or making a new entity.
- Entities of an [inner game](inner-games.md). Only the outer game's are sent.
- Runs without a window, and games in a browser.
