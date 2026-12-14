using Games.TaiXiu;

namespace Platform.Infrastructure.Games.Crowd;

/// <summary>A crowd pool as it bets: its player and the live login its chunks are placed with.</summary>
public readonly record struct CrowdPool(long PlayerId, long LoginId);

/// <summary>A game's two crowd pools (game.crowd_pool), one per side.</summary>
public sealed record CrowdPools(CrowdPool Tai, CrowdPool Xiu)
{
    public CrowdPool Of(Side side) => side == Side.Tai ? Tai : Xiu;
}

/// <summary>A crowd identity: a name the shares of a chunk are shown under, and when it was made.</summary>
public readonly record struct CrowdIdentity(long Id, DateTimeOffset CreatedAt);

/// <summary>
/// How a round stands for the crowd at the instant a chunk is written (P7c §5.1): each side's stake as the room sees it
/// (game.round_side, the pools included), what each pool has in the round for sure (its landed bets, game.round_player) and
/// at most (every chunk written for it, landed, in flight or abandoned), and the next chunk number of each side.
/// </summary>
public sealed record CrowdStanding(
    long TaiStake,
    long XiuStake,
    long PoolTaiSure,
    long PoolXiuSure,
    long PoolTaiMost,
    long PoolXiuMost,
    int NextTaiChunk,
    int NextXiuChunk)
{
    /// <summary>
    /// The most a chunk on <paramref name="side"/> may still add so that the pools never lean more than
    /// <paramref name="cap"/> to one side (owner, 2026-10-13: the round's loss ceiling) — whatever the chunks in flight
    /// become: that side counted at the most it may hold, the other at what it holds for sure. Never negative.
    /// </summary>
    public long Headroom(Side side, long cap)
    {
        var (most, otherSure) = side == Side.Tai
            ? (Math.Max(PoolTaiMost, PoolTaiSure), PoolXiuSure)
            : (Math.Max(PoolXiuMost, PoolXiuSure), PoolTaiSure);
        return Math.Max(0, cap - (most - otherSure));
    }

    public int NextChunk(Side side) => side == Side.Tai ? NextTaiChunk : NextXiuChunk;
}

/// <summary>The shares a chunk is shown as, in the order shown: who (a crowd identity) and how much.</summary>
public sealed record CrowdShares(IReadOnlyList<long> IdentityIds, IReadOnlyList<long> Amounts)
{
    /// <summary>
    /// A big entry (P7d, V026): ONE share under one big name, the only chunks the day's top reads. The database refuses a big
    /// chunk of more than one share.
    /// </summary>
    public bool Big { get; init; }
}

/// <summary>A chunk written: its number, the request id its bet must carry, its amount, and the standing it was decided on.</summary>
public sealed record WrittenChunk(int ChunkNo, Guid RequestId, long Amount, CrowdStanding Standing);
