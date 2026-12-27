using System.Globalization;
using Games.Slots.Cc30;
using Games.Slots.Witcher;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Compaction;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// The family's checks (LedgerReconciler.Cc30Slot.cs, docs/cong/go88/THIET-KE-SLOT-WITCHER.md §10): silent on sessions played as they
/// are played — a paid spin that pays nothing, one that pops "Săn Tiền Thưởng", a free game, one still open — and each loud on the one
/// thing it is about, broken on a scratch copy: what a step says against what its transaction moved, a transaction no step owns, a pool
/// moved by none of its sessions or below its seed, a pool moved at another rate than its own; and a session left waiting told as a
/// notice, which leaves a run clean. Every check reads a session's pools by its <c>pool_level</c>, never its bet level: this version
/// keeps ONE pool, which every bet level plays for (WitcherGame.PoolLevel, V961).
/// </summary>
public sealed class Cc30SlotReconciliationTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly ReconciliationCheck[] Family =
    [
        ReconciliationCheck.Cc30SlotStepMovedAsItSays, ReconciliationCheck.Cc30SlotSessionHasOnlyItsSteps,
        ReconciliationCheck.Cc30SlotStepsLeadToTheSession, ReconciliationCheck.Cc30SlotPoolMovesOnlyWithItsSessions,
        ReconciliationCheck.Cc30SlotPoolHoldsItsSeed, ReconciliationCheck.Cc30SlotPoolMovedByItsTier,
    ];

    [Fact]
    public async Task Sessions_as_played_reconcile_and_each_check_names_the_session_or_pool_broken_under_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct);
        var loser = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(loser, WitcherOrders.Nothing, null);
        var lost = await game.SpinAsync(loser, "50", Ct);
        var popper = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(popper, WitcherOrders.Jackpot, JackpotTier.Grand);
        var popped = await game.SpinAsync(popper, "50", Ct);
        Assert.True(popped.Finished);
        var freed = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(freed, WitcherOrders.FreeGame, null);
        var free = await game.SpinAsync(freed, "50", Ct);
        await game.PlayOutAsync(freed, 0, Ct);
        // A spin of the cheapest level, into the same one pool: the checks read it there, by the session's pool_level.
        var small = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(small, WitcherOrders.Nothing, null);
        await game.SpinAsync(small, "10", Ct);
        var waiter = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(waiter, WitcherOrders.FreeGame, null);
        var open = await game.SpinAsync(waiter, "50", Ct);
        Assert.False(open.Finished);

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(clean));
        Assert.True(await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.Cc30SlotSession}") >= 5);

        // The paid spin that opened the free game says it paid a coin more than it did.
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_step SET won = won + 1 WHERE session_id = {free.SessionId} AND version = 1");
        // The spin that popped says it paid nothing: its transaction is still there.
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_step SET won = 0, jackpot_tier = NULL, jackpot_won = 0, boost = 0, top_up = 0 WHERE session_id = {popped.SessionId} AND version = 1");
        // A transaction in the name of the plain spin, under no step's key.
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await PostAsync(db, LedgerCommand.Create(
            IdempotencyKey.From("test:cc30slot-stranger:1"),
            TransactionKind.Transfer,
            [new Posting(house, -1), new Posting(loser.Main, 1)],
            new LedgerReference(LedgerReferenceKind.Cc30SlotSession, lost.SessionId)));
        // The one pool moved by nobody's step, and then drained under its seed.
        var (pool, poolAccount) = await PoolAsync(db, WitcherGame.PoolLevel, JackpotTier.Grand);
        await PostAsync(db, LedgerCommand.Create(IdempotencyKey.From("test:cc30slot-pool:1"), TransactionKind.Transfer, [new Posting(house, -1), new Posting(poolAccount, 1)]));
        var drain = await game.BalanceAsync(poolAccount, Ct) - await db.ScalarAsync<long>($"SELECT seed FROM game.cc30_slot_pool WHERE id = {pool}") + 1;
        await PostAsync(db, LedgerCommand.Create(IdempotencyKey.From("test:cc30slot-pool:2"), TransactionKind.Transfer, [new Posting(poolAccount, -drain), new Posting(house, drain)]));
        // The open session has waited eight days.
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_session SET stepped_at = stepped_at - interval '8 days' WHERE id = {open.SessionId}");

        var broken = await Reconciler(db).RunAsync(Ct);
        long[] steps = [.. new[] { free.SessionId, popped.SessionId }.Order()];
        Assert.Equal(steps, Subjects(broken, ReconciliationCheck.Cc30SlotStepMovedAsItSays));
        Assert.Equal(steps, Subjects(broken, ReconciliationCheck.Cc30SlotStepsLeadToTheSession));
        Assert.Equal([lost.SessionId], Subjects(broken, ReconciliationCheck.Cc30SlotSessionHasOnlyItsSteps));
        Assert.Equal([pool], Subjects(broken, ReconciliationCheck.Cc30SlotPoolMovesOnlyWithItsSessions));
        Assert.Equal([pool], Subjects(broken, ReconciliationCheck.Cc30SlotPoolHoldsItsSeed));
        // The session left waiting is told — and is no violation: it holds no money (the adversarial round of step K, L2).
        Assert.Contains(broken.Notices, notice => notice.Subject == open.SessionId && notice.Detail.StartsWith($"cc30 slot session {open.SessionId} ", StringComparison.Ordinal));
        Assert.DoesNotContain(clean.Notices, notice => notice.Subject == open.SessionId);
    }

    [Fact]
    public async Task A_pool_moved_at_another_rate_than_its_own_is_named_when_every_sum_holds()
    {
        // The sums of a step (Cc30SlotStepMovedAsItSays) hold whatever rate the pool took: a pool moved at another rate than its own is
        // seen only on the pool's own entry (the adversarial round of step K, M2). The Witcher has one tier and one pool, so what each
        // spin owed it is the rate against the spin's OWN bet - 1,000 of a bet of 100,000, 10 of one of 1,000.
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct);
        var big = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(big, WitcherOrders.Nothing, null);
        var played = await game.SpinAsync(big, "50", Ct);
        var small = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(small, WitcherOrders.Nothing, null);
        var spun = await game.SpinAsync(small, "10", Ct);

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));

        // The one pool took another rate than its own: both spins owed it more than they put in, each at its own bet.
        await AsOwnerAsync(
            db,
            $"UPDATE game.cc30_slot_pool SET contribution_bp = contribution_bp + 10 WHERE game_id = {WitcherGame.Gid} AND bet_level = {WitcherGame.PoolLevel} AND tier = {(short)JackpotTier.Grand}");

        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Equal([.. new[] { played.SessionId, spun.SessionId }.Order()], Subjects(broken, ReconciliationCheck.Cc30SlotPoolMovedByItsTier));
        Assert.DoesNotContain(broken.Violations, v => Family.Contains(v.Check) && v.Check != ReconciliationCheck.Cc30SlotPoolMovedByItsTier);
    }

    /// <summary>
    /// 🔴 A session of the TOP bet level moves the pool of the first: the Witcher keeps one pool, which every level plays for
    /// (WitcherGame.PoolLevel, V961), and each session writes down which pool that was. Both pool checks read it by that column and
    /// not by the bet level — read by bet_level, a spin of level 5 would be "a pool moved by no session of its game and bet level",
    /// and the tier check would find no pool of level 5 to read at all. Spun at every level the run is clean; told that one session
    /// played for a pool of its own level — one the version does not have — the checks say so.
    /// </summary>
    [Fact]
    public async Task A_session_of_the_top_bet_level_moves_the_pool_of_the_first_and_the_checks_read_it_there()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct);
        var player = await game.Players.PlayerAsync(Funds, Ct);
        foreach (var bet in WitcherGame.Ladder.All)
        {
            await game.OrderAsync(player, WitcherOrders.Nothing, null);
            await game.SpinAsync(player, bet.Id, Ct);
        }

        var top = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(top, WitcherOrders.Jackpot, JackpotTier.Grand);
        var popped = await game.SpinAsync(top, "50", Ct);
        Assert.True(popped.JackpotWon > 0);

        var (pool, _) = await PoolAsync(db, WitcherGame.PoolLevel, JackpotTier.Grand);
        Assert.Equal(
            1L,
            await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {WitcherGame.Gid}"));
        Assert.Equal(
            6L,
            await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_session WHERE game_id = {WitcherGame.Gid} AND pool_level = {WitcherGame.PoolLevel}"));

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));

        // The level-5 session is told it played for a pool of level 5. The pool it really moved is then none of its, and the
        // pool entries of its transaction are on an account the step knows nothing about.
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_session SET pool_level = 5 WHERE id = {popped.SessionId}");

        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Equal([pool], Subjects(broken, ReconciliationCheck.Cc30SlotPoolMovesOnlyWithItsSessions));
        Assert.Equal([popped.SessionId], Subjects(broken, ReconciliationCheck.Cc30SlotStepMovedAsItSays));
    }

    private static LedgerReconciler Reconciler(TestDatabase db) =>
        // A threshold no test reaches: no relay runs here (CompactionWorld.Reconciler).
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance);

    private static async Task PostAsync(TestDatabase db, LedgerCommand command) =>
        Assert.Equal(PostingStatus.Applied, (await db.Ledger.PostAsync(command, Ct)).Status);

    private static long[] Subjects(ReconciliationReport report, ReconciliationCheck check) =>
        [.. report.Violations.Where(v => v.Check == check && v.Subject is not null).Select(v => v.Subject!.Value).Distinct().Order()];

    private static async Task<(long Pool, AccountId Account)> PoolAsync(TestDatabase db, int betLevel, JackpotTier tier)
    {
        var pool = await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"SELECT id FROM game.cc30_slot_pool WHERE game_id = {WitcherGame.Gid} AND bet_level = {betLevel} AND tier = {(short)tier}"));
        var account = await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"SELECT id FROM ledger.account WHERE kind = {(short)AccountKind.Cc30SlotJackpot} AND owner_id = {pool}"));
        return (pool, new AccountId(account));
    }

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
            Assert.Equal(1, await write.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }
}
