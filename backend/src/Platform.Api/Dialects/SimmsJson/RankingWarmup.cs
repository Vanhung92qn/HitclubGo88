using Games.TaiXiu.Classic;
using Games.TaiXiu.Md5;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// Reads what the rankings are ranked from as the process starts and every <see cref="Every"/> after (the owner, 2026-12-26: Tài Xỉu's board
/// was slow to open): the week's rounds of both Tài Xỉu, the crowd's names and the bot settings. An ask then finds them in memory, the first
/// one after a deploy too. A read that fails is tried again <see cref="RetryAfter"/> on; the asks go on reading for themselves meanwhile.
/// </summary>
internal sealed partial class RankingWarmup(IServiceProvider services, TimeProvider time, BusinessCalendar calendar, ILogger<RankingWarmup> logger)
    : BackgroundService
{
    /// <summary>A round or two of Tài Xỉu.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(60);

    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            while (true)
            {
                await Task.Delay(await PassAsync(stoppingToken) ? Every : RetryAfter, time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    private async Task<bool> PassAsync(CancellationToken stoppingToken)
    {
        var all = true;
        foreach (var read in new Func<Task>[]
        {
            () => services.GetRequiredKeyedService<TaiXiuRankingWeek>(TaiXiuClassicGame.GameId).NetsAsync(week: true, stoppingToken),
            () => services.GetRequiredKeyedService<TaiXiuRankingWeek>(TaiXiuMd5Game.GameId).NetsAsync(week: true, stoppingToken),
            async () =>
            {
                var today = calendar.BusinessDayOf(time.GetUtcNow());
                foreach (var gameId in SimmsJsonRest.RankedGameIds)
                {
                    await services.GetRequiredService<RankingRacers>().OverAsync(gameId, CrowdTopBoard.Wins, BusinessCalendar.WeekStartOf(today), today, stoppingToken);
                }
            },
        })
        {
            try
            {
                await read();
            }
            catch (Exception fault) when (fault is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                WarmupLog.NotRead(logger, fault.GetType().Name, fault.Message);
                all = false;
            }
        }

        return all;
    }

    private static partial class WarmupLog
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "The rankings' background read failed: {Kind}: {Detail}")]
        public static partial void NotRead(ILogger logger, string kind, string detail);
    }
}
