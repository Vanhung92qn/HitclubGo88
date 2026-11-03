using Games.Slots;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.Slots;

/// <summary>The mini slots on a game host (docs/THIET-KE-MINI-SLOT.md §7): no driver and no lease, a spin is the whole of a round.</summary>
internal static class SlotServiceCollectionExtensions
{
    public static IServiceCollection AddMiniSlots(this IServiceCollection services) =>
        services
            .AddSingleton(provider => new SlotSpinStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                new CryptoRandomSource(),
                provider.GetRequiredService<IConfiguration>()))
            .AddSingleton(provider => new SlotPoolReader(provider.GetRequiredService<NpgsqlDataSource>()))
            .AddSingleton<SlotBoard>()
            .AddHostedService<SlotJackpotPump>()
            .AddSingleton<SlotSpinCommand>()
            .AddSingleton<SlotSubscribeCommand>()
            .AddSingleton<SlotLobbySubscribeCommand>()
            .AddSingleton<SlotCommands>();
}
