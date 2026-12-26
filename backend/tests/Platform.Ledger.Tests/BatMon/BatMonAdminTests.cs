using System.Net;
using System.Text.Json.Nodes;
using Games.BatMon;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.BatMon;

/// <summary>
/// Bát Môn's chỉnh cầu (game.batmon_admin_table and game.admin_ask_batmon_jackpot, V752, and <see cref="BatMonResultAdmin"/>) as backoffice_app
/// over rounds played through the real store on a real PostgreSQL: 🔴 a round's cells and X2 cells only once its bets are closed; the real
/// money per gate and the real bettors; a set laid by the next close; what four gates would leave the house, between the X2 cells under no
/// ball and under every ball, worked out here by hand from the paytable (docs/cong/go88/HOP-DONG-BAT-MON.md §2); a set behind the lab gate,
/// never the jackpot's pattern, replaced, cleared, every one audited; the admin's jackpot ask laid by the round's close; the worker's
/// jackpot-pop over the game's asker; the admin host reading the game only through its two windows.
/// </summary>
public sealed class BatMonAdminTests(PostgresFixture fixture)
{
    private const long Funds = 300_000_000;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.7");

    /// <summary>Wheels 0 and 1 on gate 2, wheel 2 on 5, wheel 3 on 7.</summary>
    private static readonly int[] Set = [2, 2, 5, 7];

    /// <summary>One wheel on each of the first four gates: the set that replaces <see cref="Set"/>.</summary>
    private static readonly int[] Ladder = [0, 1, 2, 3];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_board_shows_a_rounds_cells_only_once_its_bets_are_closed_and_the_set_the_close_laid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.SignUpClosed);
        var admin = new BatMonResultAdmin(backoffice, BatMonWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, first, Ct, (2, 3_000), (4, 1_000));
        await world.TakeAsync(round.Id, second, Ct, (2, 2_000));
        Assert.NotNull(await admin.SetAsync(Set, actor, "smokeadmin", null, Ip, Ct));

        var open = await BoardAsync(admin);
        Assert.Equal((round.Counter, 1), ((long)open["round"]!["counter"]!, (int)open["round"]!["status"]!));
        Assert.Null(open["round"]!["cells"]);
        Assert.Null(open["round"]!["bonus"]);
        Assert.Null(open["round"]!["houseNet"]);
        Assert.Null(open["round"]!["lever"]);
        Assert.Equal(2L, (long)open["round"]!["players"]!);
        Assert.Equal("2:5000:2,4:1000:1", Gates(open));
        Assert.Equal($"{first.Id}:4000:2=3000|4=1000,{second.Id}:2000:2=2000", Bettors(open));
        Assert.Equal(Funds - 4_000, (long)open["bettors"]!.AsArray()[0]!["balance"]!);
        Assert.Equal(Set, open["pending"]!["gates"]!.AsArray().Select(gate => (int)gate!));
        Assert.Equal(Wheels.CellsOfGates(Set), open["pending"]!["cells"]!.AsArray().Select(cell => (int)cell!));
        Assert.Empty(open["history"]!.AsArray());
        Assert.Equal((50_000_000L, 100), ((long)open["jackpot"]!["amount"]!, (int)open["jackpot"]!["contributionBps"]!));
        // One ball on the gate, the others where nobody bet: 6,000 less gate 2's 5,000 × 2, less gate 4's 1,000 × 2, and all of it elsewhere.
        Assert.Equal([6_000L, 6_000L, -4_000L, 6_000L, 4_000L, 6_000L, 6_000L, 6_000L], open["houseIf"]!.AsArray().Select(net => (long)net!));

        // The guests as a game host told them: none told yet; this round's stakes; another round's never.
        Assert.Null(open["virtual"]);
        await TellGuestsAsync(db, round.Id);
        var told = (await BoardAsync(admin))["virtual"]!;
        Assert.Equal((412, 2, 900_000L, 7), ((int)told["people"]!, (int)told["gates"]![0]!["gate"]!, (long)told["gates"]![0]!["stake"]!, (int)told["gates"]![0]!["people"]!));
        await TellGuestsAsync(db, round.Id - 1);
        told = (await BoardAsync(admin))["virtual"]!;
        Assert.Equal((412, 0), ((int)told["people"]!, told["gates"]!.AsArray().Count));

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(BatMonLever.SetResult, close.Lever);
        var closed = await BoardAsync(admin);
        Assert.Equal(Wheels.CellsOfGates(Set), closed["round"]!["cells"]!.AsArray().Select(cell => (int)cell!));
        Assert.Equal(Set, closed["round"]!["gates"]!.AsArray().Select(gate => (int)gate!));
        var bonus = closed["round"]!["bonusGates"]!.AsArray().Select(gate => (int)gate!).ToArray();
        Assert.Equal(close.Bonus!.Gates, bonus);
        Assert.Equal(1, (int)closed["round"]!["lever"]!);
        Assert.Null(closed["pending"]);
        // Gate 2 counts wheels 0 and 1, each 2 on its X2 cell; gate 4 nothing. What the house keeps: 6,000 less gate 2's 5,000 × (1 + count).
        var count = (bonus[0] == 2 ? 2 : 1) + (bonus[1] == 2 ? 2 : 1);
        Assert.Equal(6_000L - (5_000L * (1 + count)), (long)closed["round"]!["houseNet"]!);
        Assert.Equal(Enumerable.Range(0, 4).Where(wheel => bonus[wheel] == Set[wheel]), closed["round"]!["hits"]!.AsArray().Select(hit => (int)hit!));

        await world.SettleAsync(lease, round.Id, Ct);
        var settled = await BoardAsync(admin);
        Assert.Equal(3_000L * (1 + count), (long)settled["bettors"]!.AsArray()[0]!["returned"]!);
        var line = Assert.Single(settled["history"]!.AsArray())!;
        Assert.Equal((round.Counter, 1, false, 2L, 6_000L, 5_000L * (1 + count)), ((long)line["counter"]!, (int)line["lever"]!, (bool)line["jackpot"]!, (long)line["players"]!, (long)line["stake"]!, (long)line["returned"]!));
        Assert.Equal(Set, line["gates"]!.AsArray().Select(gate => (int)gate!));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.batmon_result_override WHERE status = 2"));

        // A round of the history by its number: the same round, and a number no round has is no round.
        Assert.Equal(round.Counter, (long)JsonNode.Parse(await admin.TableAsync(round.Counter, Ct))!["round"]!["counter"]!);
        Assert.Null(JsonNode.Parse(await admin.TableAsync(round.Counter + 1, Ct))!["round"]);
    }

    /// <summary>
    /// What the page weighs a set by, the round's money settled on four gates: two players' 150,000,000 on gate 2 (over what one player may
    /// stake on a gate, cut by the page into bets the rules take), 7,000 on gate 5, 1,000 on gate 0. Without X2 under a ball gate 2 gives back
    /// ×3, 5 ×2; with every X2 under its ball ×5 and ×3. Once the round's X2 cells are drawn, the return under them, between the two.
    /// </summary>
    [Fact]
    public async Task Four_gates_are_weighed_on_the_rounds_money_between_no_x2_under_a_ball_and_every_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.SignUpClosed);
        var admin = new BatMonResultAdmin(backoffice, BatMonWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, first, Ct, (2, 100_000_000), (0, 1_000));
        await world.TakeAsync(round.Id, second, Ct, (2, 50_000_000), (5, 7_000));

        var open = await admin.PreviewAsync(Set, Ct);
        Assert.Equal(Set, open.Gates);
        Assert.Equal(
            (150_008_000L, 450_014_000L, 750_021_000L, (long?)null, -300_006_000L, -600_013_000L, (long?)null),
            (open.Staked, open.LeastReturned, open.MostReturned, open.Returned, open.LeastHouseNet, open.MostHouseNet, open.HouseNet));

        var close = await world.CloseAsync(lease, round.Id, Ct);
        var drawn = await admin.PreviewAsync(Set, Ct);
        var expected = RoundRules.Settle(Outcome.Of(Set), close.Bonus!, [new(first.Id, 2, 100_000_000), new(first.Id, 0, 1_000), new(second.Id, 2, 50_000_000), new(second.Id, 5, 7_000)]);
        Assert.Equal((expected.Paid, expected.HouseNet), (drawn.Returned, drawn.HouseNet));
        Assert.InRange(drawn.Returned!.Value, drawn.LeastReturned, drawn.MostReturned);
    }

    [Fact]
    public async Task A_set_replaces_the_one_that_waits_and_a_clear_cancels_it_all_audited()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new BatMonResultAdmin(backoffice, BatMonWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        var first = await admin.SetAsync(Set, actor, "smokeadmin", null, Ip, Ct);
        var second = await admin.SetAsync(Ladder, actor, "smokeadmin", "ván sau", Ip, Ct);

        Assert.Equal(Set, first!.Gates);
        Assert.Equal(Ladder, second!.Gates);
        Assert.Equal(("admin:smokeadmin", "ván sau"), (second.CreatedBy, second.Note));
        Assert.Equivalent(second, await admin.PendingAsync(Ct));
        Assert.Equal("1,3", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY status) FROM game.batmon_result_override"));
        Assert.Equal("{0,9,18,27}", await db.ScalarAsync<string>("SELECT result::text FROM game.batmon_result_override WHERE status = 1"));

        Assert.True(await admin.ClearAsync(actor, Ip, Ct));
        Assert.False(await admin.ClearAsync(actor, Ip, Ct));
        Assert.Null(await admin.PendingAsync(Ct));
        Assert.Equal(
            "batmon.result.clear,batmon.result.set,batmon.result.set",
            await db.ScalarAsync<string>("SELECT string_agg(action, ',' ORDER BY action) FROM audit.event WHERE target = 'game:601'"));
        Assert.Equal(
            """{"gates": [0, 1, 2, 3]}""",
            await db.ScalarAsync<string>("SELECT detail::text FROM audit.event WHERE action = 'batmon.result.set' ORDER BY id DESC LIMIT 1"));
    }

    [Fact]
    public async Task A_set_is_refused_and_audited_while_public_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var signUpOpen = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "true" }).Build();
        var admin = new BatMonResultAdmin(backoffice, signUpOpen);
        var actor = await InsertAdminAsync(db);

        Assert.Null(await admin.SetAsync(Set, actor, "smokeadmin", null, Ip, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.batmon_result_override"));
        Assert.Equal(
            """{"gates": [2, 2, 5, 7], "reason": "sign_up_open"}""",
            await db.ScalarAsync<string>("SELECT detail::text FROM audit.event WHERE action = 'batmon.result.set.refused' AND target = 'game:601'"));
    }

    /// <summary>Three wheels or five, a gate past 7 or under 0, and 🔴 the jackpot's pattern — four wheels on one gate, which only a pop lays.</summary>
    [Theory]
    [InlineData(new[] { 0, 1, 2 })]
    [InlineData(new[] { 0, 1, 2, 3, 4 })]
    [InlineData(new[] { 0, 1, 2, 8 })]
    [InlineData(new[] { -1, 0, 1, 2 })]
    [InlineData(new[] { 3, 3, 3, 3 })]
    public async Task Anything_but_a_gate_per_wheel_off_the_jackpots_pattern_is_refused_and_nothing_written(int[] gates)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new BatMonResultAdmin(backoffice, BatMonWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        Assert.False(BatMonResultAdmin.IsSettable(gates));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => admin.SetAsync(gates, actor, "smokeadmin", null, Ip, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => admin.PreviewAsync(gates, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.batmon_result_override"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event"));
    }

    /// <summary>
    /// The admin's ask (V752) as the backoffice over the round taking bets: a gate past 7 refused; refused while a set result waits (it comes
    /// first, §8.3), written once it is cleared, a second refused; the board shows the ask; the round's close lays the pattern on the ask's gate
    /// and shares the pool with its bettor; no round taking bets for one more second refuses.
    /// </summary>
    [Fact]
    public async Task The_admins_jackpot_ask_is_laid_by_the_rounds_close_and_refused_when_it_cannot_be()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.JackpotOn);
        var admin = new BatMonResultAdmin(backoffice, BatMonWorld.JackpotOn);
        var actor = await InsertAdminAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (3, 10_000));
        static string Refused(int gate) => $"SELECT game.admin_ask_batmon_jackpot($1, {gate}::smallint, 'admin:owner', NULL) ->> 'refused'";

        Assert.Equal("gate", await ScalarAsync<string>(backoffice, Refused(8)));
        Assert.Equal("gate", await ScalarAsync<string>(backoffice, Refused(-1)));
        Assert.NotNull(await admin.SetAsync(Set, actor, "smokeadmin", null, Ip, Ct));
        Assert.Equal("forced", await ScalarAsync<string>(backoffice, Refused(3)));
        Assert.True(await admin.ClearAsync(actor, Ip, Ct));

        var asked = JsonNode.Parse((await ScalarAsync<string>(backoffice, "SELECT game.admin_ask_batmon_jackpot($1, 3::smallint, 'admin:owner', 'thử')::text"))!)!;
        Assert.Equal(round.Counter, (long)asked["gn"]!);
        Assert.Equal("standing", await ScalarAsync<string>(backoffice, Refused(5)));
        var ask = Assert.Single((await BoardAsync(admin))["jackpot"]!["asks"]!.AsArray())!;
        Assert.Equal(((long)asked["id"]!, 3, 1, "thử"), ((long)ask["id"]!, (int)ask["gate"]!, (int)ask["status"]!, (string)ask["note"]!));

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.True(close.Popped);
        Assert.Equal(Outcome.Jackpot(3), close.Outcome);
        var popped = await BoardAsync(admin);
        Assert.True((bool)popped["round"]!["jackpot"]!);
        Assert.Null(popped["round"]!["lever"]);
        Assert.Equal(2, (int)popped["jackpot"]!["asks"]!.AsArray()[0]!["status"]!);

        // The next round, a second from its close: no round takes an ask.
        await world.SettleAsync(lease, round.Id, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(48), Ct);
        var next = await world.OpenAsync(lease, Ct);
        await world.ShiftAsync(next.Id, TimeSpan.FromMilliseconds(21_500), Ct);
        Assert.Equal("closed", await ScalarAsync<string>(backoffice, Refused(3)));
    }

    /// <summary>
    /// A close that comes while the admin's ask is in flight — its transaction still open — waits for it, seen waiting on a lock, then reads
    /// the ask and pops. It waits on two locks here: the round, which the ask holds FOR SHARE (the lead's review of 2026-12-17, point 4), and
    /// the pool, which the ask's pop holds by its key (jackpot_pop.game_id references it) and the close takes FOR UPDATE. The other order is
    /// the one the round's lock alone keeps (the test below).
    /// </summary>
    [Fact]
    public async Task A_close_waits_for_the_admins_ask_in_flight_then_pops()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (3, 10_000));

        await using var connection = await backoffice.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var ask = new NpgsqlCommand($"SELECT game.admin_ask_batmon_jackpot({BatMonWorld.GameId}::smallint, 3::smallint, 'admin:owner', NULL) ->> 'id'", connection, transaction))
        {
            Assert.NotNull(await ask.ExecuteScalarAsync(Ct));
        }

        var closing = world.CloseAsync(lease, round.Id, Ct);
        var waited = false;
        for (var polls = 0; polls < 200 && !waited && !closing.IsCompleted; polls++)
        {
            waited = await db.ScalarAsync<long>(
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") > 0;
            if (!waited)
            {
                await Task.Delay(50, Ct);
            }
        }

        Assert.True(waited, "the close did not wait for the ask's transaction");
        Assert.False(closing.IsCompleted);
        await transaction.CommitAsync(Ct);

        var close = await closing;
        Assert.True(close.Popped);
        Assert.Equal(Outcome.Jackpot(3), close.Outcome);
        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT status FROM game.jackpot_pop WHERE round_id = {round.Id}"));
    }

    /// <summary>
    /// The admin's ask holds the round FOR SHARE (the lead's review of 2026-12-17, point 4): an ask that comes while a close is in flight
    /// waits for it, then finds the round closed and is refused. The close here is its locks and its transition, written as the owner in a
    /// transaction left open: the round FOR UPDATE and closed, the pool FOR UPDATE. Without the lock the ask reads the round still open,
    /// waits for the pool alone (its pop's key), and once the close has committed writes an ask for a round already closed — one no close
    /// will ever decide.
    /// </summary>
    [Fact]
    public async Task An_admins_ask_that_comes_while_a_close_is_in_flight_waits_for_it_and_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (3, 10_000));

        await using var owner = await db.Admin.OpenConnectionAsync(Ct);
        await using var closing = await owner.BeginTransactionAsync(Ct);
        await using (var close = new NpgsqlCommand(
            $"""
            SELECT 1 FROM game.batmon_round WHERE id = {round.Id} FOR UPDATE;
            UPDATE game.batmon_round
               SET status = 2, closed_at = clock_timestamp(), result = ARRAY[2, 10, 21, 31]::smallint[], bonus = ARRAY[2, 8, 16, 24]::smallint[]
             WHERE id = {round.Id};
            SELECT 1 FROM game.jackpot_pool WHERE game_id = {BatMonWorld.GameId} FOR UPDATE;
            """,
            owner,
            closing))
        {
            await close.ExecuteNonQueryAsync(Ct);
        }

        var asking = ScalarAsync<string>(backoffice, "SELECT game.admin_ask_batmon_jackpot($1, 3::smallint, 'admin:owner', NULL)::text");
        var waited = false;
        for (var polls = 0; polls < 200 && !waited && !asking.IsCompleted; polls++)
        {
            waited = await db.ScalarAsync<long>(
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") > 0;
            if (!waited)
            {
                await Task.Delay(50, Ct);
            }
        }

        Assert.True(waited, "the ask did not wait for the close in flight");
        await closing.CommitAsync(Ct);

        Assert.Equal("closed", (string?)JsonNode.Parse((await asking)!)!["refused"]);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_pop WHERE round_id = {round.Id}"));
    }

    /// <summary>
    /// The worker's jackpot-pop for 601 (docs/VAN-HANH.md "Hũ") over Bát Môn's asker: off, exit 3 saying why, nothing asked; on, a gate past 7
    /// exits 4 with the gates, and a gate is asked — undecided within a short wait (exit 6), the ask standing for the round's close.
    /// </summary>
    [Fact]
    public async Task The_workers_pop_of_601_is_refused_while_off_and_asks_a_gate_while_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);

        var (code, line, _) = await RunPopAsync(db, BatMonWorld.SignUpClosed, ["601", "--gate", "3", "--by", "owner"]);
        Assert.Equal((JackpotCommands.NoJackpot, """{"ok":false,"game":601,"off":"Jackpot:Games:601:Enabled is not true"}"""), (code, line));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));

        (code, _, var errors) = await RunPopAsync(db, BatMonWorld.JackpotOn, ["601", "--gate", "8", "--by", "owner"]);
        Assert.Equal((JackpotCommands.CouldNotRun, "jackpot-pop: game 601 has gates 0 to 7"), (code, errors.TrimEnd()));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));

        (code, _, _) = await RunPopAsync(db, BatMonWorld.JackpotOn, ["601", "--gate", "3", "--by", "owner"], TimeSpan.FromSeconds(1));
        Assert.Equal(JackpotCommands.Undecided, code);
        Assert.Equal($"{round.Id}:3", await db.ScalarAsync<string>("SELECT round_id || ':' || gate FROM game.jackpot_pop WHERE status = 1"));
    }

    /// <summary>
    /// The admin host never reads Bát Môn's rounds or bets itself — only through the board's definer function, which the game's own role may not
    /// run —, never marks a set applied (only the game host's close does), and asks a pop only through its own ask function.
    /// </summary>
    [Fact]
    public async Task The_admin_host_reads_the_game_only_through_the_board_and_cannot_mark_a_set_applied()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new BatMonResultAdmin(backoffice, BatMonWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        foreach (var table in new[] { "game.batmon_round", "game.batmon_round_player", "game.batmon_bet" })
        {
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_table_privilege('backoffice_app', '{table}', 'SELECT')"), table);
        }

        foreach (var (function, owner) in new[] { ("game.batmon_admin_table(smallint, bigint)", "admin_board_reader"), ("game.admin_ask_batmon_jackpot(smallint, smallint, text, text)", "jackpot_asker") })
        {
            Assert.True(await db.ScalarAsync<bool>($"SELECT has_function_privilege('backoffice_app', '{function}', 'EXECUTE')"), function);
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_function_privilege('platform_app', '{function}', 'EXECUTE')"), function);
            Assert.Equal(owner, await db.ScalarAsync<string>($"SELECT pg_get_userbyid(proowner) FROM pg_proc WHERE oid = '{function}'::regprocedure"));
        }

        // Nothing of a bet the board does not show: its request id and the login it came on.
        Assert.False(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.batmon_bet', 'request_id', 'SELECT')"));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.batmon_bet', 'login_id', 'SELECT')"));

        Assert.NotNull(await admin.SetAsync(Set, actor, "smokeadmin", null, Ip, Ct));
        await using var command = backoffice.CreateCommand("UPDATE game.batmon_result_override SET status = 2, applied_round_id = 1, applied_at = now()");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);

        // A game with no round: an empty board, and four gates leave nothing.
        var board = await BoardAsync(admin);
        Assert.Null(board["round"]);
        Assert.Empty(board["gates"]!.AsArray());
        Assert.Empty(board["bettors"]!.AsArray());
        var preview = await admin.PreviewAsync(Set, Ct);
        Assert.Equal((0L, 0L, 0L, (long?)null), (preview.Staked, preview.LeastReturned, preview.MostReturned, preview.Returned));
    }

    /// <summary>The table's guests as a game host tells them (V975): 412 of them, seven with 900,000 on gate 2 in <paramref name="roundId"/>.</summary>
    private static async Task TellGuestsAsync(TestDatabase db, long roundId)
    {
        await using var tell = db.Admin.CreateCommand(
            """
            INSERT INTO game.virtual_table_shown (game_id, room, round_id, people, gates, told_at)
            VALUES (601, '', $1, 412, '[{"gate": 2, "stake": 900000, "people": 7}]', now())
            ON CONFLICT (game_id, room) DO UPDATE SET round_id = EXCLUDED.round_id
            """);
        tell.Parameters.AddWithValue(roundId);
        await tell.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<JsonNode> BoardAsync(BatMonResultAdmin admin) => JsonNode.Parse(await admin.TableAsync(null, Ct))!;

    /// <summary>The board's gates: gate, stake, players.</summary>
    private static string Gates(JsonNode board) =>
        string.Join(',', board["gates"]!.AsArray().Select(g => $"{(int)g!["gate"]!}:{(long)g["stake"]!}:{(long)g["players"]!}"));

    /// <summary>The board's bettors: id, whole stake, the stake on each gate.</summary>
    private static string Bettors(JsonNode board) =>
        string.Join(',', board["bettors"]!.AsArray().Select(b =>
            $"{(long)b!["id"]!}:{(long)b["stake"]!}:{string.Join('|', b["gates"]!.AsArray().Select(g => $"{(int)g!["gate"]!}={(long)g["stake"]!}"))}"));

    private static async Task<T?> ScalarAsync<T>(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = BatMonGame.GameId });
        return (T?)await command.ExecuteScalarAsync(Ct);
    }

    // The worker's command over Bát Môn's asker: its exit code, its one stdout line and stderr.
    private static async Task<(int Code, string Line, string Errors)> RunPopAsync(TestDatabase db, IConfiguration settings, string[] arguments, TimeSpan? wait = null)
    {
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var code = await JackpotCommands.PopAsync(
            settings, new JackpotStore(db.App), [new BatMonJackpotAsker(db.App)], arguments, output, errors, wait ?? TimeSpan.FromSeconds(30), TimeProvider.System, Ct);
        return (code, output.ToString().TrimEnd('\r', '\n'), errors.ToString());
    }

    private static async Task<long> InsertAdminAsync(TestDatabase db)
    {
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForBatMonTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
            RETURNING id
            """);
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }
}
