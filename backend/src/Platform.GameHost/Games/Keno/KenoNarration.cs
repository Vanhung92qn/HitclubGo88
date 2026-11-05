using Games.Keno;
using Platform.Infrastructure.Games.Keno;
using Platform.Protocol.Keno;

namespace Platform.GameHost.Games.Keno;

/// <summary>The table as this host shows it now: the round, the phase it is told in, the money on its gates, its facts, its ticket boxes.</summary>
/// <param name="Reveal">What phase 3 reveals: from phase 3 of a round whose bets were closed, never before (<see cref="ResultShown"/>).</param>
/// <param name="Wins">
/// What the round pays, from its balls, side bets and tickets by the settlement's own rules: with the reveal — the ticket marks of phase 3 read
/// it —, the money told only in phase 4 of a settled round.
/// </param>
/// <param name="TableVersion">
/// The version of the <c>tsu</c> that told this phase. A join or a catch-up tells the table one below it: a <c>tsu</c> of this phase or a later
/// one, queued after the join by the narrator, is then never older than what the client holds (BTGameStateTable.ts:209-224 panics on that).
/// </param>
internal sealed record KenoView(
    KenoRoundRecord Round,
    KenoPhase Phase,
    DateTimeOffset Starts,
    DateTimeOffset End,
    IReadOnlyDictionary<int, long> GateTotals,
    KenoTableFacts Facts,
    IReadOnlyList<KenoTicketBoardLine> Board,
    KenoReveal? Reveal,
    KenoRoundWins? Wins,
    long TableVersion = 0,
    KenoJackpotMeters? Meters = null,
    KenoJackpotShown? Jackpot = null)
{
    /// <summary>The balls may be told: phase 3 or 4 of a round whose bets were closed — never of one refunded, never before its reveal.</summary>
    public bool ResultShown => Phase >= KenoPhase.ShowResult && Round.Status is KenoRoundStatus.Closed or KenoRoundStatus.Settled && Reveal is not null;

    /// <summary>The wins may be told: phase 4 of a settled round.</summary>
    public bool WinsShown => Phase == KenoPhase.Finish && Round.Status == KenoRoundStatus.Settled && Wins is not null;

    public long StartsMilliseconds => Starts.ToUnixTimeMilliseconds();

    public long EndMilliseconds => End.ToUnixTimeMilliseconds();
}

/// <summary>Pure rules of what the table tells: the phase a round is shown in, the reveal, the wins, the table's facts, the ticket boxes.</summary>
internal static class KenoNarration
{
    /// <summary>The settled rounds the table's facts are drawn from at a round's opening: the road (12), the last result, hot and cold (50).</summary>
    public const int ResultsRead = 50;

    /// <summary>A phase held past its end (a settlement late, no next round yet) is told to end this much later.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Whose the virtual table's crowd money and tickets are in a round's wins: nobody's — never seated, never a recipient —, so the frames tell its
    /// wins under "a" with every other player who is not seated (as Roulette's).
    /// </summary>
    public const long CrowdBettor = 0;

    /// <summary>The side gates' chips the client is told (<c>rob</c>, docs/THIET-KE-KENO.md §4.1: the client's own, Config3995.ts:48), whole coins.</summary>
    public static readonly IReadOnlyList<long> Chips =
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 50_000_000];

    /// <summary>The ticket panel's steps (<c>ron</c>, §4.1: the rules image's +10K +50K +100K +500K +1M), whole coins.</summary>
    public static readonly IReadOnlyList<long> TicketSteps = [10_000, 50_000, 100_000, 500_000, 1_000_000];

    /// <summary>
    /// The phase a round is told in at <paramref name="now"/> (the database's clock), and its window. The clock decides, the round's status bounds
    /// it: an open round past its close is shown locked until its reveal — no bet is taken after closes_at whatever the status, and the balls do
    /// not exist before the close —; a closed one is held in phase 3 until it is settled — its <c>pfe</c> needs the settlement. A refunded one is
    /// held LOCKED, never phase 3 or 4: it has no balls; the next round's phase 0 clears it. A phase past its end is told to end <see cref="Hold"/>
    /// later, so the client waits rather than giving up on it.
    /// </summary>
    public static (KenoPhase Phase, DateTimeOffset Starts, DateTimeOffset End) Shown(KenoRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        var times = round.Times;
        var window = times.PhaseAt(now);
        (KenoPhase Phase, DateTimeOffset Starts, DateTimeOffset End) shown = round.Status switch
        {
            KenoRoundStatus.Open when window.Phase >= KenoPhase.EndBetting => (KenoPhase.EndBetting, times.Closes, times.Reveals),
            KenoRoundStatus.Closed when window.Phase == KenoPhase.Finish => (KenoPhase.ShowResult, times.Reveals, times.Settles),
            KenoRoundStatus.Voiding or KenoRoundStatus.Voided when window.Phase >= KenoPhase.EndBetting => (KenoPhase.EndBetting, times.Closes, times.Reveals),
            KenoRoundStatus.Voiding or KenoRoundStatus.Voided => (KenoPhase.EndBetting, round.ClosedAt ?? now, times.Reveals),
            _ => (window.Phase, window.Starts, window.DeclaredEnd),
        };

        return shown.End < now + Hold && now >= shown.Starts && IsHeld(round, shown.Phase, now)
            ? shown with { End = now + Hold }
            : shown;
    }

    /// <summary>A settled round as the table shows the past: its balls in the order they fell, their total, its Tài / Xỉu / 205 code.</summary>
    public static KenoPastRound Past(Draw draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        return new KenoPastRound([.. draw.Order], draw.Total, Gates.TaiXiuCode(draw));
    }

    /// <summary>The table's facts with the balls of the newest settled rounds, newest first: its limits, rates, chips and steps, road, last result, hot and cold.</summary>
    public static KenoTableFacts Facts(KenoOptions options, IReadOnlyList<Draw> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(newestFirst);
        var (hot, cold) = newestFirst.Count == 0 ? ([], []) : RoundStatistics.TableMarksOf(newestFirst);
        return new KenoTableFacts(
            [.. Enumerable.Range(1, KenoWire.GateCount).Select(options.Limits.Of)],
            options.Limits.Tickets,
            [.. Gates.All.Select(Paytable.ReturnHundredths)],
            [.. TicketPaytable.Tiers.Select(tier => new KenoTicketRate(tier.Numbers, tier.Hits, tier.ReturnHundredths))],
            Chips,
            TicketSteps,
            [.. newestFirst.Take(KenoWire.RoadLength).Select(Gates.TaiXiuCode)],
            newestFirst.Count > 0 ? Past(newestFirst[0]) : null,
            hot,
            cold);
    }

    /// <summary>
    /// What phase 3 reveals of a closed or settled round: its balls as they fall, the gates they win, the balls that make a gate sure on the way,
    /// and the previous round's balls the tray gives back first — the order of <c>lhr</c>, rising (<paramref name="previous"/>, the round the
    /// table showed as its last when this one opened). A round without balls has nothing to reveal: asking is a bug of the narrator.
    /// </summary>
    public static KenoReveal Reveal(KenoRoundRecord round, KenoPastRound? previous)
    {
        ArgumentNullException.ThrowIfNull(round);
        var balls = round.Balls ?? throw new InvalidOperationException($"Keno round {round.Id} has no balls to tell.");
        return new KenoReveal(
            [.. balls.Order],
            balls.Total,
            Gates.TaiXiuCode(balls),
            Gates.Winning(balls),
            [.. SureWins.Of(balls).Select(mark => new KenoSureWin(mark.Ball, mark.Gates))],
            previous is null ? [] : [.. previous.Balls.Order()]);
    }

    /// <summary>
    /// What the round pays, gate by gate, ticket by ticket and player by player, from its balls, side bets and tickets: the settlement's own rules
    /// (<see cref="RoundRules.Settle"/>), so the frames tell exactly what the ledger moves. Each ticket with its numbers that fell and its
    /// threshold (<see cref="TicketPaytable.Threshold"/>): the client lights it at that many hits. With what the virtual table showed bet
    /// (<paramref name="shown"/>), settled by the same rules on the same balls: its guests among the players, under their ids; its crowd as one
    /// more bettor, <see cref="CrowdBettor"/>. The crowd's tickets are not settled: they are only counted on the "soi số" boxes.
    /// </summary>
    public static KenoRoundWins Wins(
        KenoRoundRecord round, IReadOnlyList<PlacedBet> bets, IReadOnlyList<PlacedTicket> tickets, IReadOnlyList<long> seated, KenoShownBets? shown = null)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(seated);
        var balls = round.Balls ?? throw new InvalidOperationException($"Keno round {round.Id} has no balls to settle by.");
        if (shown is { } virtualBets && (virtualBets.Guests.Count > 0 || virtualBets.Crowd.Count > 0))
        {
            // The virtual bets after the players', in their order: the rules take every bet once, in the order it was placed.
            var next = bets.Count > 0 ? bets.Max(bet => bet.BetId) : 0;
            bets =
            [
                .. bets,
                .. virtualBets.Guests.Select(bet => bet with { BetId = ++next }),
                .. virtualBets.Crowd.OrderBy(gate => gate.Key).Select(gate => new PlacedBet(++next, CrowdBettor, gate.Key, gate.Value)),
            ];
        }

        var outcome = RoundRules.Settle(balls, bets, tickets);
        var players = outcome.Players.ToDictionary(
            player => player.PlayerId,
            player => new KenoPlayerWins(
                player.PlayerId,
                [.. outcome.Bets.Where(bet => bet.PlayerId == player.PlayerId)
                    .GroupBy(bet => bet.GateId)
                    .OrderBy(gate => gate.Key)
                    .Select(gate => new KenoGateWin(gate.Key, gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Returned)))],
                [.. outcome.Tickets.Where(ticket => ticket.Ticket.PlayerId == player.PlayerId)
                    .OrderBy(ticket => ticket.Ticket.Index)
                    .Select(ticket => new KenoTicketWin(
                        ticket.Ticket.Index,
                        ticket.Matched,
                        TicketPaytable.Threshold(ticket.Ticket.Numbers.Count),
                        ticket.Ticket.Amount,
                        ticket.Returned,
                        ticket.Jackpot is { } tier ? (int)tier : null))]));
        return new KenoRoundWins(seated, players);
    }

    /// <summary>The "soi số" boxes of the round's tickets so far: six, then eight (<see cref="TicketBoard"/>).</summary>
    public static IReadOnlyList<KenoTicketBoardLine> Board(IReadOnlyList<PlacedTicket> tickets)
    {
        ArgumentNullException.ThrowIfNull(tickets);
        return [.. new[] { JackpotTier.Six, JackpotTier.Eight }
            .Select(tier => TicketBoard.Of(tier, tickets.Select(ticket => ticket.Numbers)))
            .Select(line => new KenoTicketBoardLine((int)line.Tier, line.Tickets, line.Bands))];
    }

    /// <summary>
    /// The side bets placed since the table's last <c>tbr</c>, as its <c>lbd</c> tells them: a seated player's by gate under its id, in seat order;
    /// everybody else's summed by gate, with the virtual table's crowd (<paramref name="crowd"/>, by gate).
    /// </summary>
    public static KenoNewBets NewBets(IReadOnlyList<PlacedBet> bets, IReadOnlyList<long> seated, IReadOnlyDictionary<int, long>? crowd = null)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(seated);
        if (bets.Count == 0 && (crowd is null || crowd.Count == 0))
        {
            return KenoNewBets.None;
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

        return new KenoNewBets(
            [.. bySeated.OrderBy(pair => seatOf[pair.Key]).Select(pair => new KenoPlayerBets(pair.Key, pair.Value))],
            others);
    }

    /// <summary>Whether the phase stays past its end: the close, the settlement or the next round has not come yet.</summary>
    private static bool IsHeld(KenoRoundRecord round, KenoPhase phase, DateTimeOffset now) =>
        phase switch
        {
            KenoPhase.Finish => now >= round.Times.Ends,
            KenoPhase.ShowResult => round.Status == KenoRoundStatus.Closed,
            KenoPhase.EndBetting => round.IsLive || round.Status == KenoRoundStatus.Voided,
            _ => false,
        };
}
