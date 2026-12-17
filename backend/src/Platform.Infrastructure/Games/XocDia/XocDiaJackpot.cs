namespace Platform.Infrastructure.Games.XocDia;

/// <summary>
/// Where Xóc Đĩa keeps a jackpot (docs/THIET-KE-HU.md model A — LAB ONLY): Tứ Linh's (gid 14) Hoàng Kim Long room,
/// its six gates — the room the client shows the jackpot and its slot machine in (XocDiaTuLinhGameView.ts:2008-2013,
/// 1548-1556). One place for the store and the admin's ask; the pool is the shared core's (V033's row).
/// </summary>
public static class XocDiaJackpotRoom
{
    /// <summary>Tứ Linh's game: its row in game.jackpot_pool.</summary>
    public const short GameId = 14;

    /// <summary>Hoàng Kim Long, room 0 of game 14 (V023).</summary>
    public const short Room = 0;
}

/// <summary>
/// Tứ Linh's jackpot as the narrator's one statement of a tick read it (<see cref="XocDiaRoundStore.ReadLatestRoundsSeenAsync"/>):
/// the pool now, and the jackpot room's newest round's pop when that round popped — read with the round itself, so a round
/// read closed is read with what its jackpot came to, and the narrator awaits no read of its own for it.
/// </summary>
public sealed record XocDiaJackpotSeen(long Pool, XocDiaJackpotPopSeen? Popped);

/// <summary>A popped round of the jackpot room: its gate, what popped, its results (the slot machine's faces) and every share, the largest first.</summary>
public sealed record XocDiaJackpotPopSeen(long RoundId, int Gate, long Amount, IReadOnlyList<int> Results, IReadOnlyList<(long PlayerId, long Won)> Shares);
