using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Games.LoDe.SieuToc;

/// <summary>
/// What drives <see cref="LoDeSieuTocBotChatter"/> on every host (docs/THIET-KE-LO-DE.md §18): a tick every
/// <see cref="TickEvery"/>; the crowd's names read again every <see cref="NamesEvery"/>; and each stream's draw, once its
/// reveal window ended (the schedule's close + the game's reveal), read for its sheet — a read of the stream's newest drawn
/// draw, as its time-left reads it — and told to the chatter. A draw first seen long after it was shown (a host just started)
/// gets no reaction: it would come late. Off while the chat is off. Chat is decoration: a failure is logged now and then and
/// the loop goes on; nothing it does touches money or writes a row.
/// </summary>
internal sealed partial class LoDeSieuTocBotChatterLoop(
    LoDeSieuTocBotChatter chatter,
    LoDeHistoryStore history,
    DatabaseWork database,
    LoDeSieuTocOptions game,
    BusinessCalendar calendar,
    TimeProvider time,
    ILogger<LoDeSieuTocBotChatterLoop> logger) : BackgroundService
{
    public static readonly TimeSpan TickEvery = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan NamesEvery = TimeSpan.FromMinutes(5);

    /// <summary>A draw shown longer ago than this when this host first sees it gets no reaction.</summary>
    public static readonly TimeSpan ReactWithin = TimeSpan.FromSeconds(15);

    private readonly LogThrottle _failures = new(time, TimeSpan.FromSeconds(30));
    private readonly Dictionary<string, string> _shown = new(StringComparer.Ordinal);
    private DateTimeOffset? _namesAt;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Always running: the chat's switch is read at each tick (the bot settings turn it on and off live); off, a tick does nothing.
        var namelessTold = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (chatter.On)
                {
                    if (!namelessTold && chatter.Nameless)
                    {
                        Log.Nameless(logger, LoDeSieuTocOptions.GameId);
                    }

                    namelessTold = true;
                    await StepAsync(time.GetUtcNow(), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.Failed(logger, exception, heldBack);
                }
            }

            try
            {
                await Task.Delay(TickEvery, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>One step at <paramref name="now"/>: the names when due, each stream's draw just shown, then the chatter's tick.</summary>
    internal async Task StepAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_namesAt is not { } namesAt || now - namesAt >= NamesEvery || now < namesAt)
        {
            chatter.Know(await database.BoundedAsync(history.ReadCrowdNamesAsync, cancellationToken));
            _namesAt = now;
        }

        foreach (var stream in game.Streams)
        {
            var shown = stream.Schedule.Previous(calendar, stream.Schedule.OpenAt(calendar, now));
            var shownAt = shown.ClosesAt + game.Reveal;
            if (now < shownAt || _shown.GetValueOrDefault(stream.Key) == shown.Key)
            {
                continue;
            }

            // Once a draw, read or not: a sheet that cannot be read now gets no reaction.
            _shown[stream.Key] = shown.Key;
            if (now - shownAt > ReactWithin)
            {
                continue;
            }

            var view = await database.BoundedAsync(ct => history.ReadStreamAsync(LoDeSieuTocOptions.GameId, stream.Key, 1, ct), cancellationToken);
            if (view.Drawn is [{ Sheet: { } sheet } newest] && newest.DrawKey == shown.Key)
            {
                chatter.Revealed(stream, shown.Key, sheet, now);
            }
        }

        chatter.Tick(now);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề Nhanh bot chat failed a step; the room goes on without it ({HeldBack} more failures since the last line)")]
        public static partial void Failed(ILogger logger, Exception exception, long heldBack);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề Nhanh bot chat is on and Crowd:Uses:{GameId} names no guests: nobody talks in the room")]
        public static partial void Nameless(ILogger logger, short gameId);
    }
}
