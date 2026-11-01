using Games.TrenDuoi;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Games.TrenDuoi;

namespace Platform.GameHost.Games.TrenDuoi;

/// <summary>Trên Dưới on a game host: its store, the commands the zone table declares, the narrator and the sweep.</summary>
internal static class TrenDuoiHosting
{
    public static IServiceCollection AddTrenDuoi(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(new TrenDuoiOptions());
        services.TryAddSingleton<IRandomSource, CryptoRandomSource>();
        services.TryAddSingleton(new TrenDuoiTimings());
        // The levers only while public sign-up is closed: the key the api closes it with (a missing key means open).
        services.TryAddSingleton<ITrenDuoiCardLever>(provider => new TrenDuoiCardLever(
            provider.GetRequiredService<NpgsqlDataSource>(),
            provider.GetRequiredService<IRandomSource>(),
            IdentityOptions.RegistrationClosed(configuration),
            provider.GetRequiredService<ILogger<TrenDuoiCardLever>>()));
        services.TryAddSingleton<TrenDuoiSessionStore>();
        return services
            .AddSingleton<TrenDuoiNarrator>()
            .AddHostedService(provider => provider.GetRequiredService<TrenDuoiNarrator>())
            .AddHostedService<TrenDuoiSweeper>()
            .AddSingleton<TrenDuoiCommands>();
    }
}
