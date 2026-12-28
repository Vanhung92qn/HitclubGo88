using Games.Sicbo;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Protocol.Sicbo;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>The table as this host shows it now: the round, the phase it is told in, the money on its gates, its facts.</summary>
/// <param name="Wins">What the round paid: in phase 4 of a settled round only.</param>
/// <param name="TableVersion">
/// The version of the <c>tsu</c> that told this phase. A join or a catch-up tells the table one below it: a <c>tsu</c> of
/// this phase or a later one, queued after the join by the narrator, is then never older than what the client holds
/// (BTGameStateTable.ts:209-224 panics on that).
/// </param>
internal sealed record SicboView(
    SicboRoundRecord Round,
    SicboPhase Phase,
    DateTimeOffset Starts,
    DateTimeOffset End,
    IReadOnlyDictionary<int, long> GateTotals,
    SicboTableFacts Facts,
    SicboRoundWins? Wins,
    long TableVersion = 0)
{
    /// <summary>The result may be told: phase 3 or 4 of a round whose bets were closed — never of one refunded.</summary>
    public bool ResultShown => Phase >= SicboPhase.ShowResult && Round.Status is SicboRoundStatus.Closed or SicboRoundStatus.Settled;

    /// <summary>
    /// The commitment is told until the result is (live: md5 in tsu 0–2 and in mst before phase 3): the MD5 the round was opened
    /// with (its column), the same before and after a close that steered it (V300; the owner's Q4 of 2026-11-06).
    /// </summary>
    public string? Md5 => Phase < SicboPhase.ShowResult ? Round.Md5 : null;

    /// <summary>
    /// Once the result shows in a round with a bonus: what each player gets back on the bonus gate
    /// (<see cref="SicboNarration.BonusWins"/>), the <c>gbr</c> of its own <c>pse</c>. Null otherwise.
    /// </summary>
    public IReadOnlyDictionary<long, long>? BonusWins { get; init; }

    /// <summary>
    /// The gates Tụ Phú Quý raised in this round, read once its result may be told (Sicbo Super only; empty for every
    /// other version, which has no such draw). They ride the player frames, never the table's.
    /// </summary>
    public IReadOnlyList<RaisedGate> RichGates { get; init; } = [];

    public long StartsMilliseconds => Starts.ToUnixTimeMilliseconds();

    public long EndMilliseconds => End.ToUnixTimeMilliseconds();
}

/// <summary>Pure rules of what the table tells: the phase a round is shown in, the result types, the table's facts.</summary>
internal static class SicboNarration
{
    /// <summary>Recent results told as <c>rh</c> (live: 12, newest first — its first is the type of <c>lhr</c> in every capture).</summary>
    public const int HistoryLength = 12;

    /// <summary>Rounds read back to find the last bonus (live <c>lbn</c> "10:10|14": fourteen rounds ago).</summary>
    public const int BonusLookBack = 100;

    /// <summary>A phase held past its end (a settlement late, no next round yet) is told to end this much later.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(3);

    /// <summary>Who the virtual crowd's bets are settled as, within <see cref="Wins"/> only: no player's id (ids start at 1).</summary>
    private const long CrowdBettor = 0;

    /// <summary>The live chips (docs/HOP-DONG-SICBO.md §9, Config3979.ts:52-59), whole coins.</summary>
    public static readonly IReadOnlyList<long> Chips =
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 50_000_000];

    /// <summary>The single-face gate's returns on one, two and three dice (live <c>er</c> "1:2,1:3,1:4").</summary>
    public static readonly IReadOnlyList<int> SingleFaceRates = [2, 3, 4];

    /// <summary>
    /// The phase a round is told in at <paramref name="now"/> (the database's clock), and its window. The clock decides, the
    /// round's status bounds it: an open round past its close is shown locked (no bet is taken after closes_at whatever the
    /// status); a closed one is held in phase 3 until it is settled — its <c>pfe</c> needs the settlement; a refunded one
    /// is shown finished, with no result. A phase past its end is told to end <see cref="Hold"/> later, so the client
    /// waits rather than giving up on it.
    /// </summary>
    public static (SicboPhase Phase, DateTimeOffset Starts, DateTimeOffset End) Shown(SicboRoundRecord round, RoundSchedule schedule, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(schedule);
        var times = round.Times;
        var window = times.PhaseAt(now, schedule);
        (SicboPhase Phase, DateTimeOffset Starts, DateTimeOffset End) shown = round.Status switch
        {
            SicboRoundStatus.Open when window.Phase >= SicboPhase.ShowResult =>
                (SicboPhase.EndBetting, times.Closes, times.Closes + schedule.DeclaredLocked),
            SicboRoundStatus.Closed when window.Phase == SicboPhase.Finish =>
                (SicboPhase.ShowResult, times.Reveals, times.Settles),
            SicboRoundStatus.Voiding or SicboRoundStatus.Voided =>
                (SicboPhase.Finish, round.VoidedAt ?? now, times.Ends),
            _ => (window.Phase, window.Starts, window.DeclaredEnd),
        };

        return shown.End < now + Hold && now >= shown.Starts && IsHeld(round, shown.Phase, now)
            ? shown with { End = now + Hold }
            : shown;
    }

    /// <summary>The result type the client draws: 11 a triple (Bão), 3 Tài (11–17), 4 Xỉu (4–10) (GameWriter3979.ts:89-106).</summary>
    public static int ResultType(Dice dice) => dice.IsTriple ? 11 : dice.Total >= 11 ? 3 : 4;

    /// <summary>
    /// The table's facts with the rounds whose result has been shown, newest first: the 12 last types, the last result, the
    /// last bonus and how many rounds before <paramref name="currentGn"/> it fell.
    /// </summary>
    public static SicboTableFacts Facts(SicboVariant options, IReadOnlyList<SicboRoundRecord> shownNewestFirst, long currentGn)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(shownNewestFirst);
        SicboLastResult? last = shownNewestFirst.Count > 0
            ? new SicboLastResult(
                shownNewestFirst[0].Draw.Dice.First,
                shownNewestFirst[0].Draw.Dice.Second,
                shownNewestFirst[0].Draw.Dice.Third,
                ResultType(shownNewestFirst[0].Draw.Dice))
            : null;
        SicboLastBonus? bonus = shownNewestFirst.FirstOrDefault(round => round.Draw.Bonus is not null) is { Draw.Bonus: { } given } withBonus
            ? new SicboLastBonus(given.GateId, given.Multiplier, Math.Max(0, currentGn - withBonus.Gn))
            : null;
        return new SicboTableFacts(
            options.MinimumStake,
            [.. Gates.All.Select(gate => options.Limits.Of(gate.Id))],
            [.. Gates.All.Select(Paytable.ListedReturn)],
            SingleFaceRates,
            Chips,
            [.. shownNewestFirst.Take(HistoryLength).Select(round => ResultType(round.Draw.Dice))],
            last,
            bonus);
    }

    /// <summary>
    /// What each player gets back on the round's bonus gate, Thiềm Thừ's (stake × rate × multiplier, as settled), those who
    /// get something only: the <c>gbr</c> of its own result — the banner of ITS bonus win, x2/x5/x10/x88 and the amount
    /// counted up (GameWriter3979.ts:120-132, 482; ShowResultState3979.ts:144-145; BigWin3979.ts:90-126). Never sent before,
    /// the banner never showed. The bonus gate is one the dice won (§4.1), so a stake on it always gets something back.
    /// </summary>
    public static IReadOnlyDictionary<long, long> BonusWins(SicboRoundWins wins, RoundBonus bonus)
    {
        ArgumentNullException.ThrowIfNull(wins);
        return wins.Players.Values
            .Select(player => (player.PlayerId, Returned: player.Gates.Where(gate => gate.Gate == bonus.GateId).Sum(gate => gate.Returned)))
            .Where(player => player.Returned > 0)
            .ToDictionary(player => player.PlayerId, player => player.Returned);
    }

    /// <summary>
    /// What the round paid, gate by gate and player by player, from its bets and its draw — the settlement's own rules
    /// (<see cref="RoundRules.Settle"/>), so the frames tell exactly what the ledger moved. With what the virtual table
    /// showed bet (<paramref name="shown"/>, <see cref="SicboVirtualTable"/>), settled by the same rules on the same dice and
    /// bonus: its guests among the players, under their ids; its crowd's returns apart (<see cref="SicboRoundWins.Crowd"/>),
    /// told under "a"; both in each gate's net over the table.
    /// </summary>
    /// <param name="raised">
    /// What Tụ Phú Quý raised in this round, as the close wrote it (Sicbo Super): the frames must tell the rates the ledger
    /// pays, so the same list goes to both. Empty or left out for a version that raises none.
    /// </param>
    public static SicboRoundWins Wins(
        SicboRoundRecord round,
        IReadOnlyList<PlacedBet> bets,
        IReadOnlyList<long> seated,
        SicboShownBets? shown = null,
        IReadOnlyList<RaisedGate>? raised = null)
    {
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(seated);
        shown ??= SicboShownBets.None;

        // The virtual bets after the players', in their order: the rules take every bet once, in the order it was placed.
        var next = bets.Count > 0 ? bets[^1].BetId : 0;
        List<PlacedBet> all =
        [
            .. bets,
            .. shown.Guests.Select(bet => bet with { BetId = ++next }),
            .. shown.Crowd.OrderBy(gate => gate.Key).Select(gate => new PlacedBet(++next, CrowdBettor, gate.Key, gate.Value)),
        ];
        var outcome = RoundRules.Settle(all, round.Draw.Dice, round.Draw.Bonus, raised);
        var tableNet = outcome.Bets
            .Where(bet => bet.Returned > 0)
            .GroupBy(bet => bet.GateId)
            .ToDictionary(group => group.Key, group => group.Sum(bet => bet.Returned - bet.Amount));
        var players = outcome.Bets
            .Where(bet => bet.PlayerId != CrowdBettor)
            .GroupBy(bet => bet.PlayerId)
            .ToDictionary(
                group => group.Key,
                group => new SicboPlayerWins(
                    group.Key,
                    [.. group.GroupBy(bet => bet.GateId)
                        .OrderBy(gate => gate.Key)
                        .Select(gate => new SicboGateWin(gate.Key, gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Returned)))]));
        var crowd = outcome.Bets
            .Where(bet => bet.PlayerId == CrowdBettor && bet.Returned > 0)
            .ToDictionary(bet => bet.GateId, bet => bet.Returned);
        return new SicboRoundWins(outcome.WinningGates, tableNet, seated, players) { Crowd = crowd };
    }

    /// <summary>
    /// The bets placed since the table's last <c>tbr</c>, as its <c>lbd</c> tells them (<see cref="SicboNewBets"/>): a seated
    /// player's by gate under its id, in seat order; everybody else's summed by gate, with the virtual table's crowd
    /// (<paramref name="crowd"/>, by gate) — the players' and the virtual table's guests' alike (<see cref="SicboVirtualTable"/>).
    /// </summary>
    public static SicboNewBets NewBets(IReadOnlyList<PlacedBet> bets, IReadOnlyList<long> seated, IReadOnlyDictionary<int, long>? crowd = null)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(seated);
        if (bets.Count == 0 && (crowd is null || crowd.Count == 0))
        {
            return SicboNewBets.None;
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

        return new SicboNewBets(
            [.. bySeated.OrderBy(pair => seatOf[pair.Key]).Select(pair => new SicboPlayerBets(pair.Key, pair.Value))],
            others);
    }

    /// <summary>Whether the phase stays past its end: the settlement or the next round has not come yet.</summary>
    private static bool IsHeld(SicboRoundRecord round, SicboPhase phase, DateTimeOffset now) =>
        phase switch
        {
            SicboPhase.ShowResult => round.Status == SicboRoundStatus.Closed,
            SicboPhase.Finish => now >= round.Times.Ends || round.Status is SicboRoundStatus.Voiding or SicboRoundStatus.Voided,
            SicboPhase.EndBetting => round.Status == SicboRoundStatus.Open,
            _ => false,
        };
}
