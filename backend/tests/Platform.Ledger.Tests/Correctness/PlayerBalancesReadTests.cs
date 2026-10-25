using Platform.Core.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Correctness;

/// <summary>
/// A player's balances read for display with their positions (docs/THIET-KE-P4.md §4.6): main and safe in one snapshot,
/// each with its entry_seq, for a list of players or for the players a transaction touched — what the worker publishes and
/// the game host compares, so a balance shown is never moved back.
/// </summary>
public sealed class PlayerBalancesReadTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Both_balances_come_with_how_many_entries_each_account_has_applied()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var main = await Accounts.PlayerAsync(db, 7, 1_000, Ct);
        var safe = await db.Ledger.EnsureAccountAsync(AccountKind.PlayerSafe, 7, Ct);

        var first = Assert.Single(await db.Ledger.ReadPlayerBalancesAsync([7], Ct));
        await db.Ledger.PostAsync(Commands.Transfer("transfer:balances:to-safe", main, safe, 300), Ct);
        var second = Assert.Single(await db.Ledger.ReadPlayerBalancesAsync([7], Ct));

        Assert.Equal(new PlayerBalances(7, Gold: 1_000, GoldSeq: 1, Safe: 0, SafeSeq: 0), first);
        Assert.Equal(new PlayerBalances(7, Gold: 700, GoldSeq: 2, Safe: 300, SafeSeq: 1), second);
        Assert.True(second.IsNewerThan(first));
    }

    [Fact]
    public async Task Several_players_come_in_one_read_and_one_without_accounts_is_left_out()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        foreach (var player in new long[] { 3, 1, 2 })
        {
            await Accounts.PlayerAsync(db, player, 100 * player, Ct);
            await db.Ledger.EnsureAccountAsync(AccountKind.PlayerSafe, player, Ct);
        }

        var balances = await db.Ledger.ReadPlayerBalancesAsync([2, 404, 3, 1], Ct);

        Assert.Equal([1L, 2L, 3L], balances.Select(b => b.PlayerId));
        Assert.Equal([100L, 200L, 300L], balances.Select(b => b.Gold));
        Assert.Empty(await db.Ledger.ReadPlayerBalancesAsync([], Ct));
    }

    [Fact]
    public async Task A_player_with_one_account_of_the_two_is_a_broken_invariant_not_a_zero()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, 8, Ct);

        await Assert.ThrowsAsync<LedgerInvariantViolationException>(() => db.Ledger.ReadPlayerBalancesAsync([8], Ct));
    }

    [Fact]
    public async Task A_transaction_names_the_players_whose_main_or_safe_it_touched_and_only_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var alice = await Accounts.PlayerAsync(db, 1, 1_000, Ct);
        var bob = await Accounts.PlayerAsync(db, 2, 0, Ct);
        await Accounts.PlayerAsync(db, 3, 50, Ct);
        foreach (var player in new long[] { 1, 2, 3 })
        {
            await db.Ledger.EnsureAccountAsync(AccountKind.PlayerSafe, player, Ct);
        }

        var transfer = await db.Ledger.PostAsync(Commands.Transfer("transfer:balances:alice-bob", alice, bob, 400), Ct);
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var promo = await db.Ledger.EnsureAccountAsync(AccountKind.PromoBudget, null, Ct);
        var noPlayer = await db.Ledger.PostAsync(Commands.Issue("issue:balances:promo", issuance, promo, 100), Ct);

        Assert.Equal(
            [new PlayerBalances(1, 600, 2, 0, 0), new PlayerBalances(2, 400, 1, 0, 0)],
            await db.Ledger.ReadPlayerBalancesTouchedByAsync(transfer.TransactionId, Ct));
        Assert.Empty(await db.Ledger.ReadPlayerBalancesTouchedByAsync(noPlayer.TransactionId, Ct));
        Assert.Empty(await db.Ledger.ReadPlayerBalancesTouchedByAsync(999_999, Ct));
    }
}
