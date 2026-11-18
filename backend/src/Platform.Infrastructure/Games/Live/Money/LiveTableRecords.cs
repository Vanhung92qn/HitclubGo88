namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>
/// The newest Dealer round of a live table, as the mirror holds it (docs/THIET-KE-LIVE.md §6.1): its number (the "#" players see), whether
/// its result is in, when its betting closes — the earlier of what the upstream announced and its countdown from first sight, as a round of
/// ours is laid on it — its dealer, its result once recorded, and when its betting opened as the upstream said (Sunwin's
/// <c>startBettingTime</c>; the pages' <c>startTime</c>, TaiXiuLiveStreamController.ts:560-562): null when it said nothing.
/// </summary>
public sealed record LiveDealerRound(
    long SessionId,
    bool ResultIn,
    DateTimeOffset? ClosesAt,
    string? DealerName,
    string? ResultRaw,
    DateTimeOffset? ResultRecordedAt,
    DateTimeOffset? OpensAt)
{
    /// <summary>
    /// The jackpot the Dealer's round opened with as upstream says it (1955 for Sunwin, V388; a C5 table's <c>jackpotAmounts</c> meter,
    /// V433): what the lanes show in 1950/1955, and the amount a pop of the round shares (§5.14). For a two-tier C5 table it is the GRAND
    /// tier (<see cref="JackpotMinor"/> the MINOR). Null for a round whose jackpot was not seen.
    /// </summary>
    public long? JackpotAmount { get; init; }

    /// <summary>
    /// The MINOR tier's running jackpot of a two-tier C5 table (Xóc Đĩa JP 329: <c>jackpotAmounts.minorJP</c>), beside
    /// <see cref="JackpotAmount"/> (its GRAND tier). Null for a single-tier table (Baccarat 324, Tài Xỉu JP 327) and for Sunwin.
    /// </summary>
    public long? JackpotMinor { get; init; }

    /// <summary>
    /// The jackpot slot the C5 Dealer's round showed (its <c>jackpot</c> cells, comma-joined — the reels a jackpot page spins at the
    /// result): null while betting, and a short placeholder for a table with no reels (Baccarat); set once the result is in.
    /// </summary>
    public string? JackpotRaw { get; init; }

    /// <summary>Whether upstream said this round popped its jackpot (the mirror's <c>is_jackpot</c>): a jackpot page animates on it.</summary>
    public bool IsJackpot { get; init; }

    /// <summary>
    /// The lightning a C5 lightning table's Dealer names for the round (Platform.Core.Live.LiveLightning, its one form; live-core-11): null
    /// while betting — and for a table without lightning —; from the Dealer's lock, what the pages may show ('waiting', 'starting'), which
    /// may still change until the result; with the result, the final one, which the result carries ('&lt;result&gt;|&lt;lightning&gt;') as
    /// does each <see cref="LiveResult"/> of the table.
    /// </summary>
    public string? Lightning { get; init; }

    /// <summary>
    /// When the feed first saw a lightning table's Dealer round locked (the database's clock; live-core-11): from then on no round of ours
    /// opens on it and no bet is taken. Null while betting, and for a table without lightning.
    /// </summary>
    public DateTimeOffset? LockedAt { get; init; }
}

/// <summary>
/// A Dealer result of a table: its round's number, the result as the mirror stores it (THIET-KE-LIVE §4.3), when it was recorded, and when
/// the round's betting opened as the upstream said (live, or a history row's <c>st</c>: the pages' <c>htr[].st</c>,
/// TaiXiuLiveStreamController.ts:1206) — null when it said nothing. <see cref="RecordedAt"/> is OUR clock: rounds backfilled from a history
/// share it.
/// </summary>
public sealed record LiveResult(long SessionId, string ResultRaw, DateTimeOffset RecordedAt, DateTimeOffset? OpensAt);

/// <summary>
/// A live table in one read (<see cref="LiveBetStore.ReadTableAsync"/>): its newest Dealer round, our newest round, what our players put
/// on each gate of it, and how many of them bet — on the round (<see cref="Players"/>) and on each gate (<see cref="PlayersByGate"/>: a
/// player on two gates counts on both). Our players' money and people only (the owner's Q9: no crowd in v1).
/// </summary>
/// <param name="Players">The players with a bet in our newest round: the Sunwin pages' <c>uC</c> (XocDiaLiveStreamController.ts:1166-1169), the C5 pages' <c>players</c>.</param>
/// <param name="PlayersByGate">The players with a bet on each gate of it: Tài Xỉu Live's <c>bs[].uC</c> (TaiXiuLiveStreamController.ts:528-537).</param>
public sealed record LiveTableRead(
    short GameId,
    LiveDealerRound? Dealer,
    LiveBetRoundRecord? Round,
    IReadOnlyDictionary<short, long> Totals,
    int Players,
    IReadOnlyDictionary<short, int> PlayersByGate)
{
    /// <summary>
    /// The newest Dealer round with its result (its session), whatever phase the newest round is in: a table's results are read again
    /// when it is not their first — a round that opened at once after the result does not hide it (the 323 lane, live-core-3).
    /// </summary>
    public long? NewestResult { get; init; }

    /// <summary>Whether two reads show the same table: the same rounds, as far as each is, the same totals and the same players.</summary>
    public bool SameAs(LiveTableRead other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return GameId == other.GameId && Equals(Dealer, other.Dealer) && Equals(Round, other.Round) && Players == other.Players
            && NewestResult == other.NewestResult
            && Totals.Count == other.Totals.Count && Totals.All(total => other.Totals.TryGetValue(total.Key, out var amount) && amount == total.Value)
            && PlayersByGate.Count == other.PlayersByGate.Count
            && PlayersByGate.All(gate => other.PlayersByGate.TryGetValue(gate.Key, out var players) && players == gate.Value);
    }
}
