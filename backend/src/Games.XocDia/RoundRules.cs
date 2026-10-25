using Platform.Core.Ledger;

namespace Games.XocDia;

/// <summary>
/// One bet increment as it was taken. The client sends INCREMENTS, not totals: a SELF_BET carries the selected chip value
/// (XocDiaTuLinhGameView.ts:1438, <c>getBetAmount</c> = the chosen chip), a BET_MULTI the amount to add on each gate
/// (:1463, <c>b = my_bet[i] × ratio</c>); the server accumulates them into the player's total on the gate (the response's
/// <c>teb</c>). 🔴 This is the OPPOSITE of Sicbo/cc30, which sends totals — never treat the amount as a total.
/// </summary>
public readonly record struct PlacedBet(long BetId, long PlayerId, int GateId, long Amount);

/// <summary>A player's whole position on one gate — the sum of their increments there — and what it gets back.</summary>
public readonly record struct GateResult(long PlayerId, int GateId, long Stake, long Returned);

/// <summary>One player's round: everything they staked, on every gate, and everything the round gives back.</summary>
public readonly record struct PlayerOutcome(long PlayerId, long Stake, long Returned)
{
    public long Net => Returned - Stake;
}

/// <param name="WinningGates">Every gate the coins win, ascending by eid — whether anyone bet on it or not.</param>
/// <param name="Positions">Each player's total on each gate they bet, and its return, by (player, gate).</param>
/// <param name="Players">Every player of the round, by player id.</param>
public sealed record RoundOutcome(
    Coins Coins,
    IReadOnlyList<int> WinningGates,
    IReadOnlyList<GateResult> Positions,
    IReadOnlyList<PlayerOutcome> Players,
    long TotalStake,
    long TotalReturned)
{
    /// <summary>What the house keeps: negative when the round pays out more than it took.</summary>
    public long HouseNet => TotalStake - TotalReturned;
}

/// <summary>
/// Settles a round against the house. A player's position on a gate is the SUM of their increments there; a winning
/// position gets back <c>floor(position × bps / 10000)</c> (<see cref="Paytable.ReturnBasisPoints"/>), floored ONCE on the
/// total — not on each increment, so repeated rounding never loses the player a coin. A losing position gets nothing.
/// Integers only: the rounding remainder stays with the house, whose share is <c>Σ stake − Σ returned</c>
/// (<see cref="RoundOutcome.HouseNet"/>), so the round balances to the coin (CLAUDE.md rule 8). Pure and deterministic.
/// The owner chose no bet or loss limit (2026-10-15); the only ceiling is the JavaScript-safe range (rule 13).
/// </summary>
public static class RoundRules
{
    /// <param name="bets">The round's increments, in placement order (ascending <see cref="PlacedBet.BetId"/>).</param>
    public static RoundOutcome Settle(IReadOnlyList<PlacedBet> bets, Coins coins)
    {
        ArgumentNullException.ThrowIfNull(bets);
        var winning = Gates.Winning(coins);

        // Fold the increments into each player's position on each gate, in a deterministic order.
        var staked = new SortedDictionary<(long PlayerId, int GateId), long>();
        var previousId = long.MinValue;
        foreach (var bet in bets)
        {
            if (bet.BetId <= previousId)
            {
                throw new ArgumentException("Bets must be in placement order, each id once.", nameof(bets));
            }

            previousId = bet.BetId;
            if (!Gates.IsValid(bet.GateId))
            {
                throw new ArgumentException($"Bet {bet.BetId} names gate {bet.GateId}, not 0 to 6.", nameof(bets));
            }

            if (bet.Amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentException($"Bet {bet.BetId} has an amount out of range: {bet.Amount}.", nameof(bets));
            }

            var key = (bet.PlayerId, bet.GateId);
            staked.TryGetValue(key, out var soFar);
            staked[key] = checked(soFar + bet.Amount);
        }

        var positions = new List<GateResult>(staked.Count);
        var players = new SortedDictionary<long, (long Stake, long Returned)>();
        long totalStake = 0;
        long totalReturned = 0;
        foreach (var position in staked)
        {
            var (playerId, gateId) = position.Key;
            var stake = position.Value;
            var returned = Returned(stake, Gates.Of(gateId), coins);
            positions.Add(new GateResult(playerId, gateId, stake, returned));
            players.TryGetValue(playerId, out var player);
            players[playerId] = (checked(player.Stake + stake), checked(player.Returned + returned));
            totalStake = checked(totalStake + stake);
            totalReturned = checked(totalReturned + returned);
        }

        // Every sum travels to the ledger and to a JavaScript client: keep them all exactly representable.
        if (totalStake > MoneyLimits.MaxAbsoluteAmount || totalReturned > MoneyLimits.MaxAbsoluteAmount)
        {
            throw new ArgumentException("The round's stakes or returns exceed the JavaScript-safe range.", nameof(bets));
        }

        return new RoundOutcome(
            coins,
            winning,
            positions,
            [.. players.Select(pair => new PlayerOutcome(pair.Key, pair.Value.Stake, pair.Value.Returned))],
            totalStake,
            totalReturned);
    }

    /// <summary>
    /// The most a position of <paramref name="amount"/> on <paramref name="gateId"/> can get back: its winning return,
    /// floored. Exact for every JavaScript-safe amount — what a bet's admission checks against the safe range.
    /// </summary>
    public static Int128 MostReturned(int gateId, long amount) =>
        (Int128)amount * Paytable.WinningReturnBasisPoints(Gates.Of(gateId)) / Paytable.BasisPointScale;

    private static long Returned(long stake, Gate gate, Coins coins)
    {
        var bps = Paytable.ReturnBasisPoints(gate, coins.WhiteCount);
        if (bps == 0)
        {
            return 0;
        }

        // stake ≤ 2^53 and bps ≤ 158_400, so the product needs more than 64 bits: Int128, then floor by integer division.
        Int128 returned = (Int128)stake * bps / Paytable.BasisPointScale;
        return returned <= MoneyLimits.MaxAbsoluteAmount
            ? (long)returned
            : throw new ArgumentException($"A position on gate {(int)gate} would get back more than the JavaScript-safe range.", nameof(stake));
    }
}
