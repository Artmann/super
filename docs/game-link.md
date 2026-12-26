# Looking inside a running game

A script, a tool or a coding agent can look inside a game while it plays: what it prints, which entities there are and what their components hold.
It can also pause the game and step it a tick at a time.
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
spawn #0.0 yard "big door"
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

Every request is answered with `ok` or with `refused` and why, and with its number: 1 for the first line sent, 2 for the next.
The game does what's asked between two frames, and all that came in at once in one go, unless it takes long: then the rest waits for the next frame.
After an `ok` to `watch entities` or `unwatch entities`, nothing more comes of what was watched before it.

When an error stopped the game and it waits for a change to its code, as with hot reload, `step` is refused and says so.

## What the game says

| Line | What it means |
| --- | --- |
| `super-link 1` | The first line, with the version |
| `game "My game" 60` | The game's title and its ticks a second |
| `playing`, `paused` | Which of the two it is, at the start and whenever that changes |
| `ok 3`, `refused 3 "why"` | The answer to the third request |
| `log "text"`, `error "text"` | A line the game printed to its output or its error output |
| `spawn #12.0` | There's a new entity |
| `spawn #12.0 yard "big door/handle"` | The same, for one from a [scene file](ecs.md#scenes-in-files): the scene's name and the entity's path in it |
| `set #12.0 health {"amount":4}` | A component is new or has another value |
| `unset #12.0 health` | A component was taken away |
| `destroy #12.0` | The entity is gone, with its components |
| `tick 312` | The lines about entities before it are all there is to say up to the end of that tick. It comes twice for a tick after which an error stopped the game, the second time with what the failed one had changed |
| `dropped 40` | The program was too slow, and this many `log` and `error` lines were left out here. Other lines never are |

Words have a space between them.
One with a space, a quote or a control character in it is written as a JSON string.
A component's value is JSON and always the rest of the line.

An entity's name is `#`, its ID, a dot and which user of that ID it is, so an entity is never mistaken for one that had its ID before.
Its place in the tree is in its `parent` component, as `{"value":"#0.0"}`.

Components have the names and mostly the values they have in a scene file: `transform` has its rotation in degrees, and models, textures, sounds and ambiences go by their names.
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
A paused game goes on when the program that paused it leaves.

## Versions

The version goes up only when a program made for the one before couldn't follow any more.
Skip lines that start with a word you don't know, and words after the ones you do: later versions of Super may add them.
The game refuses a request it doesn't know and goes on.

Not yet:

- Setting a component's value.
- Writing the entities of a running game as a scene file.
- Entities of an [inner game](inner-games.md). Only the outer game's are sent.
- Runs without a window, and games in a browser.
