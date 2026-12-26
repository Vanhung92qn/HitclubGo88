namespace Games.LoDe.Md5;

/// <summary>
/// Lô Đề Siêu Tốc MD5, the generation-B clients' Lô Đề Nhanh (their gid 1005, lobby tile <c>mn_1005</c>; docs/cong/go88/HOP-DONG-LO-DE.md
/// §5–§8): the family of 303 on another machine — its sheet drawn and committed to (<see cref="LoDeMd5Commitment"/>) when a draw opens,
/// tickets bought for draws ahead (Nuôi số).
/// </summary>
public static class LoDeMd5Game
{
    /// <summary>The game's canonical id (the portals' registry, docs/cong/README.md §5): its draws, catalog, lease and switch (V680).</summary>
    public const short GameId = 2303;

    /// <summary>
    /// The game's streams, their periods in MINUTES: the client's own game ids (contract §5.3), and as text the stream column of
    /// game.lode_draw — what the host runs and what the admin sets a result for.
    /// </summary>
    public static IReadOnlyList<int> StreamMinutes { get; } = [1, 3, 5];
}
