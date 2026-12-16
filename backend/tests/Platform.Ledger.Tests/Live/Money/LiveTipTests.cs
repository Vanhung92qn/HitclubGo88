using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Slots;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// The live games' tips (live-core-3; docs/THIET-KE-LIVE.md §5.13; the owner, 2026-11-13): ONE ledger transaction a tip, the tipper's main
/// account to the house's live tips account (kind 74), with its row and its chat line; decided under the locks on the balance they found;
/// nothing written when refused; the same order again is the same tip. On the RUNTIME role, as the hosts.
/// </summary>
public sealed class LiveTipTests(PostgresFixture fixture)
{
    private const long TipsAccount = 8_000_000_000_000_074;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_tip_moves_its_amount_from_the_main_account_to_the_live_tips_account_in_one_transaction_with_its_row_and_its_chat_line()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var tips = new LiveTipStore(db.App, db.Ledger, TimeProvider.System);

        var order = await OrderAsync(tips, alice, 10_000);
        var taken = Assert.IsType<LiveTipTaken>((await tips.TipAsync(order, Ct)).Taken);

        Assert.Equal((order.TipId, 10_000L, 90_000L), (taken.TipId, taken.Amount, taken.Balance));
        Assert.Equal(90_000, await BalanceAsync(db, alice.Main.Value));
        Assert.Equal(10_000, await BalanceAsync(db, TipsAccount));
        Assert.Equal(
            $"1 Transfer 2 0 {order.TipId}",
            await db.ScalarAsync<string>(
                $"""
                SELECT count(*) || ' ' || CASE min(t.kind) WHEN 1 THEN 'Transfer' ELSE min(t.kind)::text END || ' '
                       || (SELECT count(*) FROM ledger.entry AS e WHERE e.transaction_id = min(t.id)) || ' '
                       || (SELECT sum(e.amount) FROM ledger.entry AS e WHERE e.transaction_id = min(t.id)) || ' ' || min(t.reference_id)
                  FROM ledger.transaction AS t WHERE t.reference_kind = {LedgerReferenceKind.LiveTip}
                """));
        Assert.Equal(
            $"{GameId} {alice.Id} {alice.LoginId} 10000 7 Dealer A",
            await db.ScalarAsync<string>($"SELECT game_id || ' ' || player_id || ' ' || login_id || ' ' || amount || ' ' || dealer_session_id || ' ' || dealer_name FROM game.live_tip WHERE id = {order.TipId}"));
        Assert.Equal(
            $"{GameId} 2 {alice.Id} name{alice.Id} {order.TipId} true",
            await db.ScalarAsync<string>($"SELECT game_id || ' ' || kind || ' ' || player_id || ' ' || sender_name || ' ' || tip_id || ' ' || (text IS NULL) FROM game.live_chat"));
        await AssertTipsCleanAsync(db, world);
    }

    [Fact]
    public async Task The_same_order_again_is_the_same_tip_and_its_key_under_another_amount_is_refused_loudly()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var tips = new LiveTipStore(db.App, db.Ledger, TimeProvider.System);
        var order = await OrderAsync(tips, alice, 10_000);
        Assert.NotNull((await tips.TipAsync(order, Ct)).Taken);

        // Asked again as an outcome not known is: the same tip, its balance as it was, nothing more moved.
        var again = Assert.IsType<LiveTipTaken>((await tips.TipAsync(order, Ct)).Taken);
        Assert.Equal((order.TipId, 90_000L), (again.TipId, again.Balance));
        Assert.Equal(90_000, await BalanceAsync(db, alice.Main.Value));
        Assert.Equal(1, await CountAsync(db, "game.live_tip"));
        Assert.Equal(1, await CountAsync(db, "game.live_chat"));

        // The key of a tip that moved 10 000, for another amount: one of the two would be swallowed.
        await Assert.ThrowsAsync<IdempotencyConflictException>(() => tips.TipAsync(order with { Amount = 20_000 }, Ct));
        Assert.Equal(90_000, await BalanceAsync(db, alice.Main.Value));
        Assert.Equal(10_000, await BalanceAsync(db, TipsAccount));
    }

    /// <summary>Killed at any point of the ledger's way — all before its COMMIT — the tip is not at all, and the same order then takes it once.</summary>
    [Theory]
    [MemberData(nameof(SlotSpinStoreTests.EveryFaultPoint), MemberType = typeof(SlotSpinStoreTests))]
    public async Task Killed_at_any_point_a_tip_is_whole_or_not_at_all_and_the_same_order_settles_it(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var tips = new LiveTipStore(db.App, db.Ledger, TimeProvider.System);
        var order = await OrderAsync(tips, alice, 10_000);
        var terminated = false;
        var fault = new OneShotFault(point, async (connection, ct) => terminated = await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        var error = await Record.ExceptionAsync(() => tips.TipAsync(order, Ct));

        db.Ledger.FaultInjector = null;
        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        Assert.True(terminated);
        Assert.True(error is LedgerOutcomeUnknownException or LedgerUnavailableException, $"Not an outcome to ask again about: {error}");
        Assert.Equal(100_000, await BalanceAsync(db, alice.Main.Value));
        Assert.Equal(0, await CountAsync(db, "game.live_tip"));
        Assert.Equal(0, await CountAsync(db, "game.live_chat"));

        var taken = Assert.IsType<LiveTipTaken>((await tips.TipAsync(order, Ct)).Taken);
        Assert.Equal(90_000, taken.Balance);
        Assert.Equal(90_000, await BalanceAsync(db, alice.Main.Value));
        Assert.Equal(10_000, await BalanceAsync(db, TipsAccount));
        Assert.Equal(1, await CountAsync(db, "game.live_tip"));
        Assert.Equal(1, await CountAsync(db, "game.live_chat"));
        await AssertTipsCleanAsync(db, world);
    }

    [Theory]
    [InlineData("funds")]
    [InlineData("closed")]
    [InlineData("login")]
    [InlineData("amount")]
    [InlineData("too much")]
    public async Task A_refused_tip_writes_nothing_and_moves_nothing(string why)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(5_000, Ct);
        var tips = new LiveTipStore(db.App, db.Ledger, TimeProvider.System);
        var (amount, refusal) = why switch
        {
            "funds" => (10_000L, LiveTipRefusal.InsufficientFunds),
            "closed" => (1_000L, LiveTipRefusal.GameClosed),
            "login" => (1_000L, LiveTipRefusal.SessionEnded),
            "amount" => (0L, LiveTipRefusal.Malformed),
            _ => (LiveTipStore.MostAmount + 1, LiveTipRefusal.Malformed),
        };

        if (why == "closed")
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: false, "the tests", "closed for the tests", Ct));
        }
        else if (why == "login")
        {
            await world.Players.RevokeAsync(alice.LoginId, Ct);
        }

        var result = await tips.TipAsync(await OrderAsync(tips, alice, amount), Ct);

        Assert.Equal(((LiveTipTaken?)null, (LiveTipRefusal?)refusal), (result.Taken, result.Refusal));
        Assert.Equal(5_000, await BalanceAsync(db, alice.Main.Value));
        Assert.Equal(0, await BalanceAsync(db, TipsAccount));
        Assert.Equal(0, await CountAsync(db, "game.live_tip"));
        Assert.Equal(0, await CountAsync(db, "game.live_chat"));
        Assert.Equal(0, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.LiveTip}"));
    }

    /// <summary>Only the nine live games tip: another game whose switch is open is stopped by V385's CHECK, nothing written (review of live-core-3, L6).</summary>
    [Fact]
    public async Task A_tip_of_a_game_that_is_no_live_game_is_stopped_whatever_its_switch()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var tips = new LiveTipStore(db.App, db.Ledger, TimeProvider.System);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(400, open: true, "the tests", "open for the tests", Ct));
        var order = await OrderAsync(tips, alice, 10_000) with { GameId = 400 };

        var refused = await Assert.ThrowsAsync<PostgresException>(() => tips.TipAsync(order, Ct));

        Assert.Equal("ck_live_tip_game", refused.ConstraintName);
        Assert.Equal(100_000, await BalanceAsync(db, alice.Main.Value));
        Assert.Equal(0, await CountAsync(db, "game.live_tip"));
    }

    /// <summary>
    /// Đợt Live 2's games (V450, live-core-10) tip as the nine do: their switch open, V385's CHECK lets the tip in. Volta S 325 went with V736.
    /// </summary>
    [Theory]
    [InlineData(313)]
    [InlineData(328)]
    [InlineData(435)]
    public async Task A_tip_of_each_new_live_game_is_taken(short game)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, game: game);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var tips = new LiveTipStore(db.App, db.Ledger, TimeProvider.System);
        var order = await OrderAsync(tips, alice, 10_000) with { GameId = game };

        Assert.NotNull((await tips.TipAsync(order, Ct)).Taken);

        Assert.Equal(90_000, await BalanceAsync(db, alice.Main.Value));
        Assert.Equal(10_000, await BalanceAsync(db, TipsAccount));
        Assert.Equal((long)game, await db.ScalarAsync<long>("SELECT game_id::bigint FROM game.live_tip"));
    }

    [Fact]
    public async Task Two_tips_racing_on_a_balance_for_one_take_one_and_refuse_the_other()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(10_000, Ct);
        var tips = new LiveTipStore(db.App, db.Ledger, TimeProvider.System);
        var first = await OrderAsync(tips, alice, 10_000);
        var second = await OrderAsync(tips, alice, 10_000);

        var results = await Task.WhenAll(Task.Run(() => tips.TipAsync(first, Ct), Ct), Task.Run(() => tips.TipAsync(second, Ct), Ct));

        Assert.Single(results, r => r.Taken is not null);
        Assert.Single(results, r => r.Refusal == LiveTipRefusal.InsufficientFunds);
        Assert.Equal(0, await BalanceAsync(db, alice.Main.Value));
        Assert.Equal(10_000, await BalanceAsync(db, TipsAccount));
        Assert.Equal(1, await CountAsync(db, "game.live_tip"));
        await AssertTipsCleanAsync(db, world);
    }

    /// <summary>
    /// The live tips account is one row every tip locks until its COMMIT (the lead's note): many players tipping at once queue on it and
    /// all go through — the main account locked first, the singleton last (ascending ids, CLAUDE.md rule 11), so no two wait on each other.
    /// </summary>
    [Fact]
    public async Task Many_players_tipping_at_once_all_go_through_on_the_one_tips_account_without_a_deadlock()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var tips = new LiveTipStore(db.App, db.Ledger, TimeProvider.System);
        var players = new List<TestPlayer>();
        for (var i = 0; i < 20; i++)
        {
            players.Add(await world.Players.PlayerAsync(30_000, Ct));
        }

        var orders = new List<LiveTipOrder>();
        foreach (var player in players)
        {
            for (var tip = 1; tip <= 3; tip++)
            {
                orders.Add(await OrderAsync(tips, player, tip * 1_000));
            }
        }

        var results = await Task.WhenAll(orders.Select(order => Task.Run(() => tips.TipAsync(order, Ct), Ct)));

        Assert.All(results, result => Assert.NotNull(result.Taken));
        Assert.Equal(20 * 6_000, await BalanceAsync(db, TipsAccount));
        foreach (var player in players)
        {
            Assert.Equal(24_000, await BalanceAsync(db, player.Main.Value));
        }

        Assert.Equal(60, await CountAsync(db, "game.live_tip"));
        Assert.Equal(60, await CountAsync(db, "game.live_chat"));
        await AssertTipsCleanAsync(db, world);
    }

    [Fact]
    public async Task A_business_days_top_tippers_are_its_tips_most_first_without_test_accounts()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var tips = new LiveTipStore(db.App, db.Ledger, TimeProvider.System);
        var calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
        var day = new DateOnly(2026, 11, 13);
        var (from, until) = (calendar.StartOf(day), calendar.StartOf(day.AddDays(1)));
        var dave = await world.Players.PlayerAsync(1_000_000, Ct);
        var erin = await world.Players.PlayerAsync(1_000_000, Ct);
        var tester = await world.Players.PlayerAsync(1_000_000, Ct);

        // 00:00 and 23:59:59 of the day in Việt Nam (17:00 UTC the day before, 16:59:59 UTC), and one second before it began.
        await TipAtAsync(db, tips, dave, 5_000, from);
        await TipAtAsync(db, tips, dave, 3_000, until.AddSeconds(-1));
        await TipAtAsync(db, tips, erin, 10_000, from.AddHours(12));
        await TipAtAsync(db, tips, tester, 50_000, from.AddHours(1));
        await TipAtAsync(db, tips, dave, 100_000, from.AddSeconds(-1));
        await using (var mark = db.Admin.CreateCommand($"UPDATE identity.player SET username = 'e2e' || lpad(id::text, 9, '0'), is_test_account = true WHERE id = {tester.Id}"))
        {
            Assert.Equal(1, await mark.ExecuteNonQueryAsync(Ct));
        }

        Assert.Equal(
            [(erin.Id, $"name{erin.Id}", 10_000L), (dave.Id, $"name{dave.Id}", 8_000L)],
            (await tips.ReadTopTippersAsync(GameId, from, until, 10, Ct)).Select(t => (t.PlayerId, t.DisplayName, t.Amount)));
        Assert.Equal([erin.Id], (await tips.ReadTopTippersAsync(GameId, from, until, 1, Ct)).Select(t => t.PlayerId));
        Assert.Equal(
            [(dave.Id, 100_000L)],
            (await tips.ReadTopTippersAsync(GameId, calendar.StartOf(day.AddDays(-1)), from, 10, Ct)).Select(t => (t.PlayerId, t.Amount)));
        Assert.Empty(await tips.ReadTopTippersAsync(305, from, until, 10, Ct));
    }

    [Fact]
    public async Task The_reconciliation_finds_a_stranger_on_the_tips_account_a_tip_paid_twice_a_tip_of_another_amount_and_a_tip_row_that_moved_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var bob = await world.Players.PlayerAsync(100_000, Ct);
        var tips = new LiveTipStore(db.App, db.Ledger, TimeProvider.System);
        var tipped = await OrderAsync(tips, alice, 10_000);
        Assert.NotNull((await tips.TipAsync(tipped, Ct)).Taken);
        await AssertTipsCleanAsync(db, world);
        var account = new AccountId(TipsAccount);

        // Alice's tip paid a second time, by another transaction referenced as it (review of live-core-3, M2): each one well formed.
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("test:twice:1"), TransactionKind.Transfer, [new Posting(alice.Main, -10_000), new Posting(account, 10_000)],
                new LedgerReference(LedgerReferenceKind.LiveTip, tipped.TipId)),
            Ct);

        // A transfer to the tips account that is no tip: no reference.
        var stranger = await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:stranger:1"), TransactionKind.Transfer, [new Posting(alice.Main, -1_000), new Posting(account, 1_000)]), Ct);

        // A tip row of 10 000 whose transaction moved 5 000.
        var lying = await tips.NextTipIdAsync(Ct);
        await InsertTipRowAsync(db, lying, bob, 10_000);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("test:lying:1"), TransactionKind.Transfer, [new Posting(bob.Main, -5_000), new Posting(account, 5_000)],
                new LedgerReference(LedgerReferenceKind.LiveTip, lying)),
            Ct);

        // A tip row no transaction stands for.
        var bare = await tips.NextTipIdAsync(Ct);
        await InsertTipRowAsync(db, bare, bob, 2_000);

        var report = await ReconcileAsync(db, world);
        Assert.Equal([(long?)stranger.TransactionId], Of(report, ReconciliationCheck.LivestreamTipAccountMovesOnlyByTips));
        Assert.Equal([(long?)tipped.TipId, tipped.TipId, lying, bare], Of(report, ReconciliationCheck.LivestreamTipMovedWhatItsTipSays));
    }

    private static async Task<LiveTipOrder> OrderAsync(LiveTipStore tips, TestPlayer player, long amount) =>
        new(Guid.NewGuid(), await tips.NextTipIdAsync(Ct), GameId, player.Id, player.LoginId, $"name{player.Id}", amount, 7, "Dealer A");

    /// <summary>A tip taken, then moved in time (as the owner, the runtime role cannot): what a day's ranking reads.</summary>
    private static async Task TipAtAsync(TestDatabase db, LiveTipStore tips, TestPlayer player, long amount, DateTimeOffset at)
    {
        var order = await OrderAsync(tips, player, amount);
        Assert.NotNull((await tips.TipAsync(order, Ct)).Taken);
        await using var move = db.Admin.CreateCommand("UPDATE game.live_tip SET tipped_at = $1 WHERE id = $2");
        move.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = at });
        move.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = order.TipId });
        Assert.Equal(1, await move.ExecuteNonQueryAsync(Ct));
    }

    private static async Task InsertTipRowAsync(TestDatabase db, long id, TestPlayer player, long amount)
    {
        await using var insert = db.Admin.CreateCommand(
            $"INSERT INTO game.live_tip (id, request_id, game_id, player_id, login_id, amount) VALUES ({id}, gen_random_uuid(), {GameId}, {player.Id}, {player.LoginId}, {amount})");
        Assert.Equal(1, await insert.ExecuteNonQueryAsync(Ct));
    }

    private static Task<long> BalanceAsync(TestDatabase db, long account) =>
        db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"SELECT balance FROM ledger.account WHERE id = {account}"));

    private static Task<long> CountAsync(TestDatabase db, string table) => db.ScalarAsync<long>($"SELECT count(*) FROM {table}");

    private static Task<ReconciliationReport> ReconcileAsync(TestDatabase db, LiveWorld world) =>
        new LedgerReconciler(
            db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, world.Catalog).RunAsync(Ct);

    private static long?[] Of(ReconciliationReport report, ReconciliationCheck check) =>
        [.. report.Violations.Where(v => v.Check == check).Select(v => v.Subject).Order()];

    /// <summary>The two checks of the tips see no violation — and see the tips (the account moved, or there are none).</summary>
    private static async Task AssertTipsCleanAsync(TestDatabase db, LiveWorld world)
    {
        var report = await ReconcileAsync(db, world);
        Assert.Empty(Of(report, ReconciliationCheck.LivestreamTipAccountMovesOnlyByTips));
        Assert.Empty(Of(report, ReconciliationCheck.LivestreamTipMovedWhatItsTipSays));
    }
}
