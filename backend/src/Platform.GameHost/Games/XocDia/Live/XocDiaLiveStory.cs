using Games.XocDia.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.XocDia.Live;

/// <summary>Something the table did that the room is told (docs/THIET-KE-XOC-DIA-LIVE.md §5).</summary>
internal abstract record XocDiaLiveTelling;

/// <summary>A new Dealer round: 1955, its countdown 0 when no round of ours takes bets on it.</summary>
internal sealed record XocDiaLiveStarted(long SessionId, int CountdownSeconds, string DealerName, DateTimeOffset StartTime, long JackpotAmount = 0)
    : XocDiaLiveTelling;

/// <summary>The table's totals or people changed while ours took bets: 1957.</summary>
internal sealed record XocDiaLiveBetting(IReadOnlyDictionary<short, long> Totals, int Players) : XocDiaLiveTelling;

/// <summary>
/// A Dealer result: 1956. <paramref name="Round"/> is our round on that session as the table showed it — settled (pay lines to tell),
/// refunded (a refund to tell its bettors), or null (no round of ours, or one that did not end in time: the result alone, no money).
/// </summary>
internal sealed record XocDiaLiveFinished(long SessionId, string ResultRaw, string DealerName, DateTimeOffset StartTime, LiveBetRoundRecord? Round)
    : XocDiaLiveTelling;

/// <summary>A round of ours refunded with no Dealer result to tell (it never came, or an operator voided it before): its bettors are told.</summary>
internal sealed record XocDiaLiveRefunded(LiveBetRoundRecord Round) : XocDiaLiveTelling;

/// <summary>The maintenance cover: 1967.</summary>
internal sealed record XocDiaLiveMaintenance(bool On) : XocDiaLiveTelling;

/// <summary>The public part of the table at a moment — what 1950 says to anyone (the receiver's own bets are added by its watcher).</summary>
/// <param name="RoundId">Our round on <paramref name="SessionId"/>, when there is one: whose standing the watcher reads for <c>b</c>.</param>
internal sealed record XocDiaLiveTableNow(
    long SessionId,
    long? RoundId,
    string DealerName,
    DateTimeOffset StartTime,
    int CountdownSeconds,
    int StopBetSeconds,
    IReadOnlyDictionary<short, long> Totals,
    int Players,
    IReadOnlyList<LiveResult> HistoryOldestFirst);

/// <summary>
/// What Xóc Đĩa Live's narrator tells, read by read (docs/THIET-KE-XOC-DIA-LIVE.md §5, §6): a pure state machine over the core's table view
/// and the clock — no I/O, no money. It only tells what the database holds (the view is read from it): "settled" is committed. The first
/// read only learns where the table is (a host starting tells nothing of the past). The narrator's loop only.
/// </summary>
internal sealed class XocDiaLiveStory
{
    /// <summary>How long a new Dealer round waits for ours before it is told with no betting: the driver sweeps each second, the table half.</summary>
    public static readonly TimeSpan OursGrace = TimeSpan.FromSeconds(2);

    /// <summary>How long a Dealer result waits for our round to end before it is told without money.</summary>
    public static readonly TimeSpan ResultGrace = TimeSpan.FromSeconds(15);

    /// <summary>The least time between two 1957: the upstream sends one a second.</summary>
    public static readonly TimeSpan BettingEvery = TimeSpan.FromSeconds(1);

    /// <summary>No new Dealer round for this long ⇒ the feed is dead: the maintenance cover (the owner's Q8 of 2026-11-13).</summary>
    public static readonly TimeSpan StaleFeed = TimeSpan.FromMinutes(3);

    private bool _primed;
    private long _toldStart = -1;
    private bool _toldStartOpen;
    private long _seenSession = -1;
    private DateTimeOffset _seenSessionAt;
    private long _toldFinish = -1;
    private long _seenResult = -1;
    private DateTimeOffset _seenResultAt;
    private long _toldRefund = -1;
    private DateTimeOffset _lastActivity;
    private bool _maintain;
    private IReadOnlyDictionary<short, long>? _toldTotals;
    private int _toldPlayers;
    private DateTimeOffset _toldBettingAt;

    /// <summary>Whether the maintenance cover is on as last told.</summary>
    public bool Maintain => _maintain;

    /// <summary>What to tell now, given the table and the clock.</summary>
    public IReadOnlyList<XocDiaLiveTelling> Next(LiveTableView view, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(view);
        var dealer = view.Table.Dealer;
        var round = view.Table.Round;
        var newestResult = view.Results.Count > 0 ? view.Results[0] : null;
        if (!_primed)
        {
            Prime(view, now);
            return [];
        }

        var told = new List<XocDiaLiveTelling>();
        if (dealer is not null && dealer.SessionId != _seenSession)
        {
            _seenSession = dealer.SessionId;
            _seenSessionAt = now;
            _lastActivity = now;
        }

        if (newestResult is not null && newestResult.SessionId != _seenResult)
        {
            _seenResult = newestResult.SessionId;
            _seenResultAt = now;
            _lastActivity = now;
        }

        // A result first: the Dealer opens its next round seconds after a result, and the client wants them in that order.
        if (newestResult is not null && newestResult.SessionId > _toldFinish)
        {
            var ours = round is not null && round.SessionId == newestResult.SessionId ? round : null;
            var ended = ours is { Status: LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided };
            if (ours is null || ended || now - _seenResultAt >= ResultGrace)
            {
                // A refunded round goes with its result once: a refund told before (no result then) is not told again.
                var tellRound = ours switch
                {
                    { Status: LiveBetRoundStatus.Settled } => ours,
                    { Status: LiveBetRoundStatus.Voided } when ours.Id > _toldRefund => ours,
                    _ => null,
                };
                told.Add(new XocDiaLiveFinished(
                    newestResult.SessionId,
                    newestResult.ResultRaw,
                    DealerOf(dealer, newestResult.SessionId),
                    StartOf(dealer, ours, newestResult),
                    tellRound));
                _toldFinish = newestResult.SessionId;
                if (tellRound is { Status: LiveBetRoundStatus.Voided })
                {
                    _toldRefund = tellRound.Id;
                }
            }
        }

        // A round of ours refunded and not told with a result: no result came (or it was told without money first) — its bettors are told.
        if (round is { Status: LiveBetRoundStatus.Voided } voided && voided.Id > _toldRefund
            && !(newestResult is not null && newestResult.SessionId == voided.SessionId && _toldFinish < voided.SessionId))
        {
            told.Add(new XocDiaLiveRefunded(voided));
            _toldRefund = voided.Id;
        }

        if (dealer is { ResultIn: false } open)
        {
            var ours = round is not null && round.SessionId == open.SessionId ? round : null;
            var takingBets = ours is { Status: LiveBetRoundStatus.Open };
            if (open.SessionId != _toldStart)
            {
                if (ours is not null || now - _seenSessionAt >= OursGrace)
                {
                    told.Add(new XocDiaLiveStarted(open.SessionId, takingBets ? CountdownSeconds(ours!.DealerClosesAt, now) : 0, open.DealerName ?? string.Empty,
                        open.OpensAt ?? ours?.OpensAt ?? now, open.JackpotAmount ?? 0));
                    _toldStart = open.SessionId;
                    _toldStartOpen = takingBets;
                    _toldTotals = null;
                    _toldPlayers = 0;
                }
            }
            else if (!_toldStartOpen && takingBets)
            {
                // Ours opened after the round was told without betting: told again, with its countdown.
                told.Add(new XocDiaLiveStarted(open.SessionId, CountdownSeconds(ours!.DealerClosesAt, now), open.DealerName ?? string.Empty, open.OpensAt ?? ours.OpensAt,
                    open.JackpotAmount ?? 0));
                _toldStartOpen = true;
            }

            if (takingBets && _toldStart == open.SessionId && now - _toldBettingAt >= BettingEvery
                && (_toldTotals is null ? view.Table.Totals.Count > 0 || view.Table.Players > 0 : !SameTotals(_toldTotals, view.Table.Totals) || _toldPlayers != view.Table.Players))
            {
                told.Add(new XocDiaLiveBetting(view.Table.Totals, view.Table.Players));
                _toldTotals = view.Table.Totals;
                _toldPlayers = view.Table.Players;
                _toldBettingAt = now;
            }
        }

        var stale = now - _lastActivity >= StaleFeed;
        if (stale != _maintain)
        {
            _maintain = stale;
            told.Add(new XocDiaLiveMaintenance(stale));
        }

        return told;
    }

    /// <summary>The table as 1950 shows it at <paramref name="now"/>: the newest Dealer round, and ours when it is on that round.</summary>
    public static XocDiaLiveTableNow TableNow(LiveTableView view, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(view);
        var dealer = view.Table.Dealer;
        var round = view.Table.Round;
        var session = dealer?.SessionId ?? round?.SessionId ?? 0;
        // A refunded round shows nothing on the table: its money went back.
        var ours = round is { Status: not LiveBetRoundStatus.Voided } && round.SessionId == session ? round : null;
        IReadOnlyDictionary<short, long> totals = ours is null ? new Dictionary<short, long>() : view.Table.Totals;
        return new XocDiaLiveTableNow(
            session,
            ours?.Id,
            dealer?.DealerName ?? string.Empty,
            dealer?.OpensAt ?? ours?.OpensAt ?? now,
            ours is { Status: LiveBetRoundStatus.Open } && dealer is { ResultIn: false } ? CountdownSeconds(ours.DealerClosesAt, now) : 0,
            ours is null ? DefaultStopBetSeconds : StopBetSeconds(ours),
            totals,
            ours is null ? 0 : view.Table.Players,
            [.. view.Results.Reverse()]);
    }

    /// <summary>The client's own default <c>stopBetSecond</c> (XocDiaLiveStreamController.ts:258): the core's default margin.</summary>
    public const int DefaultStopBetSeconds = 3;

    /// <summary>
    /// Whole seconds to the Dealer's close, rounded DOWN: the client counts whole seconds and stops at <c>stopBetSecond</c> (rounded up), so it
    /// stops no later than our close (docs/THIET-KE-XOC-DIA-LIVE.md §6). Never below 0.
    /// </summary>
    public static int CountdownSeconds(DateTimeOffset dealerClosesAt, DateTimeOffset now)
    {
        var left = dealerClosesAt - now;
        return left <= TimeSpan.Zero ? 0 : (int)Math.Min(int.MaxValue, Math.Floor(left.TotalSeconds));
    }

    /// <summary>Whole seconds from our close to the Dealer's, rounded UP (§6).</summary>
    public static int StopBetSeconds(LiveBetRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var margin = round.DealerClosesAt - round.ClosesAt;
        return margin <= TimeSpan.Zero ? 0 : (int)Math.Ceiling(margin.TotalSeconds);
    }

    /// <summary>The gates the red faces win, by wire name, for <c>betTypeResult</c>; none for a result the rules do not read.</summary>
    public static IReadOnlyList<string> WinningGates(string resultRaw) =>
        XocDiaLiveRules.TryReadReds(resultRaw, out var reds) ? [.. XocDiaLiveGates.Winning(reds).Select(XocDiaLiveGates.WireName)] : [];

    private void Prime(LiveTableView view, DateTimeOffset now)
    {
        var dealer = view.Table.Dealer;
        var round = view.Table.Round;
        _primed = true;
        _lastActivity = now;
        _seenSession = dealer?.SessionId ?? -1;
        _seenSessionAt = now;
        _seenResult = view.Results.Count > 0 ? view.Results[0].SessionId : -1;
        _seenResultAt = now;
        _toldFinish = _seenResult;
        _toldRefund = round is { Status: LiveBetRoundStatus.Voided } ? round.Id : -1;
        if (dealer is { ResultIn: false })
        {
            _toldStart = dealer.SessionId;
            _toldStartOpen = round is not null && round.SessionId == dealer.SessionId && round.Status == LiveBetRoundStatus.Open;
        }
    }

    private static string DealerOf(LiveDealerRound? dealer, long session) =>
        dealer is not null && dealer.SessionId == session ? dealer.DealerName ?? string.Empty : dealer?.DealerName ?? string.Empty;

    private static DateTimeOffset StartOf(LiveDealerRound? dealer, LiveBetRoundRecord? ours, LiveResult result) =>
        (dealer is not null && dealer.SessionId == result.SessionId ? dealer.OpensAt : null) ?? result.OpensAt ?? ours?.OpensAt ?? result.RecordedAt;

    private static bool SameTotals(IReadOnlyDictionary<short, long> a, IReadOnlyDictionary<short, long> b) =>
        a.Count == b.Count && a.All(entry => b.TryGetValue(entry.Key, out var amount) && amount == entry.Value);
}
