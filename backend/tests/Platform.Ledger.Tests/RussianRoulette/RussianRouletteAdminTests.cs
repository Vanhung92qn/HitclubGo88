using System.Net;
using System.Text.Json.Nodes;
using Games.RussianRoulette;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.RussianRoulette;

/// <summary>
/// Cò Quay Nga's chỉnh cầu (game.russianroulette_admin_table and game.admin_ask_russianroulette_jackpot, V932, and
/// <see cref="RussianRouletteResultAdmin"/>) as backoffice_app over rounds played through the real store on a real PostgreSQL — a copy of
/// Tam Hoa's (TamHoaAdminTests): 🔴 a round's outcome, its source and its reels only once its bets are closed, and never the outcome
/// drawn at its open or its key, whatever the board is made to read; the real money per gate and the real bettors; a set laid by the next
/// close and marked; what each of the twelve outcomes would leave the house, by the game's rules; a set behind the lab gate, replaced,
/// cleared, every one audited; the admin's jackpot ask on a chamber laid by the round's close; the admin host reading the game only through
/// its two windows.
/// </summary>
public sealed class RussianRouletteAdminTests(PostgresFixture fixture)
{
    private const long Funds = 300_000_000;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.11");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Green fires first and chamber 2 is live, so green is left standing (the even chambers spare the starter): the 5,000 on green pay 2,
    /// the 1,000 on chamber 3 nothing. The round took 6,000 and gave back 10,000.
    /// </summary>
    [Fact]
    public async Task The_board_shows_a_rounds_outcome_only_once_its_bets_are_closed_and_the_set_the_close_laid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await RussianRouletteWorld.CreateAsync(db, Ct, RussianRouletteWorld.SignUpClosed);
        var admin = new RussianRouletteResultAdmin(backoffice, RussianRouletteWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, first, Ct, (Entries.Green, 3_000), (3, 1_000));
        await world.TakeAsync(round.Id, second, Ct, (Entries.Green, 2_000));
        Assert.NotNull(await admin.SetAsync(Entries.Green, 2, actor, "smokeadmin", null, Ip, Ct));

        var open = await BoardAsync(admin);
        Assert.Equal((round.Counter, 1), ((long)open["round"]!["counter"]!, (int)open["round"]!["status"]!));
        Assert.Null(open["round"]!["starter"]);
        Assert.Null(open["round"]!["winner"]);
        Assert.Null(open["round"]!["chamber"]);
        Assert.Null(open["round"]!["source"]);
        Assert.Null(open["round"]!["reels"]);
        Assert.Null(open["round"]!["houseNet"]);
        Assert.Equal(2L, (long)open["round"]!["players"]!);
        Assert.Equal("3:1000:1,10:5000:2", Gates(open));
        Assert.Equal($"{first.Id}:4000:3=1000|10=3000,{second.Id}:2000:10=2000", Bettors(open));
        Assert.Equal(Funds - 4_000, (long)open["bettors"]!.AsArray()[0]!["balance"]!);
        // The pending set names the gunman the rules leave standing, never asked for: green fires first, chamber 2, green lives.
        Assert.Equal(
            (Entries.Green, 2, Entries.Green),
            ((int)open["pending"]!["starter"]!, (int)open["pending"]!["chamber"]!, (int)open["pending"]!["winner"]!));
        Assert.Empty(open["history"]!.AsArray());
        Assert.Equal((50_000_000L, 100), ((long)open["jackpot"]!["amount"]!, (int)open["jackpot"]!["contributionBps"]!));
        // 🔴 Nothing of the draw: not under any name the board has.
        AssertNoDraw(open);

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal((Entries.Green, 2, ResultSource.AdminSet), (close.Outcome!.Starter, close.Outcome.Chamber, close.Source!.Value));
        var closed = await BoardAsync(admin);
        Assert.Equal(
            (Entries.Green, Entries.Green, 2, (int)ResultSource.AdminSet),
            ((int)closed["round"]!["starter"]!, (int)closed["round"]!["winner"]!, (int)closed["round"]!["chamber"]!, (int)closed["round"]!["source"]!));
        Assert.Equal(3, closed["round"]!["reels"]!.AsArray().Count);
        Assert.Null(closed["pending"]);
        // Green holds 5,000: 10,000 back, the stake in it. What the house keeps: 6,000 less 10,000.
        Assert.Equal(
            (6_000L, 10_000L, -4_000L),
            ((long)closed["round"]!["staked"]!, (long)closed["round"]!["paid"]!, (long)closed["round"]!["houseNet"]!));
        AssertNoDraw(closed);

        await world.SettleAsync(lease, round.Id, Ct);
        var settled = await BoardAsync(admin);
        Assert.Equal(6_000L, (long)settled["bettors"]!.AsArray()[0]!["returned"]!);
        var line = Assert.Single(settled["history"]!.AsArray())!;
        Assert.Equal(
            (round.Counter, Entries.Green, Entries.Green, 2, (int)ResultSource.AdminSet, 2L, 6_000L, 10_000L),
            ((long)line["counter"]!, (int)line["starter"]!, (int)line["winner"]!, (int)line["chamber"]!, (int)line["source"]!,
             (long)line["players"]!, (long)line["stake"]!, (long)line["returned"]!));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.russianroulette_result_override WHERE status = 2"));
        AssertNoDraw(settled);

        // A round of the history by its number: the same round, and a number no round has is no round.
        Assert.Equal(round.Counter, (long)JsonNode.Parse(await admin.TableAsync(round.Counter, Ct))!["round"]!["counter"]!);
        Assert.Null(JsonNode.Parse(await admin.TableAsync(round.Counter + 1, Ct))!["round"]);
    }

    /// <summary>
    /// What the page weighs an outcome by, the round's money settled under it: two players' 150,000,000 on green (over what one player may
    /// stake on a gate, cut by the page into bets the rules take), 1,000 on chamber 3, 7,000 on chamber 5 — worked out here by hand from the
    /// paytable (a gunman 2, a chamber 6, the stake in both), and equal to the rules' settlement of the real bets. The board's twelve cells
    /// say the same.
    /// </summary>
    [Fact]
    public async Task Each_outcome_is_weighed_on_the_rounds_money_by_the_games_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await RussianRouletteWorld.CreateAsync(db, Ct, RussianRouletteWorld.SignUpClosed);
        var admin = new RussianRouletteResultAdmin(backoffice, RussianRouletteWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, first, Ct, (Entries.Green, 100_000_000), (3, 1_000));
        await world.TakeAsync(round.Id, second, Ct, (Entries.Green, 50_000_000), (5, 7_000));
        PlacedBet[] bets =
        [
            new(first.Id, Entries.Green, 100_000_000), new(first.Id, 3, 1_000),
            new(second.Id, Entries.Green, 50_000_000), new(second.Id, 5, 7_000),
        ];
        const long Staked = 150_008_000;

        // Green first and chamber 2: green lives, 300,000,000 out. Green first and chamber 3: red lives (an odd chamber takes the starter),
        // only chamber 3's 1,000 pays 6,000. Red first and chamber 5: green lives and chamber 5 pays. Red first and chamber 4: red lives,
        // nobody holds red or chamber 4.
        foreach (var (starter, chamber, returned) in new[]
                 {
                     (Entries.Green, 2, 300_000_000L),
                     (Entries.Green, 3, 6_000L),
                     (Entries.Red, 5, 300_042_000L),
                     (Entries.Red, 4, 0L),
                 })
        {
            var preview = await admin.PreviewAsync(starter, chamber, Ct);
            var outcome = Outcome.Of(starter, chamber);
            Assert.Equal(
                (starter, outcome.Winner, chamber, Staked, returned, Staked - returned),
                (preview.Starter, preview.Winner, preview.Chamber, preview.Staked, preview.Returned, preview.HouseNet));
            var rules = RoundRules.Settle(outcome, bets);
            Assert.Equal((rules.Paid, rules.HouseNet), (preview.Returned, preview.HouseNet));
        }

        // The board's own grid: the twelve outcomes in the rules' order, each the rules' own house net.
        var cells = (await BoardAsync(admin))["houseIf"]!.AsArray();
        Assert.Equal(Outcome.Count, cells.Count);
        foreach (var (outcome, cell) in Outcome.All.Zip(cells))
        {
            Assert.Equal(
                (outcome.Starter, outcome.Winner, outcome.Chamber, RoundRules.Settle(outcome, bets).HouseNet),
                ((int)cell!["starter"]!, (int)cell["winner"]!, (int)cell["chamber"]!, (long)cell["houseNet"]!));
        }
    }

    [Fact]
    public async Task A_set_replaces_the_one_that_waits_and_a_clear_cancels_it_all_audited()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new RussianRouletteResultAdmin(backoffice, RussianRouletteWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        var first = await admin.SetAsync(Entries.Green, 2, actor, "smokeadmin", null, Ip, Ct);
        var second = await admin.SetAsync(Entries.Red, 3, actor, "smokeadmin", "ván sau", Ip, Ct);

        Assert.Equal((Entries.Green, Entries.Green, 2), (first!.Starter, first.Winner, first.Chamber));
        // Red fires first and chamber 3 is live: an odd chamber takes whoever fired first, so green is left standing.
        Assert.Equal((Entries.Red, Entries.Green, 3), (second!.Starter, second.Winner, second.Chamber));
        Assert.Equal(("admin:smokeadmin", "ván sau"), (second.CreatedBy, second.Note));
        Assert.Equivalent(second, await admin.PendingAsync(Ct));
        Assert.Equal("1,3", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY status) FROM game.russianroulette_result_override"));
        Assert.Equal("11/3", await db.ScalarAsync<string>("SELECT starter || '/' || chamber FROM game.russianroulette_result_override WHERE status = 1"));

        Assert.True(await admin.ClearAsync(actor, Ip, Ct));
        Assert.False(await admin.ClearAsync(actor, Ip, Ct));
        Assert.Null(await admin.PendingAsync(Ct));
        Assert.Equal(
            "russianroulette.result.clear,russianroulette.result.set,russianroulette.result.set",
            await db.ScalarAsync<string>("SELECT string_agg(action, ',' ORDER BY action) FROM audit.event WHERE target = 'game:611'"));
        Assert.Equal(
            """{"chamber": 3, "starter": 11}""",
            await db.ScalarAsync<string>("SELECT detail::text FROM audit.event WHERE action = 'russianroulette.result.set' ORDER BY id DESC LIMIT 1"));
    }

    [Fact]
    public async Task A_set_is_refused_and_audited_while_public_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var signUpOpen = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "true" }).Build();
        var admin = new RussianRouletteResultAdmin(backoffice, signUpOpen);
        var actor = await InsertAdminAsync(db);

        Assert.Null(await admin.SetAsync(Entries.Green, 2, actor, "smokeadmin", null, Ip, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.russianroulette_result_override"));
        Assert.Equal(
            """{"reason": "sign_up_open", "chamber": 2, "starter": 10}""",
            await db.ScalarAsync<string>("SELECT detail::text FROM audit.event WHERE action = 'russianroulette.result.set.refused' AND target = 'game:611'"));
    }

    /// <summary>A result is a gunman (10 green, 11 red) and a chamber 1..6: a winner's gate, a chamber out of the cylinder and 0 are none.</summary>
    [Theory]
    [InlineData(9, 2)]
    [InlineData(12, 2)]
    [InlineData(0, 2)]
    [InlineData(10, 0)]
    [InlineData(10, 7)]
    [InlineData(10, -1)]
    public async Task Anything_but_a_gunman_and_a_chamber_is_refused_and_nothing_written(int starter, int chamber)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new RussianRouletteResultAdmin(backoffice, RussianRouletteWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        Assert.False(RussianRouletteResultAdmin.IsSettable(starter, chamber));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => admin.SetAsync(starter, chamber, actor, "smokeadmin", null, Ip, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => admin.PreviewAsync(starter, chamber, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.russianroulette_result_override"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event"));
    }

    /// <summary>
    /// The admin's ask (V932) as the backoffice over the round taking bets: a chamber out of the cylinder and a GUNMAN's gate are refused
    /// (only a chamber pops); refused while a set result waits (it comes first, §8.3), written once it is cleared, a second refused; the board
    /// shows the ask; the round's close lays that chamber live, keeps the gunman the draw sent first, and shows the round's own picture on
    /// all three reels; no round taking bets for one more second refuses.
    /// </summary>
    [Fact]
    public async Task The_admins_jackpot_ask_is_laid_by_the_rounds_close_and_refused_when_it_cannot_be()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await RussianRouletteWorld.CreateAsync(db, Ct, RussianRouletteWorld.JackpotOn);
        var admin = new RussianRouletteResultAdmin(backoffice, RussianRouletteWorld.JackpotOn);
        var actor = await InsertAdminAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (3, 10_000));
        static string Refused(int gate) =>
            $"SELECT game.admin_ask_russianroulette_jackpot({RussianRouletteWorld.GameId}::smallint, {gate}::smallint, 'admin:owner', NULL) ->> 'refused'";

        Assert.Equal("gate", await ScalarAsync<string>(backoffice, Refused(0)));
        Assert.Equal("gate", await ScalarAsync<string>(backoffice, Refused(7)));
        Assert.Equal("gate", await ScalarAsync<string>(backoffice, Refused(Entries.Green)));
        Assert.Equal("gate", await ScalarAsync<string>(backoffice, Refused(Entries.Red)));
        Assert.NotNull(await admin.SetAsync(Entries.Green, 2, actor, "smokeadmin", null, Ip, Ct));
        Assert.Equal("forced", await ScalarAsync<string>(backoffice, Refused(3)));
        Assert.True(await admin.ClearAsync(actor, Ip, Ct));

        var asked = JsonNode.Parse((await ScalarAsync<string>(
            backoffice,
            $"SELECT game.admin_ask_russianroulette_jackpot({RussianRouletteWorld.GameId}::smallint, 3::smallint, 'admin:owner', 'thử')::text"))!)!;
        Assert.Equal(round.Counter, (long)asked["gn"]!);
        Assert.Equal("standing", await ScalarAsync<string>(backoffice, Refused(1)));
        var ask = Assert.Single((await BoardAsync(admin))["jackpot"]!["asks"]!.AsArray())!;
        Assert.Equal(((long)asked["id"]!, 3, 1, "thử"), ((long)ask["id"]!, (int)ask["gate"]!, (int)ask["status"]!, (string)ask["note"]!));

        var (drawn, _) = await world.CommitmentAsync(round.Id);
        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.True(close.Popped);
        Assert.Equal((drawn.Starter, 3, ResultSource.Jackpot), (close.Outcome!.Starter, close.Outcome.Chamber, close.Source!.Value));
        var popped = await BoardAsync(admin);
        Assert.Equal(
            (drawn.Starter, 3, (int)ResultSource.Jackpot),
            ((int)popped["round"]!["starter"]!, (int)popped["round"]!["chamber"]!, (int)popped["round"]!["source"]!));
        var picture = Outcome.Of(drawn.Starter, 3).JackpotSymbol;
        Assert.Equal([picture, picture, picture], popped["round"]!["reels"]!.AsArray().Select(reel => (int)reel!));
        Assert.Equal(2, (int)popped["jackpot"]!["asks"]!.AsArray()[0]!["status"]!);

        // The next round, a second from its close: no round takes an ask.
        await world.SettleAsync(lease, round.Id, Ct);
        await world.PastEndAsync(round.Id, Ct);
        var next = await world.OpenAsync(lease, Ct);
        await world.ShiftAsync(next.Id, TimeSpan.FromMilliseconds(16_500), Ct);
        Assert.Equal("closed", await ScalarAsync<string>(backoffice, Refused(3)));
    }

    /// <summary>
    /// The admin host never reads Cò Quay Nga's rounds, positions or bets itself — only through the board's definer function, which the
    /// game's own role may not run —, never marks a set applied (only the game host's close does), and asks a pop only through its own ask
    /// function. 🔴 Neither window's role may read the outcome drawn at a round's open, its key or its hash (contract §7): a board edited
    /// to read them is refused by the database, whatever the edit.
    /// </summary>
    [Fact]
    public async Task The_admin_host_reads_the_game_only_through_the_board_and_never_the_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new RussianRouletteResultAdmin(backoffice, RussianRouletteWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        foreach (var table in new[] { "game.russianroulette_round", "game.russianroulette_round_player", "game.russianroulette_bet" })
        {
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_table_privilege('backoffice_app', '{table}', 'SELECT')"), table);
        }

        foreach (var (function, owner) in new[]
                 {
                     ("game.russianroulette_admin_table(smallint, bigint)", "admin_board_reader"),
                     ("game.admin_ask_russianroulette_jackpot(smallint, smallint, text, text)", "jackpot_asker"),
                 })
        {
            Assert.True(await db.ScalarAsync<bool>($"SELECT has_function_privilege('backoffice_app', '{function}', 'EXECUTE')"), function);
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_function_privilege('platform_app', '{function}', 'EXECUTE')"), function);
            Assert.Equal(owner, await db.ScalarAsync<string>($"SELECT pg_get_userbyid(proowner) FROM pg_proc WHERE oid = '{function}'::regprocedure"));
        }

        // 🔴 The draw, the key and the hash, to no window's role and not to the admin host; and the board's role reads the round's other
        // columns (the check sees the grants, not an empty list).
        foreach (var role in new[] { "admin_board_reader", "jackpot_asker", "backoffice_app" })
        {
            foreach (var column in new[] { "drawn_starter", "drawn_chamber", "result_key", "md5" })
            {
                Assert.False(await db.ScalarAsync<bool>($"SELECT has_column_privilege('{role}', 'game.russianroulette_round', '{column}', 'SELECT')"), $"{role} {column}");
            }
        }

        Assert.True(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.russianroulette_round', 'chamber', 'SELECT')"));

        // Nothing of a bet the board does not show: its request id and the login it came on.
        Assert.False(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.russianroulette_bet', 'request_id', 'SELECT')"));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.russianroulette_bet', 'login_id', 'SELECT')"));

        Assert.NotNull(await admin.SetAsync(Entries.Green, 2, actor, "smokeadmin", null, Ip, Ct));
        await using var command = backoffice.CreateCommand("UPDATE game.russianroulette_result_override SET status = 2, applied_round_id = 1, applied_at = now()");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);

        // A game with no round: an empty board, and an outcome leaves nothing.
        var board = await BoardAsync(admin);
        Assert.Null(board["round"]);
        Assert.Empty(board["gates"]!.AsArray());
        Assert.Empty(board["bettors"]!.AsArray());
        Assert.All(board["houseIf"]!.AsArray(), cell => Assert.Equal(0L, (long)cell!["houseNet"]!));
        var preview = await admin.PreviewAsync(Entries.Green, 2, Ct);
        Assert.Equal((0L, 0L, 0L), (preview.Staked, preview.Returned, preview.HouseNet));
    }

    private static async Task<JsonNode> BoardAsync(RussianRouletteResultAdmin admin) => JsonNode.Parse(await admin.TableAsync(null, Ct))!;

    /// <summary>🔴 The board names nothing of the draw: no "drawn", no key, no hash, anywhere in it.</summary>
    private static void AssertNoDraw(JsonNode board)
    {
        var text = board.ToJsonString();
        Assert.DoesNotContain("drawn", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"key\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("result_key", text, StringComparison.Ordinal);
        Assert.DoesNotContain("md5", text, StringComparison.Ordinal);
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
        return (T?)await command.ExecuteScalarAsync(Ct);
    }

    private static async Task<long> InsertAdminAsync(TestDatabase db)
    {
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForRouletteTests==', decode(repeat('00', 40), 'hex'), 1)
            RETURNING id
            """);
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }
}
