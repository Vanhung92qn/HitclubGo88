using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// The live money layer's reconciliation (docs/THIET-KE-LIVE.md §5.9): over rounds the store made — settled with players on both sides,
/// refunded, open, closed — every Livestream check is clean; then each round is broken the way one check must see, and each check names
/// exactly the rounds broken its way. And the shared checks see the live rounds: a transaction or an escrow whose round does not exist.
/// </summary>
public sealed class LivestreamReconciliationTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_check_is_clean_over_the_stores_rounds_and_names_exactly_the_rounds_broken_its_way()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var alice = await world.Players.PlayerAsync(Funds * 10, Ct);
        var bob = await world.Players.PlayerAsync(Funds * 10, Ct);

        // Settled rounds, each with A and B bet.
        var settled = new Dictionary<int, LiveBetRoundRecord>();
        foreach (var session in new[] { 1, 3, 4, 5, 6, 7, 8, 11, 12 })
        {
            var round = await world.OpenAsync(lease, session, Ct);
            await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)), Request(bob, (B, 10_000)));
            await world.CloseAndSettleOnAsync(lease, round, "A", Ct);
            settled[session] = round;
        }

        // A refunded round (no result in time), a round stuck closed, and the open round of the game.
        var refunded = await world.OpenAsync(lease, 2, Ct);
        await world.BetAsync(refunded.Id, Ct, Request(alice, (A, 5_000)));
        await world.CloseAsync(lease, refunded.Id, Ct);
        await world.ShiftAsync(refunded.Id, TimeSpan.FromMinutes(11), Ct);
        Assert.True(await world.Store.FreezeAsync(lease, refunded.Id, LiveVoidReason.NoResultInTime, Timing, null, Ct));
        Assert.True(await world.Store.RefundAsync(lease, refunded.Id, Ct));
        // A refunded round two players were in. Its Dealer round never gets a result, so the rounds opened after it take higher numbers:
        // a round opens on the newest Dealer round still betting.
        var refundedTwo = await world.OpenAsync(lease, 13, Ct);
        await world.BetAsync(refundedTwo.Id, Ct, Request(alice, (A, 3_000)), Request(bob, (B, 7_000)));
        await world.CloseAsync(lease, refundedTwo.Id, Ct);
        await world.ShiftAsync(refundedTwo.Id, TimeSpan.FromMinutes(11), Ct);
        Assert.True(await world.Store.FreezeAsync(lease, refundedTwo.Id, LiveVoidReason.NoResultInTime, Timing, null, Ct));
        Assert.True(await world.Store.RefundAsync(lease, refundedTwo.Id, Ct));
        var stuck = await world.OpenAsync(lease, 21, Ct);
        await world.BetAsync(stuck.Id, Ct, Request(alice, (A, 2_000)));
        await world.CloseAsync(lease, stuck.Id, Ct);
        var open = await world.OpenAsync(lease, 22, Ct);
        await world.BetAsync(open.Id, Ct, Request(alice, (A, 3_000)));

        var clean = await Reconciler(db, world).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal)
                                                     || v.Check == ReconciliationCheck.NoRoundTransactionOutlivesItsRound);

        // Round 3: its escrow holds a coin after it ended.
        await AsOwnerAsync(db, $"UPDATE ledger.account SET balance = balance + 7 WHERE kind = {(short)AccountKind.LiveRoundEscrow} AND owner_id = {settled[3].Id}");
        // Round 4: a player's stored return says a coin more than the ledger paid.
        await AsOwnerAsync(db, $"UPDATE game.live_bet_player SET returned = returned + 1 WHERE round_id = {settled[4].Id} AND player_id = {alice.Id}");
        // Round 5: a bet on another gate than the one paid — the ledger and the rows agree, the rules do not.
        await AsOwnerAsync(db, $"UPDATE game.live_bet SET gate = {Tie} WHERE round_id = {settled[5].Id} AND player_id = {alice.Id}");
        // Round 6: settled on another result than its Dealer round holds.
        await AsOwnerAsync(db, $"UPDATE game.live_bet_round SET result_raw = 'T' WHERE id = {settled[6].Id}");
        // Round 7: a transaction in its name that is no bet, settlement or void.
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var escrow7 = await db.Ledger.EnsureAccountAsync(AccountKind.LiveRoundEscrow, settled[7].Id, Ct);
        await PostAsync(db, "test:live-stranger:7", [new Posting(house, -1), new Posting(escrow7, 1)], new LedgerReference(LedgerReferenceKind.LiveRound, settled[7].Id));
        // Round 8: a bet placed after its round's close.
        await AsOwnerAsync(db, $"UPDATE game.live_bet SET placed_at = (SELECT closes_at FROM game.live_bet_round WHERE id = {settled[8].Id}) + interval '1 second' WHERE round_id = {settled[8].Id} AND player_id = {bob.Id}");
        // Round 11: settled on a result its Dealer round recorded before our close (one that must be voided, never paid).
        await AsOwnerAsync(db, $"""
            UPDATE game.live_round AS l SET result_recorded_at = r.closes_at - interval '1 second'
              FROM game.live_bet_round AS r
             WHERE r.id = {settled[11].Id} AND l.game_id = r.game_id AND l.session_id = r.session_id
            """);
        // Round 12: its positions say a rake the rake account never got.
        await AsOwnerAsync(db, $"UPDATE game.live_bet_player SET rake = rake + 1 WHERE round_id = {settled[12].Id} AND player_id = {alice.Id}");
        // The refunded round of two: its bets swapped between its players — the totals hold, each player's does not.
        await AsOwnerAsync(db, $"UPDATE game.live_bet SET amount = CASE WHEN player_id = {alice.Id} THEN 7000 ELSE 3000 END WHERE round_id = {refundedTwo.Id}");
        // The stuck round: still closed two hours after its close.
        await world.ShiftAsync(stuck.Id, TimeSpan.FromHours(2), Ct);
        // The open round: a position that says more than its escrow and bets hold.
        await AsOwnerAsync(db, $"UPDATE game.live_bet_player SET stake = stake + 1000 WHERE round_id = {open.Id}");
        // A transaction and a written escrow of live rounds that do not exist; and an escrow opened for none, empty and never written.
        var orphanEscrow = await db.Ledger.EnsureAccountAsync(AccountKind.LiveRoundEscrow, 888_888, Ct);
        await PostAsync(db, "test:live-orphan:1", [new Posting(house, -1), new Posting(orphanEscrow, 1)], new LedgerReference(LedgerReferenceKind.LiveRound, 999_999));
        await db.Ledger.EnsureAccountAsync(AccountKind.LiveRoundEscrow, 777_777, Ct);

        var broken = await Reconciler(db, world).RunAsync(Ct);

        Assert.Equal(Sorted(settled[3].Id, settled[7].Id), Subjects(broken, ReconciliationCheck.LivestreamEndedRoundEscrowIsEmpty));
        Assert.Equal([open.Id], Subjects(broken, ReconciliationCheck.LivestreamOpenRoundEscrowHoldsItsBets));
        // The open round too: its position says a stake the ledger never took. And the refunded round whose bets disagree with its positions.
        Assert.Equal(Sorted(settled[4].Id, open.Id, refundedTwo.Id), Subjects(broken, ReconciliationCheck.LivestreamRoundPaidEachPlayerItsReturn));
        Assert.Equal(Sorted(settled[4].Id, settled[5].Id, settled[6].Id, settled[12].Id), Subjects(broken, ReconciliationCheck.LivestreamRoundPaidAsItsResultSays));
        Assert.Equal(Sorted(settled[6].Id, settled[11].Id), Subjects(broken, ReconciliationCheck.LivestreamRoundSettledOnTheDealersResult));
        Assert.Equal([settled[12].Id], Subjects(broken, ReconciliationCheck.LivestreamRoundRakeIsBooked));
        Assert.Equal(Sorted(settled[7].Id, 999_999), Subjects(broken, ReconciliationCheck.LivestreamRoundMovesOnlyItsOwn));
        Assert.Equal([settled[8].Id], Subjects(broken, ReconciliationCheck.LivestreamBetsTakenWhileOpen));
        Assert.Equal([stuck.Id], Subjects(broken, ReconciliationCheck.LivestreamGameKeepsItsSchedule));
        Assert.True(ReconciliationChecks.IsOperational(ReconciliationCheck.LivestreamGameKeepsItsSchedule));
        Assert.Equal(Sorted(888_888, 999_999), Subjects(broken, ReconciliationCheck.NoRoundTransactionOutlivesItsRound));
        Assert.Contains(broken.Notices, n => n.Subject == 777_777);
        Assert.DoesNotContain(clean.Notices, n => n.Subject == 777_777);
    }

    [Fact]
    public async Task A_settled_round_whose_game_has_no_rules_cannot_be_settled_again_and_says_so()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var round = await world.OpenAsync(lease, 1, Ct);
        await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)));
        await world.CloseAndSettleOnAsync(lease, round, "A", Ct);

        var report = await new LedgerReconciler(
            db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new NoRules()).RunAsync(Ct);

        var said = Assert.Single(report.Violations, v => v.Check == ReconciliationCheck.LivestreamRoundPaidAsItsResultSays);
        Assert.Equal(round.Id, said.Subject);
        Assert.Contains("has no rules", said.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// Review of C2.6: a round is settled again with the rake it was settled with, not with the rules' of today — a rake changed since is no
    /// violation — and the rake its positions took is the rake account's.
    /// </summary>
    [Fact]
    public async Task A_round_is_settled_again_with_the_rake_it_was_settled_with_not_todays()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, rakeBp: 500);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var bob = await world.Players.PlayerAsync(Funds, Ct);
        var round = await world.OpenAsync(lease, 1, Ct);
        await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)), Request(bob, (B, 4_000)));
        await world.CloseAndSettleOnAsync(lease, round, "A", Ct);
        Assert.Equal("500", await world.RoundAsync(round.Id, "rake_bp"));
        Assert.Equal(475, await world.HouseRakeAsync());

        var today = new TestCatalog(new TestRules(0));
        var report = await new LedgerReconciler(
            db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, today).RunAsync(Ct);

        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }

    private static LedgerReconciler Reconciler(TestDatabase db, LiveWorld world) =>
        // A threshold no test reaches: no relay runs here.
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, world.Catalog);

    private static long[] Sorted(params long[] rounds) => [.. rounds.Order()];

    private static long[] Subjects(ReconciliationReport report, ReconciliationCheck check) =>
        [.. report.Violations.Where(v => v.Check == check && v.Subject is not null).Select(v => v.Subject!.Value).Distinct().Order()];

    private static async Task PostAsync(TestDatabase db, string key, Posting[] postings, LedgerReference reference) =>
        Assert.Equal(PostingStatus.Applied, (await db.Ledger.PostAsync(LedgerCommand.Create(IdempotencyKey.From(key), TransactionKind.Transfer, postings, reference), Ct)).Status);

    /// <summary>A write no role of the game may make, as the owner with the triggers off: what a broken row looks like.</summary>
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

    /// <summary>A catalog with no game's rules: the real one (LiveRulesCatalog) has the lanes' as they add them.</summary>
    private sealed class NoRules : ILiveRulesCatalog
    {
        public ILiveRules? RulesOf(short gameId) => null;
    }
}
