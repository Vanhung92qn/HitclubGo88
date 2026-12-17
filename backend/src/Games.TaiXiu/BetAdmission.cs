namespace Games.TaiXiu;

/// <summary>A bet waiting in a batch, in the order it arrived.</summary>
/// <param name="AllIn">
/// The player bet everything (Tài Xỉu MD5's <c>a</c>, TaiXiuMd5Controller.ts:618-622): the stake is the main balance its batch reads
/// under lock, cut to the round's caps (Md5BetAdmission), never <paramref name="Amount"/> — what the client sent, kept for the batch's
/// intent. Only the MD5 store reads it; the balanced store refuses a batch that carries it.
/// </param>
public readonly record struct BetRequest(Guid RequestId, long LoginId, long PlayerId, Side Side, long Amount, bool AllIn = false);

/// <summary>Why a bet was refused. Each one has its own words for the player (docs/THIET-KE-P5.md §11, E8).</summary>
public enum BetRefusal
{
    /// <summary>The round no longer takes bets (E8-a).</summary>
    BettingClosed = 1,

    /// <summary>The login that sent it has ended, or the account is locked: the third money check (E8-e).</summary>
    SessionEnded = 2,

    /// <summary>Below the round's minimum stake (E8-d).</summary>
    BelowMinimum = 3,

    /// <summary>The player already bet on the other side of this round (E8-c).</summary>
    OtherSide = 4,

    /// <summary>Not enough in the main wallet (E8-b).</summary>
    InsufficientFunds = 5,

    /// <summary>(Tài Xỉu MD5) Above the most one bet may stake.</summary>
    AboveBetCap = 6,

    /// <summary>(Tài Xỉu MD5) Would take the player's stakes in the round above the most a player may stake in one.</summary>
    AboveRoundCap = 7,

    // 8 was Tài Xỉu MD5's FundExhausted (the house's fund could not hold what a bet could win), gone since the house pays out of its
    // capital (the owner, 2026-12-17). Not to be reused: a log or a test of before read 8 as it.
}

/// <summary>A bet taken (<see cref="Refusal"/> null) or refused.</summary>
public readonly record struct BetDecision(BetRequest Request, BetRefusal? Refusal)
{
    public bool Accepted => Refusal is null;
}

/// <summary>
/// Which bets of a batch are taken — decided inside the batch's ledger transaction, on what it read under its locks
/// (docs/THIET-KE-P5.md §4.5): whether the round still takes bets, which logins are live, each player's side so far and
/// main balance. Pure: the transaction feeds it and writes what it decides.
/// </summary>
public static class BetAdmission
{
    /// <param name="bets">In arrival order: a player's earlier bet in the batch is decided first and spends first.</param>
    /// <param name="liveLogins">Each login of the batch that is live, with the player it belongs to.</param>
    /// <param name="sides">The side each player already holds in this round.</param>
    /// <param name="balances">Each player's main balance, read under the transaction's lock.</param>
    public static IReadOnlyList<BetDecision> Decide(
        IReadOnlyList<BetRequest> bets,
        bool bettingOpen,
        long minimumStake,
        IReadOnlyDictionary<long, long> liveLogins,
        IReadOnlyDictionary<long, Side> sides,
        IReadOnlyDictionary<long, long> balances)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(liveLogins);
        ArgumentNullException.ThrowIfNull(sides);
        ArgumentNullException.ThrowIfNull(balances);

        var decisions = new List<BetDecision>(bets.Count);
        var chosen = new Dictionary<long, Side>(sides);
        var left = new Dictionary<long, long>();
        foreach (var bet in bets)
        {
            decisions.Add(new BetDecision(bet, Refuse(bet)));
        }

        return decisions;

        BetRefusal? Refuse(BetRequest bet)
        {
            if (!bettingOpen)
            {
                return BetRefusal.BettingClosed;
            }

            // Live, and the bettor's own: a live login of somebody else proves nothing about this player's session.
            if (!liveLogins.TryGetValue(bet.LoginId, out var loggedIn) || loggedIn != bet.PlayerId)
            {
                return BetRefusal.SessionEnded;
            }

            if (bet.Amount < minimumStake)
            {
                return BetRefusal.BelowMinimum;
            }

            if (chosen.TryGetValue(bet.PlayerId, out var side) && side != bet.Side)
            {
                return BetRefusal.OtherSide;
            }

            if (!left.TryGetValue(bet.PlayerId, out var balance))
            {
                // A player in the batch whose balance was not read is a bug in the caller; never treat it as zero
                // (CLAUDE.md rule 20) — and never as enough.
                balance = balances.TryGetValue(bet.PlayerId, out var read)
                    ? read
                    : throw new ArgumentException($"No balance was read for player {bet.PlayerId}.", nameof(balances));
            }

            if (balance < bet.Amount)
            {
                left[bet.PlayerId] = balance;
                return BetRefusal.InsufficientFunds;
            }

            left[bet.PlayerId] = balance - bet.Amount;
            chosen[bet.PlayerId] = bet.Side;
            return null;
        }
    }
}
