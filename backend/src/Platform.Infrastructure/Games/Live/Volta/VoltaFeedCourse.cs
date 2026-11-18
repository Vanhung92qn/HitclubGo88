using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Games.Volta;

namespace Platform.Infrastructure.Games.Live.Volta;

/// <summary>
/// What a Volta feed connection does with the matches it reads (docs/THIET-KE-VOLTA.md §B.5.4), one per connection, for both versions:
/// <list type="bullet">
/// <item>a match without its result opens a round in the mirror ONCE — betting open from now (the feed's first sight) and closing at the
/// match's start: the provider takes no bet once the clip plays (313 shows the next match 34–35 s before its start, 325 24–25 s, and closes
/// ~3 s before). The money's driver lays a round of ours on the newest such round, its close the start less its margin. A frame holds one
/// match (the capture of 2026-11-18), so the newest open round is the match coming up;</item>
/// <item>a match with its result settles the mirror ONCE with <see cref="VoltaFeedFrames.ResultRawOf"/> — what the rules read;</item>
/// <item>what the pages show of a match (its row in <c>game.volta_match</c>) is written when it changes, and the feed's last game frame at
/// most every <see cref="FrameEvery"/>. Those writes are display only: one that fails is logged, never fatal — the mirror's are.</item>
/// </list>
/// Nothing of the provider's own players (field "31", the "top" frames) is kept or logged.
/// </summary>
internal sealed partial class VoltaFeedCourse(
    short gameId, ILiveRoundStore rounds, IVoltaMatchSink? matches, TimeProvider time, ILogger logger)
{
    /// <summary>How often the feed's last game frame is written (the hosts put the game in maintenance after 3 silent minutes).</summary>
    public static readonly TimeSpan FrameEvery = TimeSpan.FromSeconds(10);

    /// <summary>How long a match's display row is kept.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromDays(7);

    private readonly HashSet<long> _opened = [];
    private readonly HashSet<long> _settled = [];
    private readonly Dictionary<long, VoltaMatchSighting> _shown = [];
    private VoltaFeedJackpot? _jackpot;
    private DateTimeOffset? _frameWrittenAt;
    private bool _swept;

    /// <summary>A game frame arrived (one that carries matches): the feed's last frame, at most every <see cref="FrameEvery"/>.</summary>
    public async Task FrameAsync(string? videoBase, CancellationToken cancellationToken)
    {
        if (matches is null)
        {
            return;
        }

        var now = time.GetUtcNow();
        if (_frameWrittenAt is { } written && now - written < FrameEvery)
        {
            return;
        }

        _frameWrittenAt = now;
        await DisplayAsync(() => matches.RecordFrameAsync(gameId, videoBase, cancellationToken)).ConfigureAwait(false);
        if (!_swept)
        {
            _swept = true;
            await DisplayAsync(() => matches.SweepAsync(Keep, cancellationToken)).ConfigureAwait(false);
        }
    }

    /// <summary>One match of a game frame.</summary>
    public async Task MatchAsync(VoltaFeedEvent match, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(match);
        if (matches is not null
            && VoltaMatchSighting.Of(gameId, match.EventId, match.Home, match.Away, match.StartsAt, match.FinishesAt, match.HomeLogo,
                match.AwayLogo, match.VideoLink, match.Hash, match.ResultCode, match.HeadToHeadJson) is { } sighting
            && (!_shown.TryGetValue(match.EventId, out var shown) || shown != sighting))
        {
            _shown[match.EventId] = sighting;
            await DisplayAsync(() => matches.RecordMatchAsync(sighting, cancellationToken)).ConfigureAwait(false);
        }

        if (match.Won is 1 or 2)
        {
            if (!_settled.Add(match.EventId))
            {
                return;
            }

            if (VoltaFeedFrames.ResultRawOf(match) is not { } raw)
            {
                Log.Unwritable(logger, gameId, match.EventId);
                return;
            }

            await rounds.SettleAsync(gameId, match.EventId, raw, null, null, null, false, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
            Log.Settled(logger, gameId, match.Home, match.Won == 1 ? 1 : 0, match.Won == 2 ? 1 : 0, match.Away);
            return;
        }

        if (_opened.Add(match.EventId))
        {
            await rounds.OpenAsync(
                gameId, match.EventId, time.GetUtcNow(), match.StartsAt, null, false, $"{match.Home} – {match.Away}", cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Volta S's jackpot as the provider shows it, written when it changes.</summary>
    public async Task JackpotAsync(VoltaFeedJackpot jackpot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(jackpot);
        if (matches is null || jackpot == _jackpot)
        {
            return;
        }

        _jackpot = jackpot;
        await DisplayAsync(() => matches.RecordJackpotAsync(gameId, jackpot.Amount, jackpot.Slots, jackpot.Won, cancellationToken))
            .ConfigureAwait(false);
    }

    private async Task DisplayAsync(Func<Task> write)
    {
        try
        {
            await write().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.DisplayFailed(logger, gameId, ex);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Volta feed (game {GameId}): settled {Home} {HomeScore}-{AwayScore} {Away}")]
        public static partial void Settled(ILogger logger, short gameId, string home, int homeScore, int awayScore, string away);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta feed (game {GameId}): match {EventId} has a result whose teams cannot be written; not settled")]
        public static partial void Unwritable(ILogger logger, short gameId, long eventId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta feed (game {GameId}): a display write failed (the money's mirror is not touched)")]
        public static partial void DisplayFailed(ILogger logger, short gameId, Exception exception);
    }
}
