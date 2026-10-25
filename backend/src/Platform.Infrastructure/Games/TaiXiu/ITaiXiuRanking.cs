namespace Platform.Infrastructure.Games.TaiXiu;

/// <summary>Tài Xỉu's daily ranking (fetch-mini-game-ranking, docs/THIET-KE-P5.md §4.11), as the api reads it.</summary>
public interface ITaiXiuRanking
{
    /// <summary>
    /// What the rounds settled from <paramref name="settledFrom"/> until <paramref name="settledUntil"/>, of a session
    /// number above <paramref name="afterSid"/>, won or lost each of their players: its net winnings, refund + payout −
    /// stake summed over those rounds. And each big name of the crowd (P7d): what its big entries in those rounds won or
    /// lost, summed — each as the round's session detail shows it (Crowd.CrowdDisplay.ShareNet). The oldest
    /// <paramref name="maxRounds"/> of them at the most: a caller that is handed that many asks again, above
    /// <see cref="RankingDelta.LastSid"/>.
    /// </summary>
    Task<RankingDelta> ReadNetWinningsAsync(
        DateTimeOffset settledFrom, DateTimeOffset settledUntil, long afterSid, int maxRounds, CancellationToken cancellationToken);
}

/// <summary>
/// The net winnings a read added: each player of the rounds read and each big name with an entry in them — ranked together,
/// by money (owner, 2026-10-16) — the number of those rounds, and the highest session number among them — the one the read
/// was asked above when there was none.
/// </summary>
public sealed record RankingDelta(IReadOnlyList<PlayerNet> Players, long LastSid, int Rounds);

/// <summary>
/// A player's net winnings over some rounds — below 0 when it lost — and its display name as it is now. A big name's
/// (a crowd player, kind 3) is what its big entries won or lost.
/// </summary>
public sealed record PlayerNet(long PlayerId, string DisplayName, long Net);

/// <summary>A ranked player: its display name, and its net winnings.</summary>
public sealed record RankedPlayer(string DisplayName, long Net);
