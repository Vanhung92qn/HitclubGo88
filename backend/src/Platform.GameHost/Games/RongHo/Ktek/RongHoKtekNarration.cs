using Games.RongHo;
using Games.RongHo.Ktek;
using Platform.Infrastructure.Games.RongHo;
using Platform.Protocol.RongHo.Ktek;

namespace Platform.GameHost.Games.RongHo.Ktek;

/// <summary>The table as this host shows it now: the round, the phase it is told in, the money on its gates, its facts.</summary>
/// <param name="Wins">What the round paid: in phase 3 of a settled round only.</param>
/// <param name="TableVersion">
/// The version of the <c>tsu</c> that told this phase. A join or a catch-up tells the table one below it: a <c>tsu</c> of
/// this phase or a later one, queued after the join by the narrator, is then never older than what the client holds
/// (BTGameStateTable3919.js:353-368 panics on that).
/// </param>
internal sealed record RongHoKtekView(
    RongHoRoundRecord Round,
    RongHoKtekPhase Phase,
    DateTimeOffset Starts,
    DateTimeOffset End,
    IReadOnlyDictionary<int, long> GateTotals,
    RongHoKtekTableFacts Facts,
    RongHoKtekRoundWins? Wins,
    long TableVersion = 0)
{
    /// <summary>The cards may be told: phase 3 of a round whose bets were closed — never of one refunded.</summary>
    public bool ResultShown => Phase == RongHoKtekPhase.Result && Round.Status is RongHoRoundStatus.Closed or RongHoRoundStatus.Settled;

    /// <summary>
    /// The commitment the table shows until its key comes: the hash the round was OPENED with (its column), the same before
    /// and after a close that steered the cards (<see cref="RongHoRoundRecord.Steered"/>). A round that is never revealed
    /// keeps showing it.
    /// </summary>
    public string? Md5 => ResultShown ? null : Round.Commitment?.Md5;

    public long StartsMilliseconds => Starts.ToUnixTimeMilliseconds();

    public long EndMilliseconds => End.ToUnixTimeMilliseconds();
}

/// <summary>Pure rules of what the 3919 table tells: the phase a round is shown in, the reveal, the wins, the table's facts.</summary>
internal static class RongHoKtekNarration
{
    /// <summary>The finished rounds the road (<c>rh</c>) is told with, newest first (GD:44 MAX_RESULT_HISTORY).</summary>
    public const int RoadLength = RongHoKtekWire.ResultHistoryKept;

    /// <summary>Who the virtual crowd's bets are settled as, within <see cref="Wins"/> only: no player's id (ids start at 1).</summary>
    public const long CrowdBettor = 0;

    /// <summary>What the corner prints after the game's name (<c>gv</c>, GW:688): this host's own label.</summary>
    public const string ServerVersion = "1.0.0";

    /// <summary>A phase held past its end (a settlement late, no next round yet) is told to end this much later.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(3);

    /// <summary>The client's chips (Config3919.js:28 <c>CHIPS.rob</c>), whole coins; the first is the least bet.</summary>
    public static readonly IReadOnlyList<long> Chips =
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 50_000_000];

    /// <summary>
    /// The phase a round is told in at <paramref name="now"/> (the database's clock), and its window. The clock decides, the
    /// round's status bounds it: an open round past its close is shown locked (no bet is taken after closes_at whatever the
    /// status); a closed one stays in phase 3 until it is settled — its <c>pfe</c> needs the settlement. A refunded one is
    /// held LOCKED — never phase 3: the client draws a phase-3 table's cards and its winning boxes without a check
    /// (GW:1394-1408) and a refunded round paid nobody; the next round's phase 0 clears the table. A phase past its end is
    /// told to end <see cref="Hold"/> later, so the client waits rather than giving up on it.
    /// </summary>
    public static (RongHoKtekPhase Phase, DateTimeOffset Starts, DateTimeOffset End) Shown(RongHoRoundRecord round, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        var times = round.Times;
        var window = RongHoKtekPhases.PhaseAt(times, now);
        (RongHoKtekPhase Phase, DateTimeOffset Starts, DateTimeOffset End) shown = round.Status switch
        {
            RongHoRoundStatus.Open when window.Phase >= RongHoKtekPhase.Locked => (RongHoKtekPhase.Locked, times.Closes, times.Reveals),
            RongHoRoundStatus.Voiding or RongHoRoundStatus.Voided when window.Phase >= RongHoKtekPhase.Locked =>
                (RongHoKtekPhase.Locked, times.Closes, times.Reveals),
            RongHoRoundStatus.Voiding or RongHoRoundStatus.Voided => (RongHoKtekPhase.Locked, round.ClosedAt ?? now, times.Reveals),
            _ => (window.Phase, window.Starts, window.DeclaredEnd),
        };

        return shown.End < now + Hold && now >= shown.Starts && IsHeld(round, shown.Phase, now)
            ? shown with { End = now + Hold }
            : shown;
    }

    /// <summary>The cards as <c>rg</c> carries them: each side's bundle card number and rank, and the result type.</summary>
    public static RongHoKtekResult Result(Coup coup) => new(
        RongHoKtekCards.Code(coup.DragonCard),
        coup.DragonCard.Rank,
        RongHoKtekCards.Code(coup.TigerCard),
        coup.TigerCard.Rank,
        coup.ResultCode);

    /// <summary>
    /// What opens a round's MD5: its stored key and key index, and the visible half the CARDS make
    /// (<see cref="RongHoKtekCommitment.KeyROf"/>). 🔴 <c>keyR</c> comes from the round's OWN cards as they stand now, so a
    /// close that steered them reveals a key that no longer opens the published hash — which is what the lever costs, and why
    /// <see cref="RongHoRoundRecord.Steered"/> is written. A round without a commitment has no reveal.
    /// </summary>
    public static RongHoKtekReveal? Reveal(RongHoRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return round.Commitment is { } commitment
            ? new RongHoKtekReveal(commitment.Key, RongHoKtekCommitment.KeyROf(round.Coup), commitment.KeyIndex)
            : null;
    }

    /// <summary>
    /// The table's facts with the rounds whose cards have been shown, newest first: its caps, its rates, its chips, the road
    /// and the key of the newest round BEFORE <paramref name="currentGn"/> — the <c>lMd5</c> box the player may still check.
    /// </summary>
    public static RongHoKtekTableFacts Facts(RongHoOptions options, IReadOnlyList<RongHoRoundRecord> shownNewestFirst, long currentGn)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(shownNewestFirst);
        return new RongHoKtekTableFacts(
            [.. RongHoKtekGates.All.Select(gate => options.Limits.Of((int)gate))],
            [.. RongHoKtekGates.All.Select(gate => RongHoKtekPaytable.Rate(RongHoKtekPaytable.ListedReturnUnits(gate)))],
            Chips,
            [.. shownNewestFirst.Where(round => round.Gn < currentGn).Take(RoadLength).Select(round => round.Coup.ResultCode)],
            ServerVersion,
            shownNewestFirst.FirstOrDefault(round => round.Gn < currentGn) is { } last ? Reveal(last) : null);
    }

    /// <summary>
    /// The facts a new round's phase 0 goes out with, and the <c>lhr</c> beside them: the road without its newest result,
    /// which the client unshifts onto the road itself (GW:716-731) — sent in both places it would show twice.
    /// </summary>
    public static (RongHoKtekTableFacts Facts, int? LastResultType) Opening(RongHoKtekTableFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return facts.ResultHistory.Count == 0
            ? (facts, null)
            : (facts with { ResultHistory = [.. facts.ResultHistory.Skip(1)] }, facts.ResultHistory[0]);
    }

    /// <summary>
    /// <c>sc</c>: the side whose card this player may peel — the side it has more money on, Rồng and the eight gates of its
    /// card against Hổ and the eight of its own; level, Rồng (contract §10, the lead's answer of 2026-12-27). The tie gate
    /// is neither side's. A player with nothing in the round peels Rồng.
    /// </summary>
    public static int SqueezeSide(IReadOnlyDictionary<int, long> stakes)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        long dragon = 0;
        long tiger = 0;
        foreach (var (gateId, amount) in stakes)
        {
            if (!RongHoKtekGates.IsValid(gateId))
            {
                continue;
            }

            var gate = RongHoKtekGates.Of(gateId);
            if (gate == RongHoKtekGate.Dragon || RongHoKtekGates.SideOf(gate) == RongHoKtekSide.Dragon)
            {
                dragon += amount;
            }
            else if (gate == RongHoKtekGate.Tiger || RongHoKtekGates.SideOf(gate) == RongHoKtekSide.Tiger)
            {
                tiger += amount;
            }
        }

        return tiger > dragon ? RongHoKtekWire.Tiger : RongHoKtekWire.Dragon;
    }

    /// <summary>
    /// What the round paid, gate by gate and player by player, from its bets and its cards — the settlement's own rules
    /// (<see cref="RongHoKtekRules.Settle"/>), so the frames tell exactly what the ledger moved. With what the virtual table
    /// showed bet (<paramref name="shown"/>, <see cref="RongHoKtekVirtualTable"/>), settled by the same rules on the same
    /// cards: its guests among the players, under their ids; its crowd as one more bettor, <see cref="CrowdBettor"/> — never
    /// seated, never a recipient —, which the frames tell under "a" with every other player the table does not draw.
    /// </summary>
    public static RongHoKtekRoundWins Wins(
        RongHoRoundRecord round,
        IReadOnlyList<PlacedBet> bets,
        IReadOnlyList<long> seated,
        RongHoKtekShownBets? shown = null)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(seated);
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

        var outcome = RongHoKtekRules.Settle(bets, round.Coup);
        var gateNet = outcome.Bets
            .Where(bet => bet.Returned > 0)
            .GroupBy(bet => bet.GateId)
            .ToDictionary(group => group.Key, group => group.Sum(bet => bet.Returned - bet.Amount));
        var players = outcome.Bets
            .Where(bet => bet.PlayerId != CrowdBettor)
            .GroupBy(bet => bet.PlayerId)
            .ToDictionary(
                group => group.Key,
                group => new RongHoKtekPlayerWins(
                    group.Key,
                    [.. group.GroupBy(bet => bet.GateId)
                        .OrderBy(gate => gate.Key)
                        .Select(gate => new RongHoKtekGateWin(gate.Key, gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Returned)))]));
        var crowd = outcome.Bets
            .Where(bet => bet.PlayerId == CrowdBettor && bet.Returned > 0)
            .GroupBy(bet => bet.GateId)
            .ToDictionary(group => group.Key, group => group.Sum(bet => bet.Returned));
        return new RongHoKtekRoundWins(Result(round.Coup), outcome.WinningGates, gateNet, seated, players) { Crowd = crowd };
    }

    /// <summary>
    /// The bets placed since the table's last <c>tbr</c>, as its <c>lbd</c> tells them: a seated player's by gate under its
    /// id, in seat order; everybody else's summed by gate, with the virtual table's crowd (<paramref name="crowd"/>, by
    /// gate) — the players' and the virtual table's guests' alike (<see cref="RongHoKtekVirtualTable"/>).
    /// </summary>
    public static RongHoKtekNewBets NewBets(IReadOnlyList<PlacedBet> bets, IReadOnlyList<long> seated, IReadOnlyDictionary<int, long>? crowd = null)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(seated);
        if (bets.Count == 0 && (crowd is null || crowd.Count == 0))
        {
            return RongHoKtekNewBets.None;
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

        return new RongHoKtekNewBets(
            [.. bySeated.OrderBy(pair => seatOf[pair.Key]).Select(pair => new RongHoKtekPlayerBets(pair.Key, pair.Value))],
            others);
    }

    /// <summary>Whether the phase stays past its end: the settlement or the next round has not come yet.</summary>
    private static bool IsHeld(RongHoRoundRecord round, RongHoKtekPhase phase, DateTimeOffset now) =>
        phase switch
        {
            RongHoKtekPhase.Result => round.Status == RongHoRoundStatus.Closed || now >= round.Times.Ends,
            RongHoKtekPhase.Locked => round.Status is RongHoRoundStatus.Open or RongHoRoundStatus.Voiding or RongHoRoundStatus.Voided,
            _ => false,
        };
}
