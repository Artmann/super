# Saved games

`Saves` keeps saved games, as one JSON file for each slot in a folder of their own.
What belongs to the player rather than to a save, such as volume and key choices, goes in [user data](user-data.md) instead.

Your game decides what goes in a save.
`Saves` reads and writes whatever plain class you give it.
Don't save entities directly, because their ids only last for one run, so next time a saved id points at nothing or at the wrong thing.
Save your own plain objects, such as a name, a level and a list of item names, and build the entities from them when the game loads.

## Using it

Ask for `Saves` in a constructor, then call `Write`, `Read`, `Exists`, `Delete` and `List`:

```csharp
public class SaveGame
{
    public string Name { get; set; } = "";
    public int Level { get; set; }
    public List<string> Items { get; set; } = [];
}

class MyGame(Saves saves) : IGame
{
    public void Load()
    {
        foreach (string slot in saves.List("characters"))
        {
            var save = saves.Read<SaveGame>(slot);
            // ...
        }
    }

    void Keep(SaveGame save) => saves.Write("characters/" + save.Name, save);
}
```

| Call | What it does |
| --- | --- |
| `Write<T>(slot, value)` | Writes the file straight away, replacing any save already in that slot |
| `Read<T>(slot)` | Gives the saved object, or null when there's no save or the file was broken |
| `Exists(slot)` | Says whether the slot has a save |
| `Delete(slot)` | Removes the save. A slot with no save is left alone |
| `List(under)` | Gives the slots saved under a folder, such as `"characters"`, as full slot names in ordinal order. With no argument it gives every slot |

The class needs a constructor with no parameters.
Public properties and public fields are both kept.

## Slot names

A slot name is parts joined by `/`, such as `characters/ada`.
The slot `a/b` is the file `a/b.json` in the saves folder, so each part before the last is a folder.
A part can't be empty, can't be `.` or `..`, and can't hold `< > : " \ | ? *` or control characters.
A name that breaks these rules throws an `ArgumentException` that says which name is wrong.

## Where it's kept

The saves folder is a `saves` folder inside the game's [user data folder](user-data.md#where-its-kept), so the player's saves sit next to their settings.
`--saves folder` picks another folder.

## When things go wrong

If a file isn't valid JSON for the class you asked for, it's renamed to `<slot>.json.broken` and `Read` gives null.
A warning naming both files goes to the error output, the game keeps running, and the next `Write` to that slot makes a good file.

A crash while saving can't break a save.
`Write` writes to `<slot>.json.tmp` and only swaps it in once it's complete, so the old save stays as it was.

An older file loads fine.
Values the file doesn't have keep the class's defaults, and values the class no longer has are ignored.

`List` never lists `.tmp` or `.broken` files.

## Runs without a window and tests

`--screenshot`, `--record`, `--profile` and [headless tests](testing.md) keep saves in a throwaway folder that's deleted afterwards, so they never touch the player's own saves.

To run with a particular folder, pass `--saves`.
It works in the window too:

```
dotnet run --project MyGame -- --saves test-saves --ticks 100 --screenshot loaded.png
```

A test can pick the folder by replacing the service.
Services you register there come after the engine's, so yours wins:

```csharp
using var run = HeadlessGame.Create<MyGame>(42, services => services.AddSingleton(new Saves(folder)));
```
