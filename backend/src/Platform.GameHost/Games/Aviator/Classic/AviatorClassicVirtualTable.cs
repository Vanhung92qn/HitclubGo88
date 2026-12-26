using Games.Aviator;
using Games.Aviator.Classic;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.GameHost.Games.Aviator.Classic;

/// <summary>
/// Classic's virtual table (docs/cong/go88/HOP-DONG-AVIATOR.md §5.8): the crowd's names shown betting and leaving among the players — display
/// only, no bet, no row, no ledger entry, no wallet. The house banks every bet, so what a guest does is something a player can only see. The
/// narrator tells its bets beside the round's own (<see cref="BetsOf"/>), and the take-off reads what it showed staked for the jackpot
/// (<see cref="ShownToTheClose"/>).
/// </summary>
/// <remarks>
/// 🔴 It knows no crash point of a live round: it reads the narrator's <see cref="AviatorRoundView"/>, which has none, and a guest is told out
/// only by a look that saw the bird alive at its target. Everything told before the crash is a function of the round's number, the names and
/// the flight's clock, the same whatever the crash.
/// </remarks>
internal sealed class AviatorClassicVirtualTable(AviatorClassicCrowd crowd, [FromKeyedServices(ClassicRules.GameId)] AviatorOptions options)
{
    private Drawn? _drawn;

    /// <summary>
    /// The guests' bets of <paramref name="round"/> as they stand at its clock, as the database's own rows are told: ids of their own below
    /// zero, the same at every look, and never automatic. A guest leaves where an automatic rate of its own would have been paid
    /// (AviatorRoundStore: the rate reached before the crash, or the crash itself); whatever has not left when the round is settled has lost,
    /// in a round that popped the jackpot too (§8, the lead's question 4). Any thread.
    /// </summary>
    public IReadOnlyList<AviatorBetRow> BetsOf(AviatorRoundView round)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (!crowd.Enabled)
        {
            return [];
        }

        var bets = PlanOf(round);
        var openMs = (round.Clock - round.OpensAt).TotalMilliseconds;
        var shown = new List<AviatorBetRow>(bets.Count);
        for (var i = 0; i < bets.Count; i++)
        {
            var bet = bets[i];
            if (round.Status == AviatorRoundStatus.Open && bet.PlacedMs > openMs)
            {
                // In the order they are put down: none after this one is down yet.
                break;
            }

            var status = StatusOf(round, bet.TargetRate);
            var left = status == AviatorBetStatus.CashedOut;
            shown.Add(new AviatorBetRow(
                -(i + 1),
                bet.Guest.PlayerId,
                bet.Guest.DisplayName,
                bet.Panel,
                bet.Stake,
                status,
                left ? bet.TargetRate : null,
                left ? Payout.Won(bet.Stake, bet.TargetRate, options.Version) : null,
                Auto: false));
        }

        return shown;
    }

    /// <summary>
    /// What the table showed staked in round <paramref name="roundId"/> by its take-off, for the jackpot (§8): the guests' stakes, which add
    /// to the pool beside the players', and every guest that bet, both panels together, sharing a pop with them. Nothing while the table is
    /// off. 🔴 Null when it cannot say — this host has not told the round yet, or does not know who is at the table: a pop shared then would
    /// give the wallets the guests' part of real coins; the take-off decides no ask instead.
    /// </summary>
    public JackpotClose? ShownToTheClose(long roundId)
    {
        if (!crowd.Enabled)
        {
            return JackpotClose.Nothing;
        }

        if (Volatile.Read(ref _drawn) is not { } drawn || drawn.RoundId != roundId)
        {
            return null;
        }

        IReadOnlyList<JackpotStake> names =
        [
            .. drawn.Bets.GroupBy(bet => bet.Guest)
                .Select(guest => new JackpotStake(guest.Key.PlayerId, guest.Key.DisplayName, guest.Sum(bet => bet.Stake)))
                .OrderBy(stake => stake.PlayerId),
        ];
        return new JackpotClose(
            names.Sum(stake => stake.Amount),
            names.Count == 0 ? JackpotClose.Nothing.NamesByGate : new Dictionary<int, IReadOnlyList<JackpotStake>> { [AviatorRoundStore.JackpotGate] = names });
    }

    /// <summary>
    /// The rate the guest of bet <paramref name="betId"/> (<see cref="BetsOf"/>) means to leave round <paramref name="roundId"/> at — its own
    /// plan, whatever the bird does — for its chat; null for a bet that is no guest's, or a round this host drew no bets for.
    /// </summary>
    public int? TargetOf(long roundId, long betId) =>
        betId < 0 && Volatile.Read(ref _drawn) is { } drawn && drawn.RoundId == roundId && -betId <= drawn.Bets.Count
            ? drawn.Bets[(int)(-betId - 1)].TargetRate
            : null;

    // The round's bets, drawn once: by whoever is at the table as it opens. Nobody's until this host knows who that is, and drawn then.
    private IReadOnlyList<AviatorClassicVirtualBet> PlanOf(AviatorRoundView round)
    {
        if (Volatile.Read(ref _drawn) is { } drawn && drawn.RoundId == round.Id)
        {
            return drawn.Bets;
        }

        if (!crowd.Knows)
        {
            return [];
        }

        var bets = AviatorClassicVirtualPlan.ForRound(
            round.Gn,
            round.ClosesAt - round.OpensAt,
            crowd.GuestsAt(round.OpensAt),
            LiveBotKnobs.BetPercent(crowd.Knobs, AviatorClassicVirtualPlan.BetPercent));
        Volatile.Write(ref _drawn, new Drawn(round.Id, bets));
        return bets;
    }

    private AviatorBetStatus StatusOf(AviatorRoundView round, int targetRate) => round switch
    {
        // Down: past its crash, which is not said yet — nobody more is told out until it is.
        { IsFlying: true, Down: false } when (round.Clock - round.FlyingAt!.Value).TotalMilliseconds >= options.Version.Curve.MsOf(targetRate) => AviatorBetStatus.CashedOut,
        { Status: AviatorRoundStatus.Settled } => targetRate <= round.CrashRate!.Value ? AviatorBetStatus.CashedOut : AviatorBetStatus.Lost,
        { Status: AviatorRoundStatus.Voided } => AviatorBetStatus.Refunded,
        _ => AviatorBetStatus.Open,
    };

    private sealed record Drawn(long RoundId, IReadOnlyList<AviatorClassicVirtualBet> Bets);
}
