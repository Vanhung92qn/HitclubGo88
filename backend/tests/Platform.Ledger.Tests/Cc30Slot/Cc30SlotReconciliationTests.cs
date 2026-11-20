using System.Globalization;
using Games.Slots.BiNgo;
using Games.Slots.Cc30;
using Games.Slots.Frankenstein;
using Games.Slots.LocMaNhuY;
using Games.Slots.Momotaro;
using Games.Slots.NaTra;
using Games.Slots.OngDo;
using Games.Slots.Santa;
using Games.Slots.TuThanThu;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Compaction;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// The family's checks (LedgerReconciler.Cc30Slot.cs, docs/THIET-KE-SLOT-CC30.md §10): silent on sessions played as they are played —
/// a paid spin that pays nothing, a pick that pops, Đại Chiến, Luyện Công, one still open — and each loud on the one thing it is
/// about, broken on a scratch copy: what a step says against what its transaction moved, a transaction no step owns, a pool moved
/// by none of its sessions or below its seed, a pool moved as another tier or a pop that left its pool; and a session left waiting
/// told as a notice, which leaves a run clean.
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
        await game.OrderAsync(loser, NaTraOrders.Nothing, null);
        var lost = await game.SpinAsync(loser, "55", Ct);
        var picker = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(picker, NaTraOrders.JackpotPick, JackpotTier.Mini);
        var picked = await game.SpinAsync(picker, "55", Ct);
        var picks = await game.PlayOutAsync(picker, 0, Ct);
        var fighter = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(fighter, NaTraOrders.FreeOption, null);
        var fought = await game.SpinAsync(fighter, "55", Ct);
        await game.PlayOutAsync(fighter, 1, Ct);
        var trainer = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(trainer, NaTraOrders.FreeOption, null);
        await game.SpinAsync(trainer, "55", Ct);
        await game.PlayOutAsync(trainer, 2, Ct);
        var waiter = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(waiter, NaTraOrders.FreeOption, null);
        var open = await game.SpinAsync(waiter, "55", Ct);

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(clean));
        Assert.True(await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.Cc30SlotSession}") >= 5);

        // The paid spin of Đại Chiến says it paid a coin more than it did.
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_step SET won = won + 1 WHERE session_id = {fought.SessionId} AND version = 1");
        // The pick that popped says it paid nothing: its transaction is still there.
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_step SET won = 0, jackpot_tier = NULL, jackpot_won = 0, boost = 0, top_up = 0 WHERE session_id = {picked.SessionId} AND version = {picks[^1].Version}");
        // A transaction in the name of the plain spin, under no step's key.
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await PostAsync(db, LedgerCommand.Create(
            IdempotencyKey.From("test:cc30slot-stranger:1"),
            TransactionKind.Transfer,
            [new Posting(house, -1), new Posting(loser.Main, 1)],
            new LedgerReference(LedgerReferenceKind.Cc30SlotSession, lost.SessionId)));
        // Xích Hỏa of ×10 moved by nobody's step; Tử Hỏa of ×10 drained under its seed.
        var (mini, miniAccount) = await PoolAsync(db, 5, JackpotTier.Mini);
        var (minor, minorAccount) = await PoolAsync(db, 5, JackpotTier.Minor);
        await PostAsync(db, LedgerCommand.Create(IdempotencyKey.From("test:cc30slot-pool:1"), TransactionKind.Transfer, [new Posting(house, -1), new Posting(miniAccount, 1)]));
        var drain = await game.BalanceAsync(minorAccount, Ct) - await db.ScalarAsync<long>($"SELECT seed FROM game.cc30_slot_pool WHERE id = {minor}") + 1;
        await PostAsync(db, LedgerCommand.Create(IdempotencyKey.From("test:cc30slot-pool:2"), TransactionKind.Transfer, [new Posting(minorAccount, -drain), new Posting(house, drain)]));
        // The open session has waited eight days.
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_session SET stepped_at = stepped_at - interval '8 days' WHERE id = {open.SessionId}");

        var broken = await Reconciler(db).RunAsync(Ct);
        long[] steps = [.. new[] { fought.SessionId, picked.SessionId }.Order()];
        Assert.Equal(steps, Subjects(broken, ReconciliationCheck.Cc30SlotStepMovedAsItSays));
        Assert.Equal(steps, Subjects(broken, ReconciliationCheck.Cc30SlotStepsLeadToTheSession));
        Assert.Equal([lost.SessionId], Subjects(broken, ReconciliationCheck.Cc30SlotSessionHasOnlyItsSteps));
        Assert.Equal([.. new[] { mini, minor }.Order()], Subjects(broken, ReconciliationCheck.Cc30SlotPoolMovesOnlyWithItsSessions));
        Assert.Equal([minor], Subjects(broken, ReconciliationCheck.Cc30SlotPoolHoldsItsSeed));
        // The session left waiting is told — and is no violation: it holds no money (the adversarial round of step K, L2).
        Assert.Contains(broken.Notices, notice => notice.Subject == open.SessionId && notice.Detail.StartsWith($"cc30 slot session {open.SessionId} ", StringComparison.Ordinal));
        Assert.DoesNotContain(clean.Notices, notice => notice.Subject == open.SessionId);
    }

    [Fact]
    public async Task A_pool_moved_as_another_tier_or_a_pop_said_of_another_pool_is_named_when_every_sum_holds()
    {
        // The sums of a step (Cc30SlotStepMovedAsItSays) hold however its shares are spread among the tiers: a pool moved as another
        // tier, or a pop said of a pool it did not pay, is seen on each pool's own entry (the adversarial round of step K, M2).
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct);
        var popper = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(popper, NaTraOrders.JackpotPick, JackpotTier.Mini);
        var popped = await game.SpinAsync(popper, "55", Ct);
        var picks = await game.PlayOutAsync(popper, 0, Ct);
        var small = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(small, NaTraOrders.Nothing, null);
        var spun = await game.SpinAsync(small, "15", Ct);

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));
        Assert.Equal(JackpotTier.Mini, picks[^1].JackpotTier);

        // The pick that popped Xích Hỏa says it popped Tử Hỏa; Xích Hỏa of ×1 took another rate than its own.
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_step SET jackpot_tier = {(short)JackpotTier.Minor} WHERE session_id = {popped.SessionId} AND version = {picks[^1].Version}");
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_pool SET contribution_bp = contribution_bp + 10 WHERE game_id = {NaTraGame.Gid} AND bet_level = 1 AND tier = {(short)JackpotTier.Mini}");

        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Equal([.. new[] { popped.SessionId, spun.SessionId }.Order()], Subjects(broken, ReconciliationCheck.Cc30SlotPoolMovedByItsTier));
        Assert.DoesNotContain(broken.Violations, v => Family.Contains(v.Check) && v.Check != ReconciliationCheck.Cc30SlotPoolMovedByItsTier);
    }

    [Fact]
    public async Task Ong_do_sessions_reconcile_as_played_and_a_step_broken_under_one_is_named()
    {
        // The family's checks read every version by its rows: Ông Đồ's paid spins, free games and pops are theirs as Na Tra's are.
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: OngDoGame.Gid);
        var loser = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(loser, OngDoOrders.Nothing, null);
        await game.SpinAsync(loser, "10", Ct);
        var winner = await game.Players.PlayerAsync(Funds, Ct);
        await game.OrderAsync(winner, OngDoOrders.FreeGame, JackpotTier.Grand);
        var opened = await game.SpinAsync(winner, "10", Ct);
        if (opened.Finished)
        {
            opened = await game.SpinAsync(winner, "10", Ct);
        }

        var steps = await game.PlayOutAsync(winner, 0, Ct);
        Assert.Contains(steps, step => step.JackpotTier == JackpotTier.Grand);

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(clean));

        // The pop says it paid a coin more than its pool did.
        var pop = steps.First(step => step.JackpotTier == JackpotTier.Grand);
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_step SET jackpot_won = jackpot_won + 1 WHERE session_id = {pop.SessionId} AND version = {pop.Version}");
        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Equal([opened.SessionId], Subjects(broken, ReconciliationCheck.Cc30SlotStepMovedAsItSays));
    }

    [Fact]
    public async Task Bi_ngo_sessions_reconcile_as_played_and_a_respin_broken_under_one_is_named()
    {
        // The family's checks read every version by its rows: Bí Ngô's respins are later steps as free spins are.
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: BiNgoGame.Gid);
        var player = await game.Players.PlayerAsync(1_000_000_000, Ct);
        Cc30SlotPlayed? paying = null;
        for (var session = 0; session < 100 && paying is null; session++)
        {
            await game.OrderAsync(player, BiNgoOrders.Respin, null);
            await game.SpinAsync(player, "70", Ct);
            paying = (await game.PlayOutAsync(player, 0, Ct)).FirstOrDefault(step => step.Command == PlayCommand.Respin && step.Paid > 0);
        }

        Assert.NotNull(paying);
        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(clean));

        // The respin says it paid a coin more than its transaction did.
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_step SET won = won + 1 WHERE session_id = {paying.SessionId} AND version = {paying.Version}");
        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Equal([paying.SessionId], Subjects(broken, ReconciliationCheck.Cc30SlotStepMovedAsItSays));
    }

    [Fact]
    public async Task Frankenstein_sessions_reconcile_as_played_and_a_respin_broken_under_one_is_named()
    {
        // The family's checks read every version by its rows: Frankenstein's respins are later steps as its free spins are.
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: FrankensteinGame.Gid);
        var player = await game.Players.PlayerAsync(1_000_000_000, Ct);
        await game.OrderAsync(player, FrankensteinOrders.FreeGame, JackpotTier.Grand);
        await game.SpinAsync(player, "40", Ct);
        var paying = (await game.PlayOutAsync(player, 0, Ct)).Single(step => step.Command == PlayCommand.Respin && step.JackpotTier is not null);

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(clean));

        // The respin that popped says it paid a coin more than its transaction did.
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_step SET jackpot_won = jackpot_won + 1 WHERE session_id = {paying.SessionId} AND version = {paying.Version}");
        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Contains(paying.SessionId, Subjects(broken, ReconciliationCheck.Cc30SlotStepMovedAsItSays));
    }

    [Fact]
    public async Task Loc_ma_nhu_y_sessions_reconcile_as_played_and_a_pop_broken_under_one_is_named()
    {
        // The family's checks read every version by its rows: Lộc Mã Như Ý's free spins are later steps, its board a carry.
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: LocMaNhuYGame.Gid);
        var player = await game.Players.PlayerAsync(1_000_000_000, Ct);
        for (var spin = 0; spin < 10; spin++)
        {
            await game.SpinAsync(player, "70", Ct);
            await game.PlayOutAsync(player, 0, Ct);
        }

        await game.OrderAsync(player, LocMaNhuYOrders.FreeGame, JackpotTier.Grand);
        await game.SpinAsync(player, "70", Ct);
        var popped = (await game.PlayOutAsync(player, 0, Ct)).Single(step => step.JackpotTier is not null);

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(clean));

        // The step of the eighth leaving Horse says it paid a coin more than its transaction did.
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_step SET jackpot_won = jackpot_won + 1 WHERE session_id = {popped.SessionId} AND version = {popped.Version}");
        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Contains(popped.SessionId, Subjects(broken, ReconciliationCheck.Cc30SlotStepMovedAsItSays));
    }

    [Fact]
    public async Task Momotaro_sessions_reconcile_as_played_and_a_pop_broken_under_one_is_named()
    {
        // The family's checks read every version by its rows: Momotaro's dogs' respins and free spins are later steps, its bar a carry.
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: MomotaroGame.Gid);
        var player = await game.Players.PlayerAsync(1_000_000_000, Ct);
        await game.OrderAsync(player, MomotaroOrders.Dog, null);
        await game.SpinAsync(player, "40", Ct);
        await game.PlayOutAsync(player, 0, Ct);
        var carry = $"INSERT INTO game.cc30_slot_carry (player_id, game_id, bet_level, state) VALUES ({player.Id}, 432, 4, '{MomotaroGame.Write(new MomotaroCarry(9))}') "
            + "ON CONFLICT (player_id, game_id, bet_level) DO UPDATE SET state = EXCLUDED.state";
        await using (var bar = db.App.CreateCommand(carry))
        {
            Assert.Equal(1, await bar.ExecuteNonQueryAsync(Ct));
        }

        await game.OrderAsync(player, MomotaroOrders.FreeGame, JackpotTier.Grand);
        await game.SpinAsync(player, "40", Ct);
        var popped = (await game.PlayOutAsync(player, 0, Ct)).Single(step => step.JackpotTier is not null);

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(clean));

        // The step that felled the King says it paid a coin more than its transaction did.
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_step SET jackpot_won = jackpot_won + 1 WHERE session_id = {popped.SessionId} AND version = {popped.Version}");
        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Contains(popped.SessionId, Subjects(broken, ReconciliationCheck.Cc30SlotStepMovedAsItSays));
    }

    [Fact]
    public async Task Tu_than_thu_sessions_reconcile_as_played_pop_and_all_and_a_tumble_broken_under_one_is_named()
    {
        // The family's checks read every version by its rows: Tứ Thần Thú's tumbles and guardians are later steps, its pop a later step's.
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: TuThanThuGame.Gid);
        var player = await game.Players.PlayerAsync(1_000_000_000, Ct);
        await game.OrderAsync(player, TuThanThuOrders.Jackpot, JackpotTier.Grand);
        await game.SpinAsync(player, "40", Ct);
        var steps = await game.PlayOutAsync(player, 0, Ct);
        Assert.Single(steps, step => step.JackpotTier == JackpotTier.Grand);
        var paying = steps.First(step => step.Paid > 0 && step.JackpotTier is null);

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(clean));

        // The tumble says it paid a coin more than its transaction did.
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_step SET won = won + 1 WHERE session_id = {paying.SessionId} AND version = {paying.Version}");
        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Equal([paying.SessionId], Subjects(broken, ReconciliationCheck.Cc30SlotStepMovedAsItSays));
    }

    [Fact]
    public async Task Santa_sessions_reconcile_as_played_bought_and_popped_and_a_price_or_a_tumble_broken_under_one_is_named()
    {
        // The family's checks read every version by its rows: Santa's bought free game is a paid spin of its price, its tumbles and free
        // spins later steps, its pop a later step's.
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct, gameId: SantaGame.Gid);
        var player = await game.Players.PlayerAsync(1_000_000_000, Ct);
        await game.OrderAsync(player, SantaOrders.FreeGame, JackpotTier.Grand);
        await game.SpinAsync(player, "40", Ct);
        var steps = await game.PlayOutAsync(player, 0, Ct);
        Assert.Single(steps, step => step.JackpotTier == JackpotTier.Grand);
        var bought = await game.SpinAsync(player, "41", Ct);
        steps.AddRange(await game.PlayOutAsync(player, 0, Ct));
        var tumble = steps.First(step => step.Command == PlayCommand.Respin && step.Paid > 0 && step.JackpotTier is null);

        var clean = await Reconciler(db).RunAsync(Ct);
        Assert.DoesNotContain(clean.Violations, v => Family.Contains(v.Check));
        Assert.Empty(CompactionWorld.BooksViolations(clean));

        // The bought session says it cost a coin less than its paid spin took; a tumble says it paid a coin more than its transaction did.
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_session SET total_bet = total_bet - 1 WHERE id = {bought.SessionId}");
        await AsOwnerAsync(db, $"UPDATE game.cc30_slot_step SET won = won + 1 WHERE session_id = {tumble.SessionId} AND version = {tumble.Version}");
        var broken = await Reconciler(db).RunAsync(Ct);
        Assert.Equal(new[] { tumble.SessionId, bought.SessionId }.Distinct().Order(), Subjects(broken, ReconciliationCheck.Cc30SlotStepMovedAsItSays));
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
        var pool = await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"SELECT id FROM game.cc30_slot_pool WHERE game_id = {NaTraGame.Gid} AND bet_level = {betLevel} AND tier = {(short)tier}"));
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
