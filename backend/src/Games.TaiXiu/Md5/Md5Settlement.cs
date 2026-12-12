using Platform.Core.Ledger;

namespace Games.TaiXiu.Md5;

/// <summary>What one bet of a Tài Xỉu MD5 round returned: its stake back with the win, or nothing.</summary>
public readonly record struct Md5BetResult(long BetId, long PlayerId, Side Side, long Stake, long Returned)
{
    public bool Won => Returned > 0;
}

/// <summary>One player's round: everything they staked, on either side, and everything it returned to them.</summary>
public readonly record struct Md5PlayerOutcome(long PlayerId, long Stake, long Returned)
{
    /// <summary>What the round changed their balance by, from before their first bet.</summary>
    public long Net => Returned - Stake;
}

/// <param name="Bets">Each bet, in placement order.</param>
/// <param name="Players">Each player of the round, by player id.</param>
public sealed record Md5RoundOutcome(
    Dice Dice,
    IReadOnlyList<Md5BetResult> Bets,
    IReadOnlyList<Md5PlayerOutcome> Players,
    long TotalStake,
    long TotalReturned)
{
    public Side Winner => Dice.Winner;

    /// <summary>What the house is left with: the stakes less what they returned — below zero when the winners took more.</summary>
    public long HouseNet => TotalStake - TotalReturned;
}

/// <summary>
/// Settles a Tài Xỉu MD5 round (the generation-B client's gid 101). Decided by the owner on 2026-12-12: NO balancing — the
/// house takes every side, unlike the balanced Tài Xỉu of the family (<see cref="RoundRules"/>; the client names that one
/// "taixiuBalance", TXController.ts:516, and its MD5 screen has no balancing refund to show, only the win <c>wm</c>,
/// TaiXiuMd5Controller.ts:759, 787). A bet on the side the dice win (<see cref="Dice.Winner"/>: Tài above 10) returns
/// <see cref="WinReturnBasisPoints"/> of its stake, the stake included; any other bet returns nothing. No rake: the
/// house's edge is the return below twice the stake. Each bet is settled on its own, so a player holding both sides is
/// settled correctly; whether a round lets them is the admission's question, not this one.
/// <para>
/// The one division is the return, floored, and its remainder stays with the house, whose account the round settles
/// against: <c>TotalReturned + HouseNet = TotalStake</c> to the coin (CLAUDE.md rule 8). Every stake of 50 coins' multiple
/// returns exactly 1.98 times. Pure and deterministic.
/// </para>
/// </summary>
public static class Md5Settlement
{
    /// <summary>What a winning bet returns, its stake included, in basis points: 1.98 (the owner, 2026-12-12).</summary>
    public const int WinReturnBasisPoints = 19_800;

    /// <summary>⌊<paramref name="stake"/> × 1.98⌋: what a winning bet of <paramref name="stake"/> returns.</summary>
    public static long ReturnOf(long stake) => (long)((Int128)stake * WinReturnBasisPoints / BasisPoints.Whole);

    /// <param name="bets">In placement order (ascending <see cref="PlacedBet.BetId"/>).</param>
    public static Md5RoundOutcome Resolve(IReadOnlyList<PlacedBet> bets, Dice dice)
    {
        ArgumentNullException.ThrowIfNull(bets);

        var winner = dice.Winner;
        var results = new List<Md5BetResult>(bets.Count);
        var players = new SortedDictionary<long, (long Stake, long Returned)>();
        long totalStake = 0;
        long totalReturned = 0;
        var previousId = long.MinValue;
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

            var returned = bet.Side == winner ? ReturnOf(bet.Amount) : 0;
            results.Add(new Md5BetResult(bet.BetId, bet.PlayerId, bet.Side, bet.Amount, returned));
            players[bet.PlayerId] = players.TryGetValue(bet.PlayerId, out var player)
                ? (checked(player.Stake + bet.Amount), checked(player.Returned + returned))
                : (bet.Amount, returned);
            totalStake = checked(totalStake + bet.Amount);
            totalReturned = checked(totalReturned + returned);
        }

        if (totalStake > MoneyLimits.MaxAbsoluteAmount || totalReturned > MoneyLimits.MaxAbsoluteAmount)
        {
            // The escrow and the wallets it pays could not hold them: the ledger keeps every balance JavaScript-safe.
            throw new ArgumentException("The round's stakes or returns exceed the JavaScript-safe range.", nameof(bets));
        }

        var outcomes = players.Select(entry => new Md5PlayerOutcome(entry.Key, entry.Value.Stake, entry.Value.Returned)).ToList();
        return new Md5RoundOutcome(dice, results, outcomes, totalStake, totalReturned);
    }
}
