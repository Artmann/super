# Change code while the game runs

Run the game with `dotnet watch` and save a C# file, and the change is applied to the running game without closing the window.
It usually takes under a second, and the world, the player and everything else stay where they were.

```
dotnet watch --project examples/Crafting --non-interactive
```

This is .NET's own hot reload, so an IDE's hot reload button works too.
Super adds three things on top: an error stops the game instead of closing it, a restart keeps the seed, and the game is told when its code changed.
[Content](content.md#change-it-while-the-game-runs) and [shaders](#shaders) reload as well, in any run from source.

## What changes live

Edits to method bodies apply at once, such as `Update`, `Draw`, `Ui`, systems, a formula or a colour.
The next tick runs the new code.
You can also add methods, fields, properties and classes.

Code that already ran doesn't run again by itself.
`Load` and a state's enter callbacks ran before the edit, so a change to them only shows the next time they run.
To see it now, rebuild the state when the code changes:

```csharp
public class MyGame(States<Screen> screen) : IGame
{
    public void CodeReloaded() => screen.Reenter();
}
```

`CodeReloaded` runs on the game's own thread at the start of the next tick after a change, before `Update`.
[`Reenter`](states.md#entering-a-state-again) runs the current state's exit and enter callbacks again, and rebuilds the entities scoped to it.
Leave `CodeReloaded` out and nothing is rebuilt.

A field you add starts out empty in objects that already exist: `null`, `0` or `false`.
Its initializer only runs for objects made after the change.
Give it a value in `CodeReloaded`, or reenter the state that makes the object.

## What needs a restart

Some edits can't be applied to a running program, and `dotnet watch` calls them rude edits.
With `--non-interactive` it restarts the game straight away, and without it, it asks first.
The usual ones are:

- changing a `const`, or a field of a `struct`
- changing a method's parameters or return type
- changing what a class inherits

The console tells you which edit it couldn't apply.

A restart builds the game again and starts it from `Load`.
The seed stays the same, so the world comes back as it was, and the console says `seed 1234, kept from before the restart`.
A new `dotnet watch` picks a new seed, and `--seed` lets you pick one yourself:

```
dotnet watch --project examples/Crafting --non-interactive -- --seed 7
```

If the restart's build fails, the game stays closed.
Warnings are errors in Super, so an unused variable left behind by an edit is enough.
Fix the error and save, and `dotnet watch` builds and starts the game again.

## When the code throws

With hot reload on, an exception in `Update`, `Draw` or `Ui` stops the game instead of closing it.
The console prints `Hot reload is on, so an error stops the game until the next change instead of closing it.` when the game starts.

When the game stops:

- Ticks stop, so nothing moves and no time passes in the game.
- A red panel shows the exception, the first lines of the stack trace and what to do.
- The error is printed to the error output once.
- If `Update` threw, the world is still drawn behind the panel. If `Draw` or `Ui` threw, they aren't called again until a change, so the error isn't repeated each frame.

Fix the code and save.
When the change is applied, the game carries on from the tick it stopped on.
Saving a content file also makes it try again.
If it still throws, it stops again and says so.

The tick that threw ended part way, and its changes stay.
If that left the game in a bad state, reenter the state or restart.

An exception in `Load` isn't caught, so the game closes, and `dotnet watch` starts it again after the next save.

Screenshots, recordings, profiles and headless runs never keep going after an error, so a broken game still fails loudly there.

## Shaders

Save a shader while the game runs and the next frame is drawn with it, on Vulkan.
On Direct3D 12 nothing reloads: the game runs DXIL that only the build makes, and logs one line saying so.
Rebuild, or start with `--gpu vulkan`, to see the change.
This needs no `dotnet watch`: any game run from source in its window does it, with `dotnet run` or by starting the built program.
It covers the game's own [surface shaders](rendering.md#surface-shaders) in its `Shaders` folder and the engine's shaders in `src/Rendition/Shaders`.

The console says what happened:

```
Compiled terrain.frag in 0.27 s.
```

Saving a file that other shaders include, such as `surface.glsl`, compiles every shader that includes it.
A [vertex part](rendering.md#moving-vertices) is compiled in all three of its forms, so its shadows change with it.
Only what uses a compiled shader is rebuilt, so the world, the camera and everything loaded stay as they were.

A shader that doesn't compile is reported with the compiler's own message, and the game keeps drawing with the old one until a save compiles:

```
terrain.frag didn't compile, so the game keeps the old one:
C:\game\Shaders\terrain.frag:41: error: 'slope' : undeclared identifier
```

A change to how a shader works is applied live.
A change to what it reads or writes, such as a new uniform block, texture binding or output, has to match the C# code that feeds it, so change both and restart.
A new shader file is compiled when you save it, but the game only uses it once the code that names it runs.

A pull or a switch to another branch changes the shaders and the C# together, so the game stops swapping in shaders once their checkout is on another commit than when it started:

```
The shader sources moved to another commit since the game started, so the game keeps its shaders. Restart it to use the new ones.
```

A commit you make while the game runs counts too, so restart after committing to keep swapping shaders.

Screenshots, recordings, headless runs and published games don't watch shaders, and neither does a game drawing with Direct3D 12.

## In tests

`run.CodeChanged()` acts as if hot reload changed the code, so you can test `CodeReloaded`:

```csharp
run.CodeChanged();
run.Ticks(1);
Assert.Equal(Screen.House, run.States<Screen>().Current);
```

## Where it works

Code hot reload works in the desktop window, from source, under `dotnet watch` or an IDE.
A plain `dotnet run` and a published game don't have it, and they close on an error.

A game in Debug can build the engine in Release to run faster, by giving its references to Super and Rendition `SetConfiguration="Configuration=Release"`.
`dotnet watch` works with that too, because `Super.targets` builds the engine's other projects, such as `Super.Materials`, in the same configuration.
