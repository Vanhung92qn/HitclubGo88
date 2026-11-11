using Games.CoUp;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Games.CoUp;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.CoUp;

/// <summary>
/// The admin's levers on a round's arrangement (docs/THIET-KE-CO-UP.md §11, step D1), on PostgreSQL: chosen in the start's transaction,
/// an order applied to exactly one round, the bias by label, nothing while the lab is open — and the rounds they choose stay rounds like
/// any other (their moves, their money, their reconciliation).
/// </summary>
public sealed class CoUpLeversTests(PostgresFixture fixture)
{
    private const short TestLabel = 6;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_tables_exact_order_starts_its_next_round_and_that_round_only()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var levers = Levers(db);
        var lease = await world.LeaseAsync(Ct);
        var (table, first, second) = await world.PairedAsync(cancellationToken: Ct);
        var written = Arrangement.Standard().Encode();
        var order = await OrderAsync(db, $"kind, table_id, arrangement", $"3, {table}, '{written}'");

        Assert.Equal(CoUpStart.Started, await levers.StartRoundAsync(lease, table, Ct));
        var round = await db.ScalarAsync<long>($"SELECT id FROM game.coup_round WHERE table_id = {table}");
        Assert.Equal(written, await db.ScalarAsync<string>($"SELECT arrangement FROM game.coup_round WHERE id = {round}"));
        Assert.Equal($"2 {round}", await db.ScalarAsync<string>($"SELECT status || ' ' || round_id FROM game.coup_arrangement_order WHERE id = {order}"));
        Assert.Equal($"{order} 0", await db.ScalarAsync<string>(
            $"SELECT order_id || ' ' || edge || coalesce(' ' || player_id, '') FROM game.coup_rigging WHERE round_id = {round} AND lever = {(short)CoUpLever.Exact}"));

        // The round plays and pays like any other; the table's next round draws its own arrangement, nothing logged.
        var next = await NextRoundAsync(world, levers, lease, table, round, first, second);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.coup_rigging WHERE round_id = {next}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.coup_rigging WHERE order_id = {order}"));
        Assert.Equal(round, await db.ScalarAsync<long>($"SELECT round_id FROM game.coup_arrangement_order WHERE id = {order}"));
        Assert.Empty((await Reconciler(db).RunAsync(Ct)).Violations);
    }

    [Fact]
    public async Task A_players_order_gives_its_side_the_strongest_or_the_weakest_of_the_draws()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var levers = Levers(db);
        var lease = await world.LeaseAsync(Ct);

        foreach (var (kind, lever) in new[] { (CoUpOrderKind.Strong, CoUpLever.Strong), (CoUpOrderKind.Weak, CoUpLever.Weak) })
        {
            var (table, _, second) = await world.PairedAsync(cancellationToken: Ct);
            var order = await OrderAsync(db, "kind, player_id", $"{(short)kind}, {second.Id}");
            Assert.Equal(CoUpStart.Started, await levers.StartRoundAsync(lease, table, Ct));

            var round = await db.ScalarAsync<long>($"SELECT id FROM game.coup_round WHERE table_id = {table}");
            var arrangement = Arrangement.Parse(await db.ScalarAsync<string>($"SELECT arrangement FROM game.coup_round WHERE id = {round}"));
            var side = await db.ScalarAsync<long>($"SELECT red_player FROM game.coup_round WHERE id = {round}") == second.Id ? Side.Red : Side.Black;
            var edge = ArrangementLevers.Edge(arrangement, side);
            Assert.True(kind == CoUpOrderKind.Strong ? edge > 0 : edge < 0, $"{kind}: {edge}");
            Assert.Equal($"{order} {second.Id} {ArrangementLevers.Edge(arrangement, Side.Red)}", await db.ScalarAsync<string>(
                $"SELECT order_id || ' ' || player_id || ' ' || edge FROM game.coup_rigging WHERE round_id = {round} AND lever = {(short)lever}"));
            Assert.Equal(2, await db.ScalarAsync<short>($"SELECT status FROM game.coup_arrangement_order WHERE id = {order}"));
        }
    }

    [Fact]
    public async Task The_bias_favours_the_higher_label_in_its_percent_and_leaves_equal_ranks_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var levers = Levers(db);
        var lease = await world.LeaseAsync(Ct);
        await world.AsOwnerAsync("UPDATE game.coup_bias SET bias_percent = 100 WHERE game_id = 402", Ct);

        // A TEST account against a plain player: every round the strongest of the draws for the TEST account's side.
        for (var i = 0; i < 3; i++)
        {
            var (table, first, second) = await world.PairedAsync(cancellationToken: Ct);
            var tester = i % 2 == 0 ? first : second;
            await world.AsOwnerAsync($"UPDATE identity.player SET label = {TestLabel} WHERE id = {tester.Id}", Ct);
            Assert.Equal(CoUpStart.Started, await levers.StartRoundAsync(lease, table, Ct));

            var round = await db.ScalarAsync<long>($"SELECT id FROM game.coup_round WHERE table_id = {table}");
            var arrangement = Arrangement.Parse(await db.ScalarAsync<string>($"SELECT arrangement FROM game.coup_round WHERE id = {round}"));
            var side = await db.ScalarAsync<long>($"SELECT red_player FROM game.coup_round WHERE id = {round}") == tester.Id ? Side.Red : Side.Black;
            Assert.True(ArrangementLevers.Edge(arrangement, side) > 0);
            Assert.Equal($"{tester.Id} {ArrangementLevers.Edge(arrangement, Side.Red)}", await db.ScalarAsync<string>(
                $"SELECT player_id || ' ' || edge FROM game.coup_rigging WHERE round_id = {round} AND lever = {(short)CoUpLever.Bias}"));
        }

        // Two plain players rank the same: no bias, whatever its percent.
        var (plain, _, _) = await world.PairedAsync(cancellationToken: Ct);
        Assert.Equal(CoUpStart.Started, await levers.StartRoundAsync(lease, plain, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.coup_rigging AS g JOIN game.coup_round AS r ON r.id = g.round_id WHERE r.table_id = {plain}"));

        // At 0 % the TEST account plays like anybody.
        await world.AsOwnerAsync("UPDATE game.coup_bias SET bias_percent = 0 WHERE game_id = 402", Ct);
        var (off, one, _) = await world.PairedAsync(cancellationToken: Ct);
        await world.AsOwnerAsync($"UPDATE identity.player SET label = {TestLabel} WHERE id = {one.Id}", Ct);
        Assert.Equal(CoUpStart.Started, await levers.StartRoundAsync(lease, off, Ct));
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM game.coup_rigging"));
    }

    [Fact]
    public async Task While_the_lab_is_open_no_lever_plays_and_the_orders_wait()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        await world.AsOwnerAsync("UPDATE game.coup_bias SET bias_percent = 100 WHERE game_id = 402", Ct);
        var (table, first, _) = await world.PairedAsync(cancellationToken: Ct);
        await world.AsOwnerAsync($"UPDATE identity.player SET label = {TestLabel} WHERE id = {first.Id}", Ct);
        var order = await OrderAsync(db, "kind, player_id", $"1, {first.Id}");

        // The world's store keeps the default gate: closed.
        Assert.Equal(CoUpStart.Started, await world.Store.StartRoundAsync(lease, table, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.coup_rigging"));
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.coup_arrangement_order WHERE id = {order}"));
    }

    [Fact]
    public async Task An_order_is_one_pending_per_player_and_table_of_each_sides_exact_set_and_moves_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var (table, first, _) = await world.PairedAsync(cancellationToken: Ct);
        var pending = await OrderAsync(db, "kind, player_id", $"1, {first.Id}");

        await Assert.ThrowsAsync<PostgresException>(() => OrderAsync(db, "kind, player_id", $"2, {first.Id}"));
        // Red with six pawns and four advisors is not a side's set; nor are 29 digits; nor an exact order without its table.
        var sixPawns = "111111222334455" + Arrangement.Standard().Encode()[15..];
        await Assert.ThrowsAsync<PostgresException>(() => OrderAsync(db, "kind, table_id, arrangement", $"3, {table}, '{sixPawns}'"));
        await Assert.ThrowsAsync<PostgresException>(() => OrderAsync(db, "kind, table_id, arrangement", $"3, {table}, '{Arrangement.Standard().Encode()[1..]}'"));
        await Assert.ThrowsAsync<PostgresException>(() => OrderAsync(db, "kind, arrangement", $"3, '{Arrangement.Standard().Encode()}'"));
        await OrderAsync(db, "kind, table_id, arrangement", $"3, {table}, '{Arrangement.Standard().Encode()}'");
        await Assert.ThrowsAsync<PostgresException>(() => OrderAsync(db, "kind, table_id, arrangement", $"3, {table}, '{Arrangement.Standard().Encode()}'"));

        // Cancelled, it stays cancelled: what it asked never changes, and it never comes back.
        await ExecuteAsync(db, $"UPDATE game.coup_arrangement_order SET status = 3, reason = 'the tests' WHERE id = {pending}");
        await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db, $"UPDATE game.coup_arrangement_order SET status = 1 WHERE id = {pending}"));
        await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db, $"UPDATE game.coup_arrangement_order SET status = 2, round_id = 1, applied_at = now() WHERE id = {pending}"));
    }

    [Fact]
    public async Task A_bot_against_a_person_gives_in_its_percent_and_only_its_director_learns_it_and_the_truth()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var levers = Levers(db);
        var lease = await world.LeaseAsync(Ct);
        await world.AsOwnerAsync("UPDATE game.coup_bot_settings SET give_percent = 100 WHERE game_id = 402", Ct);

        var (table, person, bot) = await world.PairedAsync(cancellationToken: Ct);
        await world.AsOwnerAsync($"UPDATE identity.player SET kind = 2 WHERE id = {bot.Id}", Ct);
        Assert.Equal(CoUpStart.Started, await levers.StartRoundAsync(lease, table, Ct));
        var round = await db.ScalarAsync<long>($"SELECT id FROM game.coup_round WHERE table_id = {table}");
        Assert.Equal($"{bot.Id} -", await db.ScalarAsync<string>(
            $"SELECT player_id || ' ' || coalesce(edge::text, '-') FROM game.coup_rigging WHERE round_id = {round} AND lever = {(short)CoUpLever.Give}"));

        // The bot's director learns that the bot gives, and Siêu cao thủ's truth when it asks for it while the levers play; nobody else does.
        var asked = await levers.ReadBotRoundAsync(round, bot.Id, truth: true, Ct);
        Assert.True(asked.Gives);
        Assert.NotNull(asked.Truth);
        Assert.Null((await levers.ReadBotRoundAsync(round, bot.Id, truth: false, Ct)).Truth);
        Assert.Equal(CoUpBotRound.Plain, await levers.ReadBotRoundAsync(round, person.Id, truth: false, Ct));
        Assert.False((await levers.ReadBotRoundAsync(round, person.Id, truth: true, Ct)).Gives);
        var (_, stranger, _) = await world.PairedAsync(cancellationToken: Ct);
        Assert.Equal(CoUpBotRound.Plain, await levers.ReadBotRoundAsync(round, stranger.Id, truth: true, Ct));

        // The lab open: what was logged is still read, the truth never handed over.
        var open = await world.Store.ReadBotRoundAsync(round, bot.Id, truth: true, Ct);
        Assert.True(open.Gives);
        Assert.Null(open.Truth);

        // Two people never: whatever the percent. The lab open: no give either.
        var (people, _, _) = await world.PairedAsync(cancellationToken: Ct);
        Assert.Equal(CoUpStart.Started, await levers.StartRoundAsync(lease, people, Ct));
        var (labOpen, _, otherBot) = await world.PairedAsync(cancellationToken: Ct);
        await world.AsOwnerAsync($"UPDATE identity.player SET kind = 2 WHERE id = {otherBot.Id}", Ct);
        Assert.Equal(CoUpStart.Started, await world.Store.StartRoundAsync(lease, labOpen, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.coup_rigging WHERE lever = {(short)CoUpLever.Give}"));

        // At 0 % the bot plays to win.
        await world.AsOwnerAsync("UPDATE game.coup_bot_settings SET give_percent = 0 WHERE game_id = 402", Ct);
        var (zero, _, zeroBot) = await world.PairedAsync(cancellationToken: Ct);
        await world.AsOwnerAsync($"UPDATE identity.player SET kind = 2 WHERE id = {zeroBot.Id}", Ct);
        Assert.Equal(CoUpStart.Started, await levers.StartRoundAsync(lease, zero, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.coup_rigging WHERE lever = {(short)CoUpLever.Give}"));
    }

    // A store whose levers play (the lab closed) and whose draws are the operating system's (the world's store always draws 0).
    private static CoUpStore Levers(TestDatabase db) =>
        new(db.App, db.Ledger, CoUpWorld.GameId, new CryptoRandomSource()) { LeversOn = static () => true };

    // An order as the admin's page will write it (step D4 grants it to backoffice_app; here the owner writes it).
    private static Task<long> OrderAsync(TestDatabase db, string columns, string values) =>
        db.ScalarAsync<long>($"INSERT INTO game.coup_arrangement_order (game_id, {columns}, created_by) VALUES (402, {values}, 'admin:the_tests') RETURNING id");

    private static async Task ExecuteAsync(TestDatabase db, string statement)
    {
        await using var command = db.Admin.CreateCommand(statement);
        await command.ExecuteNonQueryAsync(Ct);
    }

    // The round's preparing phase passed, the second seated resigns, the round settles, both say yes: the table's next round, started.
    private static async Task<long> NextRoundAsync(CoUpWorld world, CoUpStore levers, CoUpLease lease, long table, long round, TestPlayer first, TestPlayer second)
    {
        await world.ShiftAsync(table, CoUpTiming.Prepare + TimeSpan.FromSeconds(1), Ct);
        Assert.True(await world.Store.AdvanceAsync(lease, table, Ct));
        Assert.True((await world.Store.ResignAsync(second.Id, Ct)).Done);
        Assert.True(await world.Store.SettleAsync(lease, round, Ct));
        Assert.True((await world.Store.RematchAsync(first.Id, true, Ct)).Done);
        Assert.True((await world.Store.RematchAsync(second.Id, true, Ct)).Done);
        Assert.True(await world.Store.AdvanceAsync(lease, table, Ct));
        Assert.Equal(CoUpStart.Started, await levers.StartRoundAsync(lease, table, Ct));
        return await world.Db.ScalarAsync<long>($"SELECT id FROM game.coup_round WHERE table_id = {table} AND status = 1");
    }

    private static LedgerReconciler Reconciler(TestDatabase db) =>
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            new RecordingLogger<LedgerReconciler>());
}
