using System.Net;
using System.Text.Json.Nodes;
using Games.Keno.TwentyOfEighty;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Keno.TwentyOfEighty;

/// <summary>
/// Keno 2415's chỉnh cầu (game.keno_twenty_of_eighty_admin_table, V691, and <see cref="KenoTwentyOfEightyResultAdmin"/>) as backoffice_app over rounds
/// played through the real store on a real PostgreSQL: 🔴 a round's balls only once its bets are closed; the money per gate and the real bettors; a set
/// laid by the next close; what twenty balls would leave the house, by the rules themselves on the same money; a set behind the lab gate, replaced,
/// cleared, every one audited; the admin host reading the game only through its board and never marking a set applied.
/// </summary>
public sealed class KenoTwentyOfEightyAdminTests(PostgresFixture fixture)
{
    private const long Funds = 100_000_000;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.7");

    /// <summary>The top twenty balls, given falling: total 1,410 — Tài, no ball of 1..40.</summary>
    private static readonly int[] Top = [.. Enumerable.Range(61, 20).Reverse()];

    /// <summary>The first twenty balls: total 210 — Xỉu.</summary>
    private static readonly int[] Bottom = [.. Enumerable.Range(1, 20)];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_board_shows_a_rounds_balls_only_once_its_bets_are_closed_and_the_set_the_close_laid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct, KenoTwentyOfEightyWorld.SignUpClosed);
        var admin = new KenoTwentyOfEightyResultAdmin(backoffice, KenoTwentyOfEightyWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, first, TwentyOfEightyBetType.Big, 3_000, Ct);
        await world.TakeAsync(round.Id, first, TwentyOfEightyBetType.Water, 1_000, Ct);
        await world.TakeAsync(round.Id, second, TwentyOfEightyBetType.Big, 2_000, Ct);
        Assert.NotNull(await admin.SetAsync(Top, actor, "smokeadmin", null, Ip, Ct));

        var open = await BoardAsync(admin);
        Assert.Equal((round.Counter, 1), ((long)open["round"]!["counter"]!, (int)open["round"]!["status"]!));
        Assert.Null(open["round"]!["balls"]);
        Assert.Null(open["round"]!["houseNet"]);
        Assert.Equal(2L, (long)open["round"]!["players"]!);
        Assert.Equal("big:192:192:5000:2,water:247:247:1000:1", Gates(open));
        Assert.Equal(
            $"{first.Id}:4000:big=3000|water=1000,{second.Id}:2000:big=2000",
            string.Join(',', open["bettors"]!.AsArray().Select(b =>
                $"{(long)b!["id"]!}:{(long)b["stake"]!}:{string.Join('|', b["gates"]!.AsArray().Select(g => $"{(string)g!["wire"]!}={(long)g["stake"]!}"))}")));
        Assert.Equal(Funds - 4_000, (long)open["bettors"]!.AsArray()[0]!["balance"]!);
        Assert.Equal(Top.Order(), open["pending"]!["balls"]!.AsArray().Select(ball => (int)ball!));
        Assert.Empty(open["history"]!.AsArray());

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(KenoTwentyOfEightyLever.SetResult, close.Lever);
        var closed = await BoardAsync(admin);
        var drawn = closed["round"]!["balls"]!.AsArray().Select(ball => (int)ball!).ToArray();
        Assert.Equal(Top.Order(), drawn.Order());
        Assert.True((bool)closed["round"]!["steered"]!);
        Assert.Null(closed["pending"]);
        // What the balls leave the house, by the rules on the round's money: Tài 5,000 × 1.92 back; Thuỷ lost.
        Assert.Equal((1_410, 0, 6_000L - 9_600L), ((int)closed["round"]!["total"]!, (int)closed["round"]!["lowCount"]!, (long)closed["round"]!["houseNet"]!));
        Assert.Contains("big", closed["round"]!["wins"]!.AsArray().Select(win => (string)win!));

        await world.SettleAsync(lease, round.Id, Ct);
        var settled = await BoardAsync(admin);
        Assert.Equal(5_760L, (long)settled["bettors"]!.AsArray()[0]!["returned"]!);
        var line = Assert.Single(settled["history"]!.AsArray())!;
        Assert.Equal((round.Counter, true, 1_410), ((long)line["counter"]!, (bool)line["steered"]!, (int)line["total"]!));
        Assert.Equal(drawn, line["balls"]!.AsArray().Select(ball => (int)ball!));
        Assert.Equal(6, line["wins"]!.AsArray().Count);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.keno_twenty_of_eighty_result_override WHERE status = 2"));
    }

    /// <summary>
    /// What the page weighs a set by: the round's money settled on the twenty balls by TwentyOfEightyRules itself — a gate's stake beyond what one bet
    /// takes (two players' 30,000 K on Tài) included —, and the house's best of the fair draws, at least what the set leaves it.
    /// </summary>
    [Fact]
    public async Task Twenty_balls_are_weighed_by_the_rules_on_the_rounds_money_and_the_best_draw_keeps_the_most()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct, KenoTwentyOfEightyWorld.SignUpClosed);
        var admin = new KenoTwentyOfEightyResultAdmin(backoffice, KenoTwentyOfEightyWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, first, TwentyOfEightyBetType.Big, 30_000_000, Ct);
        await world.TakeAsync(round.Id, second, TwentyOfEightyBetType.Big, 30_000_000, Ct);
        await world.TakeAsync(round.Id, second, TwentyOfEightyBetType.Small, 7_000, Ct);

        var top = await admin.PreviewAsync(Top, Ct);
        var bottom = await admin.PreviewAsync(Bottom, Ct);

        TwentyOfEightyPlacedBet[] bets =
        [
            new(first.Id, TwentyOfEightyBetType.Big, 30_000_000, 192),
            new(second.Id, TwentyOfEightyBetType.Big, 30_000_000, 192),
            new(second.Id, TwentyOfEightyBetType.Small, 7_000, 192),
        ];
        var expected = TwentyOfEightyRules.Settle(TwentyOfEightyDraw.FromOrder(Top), bets);
        Assert.Equal((1_410, 0, 60_007_000L, 115_200_000L), (top.Total, top.LowCount, top.Staked, top.Returned));
        Assert.Equal(expected.HouseNet, top.HouseNet);
        Assert.Equal(Top.Order(), top.Balls);
        Assert.Contains("big", top.Wins);
        Assert.DoesNotContain("small", top.Wins);
        Assert.Equal((210, 20, 13_440L), (bottom.Total, bottom.LowCount, bottom.Returned));

        var best = await admin.BestForTheHouseAsync(new TwentyOfEightyCryptoRandomSource(), Ct);
        Assert.Equal(20, best.Balls.Distinct().Count());
        Assert.Equal(best.HouseNet, (await admin.PreviewAsync(best.Balls, Ct)).HouseNet);
        Assert.True(best.HouseNet >= top.HouseNet);
    }

    [Fact]
    public async Task A_set_replaces_the_one_that_waits_and_a_clear_cancels_it_all_audited()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new KenoTwentyOfEightyResultAdmin(backoffice, KenoTwentyOfEightyWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        var first = await admin.SetAsync(Top, actor, "smokeadmin", null, Ip, Ct);
        var second = await admin.SetAsync(Bottom, actor, "smokeadmin", "ván sau", Ip, Ct);

        // Kept rising, whatever order they came in.
        Assert.Equal(Top.Order(), first!.Balls);
        Assert.Equal(Bottom, second!.Balls);
        Assert.Equal(((short)1, "admin:smokeadmin", "ván sau"), (second.TableId, second.CreatedBy, second.Note));
        Assert.Equivalent(second, await admin.PendingAsync(Ct));
        Assert.Equal("1,3", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY status) FROM game.keno_twenty_of_eighty_result_override"));

        Assert.True(await admin.ClearAsync(actor, Ip, Ct));
        Assert.False(await admin.ClearAsync(actor, Ip, Ct));
        Assert.Null(await admin.PendingAsync(Ct));
        Assert.Equal(
            "keno.result.clear,keno.result.set,keno.result.set",
            await db.ScalarAsync<string>("SELECT string_agg(action, ',' ORDER BY action) FROM audit.event WHERE target = 'game:2415'"));
        Assert.Equal(
            """{"balls": [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20], "table": 1}""",
            await db.ScalarAsync<string>("SELECT detail::text FROM audit.event WHERE action = 'keno.result.set' ORDER BY id DESC LIMIT 1"));
    }

    [Fact]
    public async Task A_set_is_refused_and_audited_while_public_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var signUpOpen = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "true" }).Build();
        var admin = new KenoTwentyOfEightyResultAdmin(backoffice, signUpOpen);
        var actor = await InsertAdminAsync(db);

        Assert.Null(await admin.SetAsync(Top, actor, "smokeadmin", null, Ip, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.keno_twenty_of_eighty_result_override"));
        Assert.Equal(
            """{"balls": [61, 62, 63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79, 80], "table": 1, "reason": "sign_up_open"}""",
            await db.ScalarAsync<string>("SELECT detail::text FROM audit.event WHERE action = 'keno.result.set.refused' AND target = 'game:2415'"));
    }

    [Theory]
    [InlineData(19, 1)]
    [InlineData(21, 1)]
    [InlineData(20, 0)]
    [InlineData(20, 62)]
    public async Task Anything_but_twenty_different_balls_of_1_to_80_is_refused_and_nothing_written(int count, int first)
    {
        // count balls from first: from 0 a ball 0, from 62 a ball 81. And every case also tries twenty balls with one of them twice.
        var balls = Enumerable.Range(first, count).ToArray();
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new KenoTwentyOfEightyResultAdmin(backoffice, KenoTwentyOfEightyWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);
        int[] repeated = [.. Bottom[..19], 1];

        foreach (var wrong in new[] { balls, repeated })
        {
            Assert.False(KenoTwentyOfEightyResultAdmin.IsTwenty(wrong));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => admin.SetAsync(wrong, actor, "smokeadmin", null, Ip, Ct));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => admin.PreviewAsync(wrong, Ct));
        }

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.keno_twenty_of_eighty_result_override"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event"));
    }

    /// <summary>
    /// The admin host never reads Keno 2415's rounds or bets itself — only through the board's definer function, which the game's own role may not
    /// run —, and never marks a set applied: only the game host's close does.
    /// </summary>
    [Fact]
    public async Task The_admin_host_reads_the_game_only_through_the_board_and_cannot_mark_a_set_applied()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new KenoTwentyOfEightyResultAdmin(backoffice, KenoTwentyOfEightyWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        foreach (var table in new[] { "game.keno_twenty_of_eighty_round", "game.keno_twenty_of_eighty_round_player", "game.keno_twenty_of_eighty_bet" })
        {
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_table_privilege('backoffice_app', '{table}', 'SELECT')"), table);
        }

        const string Board = "game.keno_twenty_of_eighty_admin_table(smallint, smallint)";
        Assert.True(await db.ScalarAsync<bool>($"SELECT has_function_privilege('backoffice_app', '{Board}', 'EXECUTE')"));
        Assert.False(await db.ScalarAsync<bool>($"SELECT has_function_privilege('platform_app', '{Board}', 'EXECUTE')"));
        Assert.Equal("admin_board_reader", await db.ScalarAsync<string>($"SELECT pg_get_userbyid(proowner) FROM pg_proc WHERE oid = '{Board}'::regprocedure"));
        // Nothing of a bet the board does not show: its request id and the login it came on.
        Assert.False(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.keno_twenty_of_eighty_bet', 'request_id', 'SELECT')"));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.keno_twenty_of_eighty_bet', 'login_id', 'SELECT')"));

        Assert.NotNull(await admin.SetAsync(Top, actor, "smokeadmin", null, Ip, Ct));
        await using var command = backoffice.CreateCommand(
            "UPDATE game.keno_twenty_of_eighty_result_override SET status = 2, applied_round_id = 1, applied_at = now()");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);

        // A game with no round: an empty board, and twenty balls leave nothing.
        var board = await BoardAsync(admin);
        Assert.Null(board["round"]);
        Assert.Empty(board["gates"]!.AsArray());
        Assert.Empty(board["bettors"]!.AsArray());
        Assert.Equal((0L, 0L, 0L), ((await admin.PreviewAsync(Bottom, Ct)).Staked, (await admin.PreviewAsync(Bottom, Ct)).Returned, (await admin.PreviewAsync(Bottom, Ct)).HouseNet));
    }

    private static async Task<JsonNode> BoardAsync(KenoTwentyOfEightyResultAdmin admin) => JsonNode.Parse(await admin.TableAsync(Ct))!;

    /// <summary>The board's gates: wire, rate taken, paytable now, stake, players.</summary>
    private static string Gates(JsonNode board) =>
        string.Join(',', board["gates"]!.AsArray().Select(g =>
            $"{(string)g!["wire"]!}:{(int)g["rate"]!}:{(int)g["paytable"]!}:{(long)g["stake"]!}:{(long)g["players"]!}"));

    private static async Task<long> InsertAdminAsync(TestDatabase db)
    {
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForKenoTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
            RETURNING id
            """);
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }
}
