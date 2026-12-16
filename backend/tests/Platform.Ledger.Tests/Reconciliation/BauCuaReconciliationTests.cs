using Games.BauCua;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.BauCua;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciler's checks of Bầu Cua's rounds (docs/THIET-KE-BAU-CUA.md §4.9), against rounds played through the real
/// store. Each check gets its own break — a ledger transaction no round would post, or a row rewritten as the OWNER — and
/// must report exactly it: the right check, the right round, nothing spurious.
/// </summary>
public sealed class BauCuaReconciliationTests(PostgresFixture fixture)
{
    private const int Deer = (int)Animal.Deer;
    private const int Gourd = (int)Animal.Gourd;
    private const int Rooster = (int)Animal.Rooster;
    private const int Fish = (int)Animal.Fish;
    private const int Crab = (int)Animal.Crab;
    private const int Shrimp = (int)Animal.Shrimp;

    /// <summary>The levers (a result set, auto-lose) act only while sign-up is closed: the lab's sandbox.</summary>
    private static readonly IConfiguration SignUpClosed = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    // Deer, fish and shrimp show once each (each pays 2x); gourd, rooster and crab show on no die (they lose).
    private static readonly Dice OneEach = new(Animal.Deer, Animal.Fish, Animal.Shrimp);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Played_and_refunded_rounds_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal("3,4", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.baucua_round"));
        Assert.Equal(110_000, await played.World.BalanceAsync(played.Winner.Main, Ct));
    }

    [Fact]
    public async Task An_ended_round_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.BauCuaRoundEscrow, played.Settled.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:baucua:ended", played.Winner.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.BauCuaEndedRoundEscrowIsEmpty, played.Settled.Id);
    }

    [Fact]
    public async Task A_live_round_whose_escrow_is_not_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.BettingAsync(played.Lease, OneEach, Ct);
        await played.World.BetAsync(live.Id, Ct, BauCuaWorld.Request(played.Loser, 1, (Gourd, 2_000)));
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.BauCuaRoundEscrow, live.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:baucua:live", escrow, played.Loser.Main, 1), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.BauCuaLiveRoundEscrowHoldsItsBets, live.Id);
    }

    [Fact]
    public async Task A_position_that_is_not_the_sum_of_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.baucua_round_player SET stake = stake + 1 WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.BauCuaPositionsEqualTheirBets, played.Settled.Id);
    }

    /// <summary>A stored return rewritten: paid other than stored, and stored other than the round's dice give — both checks name it.</summary>
    [Theory]
    [InlineData("UPDATE game.baucua_round_player SET returned = returned + 1 WHERE round_id = {0} AND player_id = {1}")]
    [InlineData("UPDATE game.baucua_round_player SET returned = NULL WHERE round_id = {0} AND player_id = {2}")]
    public async Task A_settled_round_that_did_not_pay_each_player_its_stored_return_is_reported(string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, string.Format(System.Globalization.CultureInfo.InvariantCulture, rewrite, played.Settled.Id, played.Winner.Id, played.Loser.Id));
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertExactly(
            report, log, played.Settled.Id, ReconciliationCheck.BauCuaRoundPaidEachPlayerItsReturn, ReconciliationCheck.BauCuaRoundReturnsFollowItsDiceAndCells);
    }

    /// <summary>
    /// Every settled round of the family is held to what its stored dice pay, whoever laid them: the classic's round as drawn (one, two
    /// and no dice), one whose dice an admin set (three), one auto-lose chose; Lộc Thú's round whose jackpot popped — its pattern laid as
    /// the dice at the close; in this family a pop stands only in a round without a wallet bet and shares its pool to the virtual table's
    /// names, never through the ledger, so no return holds a pot — and Lộc Thú's next round, played; and a refunded round whose dice
    /// would have paid, held to its stake instead. They reconcile clean. Then one die of the drawn round rewritten under the ledger:
    /// stored and posted still agree, so only the recomputation names it. A settlement paying a multiple wrong stores and posts alike:
    /// this check is the one that sees it.
    /// </summary>
    [Fact]
    public async Task Every_settled_round_returns_what_its_dice_pay_whoever_laid_them_and_a_die_rewritten_is_named()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var classic = await BauCuaWorld.CreateAsync(
            db,
            BauCuaWorld.ClassicGameId,
            database => new BauCuaRoundStore(database.App, database.Ledger, TimeProvider.System, BauCuaWorld.ClassicGameId, SignUpClosed),
            Ct);
        var locThu = await BauCuaWorld.CreateAsync(db, Ct);
        var lease12 = await classic.LeaseAsync(cancellationToken: Ct);
        var lease16 = await locThu.LeaseAsync(cancellationToken: Ct);
        var player = await classic.Players.PlayerAsync(1_000_000, Ct);

        // As drawn: Deer on two dice, Fish on one, Gourd on none — 1,000 x 3 + 2,000 x 2.
        var drawn = await classic.BettingAsync(lease12, new Dice(Animal.Deer, Animal.Deer, Animal.Fish), Ct);
        await classic.BetAsync(drawn.Id, Ct, BauCuaWorld.Request(player, 1, (Deer, 1_000), (Fish, 2_000), (Gourd, 3_000)));
        await CloseAndSettleAsync(classic, lease12, drawn.Id);

        // Set by the admin: Fish on all three — 1,000 x 4.
        await OwnerAsync(db, $"INSERT INTO game.baucua_result_override (game_id, die1, die2, die3, created_by) VALUES (12, {Fish}, {Fish}, {Fish}, 'admin:tester')");
        var set = await classic.BettingAsync(lease12, new Dice(Animal.Deer, Animal.Gourd, Animal.Crab), Ct);
        await classic.BetAsync(set.Id, Ct, BauCuaWorld.Request(player, 2, (Fish, 1_000)));
        await CloseAndSettleAsync(classic, lease12, set.Id);

        // Refunded: Shrimp shows, it would have paid 2 x 5,000; the round gives the stake back instead.
        var refunded = await classic.BettingAsync(lease12, new Dice(Animal.Shrimp, Animal.Fish, Animal.Crab), Ct);
        await classic.BetAsync(refunded.Id, Ct, BauCuaWorld.Request(player, 3, (Shrimp, 5_000)));
        Assert.True(await classic.Store.FreezeForVoidAsync(lease12, refunded.Id, Ct));
        Assert.True(await classic.Store.VoidAsync(lease12, refunded.Id, Ct));

        // Auto-lose at 100 %: the least the bets get back is Deer on all three, 1,000 x 4 (a pair is 3 x 1,000 + 2 x 1,100 at best).
        await OwnerAsync(db, "INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by, updated_at) VALUES (12, true, 100, 'admin:tester', now())");
        var lost = await classic.BettingAsync(lease12, new Dice(Animal.Shrimp, Animal.Fish, Animal.Crab), Ct);
        await classic.BetAsync(
            lost.Id,
            Ct,
            BauCuaWorld.Request(player, 4, (Deer, 1_000), (Gourd, 1_100), (Rooster, 1_200), (Fish, 1_300), (Crab, 1_400), (Shrimp, 1_500)));
        await CloseAndSettleAsync(classic, lease12, lost.Id);

        // Lộc Thú's jackpot pops on Crab in a round nobody with a wallet bet: Crab on its three dice and both reels.
        var popped = await locThu.Store.OpenAsync(
            lease16, BauCuaWorld.Schedule, BauCuaWorld.MinimumStake, new Dice(Animal.Deer, Animal.Deer, Animal.Fish), new BauCuaReels(Animal.Fish, Animal.Gourd), Ct)
            ?? throw new InvalidOperationException("The round did not open.");
        await locThu.ShiftAsync(popped.Id, TimeSpan.FromSeconds(2), Ct);
        Assert.True((await new BauCuaJackpotAsker(db.App, [16, 12]).AskAsync(16, Crab, "owner", null, Ct)).Stands);
        await locThu.ShiftAsync(popped.Id, TimeSpan.FromSeconds(22), Ct);
        var pop = await locThu.Store.CloseAsync(
            lease16,
            popped.Id,
            new JackpotClose(1_000_000, new Dictionary<int, IReadOnlyList<JackpotStake>> { [Crab] = [new JackpotStake(501, "anna", 10_000)] }),
            Ct);
        Assert.Equal((true, JackpotPopStatus.Popped), (pop.Closed, pop.Jackpot!.Status));
        await locThu.ShiftAsync(popped.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await locThu.Store.SettleAsync(lease16, popped.Id, Ct));

        // Lộc Thú's next round, played: Crab on one die — 2,000 x 2.
        await locThu.ShiftAsync(popped.Id, TimeSpan.FromSeconds(60), Ct);
        var next = await locThu.Store.OpenAsync(
            lease16, BauCuaWorld.Schedule, BauCuaWorld.MinimumStake, new Dice(Animal.Crab, Animal.Gourd, Animal.Rooster), new BauCuaReels(Animal.Fish, Animal.Gourd), Ct)
            ?? throw new InvalidOperationException("The round did not open.");
        await locThu.ShiftAsync(next.Id, TimeSpan.FromSeconds(2), Ct);
        await locThu.BetAsync(next.Id, Ct, BauCuaWorld.Request(player, 1, (Crab, 2_000)));
        await CloseAndSettleAsync(locThu, lease16, next.Id);

        var (reconciler, log) = CreateReconciler(db);
        var clean = await reconciler.RunAsync(Ct);
        Assert.True(clean.IsClean, string.Join("; ", clean.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));

        // Each round: its game, its status, its dice, its stakes and returns — the cases above, as the rows hold them.
        Assert.Equal(
            $"12 3 {Deer}{Deer}{Fish} 6000:7000|12 3 {Fish}{Fish}{Fish} 1000:4000|12 4 {Shrimp}{Fish}{Crab} 5000:|12 3 {Deer}{Deer}{Deer} 7500:4000"
                + $"|16 3 {Crab}{Crab}{Crab}|16 3 {Crab}{Gourd}{Rooster} 2000:4000",
            await db.ScalarAsync<string>(
                """
                SELECT string_agg(concat_ws(' ', r.game_id, r.status, concat(r.die1, r.die2, r.die3),
                                            (SELECT string_agg(p.stake || ':' || coalesce(p.returned::text, ''), ',') FROM game.baucua_round_player AS p WHERE p.round_id = r.id)),
                                  '|' ORDER BY r.id)
                  FROM game.baucua_round AS r
                """));
        Assert.Equal(1_000_000 - 6_000 + 7_000 - 1_000 + 4_000 - 7_500 + 4_000 - 2_000 + 4_000, await classic.BalanceAsync(player.Main, Ct));

        // The drawn round's third die made a Gourd: Deer on two, Fish on none, Gourd on one — due 1,000 x 3 + 3,000 x 2, stored 7,000.
        await CorruptAsync(db, $"UPDATE game.baucua_round SET die3 = {Gourd} WHERE id = {drawn.Id}");

        var broken = await reconciler.RunAsync(Ct);
        AssertOnly(broken, log, ReconciliationCheck.BauCuaRoundReturnsFollowItsDiceAndCells, drawn.Id);
        Assert.Contains("(stored 7000, due 9000)", broken.Violations[0].Detail, StringComparison.Ordinal);
    }

    /// <summary>The status moved without the money: every stake still in escrow, nobody refunded.</summary>
    [Fact]
    public async Task A_round_marked_refunded_whose_money_never_moved_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.BettingAsync(played.Lease, OneEach, Ct);
        await played.World.BetAsync(live.Id, Ct, BauCuaWorld.Request(played.Loser, 1, (Gourd, 2_000)));
        await CorruptAsync(db, $"UPDATE game.baucua_round SET status = 4, closed_at = now(), voided_at = now() WHERE id = {live.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertExactly(report, log, live.Id, ReconciliationCheck.BauCuaEndedRoundEscrowIsEmpty, ReconciliationCheck.BauCuaRoundPaidEachPlayerItsReturn);
    }

    /// <summary>A settlement that keeps failing leaves the round closed past its time: the game stands still.</summary>
    [Fact]
    public async Task A_round_still_live_long_after_it_was_due_to_settle_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.BettingAsync(played.Lease, OneEach, Ct);
        await played.World.BetAsync(live.Id, Ct, BauCuaWorld.Request(played.Loser, 1, (Gourd, 2_000)));
        await played.World.ShiftAsync(live.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await played.World.Store.CloseAsync(played.Lease, live.Id, Ct));
        await played.World.ShiftAsync(live.Id, TimeSpan.FromMinutes(3), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.BauCuaGameKeepsItsSchedule, live.Id);
    }

    /// <summary>
    /// One round settled — the winner on Deer (10,000 back 20,000 at one match), the loser on Gourd (5,000, no match) — and
    /// one refunded (the loser's 1,000 back): what every check above breaks from.
    /// </summary>
    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var winner = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);

        var settled = await world.BettingAsync(lease, OneEach, Ct);
        await world.BetAsync(settled.Id, Ct, BauCuaWorld.Request(winner, 1, (Deer, 10_000)), BauCuaWorld.Request(loser, 1, (Gourd, 5_000)));
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, settled.Id, Ct));
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, settled.Id, Ct));

        var refunded = await world.BettingAsync(lease, OneEach, Ct);
        await world.BetAsync(refunded.Id, Ct, BauCuaWorld.Request(loser, 1, (Gourd, 1_000)));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        return new Played(world, lease, settled, refunded, winner, loser);
    }

    /// <summary>Closes as the driver does — the close that takes a pending result set and auto-lose, where the store has them — and settles.</summary>
    private static async Task CloseAndSettleAsync(BauCuaWorld world, BauCuaLease lease, long roundId)
    {
        await world.ShiftAsync(roundId, TimeSpan.FromSeconds(22), Ct);
        Assert.True((await world.Store.CloseAsync(lease, roundId, null, Ct)).Closed);
        await world.ShiftAsync(roundId, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, roundId, Ct));
    }

    /// <summary>A statement as the OWNER: the admin's writes (a result set, a lever armed) the runtime role may not make.</summary>
    private static async Task OwnerAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        // A threshold no test reaches: no relay runs here, and the outbox fills with the rounds' balance changes.
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        return (new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), log), log);
    }

    /// <summary>Rewrites rows as the database owner, triggers off — the only way such a state can arise.</summary>
    private static async Task CorruptAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    private static void AssertOnly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, ReconciliationCheck check, long roundId)
    {
        var violation = Assert.Single(report.Violations);
        Assert.Equal((check, (long?)roundId), (violation.Check, violation.Subject));
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal));
    }

    private static void AssertExactly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, long roundId, params ReconciliationCheck[] checks)
    {
        Assert.Equal(
            checks.Select(c => $"{c} {roundId}").Order(StringComparer.Ordinal),
            report.Violations.Select(v => $"{v.Check} {v.Subject}").Order(StringComparer.Ordinal));
        Assert.All(
            report.Violations,
            violation => Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal)));
    }

    private sealed record Played(BauCuaWorld World, BauCuaLease Lease, BauCuaRoundRecord Settled, BauCuaRoundRecord Refunded, TestPlayer Winner, TestPlayer Loser);
}
