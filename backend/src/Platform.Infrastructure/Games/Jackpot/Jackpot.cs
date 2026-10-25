namespace Platform.Infrastructure.Games.Jackpot;

/// <summary>
/// A game's jackpot as its row has it (V031, docs/THIET-KE-HU.md model A — LAB ONLY): what it shows, its seed, what a round
/// adds (ten-thousandths of its stakes), where a round stops adding (none: no cap), the newest round counted in.
/// </summary>
public sealed record JackpotPool(short GameId, long Amount, long Seed, int ContributionBasisPoints, long? Cap, long LastRoundId, DateTimeOffset UpdatedAt);

/// <summary>What became of an operator's ask: the numbers of game.jackpot_pop.status (V031).</summary>
public enum JackpotPopStatus : short
{
    /// <summary>Asked: the round's close decides.</summary>
    Asked = 1,

    /// <summary>The round popped the jackpot on the gate.</summary>
    Popped = 2,

    /// <summary>Cancelled — no effect — with the reason the operator is told.</summary>
    Cancelled = 3,
}

/// <summary>
/// An operator's ask that a round pop the jackpot on a gate, and what came of it (game.jackpot_pop): <see cref="Results"/> is
/// the round's result as the game laid it for the gate, written when it pops.
/// </summary>
public sealed record JackpotPop(
    long Id,
    short GameId,
    long RoundId,
    long Gn,
    int Gate,
    DateTimeOffset AskedAt,
    string AskedBy,
    string? Note,
    JackpotPopStatus Status,
    DateTimeOffset? DecidedAt,
    string? Reason,
    long? Amount,
    IReadOnlyList<int>? Results);

/// <summary>A name a popped jackpot was shared to: a name of the crowd, its stake on the popped gate, and its share.</summary>
public sealed record JackpotShare(long PlayerId, string DisplayName, long Stake, long Won);

/// <summary>A name of a virtual table with what it was shown staking on a gate: who shares a pop there.</summary>
public readonly record struct JackpotStake(long PlayerId, string DisplayName, long Amount);

/// <summary>
/// What a round's close adds to its transaction from the game's virtual table — never from a wallet: what the table showed
/// staked, which adds to the pool beside the players' stakes, and on each gate the names a pop there is shared to — exactly
/// those the table showed betting it.
/// </summary>
public sealed record JackpotClose(long VirtualStake, IReadOnlyDictionary<int, IReadOnlyList<JackpotStake>> NamesByGate)
{
    /// <summary>A round the virtual table showed nothing of (or could not say): the players' stakes alone add, nobody shares a pop.</summary>
    public static readonly JackpotClose Nothing = new(0, new Dictionary<int, IReadOnlyList<JackpotStake>>());
}

/// <summary>An ask as the store took it: the ask written (asked, or cancelled at once with its reason), or a refusal with none written.</summary>
public sealed record JackpotAsked(JackpotPop? Pop, string? Refusal)
{
    /// <summary>The ask stands: the round's close decides it.</summary>
    public bool Stands => Pop is { Status: JackpotPopStatus.Asked };
}

/// <summary>
/// A popped jackpot shared out (docs/THIET-KE-HU.md §2, Phần 3): each name gets its stake ÷ the gate's total × the jackpot,
/// floored, and the coins the floors leave go one each to the largest remainders (ties: the larger stake, then the lower id)
/// — so the shares add up to the jackpot exactly. A name staked twice is one name with both stakes. Pure. (server-39's.)
/// </summary>
public static class JackpotShares
{
    public static IReadOnlyList<JackpotShare> Split(long jackpot, IReadOnlyList<JackpotStake> stakes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(jackpot);
        ArgumentNullException.ThrowIfNull(stakes);
        var named = stakes
            .Where(stake => stake.Amount > 0)
            .GroupBy(stake => stake.PlayerId)
            .Select(name => (Id: name.Key, Name: name.First().DisplayName, Stake: name.Sum(stake => stake.Amount)))
            .ToList();
        if (named.Count == 0)
        {
            return [];
        }

        Int128 total = 0;
        foreach (var name in named)
        {
            total += name.Stake;
        }

        var shares = named
            .Select(name =>
            {
                var exact = (Int128)jackpot * name.Stake;
                return (name.Id, name.Name, name.Stake, Won: (long)(exact / total), Left: exact % total);
            })
            .ToList();
        var leftOver = jackpot - shares.Sum(share => share.Won);
        var order = shares
            .Select((share, index) => (share, index))
            .OrderByDescending(entry => entry.share.Left)
            .ThenByDescending(entry => entry.share.Stake)
            .ThenBy(entry => entry.share.Id)
            .Select(entry => entry.index)
            .ToList();
        var won = shares.Select(share => share.Won).ToArray();
        for (var k = 0; k < leftOver; k++)
        {
            won[order[k]]++;
        }

        return [.. shares.Select((share, index) => new JackpotShare(share.Id, share.Name, share.Stake, won[index]))
            .OrderByDescending(share => share.Won).ThenBy(share => share.PlayerId)];
    }
}
