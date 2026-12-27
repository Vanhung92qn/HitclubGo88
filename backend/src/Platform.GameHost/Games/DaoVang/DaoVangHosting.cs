using Games.DaoVang;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.DaoVang;

namespace Platform.GameHost.Games.DaoVang;

/// <summary>
/// Đào Vàng on a game host: its store, the commands the zone table declares, the zones watching it, the sweep that takes the
/// money of a session whose clock ran out (docs/cong/go88/HOP-DONG-DAO-VANG.md §4), and its virtual people
/// (<see cref="DaoVangVirtualFeed"/>: crowd names shown taking money and counted, display only, under <c>DaoVang:Bots:Enabled</c>;
/// its parts are registered whatever the switch says and do nothing while it is off). No driver and no lease: nothing moves
/// between a player's own clicks, so every host serves every session.
/// </summary>
internal static class DaoVangHosting
{
    public static IServiceCollection AddDaoVang(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton(new DaoVangOptions());
        services.TryAddSingleton(new DaoVangTimings());
        services.TryAddSingleton<IRandomSource, CryptoRandomSource>();
        services.TryAddSingleton<DaoVangSessionStore>();
        return services
            .AddCrowdTimeline()
            .AddSingleton(DaoVangBotOptions.From(configuration))
            .AddSingleton(provider => new DaoVangCrowd(
                provider.GetRequiredService<DaoVangBotOptions>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<IBotKnobs>()))
            .AddSingleton<DaoVangVirtualFeed>()
            .AddHostedService<DaoVangCrowdRoster>()
            .AddSingleton<DaoVangNarrator>()
            .AddHostedService<DaoVangSweeper>()
            .AddHostedService<DaoVangFeeder>()
            .AddSingleton<DaoVangCommands>();
    }
}
