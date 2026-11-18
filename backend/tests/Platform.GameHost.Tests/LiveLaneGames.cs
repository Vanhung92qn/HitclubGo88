using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// The host under a test of the core's live parts, without what the game lanes add in <see cref="LiveGameCatalog"/> (live-core-3, C0;
/// the 323 lane's report): such a test puts its own game on a table's gid — Bầu Cua's wire id, Tài Xỉu's plugin — and must not meet the
/// lane's real one there (two C5 games of one wire id, or two Dual games on one plugin, stop the host), nor its narrator, its chat room or
/// anything else a lane's line adds. Whatever the catalog adds, replayed on an empty collection, is taken out of the host's again: a lane's
/// line registers its game's own types (docs/HUONG-DAN-VIET-GAME-LIVE.md §2).
/// </summary>
internal static class LiveLaneGames
{
    /// <summary>Called first in a test's <c>services</c>, before it adds its own game: the host's registrations are in by then.</summary>
    public static IServiceCollection WithoutTheLanesGames(this IServiceCollection services)
    {
        var lanes = new ServiceCollection().AddLiveGames();
        for (var i = services.Count - 1; i >= 0; i--)
        {
            if (lanes.Any(added => Same(added, services[i])))
            {
                services.RemoveAt(i);
            }
        }

        return services;
    }

    /// <summary>The same service by the same implementation: a type, an instance's type, or one factory.</summary>
    private static bool Same(ServiceDescriptor a, ServiceDescriptor b) =>
        a.ServiceType == b.ServiceType
        && a.IsKeyedService == b.IsKeyedService
        && Equals(a.ServiceKey, b.ServiceKey)
        && a.Lifetime == b.Lifetime
        && Equals(ImplementationOf(a), ImplementationOf(b));

    /// <remarks>A keyed descriptor throws on its unkeyed properties, and the other way round.</remarks>
    private static object? ImplementationOf(ServiceDescriptor descriptor) =>
        descriptor.IsKeyedService
            ? descriptor.KeyedImplementationType ?? descriptor.KeyedImplementationInstance?.GetType() ?? (object?)descriptor.KeyedImplementationFactory?.Method
            : descriptor.ImplementationType ?? descriptor.ImplementationInstance?.GetType() ?? (object?)descriptor.ImplementationFactory?.Method;
}
