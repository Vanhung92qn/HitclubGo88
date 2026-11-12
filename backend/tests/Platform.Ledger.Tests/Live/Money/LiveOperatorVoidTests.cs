using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// An operator's void of a live round nothing else will end (live-void, LiveBetStore.VoidByOperatorAsync; the owner's approval of 2026-11-12):
/// open, closed or frozen, every stake back in one transaction, once; never paid after; a settled round refused; the escrow brake holds.
/// </summary>
public sealed class LiveOperatorVoidTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_closed_round_nothing_will_settle_is_voided_once_and_never_paid_after()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var bob = await world.Players.PlayerAsync(Funds, Ct);
        var round = await world.OpenAsync(lease, 1, Ct);
        await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)), Request(bob, (B, 5_000)));
        await world.CloseAsync(lease, round.Id, Ct);

        Assert.True(await world.Store.VoidByOperatorAsync(round.Id, "the tests", Ct));

        Assert.Equal("4 4", $"{await world.RoundAsync(round.Id, "status")} {await world.RoundAsync(round.Id, "void_reason")}");
        Assert.Equal((Funds, Funds), (await world.BalanceAsync(alice.Main, Ct), await world.BalanceAsync(bob.Main, Ct)));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        // Run again: nothing twice. Then the Dealer's result: nothing is paid on it.
        Assert.False(await world.Store.VoidByOperatorAsync(round.Id, "the tests", Ct));
        await world.DealerResultAsync(1, "A", Ct);
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal((Funds, Funds), (await world.BalanceAsync(alice.Main, Ct), await world.BalanceAsync(bob.Main, Ct)));
        // One bet batch, one void.
        Assert.Equal(2, await world.TransactionsAsync(round.Id));
    }

    [Fact]
    public async Task An_open_round_is_voided_and_takes_no_bet_after_and_a_frozen_one_keeps_its_reason()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var open = await world.OpenAsync(lease, 1, Ct);
        await world.BetAsync(open.Id, Ct, Request(alice, (A, 3_000)));

        Assert.True(await world.Store.VoidByOperatorAsync(open.Id, "the tests", Ct));
        var after = (await world.BetAsync(open.Id, Ct, Request(alice, (A, 2_000)))).Answers.Values.Single();
        Assert.NotEqual(LiveBetFate.Taken, after.Fate);
        Assert.Equal(Funds, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal("4 4", $"{await world.RoundAsync(open.Id, "status")} {await world.RoundAsync(open.Id, "void_reason")}");

        // Frozen by the driver (no result in time), its refund stuck: the operator's void refunds it and keeps the driver's reason.
        var frozen = await world.OpenAsync(lease, 2, Ct);
        await world.BetAsync(frozen.Id, Ct, Request(alice, (B, 4_000)));
        await world.CloseAsync(lease, frozen.Id, Ct);
        await world.ShiftAsync(frozen.Id, TimeSpan.FromMinutes(11), Ct);
        Assert.True(await world.Store.FreezeAsync(lease, frozen.Id, LiveVoidReason.NoResultInTime, Timing, null, Ct));

        Assert.True(await world.Store.VoidByOperatorAsync(frozen.Id, "the tests", Ct));
        Assert.Equal("4 1", $"{await world.RoundAsync(frozen.Id, "status")} {await world.RoundAsync(frozen.Id, "void_reason")}");
        Assert.Equal(Funds, await world.BalanceAsync(alice.Main, Ct));
        // The driver's refund comes too late: nothing moves twice.
        Assert.False(await world.Store.RefundAsync(lease, frozen.Id, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(alice.Main, Ct));
    }

    [Fact]
    public async Task A_settled_round_is_refused_an_empty_one_is_voided_and_the_escrow_brake_holds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);

        var settled = await world.OpenAsync(lease, 1, Ct);
        await world.BetAsync(settled.Id, Ct, Request(alice, (A, 10_000)));
        await world.CloseAndSettleOnAsync(lease, settled, "A", Ct);
        Assert.False(await world.Store.VoidByOperatorAsync(settled.Id, "the tests", Ct));
        Assert.Equal(Funds - 10_000 + 19_500, await world.BalanceAsync(alice.Main, Ct));

        var empty = await world.OpenAsync(lease, 2, Ct);
        Assert.True(await world.Store.VoidByOperatorAsync(empty.Id, "the tests", Ct));
        Assert.Equal(("4", 0L), (await world.RoundAsync(empty.Id, "status"), await world.TransactionsAsync(empty.Id)));

        var broken = await world.OpenAsync(lease, 3, Ct);
        await world.BetAsync(broken.Id, Ct, Request(alice, (B, 2_000)));
        await world.CloseAsync(lease, broken.Id, Ct);
        await AsOwnerAsync(db, $"UPDATE ledger.account SET balance = balance + 1 WHERE kind = {(short)AccountKind.LiveRoundEscrow} AND owner_id = {broken.Id}");
        await Assert.ThrowsAsync<LiveEscrowMismatchException>(() => world.Store.VoidByOperatorAsync(broken.Id, "the tests", Ct));
        Assert.Equal("2", await world.RoundAsync(broken.Id, "status"));
    }

    private static async Task AsOwnerAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var write = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.True(await write.ExecuteNonQueryAsync(Ct) > 0, sql);
        }

        await transaction.CommitAsync(Ct);
    }
}
