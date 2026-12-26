using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Games.Live;

/// <summary>
/// The live games' round drivers on this host (docs/THIET-KE-LIVE.md §5.7): one <see cref="LiveRoundDriver"/> per game whose rules a
/// lane has given (<see cref="ILiveRulesCatalog"/> — no rules, no round of ours to drive), each with its own lease. Their loops are
/// supervised together; the drain hands every lease over at once.
/// </summary>
internal sealed class LiveRoundDrivers : BackgroundService, IDrainParticipant, IAsyncDisposable
{
    private readonly IReadOnlyList<LiveRoundDriver> _drivers;
    private readonly CancellationTokenSource _stop = new();
    private Task? _supervised;
    private int _disposed;

    // Set by the first of DrainAsync and DisposeAsync to end the supervision: the other leaves _stop alone. The test host can let this
    // go before its drain runs (the shape of BanCaDesks, d1ffaadf), and a CancelAsync on the disposed source threw from the drain:
    // "Drain participant LiveRoundDrivers failed".
    private int _stopped;

    public LiveRoundDrivers(
        LiveBetStore store, LiveJackpotStore jackpot, IEnumerable<ILiveShownStakes> shown, IEnumerable<ILivePortalJackpot> portalJackpots,
        ILiveRulesCatalog catalog, LiveBettingOptions options, TimeProvider time, ILogger<LiveRoundDriver> logger)
        : this([.. LiveBettingOptions.LiveGames
            .Where(game => catalog.RulesOf(game) is not null)
            .Select(game => new LiveRoundDriver(
                store, game, options.TimingOf(game), time, logger, Environment.MachineName, LeaseTiming.Production,
                // Only a jackpot game (LiveJackpotStore.Games) whose rules pop decides pops and keeps its guests at close (§5.14): a lane's
                // registration for another game is ignored — the tables hold pops and guests to those games (review of live-core-4, L4).
                HasJackpot(catalog, game) ? jackpot : null,
                HasJackpot(catalog, game) ? shown.LastOrDefault(table => table.GameId == game) : null,
                // A game whose rules say why a result does not read (live-core-12): its freezes for an unreadable result log the code.
                catalog.RulesOf(game) as Platform.Core.Live.ILiveResultDiagnosis,
                // The portal's own jackpot (docs/THIET-KE-HU.md §13.10): the gen-B rooms 2305 and 2306, where their wire is served.
                portalJackpots.LastOrDefault(portal => portal.GameId == game)))])
    {
    }

    internal LiveRoundDrivers(IReadOnlyList<LiveRoundDriver> drivers) => _drivers = drivers;

    private static bool HasJackpot(ILiveRulesCatalog catalog, short game) =>
        LiveJackpotStore.Games.Contains(game) && catalog.RulesOf(game) is Platform.Core.Live.ILiveJackpotRules;

    public IReadOnlyList<LiveRoundDriver> Drivers => _drivers;

    /// <summary>Cuts the wait of <paramref name="gameId"/>'s driver short (the feed's news of its Dealer round).</summary>
    public void Wake(short gameId)
    {
        foreach (var driver in _drivers)
        {
            if (driver.GameId == gameId)
            {
                driver.Wake();
            }
        }
    }

    /// <summary>Driving and supervised from HERE, before the host serves: since .NET 10 ExecuteAsync starts later.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var loops = _drivers.SelectMany(driver => driver.Start()).ToArray();
        _supervised = loops.Length == 0 ? Task.CompletedTask : BackgroundLoops.SuperviseAsync("the live round drivers", _stop.Token, loops);
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Nothing: the host's drain (<see cref="DrainAsync"/>) hands the leases over.</summary>
    public override Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>The supervision told first (its loops now end on purpose), then every driver drained at once.</summary>
    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            // Disposed first: every driver has stopped already, its lease left to expire in its own time — nothing to hand over here.
            return;
        }

        await _stop.CancelAsync();
        await Task.WhenAll(_drivers.Select(driver => driver.DrainAsync(cancellationToken)));
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        if (Interlocked.Exchange(ref _stopped, 1) == 0)
        {
            await _stop.CancelAsync();
        }

        foreach (var driver in _drivers)
        {
            await driver.DisposeAsync();
        }

        _stop.Dispose();
        Dispose();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _supervised ?? Task.CompletedTask;
}

internal static class LiveHosting
{
    /// <summary>
    /// The live games' money on this host (docs/THIET-KE-LIVE.md §5): the store, the bet writer, the round drivers of the games
    /// whose rules are given, and the tables and the betting desk the lanes use (§6.1) — each gated again by its game's switch, which every round's opening reads. Reads <c>Live:Betting</c> NOW:
    /// a timing that cannot be played under stops the host at startup.
    /// </summary>
    public static IServiceCollection AddLiveMoney(this IServiceCollection services, IConfiguration configuration)
    {
        var betting = LiveBettingOptions.Bind(configuration);
        services.TryAddSingleton(betting);
        services.TryAddSingleton<ILiveRulesCatalog, LiveRulesCatalog>();
        services.TryAddSingleton(provider => new LiveBetStore(
            provider.GetRequiredService<NpgsqlDataSource>(),
            provider.GetRequiredService<PostgresLedger>(),
            provider.GetRequiredService<ILiveRulesCatalog>(),
            provider.GetRequiredService<TimeProvider>()));
        // The tips (docs/THIET-KE-LIVE.md §5.13): one ledger transaction a tip, through the desk.
        services.TryAddSingleton(provider => new LiveTipStore(
            provider.GetRequiredService<NpgsqlDataSource>(),
            provider.GetRequiredService<PostgresLedger>(),
            provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<ILiveTipStore>(provider => provider.GetRequiredService<LiveTipStore>());
        // Sunwin's jackpot shared on our tables (docs/THIET-KE-LIVE.md §5.14): decided by each round's driver before its settlement.
        services.TryAddSingleton(provider => new LiveJackpotStore(
            provider.GetRequiredService<NpgsqlDataSource>(),
            provider.GetRequiredService<PostgresLedger>(),
            provider.GetRequiredService<ILiveRulesCatalog>()));
        return services
            .AddSingleton<LiveBetWriter>()
            .AddHostedService(provider => provider.GetRequiredService<LiveBetWriter>())
            .AddSingleton<LiveRoundDrivers>()
            .AddHostedService(provider => provider.GetRequiredService<LiveRoundDrivers>())
            .AddSingleton<IDrainParticipant>(provider => provider.GetRequiredService<LiveRoundDrivers>())
            // What the lanes' commands and narrators read and bet through (docs/THIET-KE-LIVE.md §6.1).
            .AddSingleton<Shell.LiveTables>()
            .AddHostedService(provider => provider.GetRequiredService<Shell.LiveTables>())
            .AddSingleton<Shell.ILiveBetDesk, Shell.LiveBetDesk>()
            // The live rooms' own chat (docs/THIET-KE-LIVE.md §6.6): the rooms the lanes register, read and told on every host.
            .AddSingleton<Platform.Infrastructure.Games.Live.Chat.LivestreamChatStore>()
            .AddSingleton<Chat.LivestreamChat>()
            .AddSingleton<Chat.ILivestreamChat>(provider => provider.GetRequiredService<Chat.LivestreamChat>())
            .AddHostedService(provider => provider.GetRequiredService<Chat.LivestreamChat>())
            // The part of the day in Vietnam, shared by the lanes' bot chatters (the owner, 2026-11-16).
            .AddSingleton<Chat.ILiveChatClock, Chat.LiveChatClock>()
            // The games' own parts, one line per game in LiveGameCatalog (docs/HUONG-DAN-VIET-GAME-LIVE.md §2).
            .AddLiveGames();
    }
}
