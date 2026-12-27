using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.NumberGame;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.NumberGame;

/// <summary>
/// Number Game 609 in the game host of a generation-B portal (docs/cong/go88/HOP-DONG-NUMBER-GAME.md): its round store, the round driver
/// (a drain participant: it hands the six tables over when the host stops), the history its REST reads, its own REST and socket
/// (<see cref="NumberGameRoutes"/>, mapped by the core as a live lane's: <see cref="ILiveRoutes"/>), and its chat on the minigame socket
/// (<see cref="NumberGameChat"/>, its commands declared by the dialect: ZoneCommands.ForGenerationB) — a room of the core's live chat.
/// <para>
/// No narrator: nothing is pushed on this game's socket. The page asks for the odds itself, every <c>ball.time</c> seconds (§5), and its
/// balance comes on the card socket as 310 / 317, from the ledger's own publisher (§7).
/// </para>
/// <para>
/// 🔴 The chat is also registered as an <see cref="ISharedChatPluginRoom"/>: its plugin is Lô Đề Siêu Tốc MD5's (2303), which declared the
/// plugin's 1311 first, and hands a line here when the login has THIS game's page open (§6).
/// </para>
/// <para>
/// Its guests (<see cref="NumberGameGuests"/>, off unless <c>NumberGame:Bots:Enabled</c>) are shown placing tickets on the page's
/// board and talking in its chat: told and nothing else — no bet, no row, no ledger entry.
/// </para>
/// Registered by the portal's games alone (<see cref="Realtime.Dialects.SocketDialects"/>): Sunwin's host has no 609.
/// </summary>
internal static class NumberGameHosting
{
    public static IServiceCollection AddNumberGame(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<IGameSwitches, GameSwitchStore>();
        return services
            .AddCrowdTimeline()
            .AddSingleton(NumberGameBotOptions.From(configuration))
            .AddSingleton(provider => new NumberGameCrowd(
                provider.GetRequiredService<NumberGameBotOptions>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<IBotKnobs>()))
            .AddHostedService<NumberGameGuests>()
            .AddSingleton<NumberGameMetrics>()
            .AddSingleton<INumberGameRoundStore>(provider => new NumberGameRoundStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<PostgresLedger>(),
                provider.GetRequiredService<TimeProvider>(),
                configuration,
                provider.GetService<ILogger<NumberGameRoundStore>>()))
            .AddSingleton(provider => new NumberGameHistoryStore(provider.GetRequiredService<NpgsqlDataSource>()))
            .AddSingleton<NumberGameDriver>()
            .AddHostedService(provider => provider.GetRequiredService<NumberGameDriver>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<NumberGameDriver>())
            .AddSingleton<ILiveRoutes, NumberGameRoutes>()
            .AddSingleton(new LivestreamChatRoom(NumberGameChat.Game, C5RoomId: null, NumberGameChat.Rules))
            .AddSingleton<NumberGameChat>()
            .AddSingleton<ISharedChatPluginRoom>(provider => provider.GetRequiredService<NumberGameChat>());
    }
}
