using System.Net;
using System.Text.Json.Nodes;
using Games.TamHoa;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.TamHoa;

/// <summary>
/// Tam Hoa's chỉnh cầu (game.tamhoa_admin_table and game.admin_ask_tamhoa_jackpot, V792, and <see cref="TamHoaResultAdmin"/>) as
/// backoffice_app over rounds played through the real store on a real PostgreSQL — a copy of Bát Môn's (BatMonAdminTests): 🔴 a round's
/// result, its source and its reels only once its bets are closed, and never the result drawn at its open or its key, whatever the board is
/// made to read; the real money per gate and the real bettors; a set laid by the next close and marked; what each gate would leave the house,
/// by the game's rules; a set behind the lab gate, replaced, cleared, every one audited; the admin's jackpot ask laid by the round's close;
/// the worker's jackpot-pop over the game's asker; the admin host reading the game only through its two windows.
/// </summary>
public sealed class TamHoaAdminTests(PostgresFixture fixture)
{
    private const long Funds = 300_000_000;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.7");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_board_shows_a_rounds_result_only_once_its_bets_are_closed_and_the_set_the_close_laid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.SignUpClosed);
        var admin = new TamHoaResultAdmin(backoffice, TamHoaWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, first, Ct, (2, 3_000), (3, 1_000));
        await world.TakeAsync(round.Id, second, Ct, (2, 2_000));
        Assert.NotNull(await admin.SetAsync(2, actor, "smokeadmin", null, Ip, Ct));

        var open = await BoardAsync(admin);
        Assert.Equal((round.Counter, 1), ((long)open["round"]!["counter"]!, (int)open["round"]!["status"]!));
        Assert.Null(open["round"]!["result"]);
        Assert.Null(open["round"]!["source"]);
        Assert.Null(open["round"]!["reels"]);
        Assert.Null(open["round"]!["houseNet"]);
        Assert.Equal(2L, (long)open["round"]!["players"]!);
        Assert.Equal("2:5000:2,3:1000:1", Gates(open));
        Assert.Equal($"{first.Id}:4000:2=3000|3=1000,{second.Id}:2000:2=2000", Bettors(open));
        Assert.Equal(Funds - 4_000, (long)open["bettors"]!.AsArray()[0]!["balance"]!);
        Assert.Equal(2, (int)open["pending"]!["result"]!);
        Assert.Empty(open["history"]!.AsArray());
        Assert.Equal((5_000_000L, 100), ((long)open["jackpot"]!["amount"]!, (int)open["jackpot"]!["contributionBps"]!));
        // 🔴 Nothing of the draw: not under any name the board has.
        AssertNoDraw(open);

        // The guests as a game host told them: none told yet; this round's stakes; another round's never.
        Assert.Null(open["virtual"]);
        await TellGuestsAsync(db, round.Id);
        var told = (await BoardAsync(admin))["virtual"]!;
        Assert.Equal((210, 2, 900_000L, 7), ((int)told["people"]!, (int)told["gates"]![0]!["gate"]!, (long)told["gates"]![0]!["stake"]!, (int)told["gates"]![0]!["people"]!));
        await TellGuestsAsync(db, round.Id - 1);
        told = (await BoardAsync(admin))["virtual"]!;
        Assert.Equal((210, 0), ((int)told["people"]!, told["gates"]!.AsArray().Count));

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(((int?)2, (ResultSource?)ResultSource.AdminSet), (close.Result, close.Source));
        var closed = await BoardAsync(admin);
        Assert.Equal((2, (int)ResultSource.AdminSet), ((int)closed["round"]!["result"]!, (int)closed["round"]!["source"]!));
        Assert.Equal(4, closed["round"]!["reels"]!.AsArray().Count);
        Assert.Null(closed["pending"]);
        // Gate 2 holds 5,000: 14,700 back. What the house keeps: 6,000 less 14,700.
        Assert.Equal(
            (6_000L, 14_700L, 6_000L - 14_700L),
            ((long)closed["round"]!["staked"]!, (long)closed["round"]!["paid"]!, (long)closed["round"]!["houseNet"]!));
        AssertNoDraw(closed);

        await world.SettleAsync(lease, round.Id, Ct);
        var settled = await BoardAsync(admin);
        Assert.Equal(8_820L, (long)settled["bettors"]!.AsArray()[0]!["returned"]!);
        var line = Assert.Single(settled["history"]!.AsArray())!;
        Assert.Equal(
            (round.Counter, 2, (int)ResultSource.AdminSet, 2L, 6_000L, 14_700L),
            ((long)line["counter"]!, (int)line["result"]!, (int)line["source"]!, (long)line["players"]!, (long)line["stake"]!, (long)line["returned"]!));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.tamhoa_result_override WHERE status = 2"));
        AssertNoDraw(settled);

        // A round of the history by its number: the same round, and a number no round has is no round.
        Assert.Equal(round.Counter, (long)JsonNode.Parse(await admin.TableAsync(round.Counter, Ct))!["round"]!["counter"]!);
        Assert.Null(JsonNode.Parse(await admin.TableAsync(round.Counter + 1, Ct))!["round"]);
    }

    /// <summary>
    /// What the page weighs a gate by, the round's money settled on each: two players' 150,000,000 on gate 2 (over what one player may stake on
    /// a gate, cut by the page into bets the rules take), 1,000 on gate 1, 7,000 on gate 3 — worked out here by hand from the paytable (2.94),
    /// and equal to the rules' settlement of the real bets.
    /// </summary>
    [Fact]
    public async Task Each_gate_is_weighed_on_the_rounds_money_by_the_games_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.SignUpClosed);
        var admin = new TamHoaResultAdmin(backoffice, TamHoaWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, first, Ct, (2, 100_000_000), (1, 1_000));
        await world.TakeAsync(round.Id, second, Ct, (2, 50_000_000), (3, 7_000));
        PlacedBet[] bets = [new(first.Id, 2, 100_000_000), new(first.Id, 1, 1_000), new(second.Id, 2, 50_000_000), new(second.Id, 3, 7_000)];

        foreach (var (gate, returned) in new[] { (1, 2_940L), (2, 441_000_000L), (3, 20_580L) })
        {
            var preview = await admin.PreviewAsync(gate, Ct);
            Assert.Equal((gate, 150_008_000L, returned, 150_008_000L - returned), (preview.Result, preview.Staked, preview.Returned, preview.HouseNet));
            var rules = RoundRules.Settle(gate, bets);
            Assert.Equal((rules.Paid, rules.HouseNet), (preview.Returned, preview.HouseNet));
        }
    }

    [Fact]
    public async Task A_set_replaces_the_one_that_waits_and_a_clear_cancels_it_all_audited()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new TamHoaResultAdmin(backoffice, TamHoaWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        var first = await admin.SetAsync(2, actor, "smokeadmin", null, Ip, Ct);
        var second = await admin.SetAsync(3, actor, "smokeadmin", "ván sau", Ip, Ct);

        Assert.Equal(2, first!.Result);
        Assert.Equal(3, second!.Result);
        Assert.Equal(("admin:smokeadmin", "ván sau"), (second.CreatedBy, second.Note));
        Assert.Equivalent(second, await admin.PendingAsync(Ct));
        Assert.Equal("1,3", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY status) FROM game.tamhoa_result_override"));
        Assert.Equal(3, await db.ScalarAsync<short>("SELECT result FROM game.tamhoa_result_override WHERE status = 1"));

        Assert.True(await admin.ClearAsync(actor, Ip, Ct));
        Assert.False(await admin.ClearAsync(actor, Ip, Ct));
        Assert.Null(await admin.PendingAsync(Ct));
        Assert.Equal(
            "tamhoa.result.clear,tamhoa.result.set,tamhoa.result.set",
            await db.ScalarAsync<string>("SELECT string_agg(action, ',' ORDER BY action) FROM audit.event WHERE target = 'game:602'"));
        Assert.Equal(
            """{"result": 3}""",
            await db.ScalarAsync<string>("SELECT detail::text FROM audit.event WHERE action = 'tamhoa.result.set' ORDER BY id DESC LIMIT 1"));
    }

    [Fact]
    public async Task A_set_is_refused_and_audited_while_public_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var signUpOpen = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "true" }).Build();
        var admin = new TamHoaResultAdmin(backoffice, signUpOpen);
        var actor = await InsertAdminAsync(db);

        Assert.Null(await admin.SetAsync(2, actor, "smokeadmin", null, Ip, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.tamhoa_result_override"));
        Assert.Equal(
            """{"reason": "sign_up_open", "result": 2}""",
            await db.ScalarAsync<string>("SELECT detail::text FROM audit.event WHERE action = 'tamhoa.result.set.refused' AND target = 'game:602'"));
    }

    /// <summary>A gate is 1 Ngô, 2 Thục or 3 Ngụy: 0, 4 and −1 are none.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(-1)]
    public async Task Anything_but_a_gate_is_refused_and_nothing_written(int result)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new TamHoaResultAdmin(backoffice, TamHoaWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        Assert.False(TamHoaResultAdmin.IsSettable(result));
        Assert.False(TamHoaResultAdmin.IsSettable(null));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => admin.SetAsync(result, actor, "smokeadmin", null, Ip, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => admin.PreviewAsync(result, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.tamhoa_result_override"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event"));
    }

    /// <summary>
    /// The admin's ask (V792) as the backoffice over the round taking bets: gate 4 and gate 0 refused; refused while a set result waits (it
    /// comes first, §8.3), written once it is cleared, a second refused; the board shows the ask; the round's close lays the four coins of the
    /// ask's gate, marked as the jackpot's, and shares the pool with its bettor; no round taking bets for one more second refuses.
    /// </summary>
    [Fact]
    public async Task The_admins_jackpot_ask_is_laid_by_the_rounds_close_and_refused_when_it_cannot_be()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.JackpotOn);
        var admin = new TamHoaResultAdmin(backoffice, TamHoaWorld.JackpotOn);
        var actor = await InsertAdminAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (3, 10_000));
        static string Refused(int gate) => $"SELECT game.admin_ask_tamhoa_jackpot($1, {gate}::smallint, 'admin:owner', NULL) ->> 'refused'";

        Assert.Equal("gate", await ScalarAsync<string>(backoffice, Refused(4)));
        Assert.Equal("gate", await ScalarAsync<string>(backoffice, Refused(0)));
        Assert.NotNull(await admin.SetAsync(2, actor, "smokeadmin", null, Ip, Ct));
        Assert.Equal("forced", await ScalarAsync<string>(backoffice, Refused(3)));
        Assert.True(await admin.ClearAsync(actor, Ip, Ct));

        var asked = JsonNode.Parse((await ScalarAsync<string>(backoffice, "SELECT game.admin_ask_tamhoa_jackpot($1, 3::smallint, 'admin:owner', 'thử')::text"))!)!;
        Assert.Equal(round.Counter, (long)asked["gn"]!);
        Assert.Equal("standing", await ScalarAsync<string>(backoffice, Refused(1)));
        var ask = Assert.Single((await BoardAsync(admin))["jackpot"]!["asks"]!.AsArray())!;
        Assert.Equal(((long)asked["id"]!, 3, 1, "thử"), ((long)ask["id"]!, (int)ask["gate"]!, (int)ask["status"]!, (string)ask["note"]!));

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.True(close.Popped);
        Assert.Equal(((int?)3, (ResultSource?)ResultSource.Jackpot), (close.Result, close.Source));
        var popped = await BoardAsync(admin);
        Assert.Equal((3, (int)ResultSource.Jackpot), ((int)popped["round"]!["result"]!, (int)popped["round"]!["source"]!));
        Assert.Equal([3, 3, 3, 3], popped["round"]!["reels"]!.AsArray().Select(reel => (int)reel!));
        Assert.Equal(2, (int)popped["jackpot"]!["asks"]!.AsArray()[0]!["status"]!);

        // The next round, a second from its close: no round takes an ask.
        await world.SettleAsync(lease, round.Id, Ct);
        await world.PastEndAsync(round.Id, Ct);
        var next = await world.OpenAsync(lease, Ct);
        await world.ShiftAsync(next.Id, TimeSpan.FromMilliseconds(9_500), Ct);
        Assert.Equal("closed", await ScalarAsync<string>(backoffice, Refused(3)));
    }

    /// <summary>
    /// A close that comes while the admin's ask is in flight — its transaction still open — waits for it, seen waiting on a lock, then reads
    /// the ask and pops: the round, which the ask holds FOR SHARE, and the pool, which the ask's pop holds by its key (as Bát Môn's).
    /// </summary>
    [Fact]
    public async Task A_close_waits_for_the_admins_ask_in_flight_then_pops()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (3, 10_000));

        await using var connection = await backoffice.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var ask = new NpgsqlCommand($"SELECT game.admin_ask_tamhoa_jackpot({TamHoaWorld.GameId}::smallint, 3::smallint, 'admin:owner', NULL) ->> 'id'", connection, transaction))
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
        Assert.Equal(((int?)3, (ResultSource?)ResultSource.Jackpot), (close.Result, close.Source));
        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT status FROM game.jackpot_pop WHERE round_id = {round.Id}"));
    }

    /// <summary>
    /// The admin's ask holds the round FOR SHARE: an ask that comes while a close is in flight waits for it, then finds the round closed and
    /// is refused. The close here is its locks and its transition, written as the owner in a transaction left open: the round FOR UPDATE and
    /// closed on its draw, the pool FOR UPDATE. Without the lock the ask reads the round still open, waits for the pool alone (its pop's key),
    /// and once the close has committed writes an ask for a round already closed — one no close will ever decide.
    /// </summary>
    [Fact]
    public async Task An_admins_ask_that_comes_while_a_close_is_in_flight_waits_for_it_and_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (3, 10_000));

        await using var owner = await db.Admin.OpenConnectionAsync(Ct);
        await using var closing = await owner.BeginTransactionAsync(Ct);
        await using (var close = new NpgsqlCommand(
            $"""
            SELECT 1 FROM game.tamhoa_round WHERE id = {round.Id} FOR UPDATE;
            UPDATE game.tamhoa_round
               SET status = 2, closed_at = clock_timestamp(), result = drawn, result_source = {(short)ResultSource.Drawn}, reels = ARRAY[1, 2, 3, 4]::smallint[]
             WHERE id = {round.Id};
            SELECT 1 FROM game.jackpot_pool WHERE game_id = {TamHoaWorld.GameId} FOR UPDATE;
            """,
            owner,
            closing))
        {
            await close.ExecuteNonQueryAsync(Ct);
        }

        var asking = ScalarAsync<string>(backoffice, "SELECT game.admin_ask_tamhoa_jackpot($1, 3::smallint, 'admin:owner', NULL)::text");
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
    /// The worker's jackpot-pop for 602 (docs/VAN-HANH.md "Hũ") over Tam Hoa's asker: off, exit 3 saying why, nothing asked; on, gate 4 exits
    /// 4 with the gates, and a gate is asked — undecided within a short wait (exit 6), the ask standing for the round's close.
    /// </summary>
    [Fact]
    public async Task The_workers_pop_of_602_is_refused_while_off_and_asks_a_gate_while_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct, TamHoaWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);

        var (code, line, _) = await RunPopAsync(db, TamHoaWorld.SignUpClosed, ["602", "--gate", "3", "--by", "owner"]);
        Assert.Equal((JackpotCommands.NoJackpot, """{"ok":false,"game":602,"off":"Jackpot:Games:602:Enabled is not true"}"""), (code, line));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));

        (code, _, var errors) = await RunPopAsync(db, TamHoaWorld.JackpotOn, ["602", "--gate", "4", "--by", "owner"]);
        Assert.Equal((JackpotCommands.CouldNotRun, "jackpot-pop: game 602 has gates 0 to 3"), (code, errors.TrimEnd()));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));

        (code, _, _) = await RunPopAsync(db, TamHoaWorld.JackpotOn, ["602", "--gate", "3", "--by", "owner"], TimeSpan.FromSeconds(1));
        Assert.Equal(JackpotCommands.Undecided, code);
        Assert.Equal($"{round.Id}:3", await db.ScalarAsync<string>("SELECT round_id || ':' || gate FROM game.jackpot_pop WHERE status = 1"));
    }

    /// <summary>
    /// The admin host never reads Tam Hoa's rounds or bets itself — only through the board's definer function, which the game's own role may
    /// not run —, never marks a set applied (only the game host's close does), and asks a pop only through its own ask function. 🔴 Neither
    /// window's role may read the result drawn at a round's open or its key (contract §7): a board edited to read them is refused by the
    /// database, whatever the edit.
    /// </summary>
    [Fact]
    public async Task The_admin_host_reads_the_game_only_through_the_board_and_never_the_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new TamHoaResultAdmin(backoffice, TamHoaWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        foreach (var table in new[] { "game.tamhoa_round", "game.tamhoa_round_player", "game.tamhoa_bet" })
        {
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_table_privilege('backoffice_app', '{table}', 'SELECT')"), table);
        }

        foreach (var (function, owner) in new[] { ("game.tamhoa_admin_table(smallint, bigint)", "admin_board_reader"), ("game.admin_ask_tamhoa_jackpot(smallint, smallint, text, text)", "jackpot_asker") })
        {
            Assert.True(await db.ScalarAsync<bool>($"SELECT has_function_privilege('backoffice_app', '{function}', 'EXECUTE')"), function);
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_function_privilege('platform_app', '{function}', 'EXECUTE')"), function);
            Assert.Equal(owner, await db.ScalarAsync<string>($"SELECT pg_get_userbyid(proowner) FROM pg_proc WHERE oid = '{function}'::regprocedure"));
        }

        // 🔴 The draw and the key, to no window's role and not to the admin host; and the board's role reads the round's other columns (the
        // check sees the grants, not an empty list).
        foreach (var role in new[] { "admin_board_reader", "jackpot_asker", "backoffice_app" })
        {
            foreach (var column in new[] { "drawn", "result_key" })
            {
                Assert.False(await db.ScalarAsync<bool>($"SELECT has_column_privilege('{role}', 'game.tamhoa_round', '{column}', 'SELECT')"), $"{role} {column}");
            }
        }

        Assert.True(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.tamhoa_round', 'result', 'SELECT')"));

        // Nothing of a bet the board does not show: its request id and the login it came on.
        Assert.False(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.tamhoa_bet', 'request_id', 'SELECT')"));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.tamhoa_bet', 'login_id', 'SELECT')"));

        Assert.NotNull(await admin.SetAsync(2, actor, "smokeadmin", null, Ip, Ct));
        await using var command = backoffice.CreateCommand("UPDATE game.tamhoa_result_override SET status = 2, applied_round_id = 1, applied_at = now()");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);

        // A game with no round: an empty board, and a gate leaves nothing.
        var board = await BoardAsync(admin);
        Assert.Null(board["round"]);
        Assert.Empty(board["gates"]!.AsArray());
        Assert.Empty(board["bettors"]!.AsArray());
        var preview = await admin.PreviewAsync(2, Ct);
        Assert.Equal((0L, 0L, 0L), (preview.Staked, preview.Returned, preview.HouseNet));
    }

    /// <summary>The table's guests as a game host tells them (V975): 210 of them, seven with 900,000 on gate 2 in <paramref name="roundId"/>.</summary>
    private static async Task TellGuestsAsync(TestDatabase db, long roundId)
    {
        await using var tell = db.Admin.CreateCommand(
            """
            INSERT INTO game.virtual_table_shown (game_id, room, round_id, people, gates, told_at)
            VALUES (602, '', $1, 210, '[{"gate": 2, "stake": 900000, "people": 7}]', now())
            ON CONFLICT (game_id, room) DO UPDATE SET round_id = EXCLUDED.round_id
            """);
        tell.Parameters.AddWithValue(roundId);
        await tell.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<JsonNode> BoardAsync(TamHoaResultAdmin admin) => JsonNode.Parse(await admin.TableAsync(null, Ct))!;

    /// <summary>🔴 The board names nothing of the draw: no "drawn", no key, anywhere in it.</summary>
    private static void AssertNoDraw(JsonNode board)
    {
        var text = board.ToJsonString();
        Assert.DoesNotContain("\"drawn\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"key\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("result_key", text, StringComparison.Ordinal);
    }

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
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = TamHoaGame.GameId });
        return (T?)await command.ExecuteScalarAsync(Ct);
    }

    // The worker's command over Tam Hoa's asker: its exit code, its one stdout line and stderr.
    private static async Task<(int Code, string Line, string Errors)> RunPopAsync(TestDatabase db, IConfiguration settings, string[] arguments, TimeSpan? wait = null)
    {
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var code = await JackpotCommands.PopAsync(
            settings, new JackpotStore(db.App), [new TamHoaJackpotAsker(db.App)], arguments, output, errors, wait ?? TimeSpan.FromSeconds(30), TimeProvider.System, Ct);
        return (code, output.ToString().TrimEnd('\r', '\n'), errors.ToString());
    }

    private static async Task<long> InsertAdminAsync(TestDatabase db)
    {
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForTamHoaTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
            RETURNING id
            """);
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }
}
