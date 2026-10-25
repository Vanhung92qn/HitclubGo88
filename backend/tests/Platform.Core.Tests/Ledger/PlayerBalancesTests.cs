using Platform.Core.Ledger;

namespace Platform.Core.Tests.Ledger;

/// <summary>
/// When one view of a player's balances is newer than another (docs/THIET-KE-P4.md §4.6): ahead in an account and behind in
/// neither. What keeps a late or repeated event from moving a balance the client shows back.
/// </summary>
public sealed class PlayerBalancesTests
{
    private static readonly PlayerBalances Shown = new(7, Gold: 1_000, GoldSeq: 5, Safe: 200, SafeSeq: 3);

    [Theory]
    [InlineData(6, 3)]   // a bet on the main account
    [InlineData(5, 4)]   // a move into the safe seen from the safe only
    [InlineData(9, 8)]   // both
    public void Ahead_in_an_account_and_behind_in_neither_is_newer(long goldSeq, long safeSeq) =>
        Assert.True((Shown with { GoldSeq = goldSeq, SafeSeq = safeSeq }).IsNewerThan(Shown));

    [Theory]
    [InlineData(5, 3)]   // the same read again: a duplicate event
    [InlineData(4, 3)]   // older: an event that arrived late
    [InlineData(5, 2)]
    [InlineData(6, 2)]   // ahead in one, behind in the other: never one snapshot after the other
    [InlineData(4, 9)]
    public void Equal_older_or_crossing_is_not(long goldSeq, long safeSeq) =>
        Assert.False((Shown with { GoldSeq = goldSeq, SafeSeq = safeSeq }).IsNewerThan(Shown));

    [Fact]
    public void Only_the_positions_decide_never_the_amounts()
    {
        // A balance can go back to an earlier amount (won, then lost): the later read is still the newer one.
        Assert.True((Shown with { Gold = 1_000, GoldSeq = 7 }).IsNewerThan(Shown with { Gold = 1_500, GoldSeq = 6 }));
        Assert.False((Shown with { Gold = 9_999 }).IsNewerThan(Shown));
    }
}
