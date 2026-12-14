using Platform.Core.Ledger;

namespace Games.TaiXiu.Md5;

/// <summary>
/// The most a Tài Xỉu MD5 round takes: of one bet, and of one player's bets in the round (the owner's C2, through the lead, 2026-12-14:
/// 500,000,000 and 1,000,000,000). Copied into the round's commitment row when it opens, so a change applies from the next round.
/// </summary>
public sealed record Md5Limits
{
    public Md5Limits(long betCap, long roundCap)
    {
        if (betCap is < 1 or > MoneyLimits.MaxAbsoluteAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(betCap), betCap, "A bet's cap is 1 to the JavaScript-safe most.");
        }

        if (roundCap < betCap || roundCap > MoneyLimits.MaxAbsoluteAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(roundCap), roundCap, "A player's cap in a round is at least a bet's, at most the JavaScript-safe most.");
        }

        BetCap = betCap;
        RoundCap = roundCap;
    }

    /// <summary>The most one bet stakes.</summary>
    public long BetCap { get; }

    /// <summary>The most one player stakes in one round, both sides counted (a round takes one side of a player).</summary>
    public long RoundCap { get; }
}

/// <summary>
/// What a round's winners would take, side by side, and what is staked in it: the book its exposure is read from. Every return is
/// <see cref="Md5Settlement.ReturnOf"/>, the very one the settlement pays — there is no second formula.
/// </summary>
public readonly record struct Md5Book(long ReturnTai, long ReturnXiu, long Staked)
{
    /// <summary>
    /// What the house must hold above the stakes for the round to pay whichever side wins: <c>max(0, max(R_tài, R_xỉu) − S)</c>.
    /// SYMMETRIC: it never asks which side the dice drawn at the open favour, so a refusal for the fund says nothing of the result — a
    /// bet refused on one side and taken on the other would have told it.
    /// </summary>
    public long Exposure => Math.Max(0, checked(Math.Max(ReturnTai, ReturnXiu) - Staked));

    /// <summary>The book with a bet of <paramref name="amount"/> on <paramref name="side"/> in it.</summary>
    public Md5Book With(Side side, long amount) => side switch
    {
        Side.Tai => this with { ReturnTai = checked(ReturnTai + Md5Settlement.ReturnOf(amount)), Staked = checked(Staked + amount) },
        Side.Xiu => this with { ReturnXiu = checked(ReturnXiu + Md5Settlement.ReturnOf(amount)), Staked = checked(Staked + amount) },
        _ => throw new ArgumentOutOfRangeException(nameof(side), side, "Unknown side."),
    };
}

/// <summary>A bet of the batch taken (its <see cref="Amount"/> staked) or refused.</summary>
/// <param name="Amount">What it stakes: the request's amount, or for an all-in the main balance it found under lock. Zero when refused.</param>
public readonly record struct Md5BetDecision(BetRequest Request, long Amount, BetRefusal? Refusal)
{
    public bool Accepted => Refusal is null;
}

/// <summary>A batch decided: each bet, and the round's book and the reserve its escrow holds once the bets taken are in.</summary>
/// <param name="Reserve">What the escrow holds above the stakes once the batch is in: the book's exposure.</param>
public sealed record Md5Admission(IReadOnlyList<Md5BetDecision> Decisions, Md5Book Book, long Reserve);

/// <summary>
/// Which bets of a Tài Xỉu MD5 batch are taken — decided inside the batch's ledger transaction, on what it read under its locks: the
/// round's state, the live logins, each player's side and stake so far, each player's main balance, the round's book and reserve, and
/// the house fund's balance. Pure. In arrival order, each bet against what the bets before it left; a refused bet claims no side and
/// spends nothing. An all-in stakes the main balance cut to the caps (the lead's N2): above them it is never refused. In order, a bet is
/// refused when: the round takes no bets; the login is not the bettor's live one; an all-in finds the round cap leaving less than the
/// minimum; it is below the round's minimum; the player holds the other side; it is above the bet cap; it takes the player above the
/// round cap; the main balance cannot pay it; the fund cannot hold what it adds to the reserve (the reserve is the book's <see cref="Md5Book.Exposure"/>, and what
/// a batch adds to it comes out of the fund in the same transaction — a release, when a bet lowers it, goes back).
/// </summary>
public static class Md5BetAdmission
{
    /// <param name="bets">In arrival order.</param>
    /// <param name="liveLogins">Each login of the batch that is live, with the player it belongs to.</param>
    /// <param name="sides">The side each player already holds in this round.</param>
    /// <param name="staked">What each player has staked in this round so far (a player absent has staked nothing).</param>
    /// <param name="balances">Each player's main balance, read under the transaction's lock.</param>
    /// <param name="book">The round's book before the batch.</param>
    /// <param name="reserve">What the round's escrow holds above its stakes before the batch: the book's exposure.</param>
    /// <param name="fund">The house fund's balance, read under the transaction's lock.</param>
    public static Md5Admission Decide(
        IReadOnlyList<BetRequest> bets,
        bool bettingOpen,
        long minimumStake,
        Md5Limits limits,
        IReadOnlyDictionary<long, long> liveLogins,
        IReadOnlyDictionary<long, Side> sides,
        IReadOnlyDictionary<long, long> staked,
        IReadOnlyDictionary<long, long> balances,
        Md5Book book,
        long reserve,
        long fund)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(liveLogins);
        ArgumentNullException.ThrowIfNull(sides);
        ArgumentNullException.ThrowIfNull(staked);
        ArgumentNullException.ThrowIfNull(balances);
        ArgumentOutOfRangeException.ThrowIfNegative(fund);
        if (reserve != book.Exposure)
        {
            // The reserve the escrow holds is the book's exposure, batch after batch: anything else is a bug upstream, and nothing is
            // decided on it (CLAUDE.md rule 16).
            throw new ArgumentException($"The reserve {reserve} is not the book's exposure {book.Exposure}.", nameof(reserve));
        }

        var decisions = new List<Md5BetDecision>(bets.Count);
        var chosen = new Dictionary<long, Side>(sides);
        var stakes = new Dictionary<long, long>(staked);
        var left = new Dictionary<long, long>();
        var fundLeft = fund;
        foreach (var bet in bets)
        {
            var (amount, refusal) = Decide(bet);
            decisions.Add(new Md5BetDecision(bet, refusal is null ? amount : 0, refusal));
        }

        return new Md5Admission(decisions, book, reserve);

        (long Amount, BetRefusal? Refusal) Decide(BetRequest bet)
        {
            if (!bettingOpen)
            {
                return (0, BetRefusal.BettingClosed);
            }

            // Live, and the bettor's own: a live login of somebody else proves nothing about this player's session.
            if (!liveLogins.TryGetValue(bet.LoginId, out var loggedIn) || loggedIn != bet.PlayerId)
            {
                return (0, BetRefusal.SessionEnded);
            }

            if (!left.TryGetValue(bet.PlayerId, out var balance))
            {
                // A player in the batch whose balance was not read is a bug in the caller; never treat it as zero (CLAUDE.md rule 20) —
                // and never as enough.
                balance = balances.TryGetValue(bet.PlayerId, out var read)
                    ? read
                    : throw new ArgumentException($"No balance was read for player {bet.PlayerId}.", nameof(balances));
                left[bet.PlayerId] = balance;
            }

            var already = stakes.GetValueOrDefault(bet.PlayerId);
            long amount;
            if (bet.AllIn)
            {
                // An all-in stakes all it can: the main balance it finds now, under the lock — whatever the client thought it held —, cut to
                // a bet's cap and to what the round's cap leaves the player (the lead's N2, 2026-12-14: the client sends a:true for "all I
                // can", TXM:618-622). A round cap that leaves less than the minimum refuses it for the round cap, the reason it cannot bet.
                var room = limits.RoundCap - already;
                if (room < minimumStake)
                {
                    return (0, BetRefusal.AboveRoundCap);
                }

                amount = Math.Min(balance, Math.Min(limits.BetCap, room));
            }
            else
            {
                amount = bet.Amount;
            }

            if (amount < minimumStake)
            {
                return (0, BetRefusal.BelowMinimum);
            }

            if (chosen.TryGetValue(bet.PlayerId, out var side) && side != bet.Side)
            {
                return (0, BetRefusal.OtherSide);
            }

            if (amount > limits.BetCap)
            {
                return (0, BetRefusal.AboveBetCap);
            }

            if (amount > limits.RoundCap - already)
            {
                return (0, BetRefusal.AboveRoundCap);
            }

            if (balance < amount)
            {
                return (0, BetRefusal.InsufficientFunds);
            }

            var next = book.With(bet.Side, amount);
            var held = checked(next.Exposure - reserve);
            if (held > fundLeft)
            {
                return (0, BetRefusal.FundExhausted);
            }

            left[bet.PlayerId] = balance - amount;
            chosen[bet.PlayerId] = bet.Side;
            stakes[bet.PlayerId] = checked(already + amount);
            fundLeft = checked(fundLeft - held);
            book = next;
            reserve = next.Exposure;
            return (amount, null);
        }
    }
}
