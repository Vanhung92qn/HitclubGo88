using Games.Slots;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Games.Slots;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// The automatic lobby news (News &amp; Mail lane, Phase 2b/2d; V481) in the worker: every <see cref="Period"/> it retracts the
/// automatic news whose time has come (2d — always, even when the feature is off), then, when jackpot news is on and within the
/// per-hour budget, publishes one news per new real jackpot pop at/above the threshold (2b — exactly once by its marker). A missing
/// or off setting leaves the lobby untouched.
/// </summary>
public sealed partial class LobbyAutoNewsService(
    LobbyNews news, LobbyAutoNewsStore store, SlotVirtualBoards boards, TimeProvider time, ILogger<LobbyAutoNewsService> logger) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(30);

    /// <summary>A real pop is turned into news only when it popped this recently — never a months-old pop as "vừa".</summary>
    public static readonly TimeSpan RecentPopWindow = TimeSpan.FromHours(24);

    /// <summary>A virtual pop becomes news only when it fell this recently — the game's history still shows it as "vừa", not a backfill flood.</summary>
    public static readonly TimeSpan RecentVirtualPopWindow = TimeSpan.FromHours(1);

    /// <summary>One pass: how many jackpot news it published.</summary>
    public async Task<int> PassAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();

        // 2d: retract the automatic news whose time has come — always, so turning the feature off still lets old items expire.
        var retracted = await news.RetractExpiredAutoAsync(now, cancellationToken).ConfigureAwait(false);
        if (retracted > 0)
        {
            Log.Retracted(logger, retracted);
        }

        // 2b: jackpot news, when on and within the per-hour budget.
        var settings = await store.ReadSettingsAsync(cancellationToken).ConfigureAwait(false);
        if (!settings.JackpotNewsOn || settings.JackpotPerHour <= 0)
        {
            return 0;
        }

        var budget = settings.JackpotPerHour - await store.JackpotNewsSinceAsync(now.AddHours(-1), cancellationToken).ConfigureAwait(false);
        if (budget <= 0)
        {
            return 0;
        }

        var autoRetractAt = now.AddHours(settings.AutoRetractHours);
        var pops = await store.NewPopsAsync(settings.JackpotThreshold, now - RecentPopWindow, cancellationToken).ConfigureAwait(false);
        var published = 0;
        // Oldest new pop first, so published_at order follows pop order (the newest pop's news lands newest in the list).
        foreach (var pop in pops.OrderBy(pop => pop.PopId))
        {
            if (budget <= 0)
            {
                break;
            }

            if (await store.PublishJackpotNewsAsync(pop, autoRetractAt, cancellationToken).ConfigureAwait(false))
            {
                published++;
                budget--;
                Log.Published(logger, pop.PopId, pop.Code, pop.Amount);
            }
        }

        // 2c-A: virtual jackpot news — the pops each game's own history popup shows (SlotVirtualBoards, V350), under the same switch,
        // budget, threshold and lifetime, so a news item always matches a pop the player can find in that game's history (owner's
        // "ảo lẫn thật"). Slots only for now; Bắn Cá a later batch.
        if (budget > 0)
        {
            var floor = now - RecentVirtualPopWindow;
            foreach (var gameId in await store.EnabledSlotBoardsAsync(cancellationToken).ConfigureAwait(false))
            {
                if (budget <= 0)
                {
                    break;
                }

                if (SlotGameNames.NameOf(gameId) is not { } game)
                {
                    continue; // a gid with no name here is not a slot this server announces.
                }

                var virtualPops = await boards.PopsAsync(gameId, cancellationToken).ConfigureAwait(false);
                // Oldest pop in the window first, so published_at order follows the pops' order.
                foreach (var win in virtualPops.Where(w => w.At >= floor && w.At <= now && w.Paid >= settings.JackpotThreshold).OrderBy(w => w.At))
                {
                    if (budget <= 0)
                    {
                        break;
                    }

                    if (await store.PublishVirtualJackpotNewsAsync(gameId, win.At.UtcTicks, game, win.Name, win.Paid, autoRetractAt, cancellationToken).ConfigureAwait(false))
                    {
                        published++;
                        budget--;
                        Log.PublishedVirtual(logger, gameId, win.Paid);
                    }
                }
            }
        }

        return published;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period, time);
        try
        {
            do
            {
                try
                {
                    await PassAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    Log.PassFailed(logger, ex, Period);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Auto news: {Count} expired automatic item(s) retracted")]
        public static partial void Retracted(ILogger logger, int count);

        [LoggerMessage(Level = LogLevel.Information, Message = "Auto news: jackpot news for pop {PopId} (code {Code}, {Amount})")]
        public static partial void Published(ILogger logger, long popId, int code, long amount);

        [LoggerMessage(Level = LogLevel.Information, Message = "Auto news: virtual jackpot news for slot {GameId} ({Amount})")]
        public static partial void PublishedVirtual(ILogger logger, short gameId, long amount);

        [LoggerMessage(Level = LogLevel.Error, Message = "Auto news: the pass failed; the next in {Period}")]
        public static partial void PassFailed(ILogger logger, Exception exception, TimeSpan period);
    }
}

public static class LobbyAutoNewsServiceCollectionExtensions
{
    /// <summary>
    /// The worker's automatic lobby news (<see cref="LobbyAutoNewsService"/>, V481): retracts expired automatic news and publishes
    /// jackpot news. Registers the lobby services it uses. Requires <c>AddPlatformDefaults</c> (NpgsqlDataSource, TimeProvider).
    /// </summary>
    public static IServiceCollection AddLobbyAutoNews(this IServiceCollection services)
    {
        services.AddSingleton<LobbyNews>();
        services.AddSingleton<LobbyAutoNewsStore>();
        // The virtual jackpot news (2c-A) reads each game's virtual board the same way the lobby popups do (SlotVirtualBoards, V350).
        services.TryAddSingleton<SlotVirtualBoards>();
        services.AddHostedService<LobbyAutoNewsService>();
        return services;
    }
}
