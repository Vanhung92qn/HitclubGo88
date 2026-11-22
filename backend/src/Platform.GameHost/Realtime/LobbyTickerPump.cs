using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Core.Time;
using Platform.Infrastructure.Lobby;

namespace Platform.GameHost.Realtime;

/// <summary>
/// The lobby ticker, built per host (News &amp; Mail lane, Phase 2a; docs/THIET-KE-P4.md §4.6): at startup and every
/// <see cref="LobbyTickerOptions.Period"/>, the lines for the current minute are built (<see cref="LobbyTickerLines"/>) and, when they
/// differ from what the host shows, set on the <see cref="TickerBoard"/> and pushed to every lobby (cmd 104). No lease, bus or table:
/// the virtual lines are a pure function of (business day, minute, name pool), so every host agrees; the real pops come from the shared
/// database. A lobby that logs in meanwhile is sent the current lines by its LogIn — the ticker is never empty after startup. The
/// existing <c>lobby.ticker</c> bus path is left in place, unused.
/// </summary>
internal sealed partial class LobbyTickerPump(
    TickerBoard board,
    LobbyDirectory lobbies,
    LobbyTickerStore store,
    LobbyTickerOptions options,
    BusinessCalendar calendar,
    TimeProvider time,
    ILogger<LobbyTickerPump> logger) : BackgroundService
{
    // The name pool changes rarely: read it this often, and keep the last good one otherwise.
    private static readonly TimeSpan NamesEvery = TimeSpan.FromMinutes(10);

    private IReadOnlyList<string> _names = [];
    private DateTimeOffset _namesReadAt = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // At startup: build at once, so a lobby logging in right away has lines.
        await TickAsync(stoppingToken).ConfigureAwait(false);

        using var timer = new PeriodicTimer(options.Period, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await TickAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    /// <summary>One build: the lines for the current minute, set and pushed when they changed. Internal for the host-real test.</summary>
    internal async Task TickAsync(CancellationToken cancellationToken)
    {
        try
        {
            var now = time.GetUtcNow();
            var names = await NamesAsync(now, cancellationToken).ConfigureAwait(false);
            var pops = await PopsAsync(now, cancellationToken).ConfigureAwait(false);

            var day = calendar.BusinessDayOf(now);
            var minuteBucket = (long)(now - calendar.StartOf(day)).TotalMinutes;
            var lines = LobbyTickerLines.Build(day, minuteBucket, names, pops, options);

            // Push only when the set changed (each change is a cmd 104 to every lobby).
            if (!lines.SequenceEqual(board.Lines, StringComparer.Ordinal))
            {
                board.Set(lines);
                lobbies.TickerChanged();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Display, not a brake (CLAUDE.md rule 16 is for brakes): a build that could not read keeps the current lines. Said
            // every tick at the most (the tick is a minute apart).
            Log.TickFailed(logger, ex);
        }
    }

    private async Task<IReadOnlyList<string>> NamesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (now - _namesReadAt < NamesEvery && _names.Count > 0)
        {
            return _names;
        }

        _names = await store.ReadNamesAsync(cancellationToken).ConfigureAwait(false);
        _namesReadAt = now;
        return _names;
    }

    private async Task<IReadOnlyList<LobbyTickerPop>> PopsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            return await store.ReadRecentPopsAsync(options.PopThreshold, now - options.RecentPopWindow, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The real part failed: the virtual lines still fill the bar.
            Log.PopsFailed(logger, ex);
            return [];
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Lobby ticker: the build failed; the lines stay as they are")]
        public static partial void TickFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Lobby ticker: the recent pops could not be read; this minute is virtual only")]
        public static partial void PopsFailed(ILogger logger, Exception exception);
    }
}
