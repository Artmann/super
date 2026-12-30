## Code Style 

- Always use bracers for control statements like if and while.

## Keeping docs current

Update the docs in `docs/` in the same change as the code, as you go, not at the end.
A new option, changed behaviour or new limit goes in the user guide (such as
`rendering.md` or `views.md`), and engine internals go in the area's file in `docs/design/`
(`docs/design.md` is only the index). Before committing, search `docs/` for the names you
touched so no old description is left.

Write docs so parallel PRs don't conflict:

- Start each new sentence on its own line in Markdown. It renders the same, and an edit
  doesn't rewrap the lines after it. Leave old paragraphs alone unless you're editing them.
- Write "Not yet" and other gap sections as a list, one gap per item, never one paragraph.
- Put a decision row, a section or a list item next to the ones on the same topic, not at
  the end of the table or file, where every other PR adds too.

## Code health

[Roe](https://github.com/Artmann/roe) checks the code for dead code, duplicates and
complexity. Run `dotnet tool restore` once, then `dotnet roe` before committing. CI fails
on any dead code and on health findings that `roe-baseline.json` doesn't already record.

- Delete dead code. When Roe is wrong because something is used from outside the
  code, such as a file the cooker compiles, say so in `roe.json`.
- When you fix a health finding, or one moves, rewrite the baseline with
  `dotnet roe health --write-baseline roe-baseline.json`. Don't rewrite it to hide a
  new finding.
- Duplicates don't fail CI yet. Don't add new ones: Vulkan descriptor setup goes
  through `Descriptors` in `src/Rendition/Vulkan`.

## Seeing the game

To see a game, use `--screenshot` or `--record` from `docs/command-line.md`, or `GameCapture`
from code. They use the renderer's own frames, so they stay clean and repeatable.
Never capture the desktop: that can pick up the user's other windows.

## Issues

Give every new issue labels when you create it. Run `gh label list` first and pick from
what is there; don't make new labels.

- One type: `bug` for something that's broken or wrong, `enhancement` for a new feature
  or an improvement, `performance` when it's slow or uses too much memory,
  `documentation` when only the docs need to change.
- Plus every area it touches, such as `rendering`, `physics`, `audio`, `animation` or
  `tools`.

For example, a slowdown in the renderer gets `performance` and `rendering`. Title the
issue with what goes wrong or what is wanted, not with the fix.

## Commits

Use conventional commits (`feat:`, `fix:`, `docs:`, `chore:`). Don't list Claude
as an author and don't add Co-Authored-By lines.

## Pull requests

Keep the description short: what changed and why, how it was tested, and what it
still can't do. Don't add a "Generated with Claude Code" line.

**When a change shows on screen** (rendering, lighting, effects, UI, an example scene),
show it in the PR:

- Take shots with `--screenshot` and `--validate` from the example that shows the
  change best, and say in the PR how many validation messages there were. Use the
  same `--seed`, `--ticks` and `--size` for every shot so they compare.
- When the default camera doesn't show the change, aim one closer for the shot only,
  then put it back.
- Put them in the PR with the `before-and-after` skill in `.claude/skills/before-and-after`.
  It uploads the shots with `gh pr edit --attach` and lays each before and after pair
  side by side under a `--label`. It needs GitHub CLI 2.99 or later.
- Crop to the part that changed, and crop the before and after shot the same way so
  they are the same size and line up.
- Save the shots in `captures/`, which git ignores. They live on GitHub once attached.
- When the docs should show the change, also save it as `.webp` in `docs/media/`
  (`-c:v libwebp`), about 1200 pixels wide, and use it there.
- Look at every image before posting it, and check that its label is true.

**When nothing on screen changes** (engine internals, tools, tests, docs), skip the
pictures.

## Running tests

While working, run the fast tests, which take about 17 seconds:

```
dotnet test Super.slnx -c Release --filter "Speed!=Slow&Needs!=GPU&Needs!=Assets"
```

Or run only the project you touched, such as `dotnet test tests/Super.Tests -c Release`.
Before committing, run everything CI runs with `--filter "Needs!=GPU&Needs!=Assets"`, and for rendering
work the GPU tests too, with `dotnet test tests/Rendition.Gpu.Tests -c Release`.
The GPU tests take about 3 minutes on a fast computer that isn't doing anything else.
Put a new one in `GpuCollection`, or in `GpuAloneCollection` when it needs the process to itself
(see `docs/design/gpu-layer.md`).
Tests marked `[Trait("Needs", "Assets")]`, such as Cannonball's, need models that aren't in git.
Run them once you have downloaded those into `assets/` (see `assets/README.md`).

Mark a test `[Trait("Speed", "Slow")]` when it takes more than about half a second on its own.

## Writing tests

Lessons from a full review of the test suite. Follow them when you add tests.

- **Prove every test can fail.** Break the production code on purpose, watch the
  test fail, then revert. A test that passes either way is worse than none.
- **Assert real behaviour, not test doubles.** If the check only sees what a fake
  returns (for example `MemoryContent` order), it proves nothing about the real
  code. Use the real thing, such as a temp folder.
- **Never assert "nothing happened" after a fixed sleep.** Use a fake clock
  (`TimeProvider`) for time-based logic, or poll until the thing you expect
  happens. Give time-based code a `TimeProvider` so it can be tested.
- **Don't assert an order that nothing promises.** Streaming and concurrent work
  have no order. Compare sorted results.
- **Ordering checks with `IndexOf` pass when both items are missing.** Assert that
  both were found first.
- **Match seed counts to what the seed changes.** About 10-20 seeds is enough for
  a property. Don't use `Seeds(1000)`. If every seed gives the same result, use
  `[Fact]`.
- **Test the behaviour, not the constants copied from the code.** Use a hand-worked
  expected value, not the production formula.
- **A `$""` string binds to a `string` overload before `FormattableString`.** Don't
  make both overloads, or invariant formatting silently never runs. Test text
  formatting under a non-English culture such as `sv-SE`.
- **Anything using real time or process-wide state** goes in a
  `DisableParallelization` collection with a `[Trait("Speed","Slow")]`.
- **Check exception messages**, not only the type, and use `Assert.Throws<T>` for
  the exact type.
- **Don't test the language or the DI library.** Delete tests that can't fail, such
  as a compile-time fact or a bool set in the test itself.
- **Names must say what is checked.** A test called "Reads every option" must read
  every option; a test called "Explains" must check the message.
- **Rebuild instead of `--no-build`** before trusting a result, because binaries go
  stale.
