# User data

`UserData` keeps what belongs to the person playing rather than to one saved game, such as volume, key choices, whether they've seen the intro and which chapters they've unlocked.
It lasts across every save slot and survives a new game.
Saved games are kept by [`Saves`](saves.md), separately.

## Using it

Write a plain class with the defaults you want, ask for `UserData` in a constructor, and call `Get` to read it and `Save` to write it:

```csharp
public class Progress
{
    public bool SeenIntro;
    public int ChaptersUnlocked { get; set; } = 1;
}

class MyGame(UserData userData, States<Screen> states) : IGame
{
    public void Load()
    {
        if (!userData.Get<Progress>().SeenIntro)
        {
            states.Set(Screen.Intro);
        }
    }

    void FinishIntro()
    {
        userData.Get<Progress>().SeenIntro = true;
        userData.Save<Progress>();
    }
}
```

`Get<T>()` hands out one shared copy of `T`, so every class that asks for it sees the same changes.
The first call reads the file, and with no file yet you get a new `T` with your defaults.

`Save<T>()` writes that copy to disk straight away.
Call it after a change you want to keep, since nothing is saved by itself.

The class needs a constructor with no parameters.
Public properties and public fields are both kept.
The class can't be generic, and two stored classes can't share a name, because the name becomes the file name.

### With Native AOT

`UserData` finds a class's properties and fields by reflection, and under Native AOT that can fail for want of compiled code.
Give it System.Text.Json's generated code instead, once, before the first `Get`:

```csharp
[JsonSourceGenerationOptions(IncludeFields = true)]
[JsonSerializable(typeof(Progress))]
partial class UserDataJson : JsonSerializerContext;

UserData.UseJson(UserDataJson.Default);
```

Leave out `IncludeFields` and public fields aren't kept.
A class the generated code doesn't know is still read and written by reflection.
The files are the same either way, so a game can start using it later, once its stored classes fit two rules of the generated code:

- Give properties a `set`, not an `init`.
  With `init`, a value missing from an older file becomes 0, `false` or null instead of the class's default, and the next `Save` keeps that.
- Make everything marked `[JsonInclude]` visible to the context, its setter too.
  The build warns with SYSLIB1038 when something isn't, and `Get` then throws on a file that holds it.

It's one setting for the whole program, and a second call replaces the first.

## Where it's kept

Each class gets its own JSON file named after the class, such as `Progress.json`, in the player's own folder for the game:

| Platform | Folder |
| --- | --- |
| Windows | `%APPDATA%\<id>` |
| macOS | `~/Library/Application Support/<id>` |
| Linux | `$XDG_CONFIG_HOME/<id>`, or `~/.config/<id>` |
| Browser | The page's `localStorage`, under keys such as `super/<id>/Progress.json` |

In the [browser](web.md#user-data), each file is copied into `localStorage` when it's written and read back when the page loads again.

The id comes from `GameOptions.Id`:

```csharp
Game.Run<MyGame>(new GameOptions { Title = "Reef: Deep Sea", Id = "reef" });
```

Never change the id once the game ships, or players lose what was kept.
Without an id, the title is used, minus the characters a folder name can't hold (`< > : " / \ | ? *`), so the folder above would be `Reef Deep Sea`.
An id with those characters stops the game at start with a message saying what's wrong.

## When things go wrong

If a file isn't valid JSON, it's renamed to `Progress.json.broken` and the class starts from its defaults.
A warning naming both files goes to the error output, the game keeps running, and the next `Save` writes a good file.

A crash while saving can't break the file.
`Save` writes to `Progress.json.tmp` and only swaps it in once it's complete, so the old file stays as it was.

An older file loads fine.
Values the file doesn't have keep the class's defaults, and values the class no longer has are ignored, so adding a field needs no extra work.

## GPU backend record

On Windows, the engine keeps one file of its own in the same folder: `gpu-backend.json`.
It names the GPU and its driver version, and says whether a run is starting on Vulkan or Vulkan failed, and why.
While it's there for the machine's GPU and driver, the [`auto` backend](rendering.md#choosing-the-gpu-backend) draws with Direct3D 12.
While Direct3D 12 starts, the file says so too, so when Direct3D 12 crashes as well the next start tries Vulkan again.
When the game makes a shader while it plays that Direct3D 12 can't run, such as a material graph's, the file says the game stays on Vulkan, and `auto` then starts on Vulkan whatever the GPU and driver.
It's safe to delete, and then the next start tries Vulkan first again.
A file that isn't a record is ignored, with a line to the error output saying so.

## Runs without a window and tests

`--screenshot`, `--record`, `--profile` and [headless tests](testing.md) keep user data in a throwaway folder that's deleted afterwards.
They never read or change the player's real settings, so a screenshot looks the same whatever you've set while playing.

To run with a particular folder, pass `--user-data`.
It works in the window too:

```
dotnet run --project MyGame -- --user-data test-settings --ticks 100 --screenshot muted.png
```

A test can pick the folder by replacing the service:

```csharp
using var run = HeadlessGame.Create<MyGame>(42, services => services.AddSingleton(new UserData(folder)));
```
