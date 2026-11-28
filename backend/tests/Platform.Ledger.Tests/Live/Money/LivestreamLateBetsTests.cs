using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// The bets a relay's receiving server takes while the Dealer's word is on its way to it (docs/THIET-KE-NGUON-LIVE-CHUNG.md §8.5 Q-R2, Q-R3;
/// the mirror carries the source's times). A round voided because its Dealer's result was recorded before our close refunded every stake:
/// its bets at or after the result are no violation of LivestreamBetsTakenWhileOpen, but a notice — and that round's bets outside its window,
/// and every other round's bets after the result, stay violations. Bets at or after the Dealer's lock: a notice, the exposure measured.
/// </summary>
public sealed class LivestreamLateBetsTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Bets_after_a_refunded_result_are_a_notice_every_other_late_bet_a_violation_and_bets_after_the_lock_a_notice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var alice = await world.Players.PlayerAsync(Funds * 10, Ct);

        // V: voided for a result recorded before our close, a bet taken after that result (the relay's latency).
        var voided = await world.OpenAsync(lease, 1, Ct);
        await world.BetAsync(voided.Id, Ct, Request(alice, (A, 10_000)));
        await ResultBeforeTheBetsAsync(world, lease, voided);
        Assert.True(await world.Store.FreezeAsync(lease, voided.Id, LiveVoidReason.ResultBeforeClose, Timing, null, Ct));
        Assert.True(await world.Store.RefundAsync(lease, voided.Id, Ct));

        // W: voided the same way, but one of its bets was also placed before its window opened.
        var outside = await world.OpenAsync(lease, 2, Ct);
        await world.BetAsync(outside.Id, Ct, Request(alice, (A, 10_000)));
        await AsOwnerAsync(db, $"UPDATE game.live_bet SET placed_at = (SELECT opens_at FROM game.live_bet_round WHERE id = {outside.Id}) - interval '1 second' WHERE round_id = {outside.Id}");
        await world.BetAsync(outside.Id, Ct, Request(alice, (A, 5_000)));
        await ResultBeforeTheBetsAsync(world, lease, outside);
        Assert.True(await world.Store.FreezeAsync(lease, outside.Id, LiveVoidReason.ResultBeforeClose, Timing, null, Ct));
        Assert.True(await world.Store.RefundAsync(lease, outside.Id, Ct));

        // S: settled, with a bet after its Dealer's result — not refunded: a violation as before.
        var settled = await world.OpenAsync(lease, 3, Ct);
        await world.BetAsync(settled.Id, Ct, Request(alice, (A, 10_000)));
        await world.CloseAndSettleOnAsync(lease, settled, "A", Ct);
        await AsOwnerAsync(db, $"""
            UPDATE game.live_round AS l SET result_recorded_at = (SELECT min(b.placed_at) FROM game.live_bet AS b WHERE b.round_id = r.id) - interval '1 second'
              FROM game.live_bet_round AS r
             WHERE r.id = {settled.Id} AND l.game_id = r.game_id AND l.session_id = r.session_id
            """);

        // L: the Dealer's lock carries a time before a bet of ours (a receiving server learns it a relay latency later); settled.
        var locked = await world.OpenAsync(lease, 4, Ct);
        await world.BetAsync(locked.Id, Ct, Request(alice, (A, 10_000)));
        Assert.True(await world.DealerLocksAsync(4, null, Ct));
        await world.CloseAndSettleOnAsync(lease, locked, "A", Ct);
        // After the close (which moves the round's instants back, not its lock): the lock a second before its bet.
        await AsOwnerAsync(db, $"""
            UPDATE game.live_round AS l SET locked_at = (SELECT min(b.placed_at) FROM game.live_bet AS b WHERE b.round_id = r.id) - interval '1 second'
              FROM game.live_bet_round AS r
             WHERE r.id = {locked.Id} AND l.game_id = r.game_id AND l.session_id = r.session_id
            """);

        var report = await new LedgerReconciler(
            db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, world.Catalog).RunAsync(Ct);

        Assert.Equal(Sorted(outside.Id, settled.Id), Violations(report, ReconciliationCheck.LivestreamBetsTakenWhileOpen));
        Assert.Equal(Sorted(voided.Id, outside.Id), Notices(report, "was voided for that result"));
        Assert.Equal([locked.Id], Notices(report, "at or after its Dealer's lock"));
    }

    /// <summary>Closes the round, has the Dealer give its result, and dates that result a second before the round's first bet.</summary>
    private static async Task ResultBeforeTheBetsAsync(LiveWorld world, LiveLease lease, LiveBetRoundRecord round)
    {
        await world.CloseAsync(lease, round.Id, Ct);
        await world.DealerResultAsync(round.SessionId, "A", Ct);
        await AsOwnerAsync(world.Db, $"""
            UPDATE game.live_round AS l SET result_recorded_at = (SELECT max(b.placed_at) FROM game.live_bet AS b WHERE b.round_id = r.id) - interval '1 second'
              FROM game.live_bet_round AS r
             WHERE r.id = {round.Id} AND l.game_id = r.game_id AND l.session_id = r.session_id
            """);
    }

    private static long[] Sorted(params long[] rounds) => [.. rounds.Order()];

    private static long[] Violations(ReconciliationReport report, ReconciliationCheck check) =>
        [.. report.Violations.Where(v => v.Check == check && v.Subject is not null).Select(v => v.Subject!.Value).Distinct().Order()];

    private static long[] Notices(ReconciliationReport report, string says) =>
        [.. report.Notices.Where(n => n.Detail.Contains(says, StringComparison.Ordinal) && n.Subject is not null).Select(n => n.Subject!.Value).Distinct().Order()];

    /// <summary>A write no role of the game may make, as the owner with the triggers off.</summary>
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
