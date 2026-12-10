using Microsoft.Extensions.DependencyInjection;
using Reef;
using ReefGpu;
using Super;

Game.Run<ReefGpuGame>(
    new GameOptions { Title = "Reef GPU", Width = 1600, Height = 900 },
    services =>
    {
        services.AddSingleton<ReefSettings>();
    });
