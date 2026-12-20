# Vista

A wide field of 50,000 small props with ten towns on the horizon, to show what
[visibility ranges](../../docs/rendering.md#visibility-ranges) and
[merged models](../../docs/rendering.md#merged-models) save.

```
dotnet run -c Release --project examples/Vista
```

Each prop is left out once it's six pixels across and stops casting a shadow 30 m away.
Each town is 392 models up close and one merged mesh from far away.
The camera flies from the field into a town and back, so you can watch the town swap on the way.

| Key | What it switches |
| --- | --- |
| V | The props' visibility ranges |
| M | The merged towns |

To measure it, take a profile with both on and one with both off:

```
dotnet run -c Release --project examples/Vista -- --seed 1 --ticks 60 --profile on.txt
dotnet run -c Release --project examples/Vista -- --seed 1 --ticks 60 --script plain --profile off.txt
```

The `no-ranges` and `no-merged` scripts switch off one of them only.
