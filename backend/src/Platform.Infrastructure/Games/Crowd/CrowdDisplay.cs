using Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.Infrastructure.Games.Crowd;

/// <summary>A bet of a round as its session detail reads it, before a crowd pool's chunk is shown as its shares.</summary>
/// <param name="ByCrowd">The bettor is a crowd player (kind 3): a pool, whose every bet is a chunk.</param>
public readonly record struct ReadBet(Side Side, string DisplayName, long Amount, long Refund, DateTimeOffset PlacedAt, Guid RequestId, bool ByCrowd);

/// <summary>A chunk as stored (game.crowd_chunk): its shares in the order shown — the names of their identities, and amounts.</summary>
public sealed record StoredChunk(IReadOnlyList<string> Names, IReadOnlyList<long> Amounts);

/// <summary>
/// A round's crowd cannot be shown as it was stored: a chunk's shares do not add up to its bet, or a pool's bet has no chunk.
/// The round's session detail is not shown at all rather than shown wrong (P7c §6.2).
/// </summary>
public sealed class CrowdDisplayException(long roundId, string detail)
    : Exception($"Round {roundId}: {detail}; its session detail is not shown.");

/// <summary>
/// How a round's crowd is shown (P7c §6.2): nothing is decided here — a chunk is shown as the shares stored with it, and only
/// once its bet is in the round. The one rule that still runs is the refund's: what balancing gave back to a chunk's bet is
/// spread over its shares from the LAST back, each taking as much of it as it holds — as balancing walks a side's bets from
/// the last one back (Games.TaiXiu RoundRules) — so every share shows what a bet of its own would have got.
/// </summary>
public static class CrowdDisplay
{
    /// <summary>
    /// The rows of a session detail in the order the bets were placed: every bet as it is, but a pool's — a chunk — as the
    /// shares it was split into, one after the other at the bet's place and time. Throws <see cref="CrowdDisplayException"/>
    /// for a chunk whose shares are not its bet, or a pool's bet without its chunk.
    /// </summary>
    /// <param name="bets">The round's bets, in the order they were placed.</param>
    /// <param name="chunks">The round's chunks by the request id of their bet.</param>
    public static List<SessionBetRecord> Expand(long roundId, IReadOnlyList<ReadBet> bets, IReadOnlyDictionary<Guid, StoredChunk> chunks)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(chunks);

        var rows = new List<SessionBetRecord>(bets.Count);
        foreach (var bet in bets)
        {
            if (!chunks.TryGetValue(bet.RequestId, out var chunk))
            {
                if (bet.ByCrowd)
                {
                    throw new CrowdDisplayException(roundId, $"the crowd's bet {bet.RequestId} has no chunk");
                }

                rows.Add(new SessionBetRecord(bet.Side, bet.DisplayName, bet.Amount, bet.Refund, bet.PlacedAt));
                continue;
            }

            if (chunk.Names.Count != chunk.Amounts.Count || chunk.Amounts.Count == 0 || chunk.Amounts.Sum() != bet.Amount)
            {
                throw new CrowdDisplayException(
                    roundId, $"the chunk of bet {bet.RequestId} shows {chunk.Names.Count} name(s) and {chunk.Amounts.Sum()} in {chunk.Amounts.Count} share(s) for a bet of {bet.Amount}");
            }

            var refunds = RefundShares(chunk.Amounts, bet.Refund);
            for (var i = 0; i < chunk.Amounts.Count; i++)
            {
                rows.Add(new SessionBetRecord(bet.Side, chunk.Names[i], chunk.Amounts[i], refunds[i], bet.PlacedAt));
            }
        }

        return rows;
    }

    /// <summary>
    /// The bets a round's session detail (1007) lists on each side — the jackpot's "số lần cược của cửa" (docs/THIET-KE-HU.md §13.8,
    /// the lead 2026-12-17): the rows of <see cref="Expand"/>, which the detail shows, counted by side; so a bet of a player or a bot
    /// is one, a crowd pool's chunk as many as its shares, and a bet given back whole is one as the detail lists it. The ONE count of
    /// them: the close (TaiXiuRoundStore) and the reconciliation (TaiXiuRulePopMatchesItsRound) both call it. Throws as
    /// <see cref="Expand"/> does.
    /// </summary>
    /// <param name="bets">The round's bets; their order does not change the count.</param>
    /// <param name="chunks">The round's chunks by the request id of their bet.</param>
    public static (int Tai, int Xiu) RowsOnEachSide(long roundId, IReadOnlyList<ReadBet> bets, IReadOnlyDictionary<Guid, StoredChunk> chunks)
    {
        var rows = Expand(roundId, bets, chunks);
        return (rows.Count(row => row.Side == Side.Tai), rows.Count(row => row.Side == Side.Xiu));
    }

    /// <summary>
    /// What a share shown <paramref name="amount"/> with <paramref name="refund"/> of it given back won or lost (P7d): its
    /// matched part m = amount − refund, paid 2m − rake when its side won (the game's own <see cref="RoundRules.RakeOf"/>), so
    /// it won m − rake; lost, it lost m. The day's top adds these for a big name — exactly what its session detail rows show.
    /// The pool's own rake is taken on all its matched coins at once, so a share's may differ from the books by a coin.
    /// </summary>
    public static long ShareNet(long amount, long refund, bool won, int rakeBasisPoints)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(refund);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(refund, amount);
        var matched = amount - refund;
        return won ? matched - RoundRules.RakeOf(matched, rakeBasisPoints) : -matched;
    }

    /// <summary>
    /// <paramref name="refund"/> spread over shares worth <paramref name="amounts"/>, from the last share back, each taking at
    /// most what it holds: they add up to the refund exactly, and at most one share is refunded in part.
    /// </summary>
    public static long[] RefundShares(IReadOnlyList<long> amounts, long refund)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        var refunds = new long[amounts.Count];
        var left = refund;
        for (var i = amounts.Count - 1; i >= 0 && left > 0; i--)
        {
            refunds[i] = Math.Min(amounts[i], left);
            left -= refunds[i];
        }

        return left == 0 ? refunds : throw new ArgumentOutOfRangeException(nameof(refund), refund, $"More than the shares hold ({amounts.Sum()}).");
    }
}
