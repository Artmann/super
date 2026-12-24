using Microsoft.Extensions.DependencyInjection;

namespace OutpostExample;

public static class OutpostServices
{
    /// <summary>Everything the game asks for. Program.cs and the tests both call this.</summary>
    public static IServiceCollection AddOutpost(this IServiceCollection services) => services
        .AddSingleton<Look>()
        .AddSingleton<Scenery>()
        .AddSingleton<Field>()
        .AddSingleton<Enemies>()
        .AddSingleton<Towers>()
        .AddSingleton<Building>()
        .AddSingleton<Shots>()
        .AddSingleton<Waves>();
}
