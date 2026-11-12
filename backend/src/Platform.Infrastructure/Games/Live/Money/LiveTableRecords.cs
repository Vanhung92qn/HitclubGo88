namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>
/// The newest Dealer round of a live table, as the mirror holds it (docs/THIET-KE-LIVE.md §6.1): its number (the "#" players see), whether
/// its result is in, when its betting closes — the earlier of what the upstream announced and its countdown from first sight, as a round of
/// ours is laid on it — its dealer, and its result once recorded.
/// </summary>
public sealed record LiveDealerRound(long SessionId, bool ResultIn, DateTimeOffset? ClosesAt, string? DealerName, string? ResultRaw, DateTimeOffset? ResultRecordedAt);

/// <summary>A Dealer result of a table: its round's number, the result as the mirror stores it (THIET-KE-LIVE §4.3) and when it was recorded.</summary>
public sealed record LiveResult(long SessionId, string ResultRaw, DateTimeOffset RecordedAt);

/// <summary>
/// A live table in one read (<see cref="LiveBetStore.ReadTableAsync"/>): its newest Dealer round, our newest round, and what our players put
/// on each gate of it. The totals are our players' money only (the owner's Q9: no crowd in v1).
/// </summary>
public sealed record LiveTableRead(short GameId, LiveDealerRound? Dealer, LiveBetRoundRecord? Round, IReadOnlyDictionary<short, long> Totals)
{
    /// <summary>Whether two reads show the same table: the same rounds, as far as each is, and the same totals.</summary>
    public bool SameAs(LiveTableRead other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return GameId == other.GameId && Equals(Dealer, other.Dealer) && Equals(Round, other.Round)
            && Totals.Count == other.Totals.Count && Totals.All(total => other.Totals.TryGetValue(total.Key, out var amount) && amount == total.Value);
    }
}
