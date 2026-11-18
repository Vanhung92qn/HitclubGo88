using Games.Volta;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Volta.Balance;

/// <summary>
/// What one 325 home socket is told each second (docs/THIET-KE-VOLTA.md §B.3.7–§B.3.8), at the provider's own pace (the capture of
/// 2026-11-18): type 1 every second while the match is <c>"Active"</c> — the page's clock moves only with it —, otherwise only when the match,
/// its status or its playing changes (one <c>"Settled"</c> a match: each makes the page ask its balance and play the result); type 4 when the
/// match changes, when it starts and when the feed saw the jackpot again; type 3 when a new result is in; type 99 once, to this player, for the
/// round of ours just settled on the match shown — what it gave back, read from the database after the settling's COMMIT. Nothing of a round
/// settled before the page came is told again. One socket's, one caller at a time.
/// </summary>
internal sealed partial class VoltaBalanceNarration(long playerId, ILiveBetDesk desk, ILogger logger)
{
    private bool _first = true;
    private (long EventId, VoltaBalanceStatus Status, bool Live)? _session;
    private (long EventId, bool Live, DateTimeOffset? SeenAt)? _jackpot;
    private long? _newestResult;
    private long? _toldRound;

    /// <summary>The frames due at <paramref name="now"/> from <paramref name="read"/> (the guests' totals on our round with it).</summary>
    public async ValueTask<IReadOnlyList<string>> NextAsync(
        VoltaBoardRead read, VoltaSideTotals guests, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (read.View is not { } view || VoltaBalanceMatches.Current(read.Matches, view.Table, view.Results, guests, now) is not { } shown)
        {
            return [];
        }

        var frames = new List<string>(3);
        var eventId = shown.Match.EventId;
        var session = (eventId, shown.Status, shown.IsLive);
        if (shown.Status == VoltaBalanceStatus.Active || _session != session)
        {
            frames.Add(VoltaBalanceFrames.Session(shown, now));
            _session = session;
        }

        var jackpot = (eventId, shown.IsLive, read.Feed?.JackpotSeenAt);
        if (_jackpot != jackpot)
        {
            frames.Add(VoltaBalanceFrames.Jackpot(VoltaBalanceJackpot.Of(read.Feed, eventId)));
            _jackpot = jackpot;
        }

        var newest = view.Results.Count > 0 ? view.Results[0].SessionId : (long?)null;
        if (!_first && newest != _newestResult)
        {
            frames.Add(VoltaBalanceFrames.Strip(ResultsOf(view)));
        }

        _newestResult = newest;
        if (view.Table.Round is { Status: LiveBetRoundStatus.Settled } round && round.SessionId == eventId && _toldRound != round.Id)
        {
            var settledBefore = _first;
            _toldRound = round.Id;
            if (!settledBefore && await PayoutAsync(round, cancellationToken).ConfigureAwait(false) is { } payout)
            {
                frames.Add(payout);
            }
        }

        _first = false;
        return frames;
    }

    /// <summary>The mirror's results the rules read, newest first.</summary>
    public static List<VoltaResult> ResultsOf(LiveTableView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return [.. view.Results.Select(result => VoltaResult.TryRead(result.ResultRaw)).OfType<VoltaResult>()];
    }

    /// <summary>The player's payout on <paramref name="round"/>, or null when it had no bet there or it could not be read (its balance tells).</summary>
    private async ValueTask<string?> PayoutAsync(LiveBetRoundRecord round, CancellationToken cancellationToken)
    {
        try
        {
            var standing = await desk.StandingAsync(round.Id, playerId, cancellationToken).ConfigureAwait(false);
            return standing.Stake > 0 && standing.Returned is { } returned ? VoltaBalanceFrames.Payout(returned, round.SessionId) : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.PayoutUnread(logger, ex, round.Id, playerId);
            return null;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta S: the payout of round {RoundId} for player {PlayerId} could not be read; not told (its balance tells)")]
        public static partial void PayoutUnread(ILogger logger, Exception exception, long roundId, long playerId);
    }
}
