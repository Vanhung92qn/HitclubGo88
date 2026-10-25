using Platform.Core.Ledger;

namespace Games.TaiXiu;

/// <summary>One bet as it was taken: <see cref="BetId"/> orders bets by placement (game.bet.id).</summary>
public readonly record struct PlacedBet(long BetId, long PlayerId, Side Side, long Amount);

/// <summary>What one bet got back from balancing.</summary>
public readonly record struct BetRefund(long BetId, long Amount);

/// <summary>
/// One player's round: everything they staked (on one side), what balancing gave back, what they were paid and the rake
/// taken from it. <see cref="Returned"/> is what the round credits to their wallet.
/// </summary>
public readonly record struct PlayerOutcome(long PlayerId, Side Side, long Stake, long Refund, long Payout, long Rake)
{
    /// <summary>The part of the stake that met the other side.</summary>
    public long Matched => Stake - Refund;

    public long Returned => Refund + Payout;
}

/// <param name="Matched">Each side's total after balancing — the two are equal (the client's <c>gBB</c>).</param>
/// <param name="Refunds">The bets balancing gave something back to, by bet id.</param>
/// <param name="Players">Every player of the round, by player id.</param>
public sealed record RoundOutcome(
    Dice Dice,
    long Matched,
    IReadOnlyList<BetRefund> Refunds,
    IReadOnlyList<PlayerOutcome> Players,
    long TotalStake,
    long TotalReturned,
    long TotalRake)
{
    public Side Winner => Dice.Winner;
}

/// <summary>
/// Settles a round from its bets and dice — docs/THIET-KE-P5.md §4.1, rules approved by the owner on 2026-10-09 (E2, E5):
/// <list type="number">
/// <item><b>Balancing.</b> The heavier side is refunded the difference, starting from its LAST bet and working back (the
///   rules image: "Nhà cái sẽ trả lại tiền của bên cược cao hơn cho user đặt sau để cân cửa"); the last bet reached may be
///   refunded in part. A side nobody bet on refunds the other entirely.</item>
/// <item><b>Payout.</b> A winner's matched stake <c>m</c> pays <c>2m − rake</c>, with <c>rake = ⌊m × bp / 10,000⌋</c>; a
///   loser is paid nothing and pays no rake.</item>
/// </list>
/// Integers only, and the rake is the one division: <c>Σ refund + Σ payout + Σ rake = Σ stake</c> to the coin, so the
/// round's escrow always ends at zero (CLAUDE.md rule 8). Pure and deterministic: the same bets, dice and rake give the
/// same outcome, however often it is computed.
/// </summary>
public static class RoundRules
{
    /// <param name="bets">In placement order (ascending <see cref="PlacedBet.BetId"/>), each player on one side only.</param>
    public static RoundOutcome Resolve(IReadOnlyList<PlacedBet> bets, Dice dice, int rakeBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(bets);
        if (rakeBasisPoints is < 0 or > BasisPoints.Whole)
        {
            throw new ArgumentOutOfRangeException(nameof(rakeBasisPoints), rakeBasisPoints, "The rake is 0 to 10,000 basis points.");
        }

        var players = new SortedDictionary<long, (Side Side, long Stake, long Refund)>();
        long tai = 0;
        long xiu = 0;
        long previousId = long.MinValue;
        foreach (var bet in bets)
        {
            if (bet.BetId <= previousId)
            {
                throw new ArgumentException("Bets must be in placement order, each id once.", nameof(bets));
            }

            previousId = bet.BetId;
            if (bet.Amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentException($"Bet {bet.BetId} has an amount out of range: {bet.Amount}.", nameof(bets));
            }

            if (!Enum.IsDefined(bet.Side))
            {
                throw new ArgumentException($"Bet {bet.BetId} has an unknown side.", nameof(bets));
            }

            if (players.TryGetValue(bet.PlayerId, out var player))
            {
                if (player.Side != bet.Side)
                {
                    // game.round_player's key refuses this before any money moves; reaching here is a bug upstream.
                    throw new ArgumentException($"Player {bet.PlayerId} bet on both sides.", nameof(bets));
                }

                players[bet.PlayerId] = player with { Stake = checked(player.Stake + bet.Amount) };
            }
            else
            {
                players[bet.PlayerId] = (bet.Side, bet.Amount, 0);
            }

            if (bet.Side == Side.Tai)
            {
                tai = checked(tai + bet.Amount);
            }
            else
            {
                xiu = checked(xiu + bet.Amount);
            }
        }

        var totalStake = checked(tai + xiu);
        if (totalStake > MoneyLimits.MaxAbsoluteAmount)
        {
            // The escrow holding them could not: the ledger keeps every balance JavaScript-safe.
            throw new ArgumentException("The round's stakes exceed the JavaScript-safe range.", nameof(bets));
        }

        var matched = Math.Min(tai, xiu);
        var heavier = tai > xiu ? Side.Tai : Side.Xiu;
        var excess = Math.Abs(tai - xiu);

        var refunds = new List<BetRefund>();
        for (var i = bets.Count - 1; i >= 0 && excess > 0; i--)
        {
            var bet = bets[i];
            if (bet.Side != heavier)
            {
                continue;
            }

            var refund = Math.Min(bet.Amount, excess);
            excess -= refund;
            refunds.Add(new BetRefund(bet.BetId, refund));
            var player = players[bet.PlayerId];
            players[bet.PlayerId] = player with { Refund = player.Refund + refund };
        }

        refunds.Reverse();

        var winner = dice.Winner;
        var outcomes = new List<PlayerOutcome>(players.Count);
        long totalReturned = 0;
        long totalRake = 0;
        foreach (var (playerId, (side, stake, refund)) in players)
        {
            long payout = 0;
            long rake = 0;
            if (side == winner)
            {
                var playerMatched = stake - refund;
                rake = RakeOf(playerMatched, rakeBasisPoints);
                payout = checked((2 * playerMatched) - rake);
            }

            outcomes.Add(new PlayerOutcome(playerId, side, stake, refund, payout, rake));
            totalReturned = checked(totalReturned + refund + payout);
            totalRake = checked(totalRake + rake);
        }

        if (checked(totalReturned + totalRake) != totalStake)
        {
            throw new InvalidOperationException("The round does not balance: returned + rake differs from the stakes.");
        }

        return new RoundOutcome(dice, matched, refunds, outcomes, totalStake, totalReturned, totalRake);
    }

    /// <summary>⌊<paramref name="matched"/> × <paramref name="basisPoints"/> / 10,000⌋, exact for every JavaScript-safe amount.</summary>
    public static long RakeOf(long matched, int basisPoints) =>
        (long)((Int128)matched * basisPoints / BasisPoints.Whole);
}
