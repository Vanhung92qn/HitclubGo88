using Games.Xeng;
using Platform.Infrastructure.Games.Xeng;
using Platform.Protocol.Xeng;

namespace Platform.GameHost.Games.Xeng;

/// <summary>The table as this host shows it now: the round, the phase it is told in, the money on its gates, its facts.</summary>
/// <param name="Shown">The result as the frames tell it: in phase 3 and 4 only (<see cref="XengNarration.Shown"/>).</param>
/// <param name="Wins">What the round paid: in phase 4 of a settled round only.</param>
/// <param name="TableVersion">
/// The version of the <c>tsu</c> that told this phase. A join or a catch-up tells the table one below it: a <c>tsu</c> of this phase or a
/// later one, queued after the join by the narrator, is then never older than what the client holds (GameState3985.ts:234 panics on that).
/// </param>
internal sealed record XengView(
    XengRoundRecord Round,
    XengPhase Phase,
    DateTimeOffset Starts,
    DateTimeOffset End,
    IReadOnlyDictionary<int, long> GateTotals,
    XengTableFacts Facts,
    XengShown? Result,
    XengRoundWins? Wins,
    long TableVersion = 0)
{
    public long StartsMilliseconds => Starts.ToUnixTimeMilliseconds();

    public long EndMilliseconds => End.ToUnixTimeMilliseconds();
}

/// <summary>Pure rules of what the table tells: the phase a round is shown in, the result and when it may be told, the wins, the table's facts.</summary>
internal static class XengNarration
{
    /// <summary>A held phase (its close, its settlement or the next round not come yet) is told to end at least this much later than now.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How much later than the round's own time the client is told phases 3 and 4 end: their next frame waits for the server — the settlement, the next
    /// round's opening — and goes a tick of the narrator after the database has done it, while the client waits for it its end and one second more
    /// before it panics and asks the state (GameState3985.ts:209-227). Measured on the real client (e2e/xeng-flow.mjs, 2026-11-06): phase 4's tsu came
    /// 1.07 s after phase 3's end on a loaded machine, and the client went to panic. Told one second later, the light still stops before the end it is
    /// told (the client spreads its run over that time, RollerSymbols3985.ts:411-437), and the next frame comes within it.
    /// </summary>
    public static readonly TimeSpan Tail = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The phase a round is told in at <paramref name="now"/> (the database's clock), and its window. The clock decides, the round's status bounds it:
    /// <list type="bullet">
    /// <item>an open round past its close is shown locked (phase 2): no bet is taken after closes_at whatever the status, and it has no result to light;</item>
    /// <item>a closed round is locked until its reveal, then lights its result (phase 3) — and is held there until it is settled: phase 4's frames need the settlement;</item>
    /// <item>a refunded round is held LOCKED, never phase 3 or 4: it has no result, and without one the client lights nothing and its finish throws
    ///   (docs/HOP-DONG-XENG.md §5.6); the next round's phase 0 clears it.</item>
    /// </list>
    /// A held phase (one that waits for the server, <see cref="IsHeld"/>) is told to end no sooner than <see cref="Hold"/> from now, so the client waits for
    /// it rather than giving up on it.
    /// </summary>
    public static (XengPhase Phase, DateTimeOffset Starts, DateTimeOffset End) Shown(XengRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        var times = round.Times;
        var window = times.PhaseAt(now);
        (XengPhase Phase, DateTimeOffset Starts, DateTimeOffset End) shown = round.Status switch
        {
            XengRoundStatus.Open when window.Phase >= XengPhase.EndBetting => (XengPhase.EndBetting, times.Closes, times.Reveals),
            XengRoundStatus.Closed when window.Phase == XengPhase.Finish => (XengPhase.ShowResult, times.Reveals, times.Settles),
            XengRoundStatus.Voiding or XengRoundStatus.Voided when window.Phase >= XengPhase.EndBetting => (XengPhase.EndBetting, times.Closes, times.Reveals),
            XengRoundStatus.Voiding or XengRoundStatus.Voided => (XengPhase.EndBetting, round.ClosedAt ?? now, times.Reveals),
            _ => (window.Phase, window.Starts, window.DeclaredEnd),
        };

        if (shown.Phase is XengPhase.ShowResult or XengPhase.Finish)
        {
            shown = shown with { End = shown.End + Tail };
        }

        return shown.End < now + Hold && now >= shown.Starts && IsHeld(round, shown.Phase, now)
            ? shown with { End = now + Hold }
            : shown;
    }

    /// <summary>
    /// What phases 3 and 4 tell of a round whose result the close wrote — the score, the cells the light stops on, the gates they pay — with
    /// <paramref name="restCell"/>, where the light stands as it starts. A round without one has nothing to tell: asking is a bug of the narrator.
    /// </summary>
    public static XengShown Result(XengRoundRecord round, int restCell)
    {
        ArgumentNullException.ThrowIfNull(round);
        var result = round.Result ?? throw new InvalidOperationException($"Xeng round {round.Id} has no result to tell.");
        return new XengShown(result.Score, result.Cells, RoundRules.WinningGates(result), result.IsJackpot, restCell);
    }

    /// <summary>Where the light stands as the next round starts: where the last settled one left it (cell 1 when there is none, as the client's own start).</summary>
    public static int RestCell(IReadOnlyList<RoundResult> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        return newestFirst.Count == 0 ? 1 : newestFirst[0].Rest;
    }

    /// <summary>The table's facts with the results of the newest settled rounds, newest first: its limits, boxes, chips, ring and history strip.</summary>
    public static XengTableFacts Facts(XengOptions options, IReadOnlyList<RoundResult> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(newestFirst);
        return new XengTableFacts(
            [.. Gates.All.Select(gate => options.Limits.Of((int)gate))],
            [.. Gates.All.Select(Paytable.BoxReturnOf)],
            options.Chips,
            [.. Ring.Kinds.Select(kind => (int)kind)],
            Road(newestFirst));
    }

    /// <summary>The history strip: each round's side and the kind of the cell the light stopped on (LUCKY's clover, JACKPOT's crown), newest first.</summary>
    public static IReadOnlyList<XengRoadCell> Road(IReadOnlyList<RoundResult> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        return [.. newestFirst.Take(XengWire.RoadLength).Select(result => new XengRoadCell((int)result.Side, (int)Ring.KindAt(result.Stop)))];
    }

    /// <summary>
    /// What the round paid, gate by gate and player by player, from its bets and its result: the settlement's own rules (<see cref="RoundRules.Settle"/>),
    /// so the frames tell exactly what the ledger moved. A player's name as <paramref name="names"/> has it (the JACKPOT board names every winner), its id
    /// when it has none. With the virtual table's bets (<paramref name="shown"/>), settled on the same result: its guests among the players, under their ids;
    /// its crowd as one more bettor, <see cref="XengWire.CrowdBettor"/> — never seated, never a recipient, never on the JACKPOT board —, which the frames
    /// tell under "a" with every other player who is not seated. Nothing of it reaches the ledger: the settlement settled the players' bets alone.
    /// </summary>
    public static XengRoundWins Wins(
        XengRoundRecord round, IReadOnlyList<PlacedBet> bets, IReadOnlyList<long> seated, IReadOnlyDictionary<long, string> names, XengShownBets? shown = null)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(seated);
        ArgumentNullException.ThrowIfNull(names);
        var result = round.Result ?? throw new InvalidOperationException($"Xeng round {round.Id} has no result to settle by.");
        if (shown is { } virtualBets && (virtualBets.Guests.Count > 0 || virtualBets.Crowd.Count > 0))
        {
            // The virtual bets after the players', in their order: the rules take every bet once, in the order it was placed.
            var next = bets.Count > 0 ? bets.Max(bet => bet.BetId) : 0;
            bets =
            [
                .. bets,
                .. virtualBets.Guests.Select(bet => bet with { BetId = ++next }),
                .. virtualBets.Crowd.OrderBy(gate => gate.Key).Select(gate => new PlacedBet(++next, XengWire.CrowdBettor, gate.Key, gate.Value)),
            ];
        }

        var outcome = RoundRules.Settle(bets, result);
        var players = outcome.Bets
            .GroupBy(bet => bet.PlayerId)
            .ToDictionary(
                group => group.Key,
                group => new XengPlayerWins(
                    group.Key,
                    names.GetValueOrDefault(group.Key) ?? group.Key.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    [.. group.GroupBy(bet => bet.GateId)
                        .OrderBy(gate => gate.Key)
                        .Select(gate => new XengGateWin(gate.Key, gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Returned)))]));
        return new XengRoundWins(seated, players);
    }

    /// <summary>
    /// The bets placed since the table's last <c>tbr</c>, as its <c>lbd</c> tells them: a seated player's by gate under its id, in seat order; everybody else's
    /// summed by gate, with the virtual table's crowd (<paramref name="crowd"/>, by gate).
    /// </summary>
    public static XengNewBets NewBets(IReadOnlyList<PlacedBet> bets, IReadOnlyList<long> seated, IReadOnlyDictionary<int, long>? crowd = null)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(seated);
        if (bets.Count == 0 && (crowd is null || crowd.Count == 0))
        {
            return XengNewBets.None;
        }

        var seatOf = new Dictionary<long, int>(seated.Count);
        for (var seat = 0; seat < seated.Count; seat++)
        {
            seatOf.TryAdd(seated[seat], seat);
        }

        var bySeated = new Dictionary<long, Dictionary<int, long>>();
        var others = new Dictionary<int, long>();
        foreach (var bet in bets)
        {
            var gates = others;
            if (seatOf.ContainsKey(bet.PlayerId) && !bySeated.TryGetValue(bet.PlayerId, out gates))
            {
                bySeated[bet.PlayerId] = gates = [];
            }

            gates[bet.GateId] = gates.GetValueOrDefault(bet.GateId) + bet.Amount;
        }

        foreach (var (gate, amount) in crowd ?? new Dictionary<int, long>())
        {
            others[gate] = others.GetValueOrDefault(gate) + amount;
        }

        return new XengNewBets(
            [.. bySeated.OrderBy(pair => seatOf[pair.Key]).Select(pair => new XengPlayerBets(pair.Key, pair.Value))],
            others);
    }

    /// <summary>
    /// Whether the phase stays past its end: the next round has not come (phase 4), the settlement has not (phase 3), the close has not or the round
    /// is refunded (phase 2). A closed round's phase 2 is not held: its light starts at its reveal, on time, whatever the driver does.
    /// </summary>
    private static bool IsHeld(XengRoundRecord round, XengPhase phase, DateTimeOffset now) =>
        phase switch
        {
            XengPhase.Finish => now >= round.Times.Ends,
            XengPhase.ShowResult => round.Status == XengRoundStatus.Closed,
            XengPhase.EndBetting => round.Status is XengRoundStatus.Open or XengRoundStatus.Voiding or XengRoundStatus.Voided,
            _ => false,
        };
}
