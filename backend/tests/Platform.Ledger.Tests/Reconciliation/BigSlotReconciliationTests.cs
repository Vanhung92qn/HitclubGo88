using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.Slots;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciler's checks of the big slots (docs/THIET-KE-SLOT-LON.md §10), against a session of Than Tai played through the real
/// stores (<see cref="BigSlotSession"/>): it reconciles clean, and each check gets its own break - a row rewritten as the OWNER
/// with the triggers off, or a ledger transaction no gamble would post - and must report it, naming what breaks it.
/// </summary>
public sealed class BigSlotReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_session_of_paid_and_free_spins_a_bonus_round_and_gambles_of_every_end_reconciles_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await BigSlotSession.PlayAsync(db, Ct);

        var report = await CreateReconciler(db).RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        // The checks saw what they judge: three free spins on a chain of six spins, a right, and a gamble of each end.
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin WHERE free_spin"));
        Assert.Equal(6L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin WHERE game_id = 204"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_free_spin"));
        Assert.Equal("2,3,4", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY status) FROM game.slot_gamble"));
    }

    [Fact]
    public async Task A_thuy_cung_session_of_treasure_rounds_free_spins_and_a_pop_reconciles_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await ThuyCungSession.PlayAsync(db, Ct);

        var report = await CreateReconciler(db).RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        // The checks saw what they judge: a chain of five spins, three of them free, two treasure rounds, a pop, a right of two.
        Assert.Equal(
            "5|3|2|1",
            await db.ScalarAsync<string>(
                "SELECT count(*) || '|' || count(*) FILTER (WHERE free_spin) || '|' || count(*) FILTER (WHERE bonus_won > 0) || '|' || count(*) FILTER (WHERE jackpot_won > 0) FROM game.slot_spin WHERE game_id = 205"));
        Assert.Equal(2, await db.ScalarAsync<int>("SELECT remaining FROM game.slot_free_spin WHERE game_id = 205"));
    }

    [Theory]
    [InlineData("treasure")]
    [InlineData("chain")]
    public async Task A_thuy_cung_row_rewritten_is_reported_by_its_check(string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var session = await ThuyCungSession.PlayAsync(db, Ct);
        var (statement, check, subject) = rewrite switch
        {
            // A treasure round of a free spin that says it paid more than its spin's transaction did.
            "treasure" => ($"UPDATE game.slot_spin SET bonus_won = bonus_won + 1 WHERE id = {session.FreeTreasure}", ReconciliationCheck.SlotSpinMovedWhatItSays, session.FreeTreasure),
            // The free spin after the pop says it left one more than it could.
            _ => ($"UPDATE game.slot_spin SET free_spins_left = free_spins_left + 1 WHERE id = {session.Middle}", ReconciliationCheck.SlotFreeSpinsFollowTheirSpins, session.Middle),
        };
        Assert.True((await CreateReconciler(db).RunAsync(Ct)).IsClean);
        await CorruptAsync(db, statement);

        var report = await CreateReconciler(db).RunAsync(Ct);

        Assert.Contains(report.Violations, violation => violation.Check == check && violation.Subject == subject);
    }

    [Fact]
    public async Task An_avenger_session_of_stone_rounds_free_spins_and_a_pop_reconciles_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await AvengerSession.PlayAsync(db, Ct);

        var report = await CreateReconciler(db).RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        // The checks saw what they judge: a chain of five spins, three of them free, two stone rounds, a pop, a right of two.
        Assert.Equal(
            "5|3|2|1",
            await db.ScalarAsync<string>(
                "SELECT count(*) || '|' || count(*) FILTER (WHERE free_spin) || '|' || count(*) FILTER (WHERE bonus_won > 0) || '|' || count(*) FILTER (WHERE jackpot_won > 0) FROM game.slot_spin WHERE game_id = 218"));
        Assert.Equal(2, await db.ScalarAsync<int>("SELECT remaining FROM game.slot_free_spin WHERE game_id = 218"));
    }

    [Theory]
    [InlineData("stones")]
    [InlineData("chain")]
    public async Task An_avenger_row_rewritten_is_reported_by_its_check(string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var session = await AvengerSession.PlayAsync(db, Ct);
        var (statement, check, subject) = rewrite switch
        {
            // The stone round of a free spin that says it paid more than its spin's transaction did.
            "stones" => ($"UPDATE game.slot_spin SET bonus_won = bonus_won + 1 WHERE id = {session.FreeStones}", ReconciliationCheck.SlotSpinMovedWhatItSays, session.FreeStones),
            // The free spin after the pop says it left one more than it could.
            _ => ($"UPDATE game.slot_spin SET free_spins_left = free_spins_left + 1 WHERE id = {session.Middle}", ReconciliationCheck.SlotFreeSpinsFollowTheirSpins, session.Middle),
        };
        Assert.True((await CreateReconciler(db).RunAsync(Ct)).IsClean);
        await CorruptAsync(db, statement);

        var report = await CreateReconciler(db).RunAsync(Ct);

        Assert.Contains(report.Violations, violation => violation.Check == check && violation.Subject == subject);
    }

    [Fact]
    public async Task A_hai_tac_session_of_a_treasure_hunt_a_chain_at_x2_and_a_pop_reconciles_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await HaiTacSession.PlayAsync(db, Ct);

        var report = await CreateReconciler(db).RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        // The checks saw what they judge: six spins, three of them free at ×2 with the reels they stuck, a hunt, a pop, a chain of five waiting.
        Assert.Equal(
            "6|3|1|1",
            await db.ScalarAsync<string>(
                "SELECT count(*) || '|' || count(*) FILTER (WHERE free_spin) || '|' || count(*) FILTER (WHERE bonus_won > 0) || '|' || count(*) FILTER (WHERE jackpot_won > 0) FROM game.slot_spin WHERE game_id = 217"));
        Assert.Equal("2|2,2|2,6|2", await db.ScalarAsync<string>("SELECT string_agg(sticky_reels || '|' || multiplier, ',' ORDER BY id) FROM game.slot_spin WHERE game_id = 217 AND free_spin"));
        Assert.Equal("5|6|2", await db.ScalarAsync<string>("SELECT remaining || '|' || sticky_reels || '|' || multiplier FROM game.slot_free_spin WHERE game_id = 217"));
    }

    [Theory]
    [InlineData("stuck")]
    [InlineData("multiplier")]
    [InlineData("symbols")]
    [InlineData("right")]
    [InlineData("lever")]
    [InlineData("order")]
    [InlineData("unreadable")]
    public async Task A_hai_tac_chain_rewritten_is_reported_by_its_check(string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var session = await HaiTacSession.PlayAsync(db, Ct);
        var (statement, subject) = rewrite switch
        {
            // The second free spin says reel 2 came unstuck: not what the state the first left makes of its grid.
            "stuck" => ($"UPDATE game.slot_spin SET sticky_reels = 0 WHERE id = {session.FreeSecond}", session.FreeSecond),
            // The first free spin of a chain five Free symbols opened says it was paid once.
            "multiplier" => ($"UPDATE game.slot_spin SET multiplier = 1 WHERE id = {session.FreeFirst}", session.FreeFirst),
            // The third free spin's grid rewritten to pouches: its lines paid what the chain's table no longer says of it.
            "symbols" => ($"UPDATE game.slot_spin SET symbols = '{{7,0,0,6,7,7,0,0,6,7,7,0,0,6,7}}' WHERE id = {session.FreeThird}", session.FreeThird),
            // The free spins that wait say only reel 2 is stuck.
            "right" => ($"UPDATE game.slot_free_spin SET sticky_reels = 2 WHERE game_id = {HaiTacSession.Game}", session.Player.Id),
            // The second free spin says an operator forced it: a chain's free spins take no lever (HT15).
            "lever" => ($"UPDATE game.slot_spin SET outcome_from = 2 WHERE id = {session.FreeSecond}", session.FreeSecond),
            // An order that says it was applied to the first free spin: it was the player's next paid spin's.
            "order" => ($"INSERT INTO game.slot_force (game_id, player_id, symbols, status, created_by, applied_spin_id, applied_at) VALUES ({HaiTacSession.Game}, {session.Player.Id}, NULL, 2, 'the tests', {session.FreeFirst}, clock_timestamp())", session.FreeFirst),
            // A line the game does not have: reported, and the run goes on (it once aborted the whole reconciliation).
            _ => ($"UPDATE game.slot_spin SET lines = '{{25}}' WHERE id = {session.FreeThird}", session.FreeThird),
        };
        Assert.True((await CreateReconciler(db).RunAsync(Ct)).IsClean);
        await CorruptAsync(db, statement);

        var report = await CreateReconciler(db).RunAsync(Ct);

        Assert.Contains(report.Violations, violation => violation.Check == ReconciliationCheck.SlotChainPlaysAsItsStateSays && violation.Subject == subject);
    }

    [Theory]
    [InlineData("bonus")]
    [InlineData("free")]
    [InlineData("chain")]
    [InlineData("right")]
    [InlineData("open-escrow")]
    [InlineData("ended-escrow")]
    [InlineData("main")]
    [InlineData("picks")]
    [InlineData("overdue")]
    public async Task A_row_rewritten_is_reported_by_its_check_naming_what_breaks_it(string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var session = await BigSlotSession.PlayAsync(db, Ct);
        var (statement, check, subject) = rewrite switch
        {
            // A bonus round that says it paid more than its spin's transaction did.
            "bonus" => ($"UPDATE game.slot_spin SET bonus_won = bonus_won + 1 WHERE id = {session.Bonus}", ReconciliationCheck.SlotSpinMovedWhatItSays, session.Bonus),
            // A free spin that says it was paid: the wallet did not pay it.
            "free" => ($"UPDATE game.slot_spin SET free_spin = false WHERE id = {session.Middle}", ReconciliationCheck.SlotSpinMovedWhatItSays, session.Middle),
            // A spin that says it left one free spin more than it could.
            "chain" => ($"UPDATE game.slot_spin SET free_spins_left = free_spins_left + 1 WHERE id = {session.Middle}", ReconciliationCheck.SlotFreeSpinsFollowTheirSpins, session.Middle),
            // A right of more free spins than the last spin left.
            "right" => ($"UPDATE game.slot_free_spin SET remaining = remaining + 4 WHERE player_id = {session.Player.Id}", ReconciliationCheck.SlotFreeSpinsAreWhatTheLastSpinLeft, session.Player.Id),
            // A gamble that plays holding more than its escrow.
            "open-escrow" => ($"UPDATE game.slot_gamble SET credit = credit + 1 WHERE id = {session.Playing}", ReconciliationCheck.SlotGambleOpenEscrowHoldsTheCredit, session.Playing),
            // A gamble that says it was collected while its escrow still holds the credit.
            "ended-escrow" => ($"UPDATE game.slot_gamble SET status = 3, collected_by = 1, ended_at = clock_timestamp() WHERE id = {session.Playing}", ReconciliationCheck.SlotGambleEndedEscrowIsEmpty, session.Playing),
            // A collected gamble that says it paid more than the wallet received.
            "main" => ($"UPDATE game.slot_gamble SET credit = credit + 1 WHERE id = {session.Collected}", ReconciliationCheck.SlotGambleMainMovedAsTheGambleSays, session.Collected),
            // A gamble whose first pick is gone.
            "picks" => ($"DELETE FROM game.slot_gamble_step WHERE gamble_id = {session.Collected} AND step = 1", ReconciliationCheck.SlotGamblePicksLeadToTheGamble, session.Collected),
            // A gamble nobody swept.
            _ => ($"UPDATE game.slot_gamble SET last_step_at = clock_timestamp() - interval '10 minutes' WHERE id = {session.Playing}", ReconciliationCheck.SlotGambleNotLeftBehind, session.Playing),
        };
        Assert.True((await CreateReconciler(db).RunAsync(Ct)).IsClean);
        await CorruptAsync(db, statement);

        var report = await CreateReconciler(db).RunAsync(Ct);

        Assert.Contains(report.Violations, violation => violation.Check == check && violation.Subject == subject);
    }

    [Fact]
    public async Task A_transaction_of_a_gamble_on_another_players_account_and_one_naming_no_gamble_are_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var session = await BigSlotSession.PlayAsync(db, Ct);
        var other = await session.World.Players.PlayerAsync(1_000_000, Ct);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("reconcile:x2:door"),
                TransactionKind.Settle,
                [new Posting(other.Main, -5), new Posting(house, 5)],
                new LedgerReference(LedgerReferenceKind.SlotGamble, session.Collected)),
            Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("reconcile:x2:orphan"),
                TransactionKind.Settle,
                [new Posting(other.Main, -7), new Posting(house, 7)],
                new LedgerReference(LedgerReferenceKind.SlotGamble, 999_999)),
            Ct);

        var report = await CreateReconciler(db).RunAsync(Ct);

        Assert.Contains(report.Violations, violation => violation.Check == ReconciliationCheck.SlotGambleMovesOnlyItsOwn && violation.Subject == session.Collected);
        Assert.Contains(report.Violations, violation => violation.Check == ReconciliationCheck.NoRoundTransactionOutlivesItsRound && violation.Subject == 999_999);
        // The gamble's own player moved as it says: the stranger's money is told by the check of the doors, not as its player's.
        Assert.DoesNotContain(report.Violations, violation => violation.Check == ReconciliationCheck.SlotGambleMainMovedAsTheGambleSays);
    }

    private static LedgerReconciler CreateReconciler(TestDatabase db)
    {
        // A threshold no test reaches: no relay runs here, and the outbox fills with the gambles' balance changes.
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        return new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), new RecordingLogger<LedgerReconciler>());
    }

    private static async Task CorruptAsync(TestDatabase db, string statement)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new Npgsql.NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var rewrite = new Npgsql.NpgsqlCommand(statement, connection, transaction))
        {
            Assert.True(await rewrite.ExecuteNonQueryAsync(Ct) >= 1, statement);
        }

        await transaction.CommitAsync(Ct);
    }
}
