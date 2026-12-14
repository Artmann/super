# Banners

A village green on a gusty day, to show [cloth](../../docs/physics.md#cloth) blowing in the wind.

Six banners hang from a beam, one of each fabric, from silk on the left to rubber on the right, so they show how each one moves in the same wind.
Behind them a silk flag flies from a mast, a sheet dries on a washing line pegged by its top corners, and a standard bearer walks to and fro with a pennant that trails behind.

![Six banners of different fabrics blowing in a gusty wind, with a flag on a mast, a pennant on a pole and a sheet on a washing line](../../docs/media/banners.webp)

```
dotnet run -c Release --project examples/Banners
dotnet test tests/Banners.Tests -c Release
```

W calms the wind and lets it blow again.
For screenshots, `--script calm` calms it from the start.

| File | What's in it |
| --- | --- |
| `BannersGame.cs` | The green, the banners, the mast, the washing line, the walking bearer and the wind |
| `Program.cs` | Starts the game with physics |
