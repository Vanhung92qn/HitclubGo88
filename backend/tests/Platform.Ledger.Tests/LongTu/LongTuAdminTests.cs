using System.Net;
using System.Text.Json.Nodes;
using Games.LongTu;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.LongTu;

/// <summary>
/// Long Tu's chỉnh cầu (game.longtu_admin_table, V941, and <see cref="LongTuResultAdmin"/>) as backoffice_app over rounds played through
/// the real store on a real PostgreSQL — Tam Hoa's tests (TamHoaAdminTests) for a game whose cards are half public:
/// 🔴 the board hands over the cards TURNED OVER, one a side more each turn, and never the fourth — the one a lever may still swap — nor
/// the round's key; the six quotes, the real money on each cell and the real bettors; what each result would leave the house and which of
/// them a lever can still reach, both by the game's own rules; a set laid by the next close and marked; a set behind the lab gate,
/// replaced, cleared, every one audited; the admin host reading the game through its one window alone.
/// </summary>
public sealed class LongTuAdminTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A round taking bets: one card a side at the first turn and one more each turn after, never the fourth. The quotes are the ones its
    /// open published, the money on a cell is its bettors', and what a result would leave the house is the rules' on that money.
    /// </summary>
    [Fact]
    public async Task The_board_shows_the_cards_turned_over_the_quotes_and_the_money_and_never_the_card_to_come()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await LongTuWorld.CreateAsync(db, Ct, LongTuWorld.SignUpClosed);
        var admin = new LongTuResultAdmin(backoffice, LongTuWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var (drawnBlue, drawnRed) = await world.CommitmentAsync(round.Id);
        var key = await world.KeyAsync(round.Id);

        // Turn by turn: one card a side more, and the fourth of neither.
        foreach (var turn in new[] { 0, 1, 2 })
        {
            await world.MoveToAsync(round.Id, LongTuWorld.Turn(turn), Ct);
            var board = await BoardAsync(admin);
            var seen = board["round"]!;
            int[] blue = [.. drawnBlue.Take(turn + 1)];
            int[] red = [.. drawnRed.Take(turn + 1)];

            Assert.Equal((round.Counter, 1, turn), ((long)seen["counter"]!, (int)seen["status"]!, (int)seen["turn"]!));
            Assert.Equal(blue, Cards(seen["blue"]));
            Assert.Equal(red, Cards(seen["red"]));
            Assert.Equal((Deck.ScoreOf(blue), Deck.ScoreOf(red)), ((int)seen["blueScore"]!, (int)seen["redScore"]!));
            // 🔴 Nothing of the card to come, nor of the key: not under any name the board has.
            AssertHoldsNothingHidden(board, drawnBlue[3], drawnRed[3], key);

            // Which results a lever can still lay: unknown until three cards of each side are up, the rules' answer once they are.
            foreach (var weigh in seen["weighed"]!.AsArray())
            {
                bool? reachable = turn == 2 ? Lever.Reachable(blue, red).Contains((RoundOutcome)(short)(int)weigh!["result"]!) : null;
                Assert.Equal(reachable, (bool?)weigh!["reachable"]);
            }
        }

        // The quotes the open published, cell by cell, and the money real players put on them.
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        var (side, quote) = await world.OpenCellAsync(round.Id, 0);
        await world.TakeAsync(round.Id, first, 0, side, 20_000, Ct);
        await world.TakeAsync(round.Id, second, 0, side, 5_000, Ct);
        var money = await BoardAsync(admin);
        var cell = CellOf(money, 0, side);

        Assert.Equal(6, money["cells"]!.AsArray().Count);
        Assert.Equal((quote, 25_000L, 2L), ((int)cell["odds"]!, (long)cell["stake"]!, (long)cell["players"]!));
        Assert.Equal(0L, (long)CellOf(money, 2, BetSide.Red)["stake"]!);
        Assert.Equal(await world.QuoteAsync(round.Id, 2, BetSide.Red), (int)CellOf(money, 2, BetSide.Red)["odds"]!);
        Assert.Equal((25_000L, 2L), ((long)money["round"]!["staked"]!, (long)money["round"]!["players"]!));
        Assert.Equal($"{first.Id}:20000:0={(short)side}@{quote},{second.Id}:5000:0={(short)side}@{quote}", Bettors(money));
        Assert.Equal(Funds - 20_000, (long)money["bettors"]!.AsArray()[0]!["balance"]!);
        AssertHoldsNothingHidden(money, drawnBlue[3], drawnRed[3], key);

        // What each result would pay on that money, against the rules on the same bet.
        foreach (var outcome in new[] { RoundOutcome.Blue, RoundOutcome.Red, RoundOutcome.Draw })
        {
            var preview = await admin.PreviewAsync((short)outcome, Ct);
            var rules = RoundRules.Settle(outcome, [new PlacedBet(0, 0, side, 25_000, quote)]);
            Assert.Equal(((int)(short)outcome, 25_000L, rules.Paid, rules.HouseNet), (preview.Result, preview.Staked, preview.Returned, preview.HouseNet));
        }
    }

    /// <summary>
    /// The result the admin set, laid by the round's close: the board shows it only then, with where it came from and what it left the
    /// house, and once the round is settled it is on the history with the cards it showed.
    /// </summary>
    [Fact]
    public async Task A_set_result_is_laid_by_the_close_and_the_board_shows_it_only_then()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await LongTuWorld.CreateAsync(db, Ct, LongTuWorld.SignUpClosed);
        var admin = new LongTuResultAdmin(backoffice, LongTuWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var (drawnBlue, drawnRed) = await world.CommitmentAsync(round.Id);
        var wanted = Lever.Reachable(Deal.Of(drawnBlue, drawnRed))[0];
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var (side, quote) = await world.OpenCellAsync(round.Id, 0);
        await world.TakeAsync(round.Id, player, 0, side, 10_000, Ct);

        var pending = await admin.SetAsync((short)wanted, actor, "smokeadmin", "ván sau", Ip, Ct);
        Assert.Equal(((int)(short)wanted, "admin:smokeadmin", "ván sau", 0), (pending!.Result, pending.CreatedBy, pending.Note, pending.Missed));
        var open = await BoardAsync(admin);
        Assert.Null(open["round"]!["result"]);
        Assert.Null(open["round"]!["source"]);
        Assert.Null(open["round"]!["paid"]);
        Assert.Equal((int)(short)wanted, (int)open["pending"]!["result"]!);
        Assert.Equal(0, (int)open["pending"]!["missed"]!);
        Assert.Single(open["sets"]!.AsArray());
        Assert.Empty(open["history"]!.AsArray());

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(((RoundOutcome?)wanted, (ResultSource?)ResultSource.AdminSet), (close.Result, close.Source));
        var closed = await BoardAsync(admin);
        var settlement = RoundRules.Settle(wanted, [new PlacedBet(player.Id, 0, side, 10_000, quote)]);
        Assert.Equal(((int)(short)wanted, (int)ResultSource.AdminSet), ((int)closed["round"]!["result"]!, (int)closed["round"]!["source"]!));
        Assert.Equal(close.Shown!.Blue, Cards(closed["round"]!["blue"]));
        Assert.Equal(close.Shown.Red, Cards(closed["round"]!["red"]));
        Assert.Equal(
            (10_000L, settlement.Paid, settlement.HouseNet),
            ((long)closed["round"]!["staked"]!, (long)closed["round"]!["paid"]!, (long)closed["round"]!["houseNet"]!));
        Assert.Null(closed["pending"]);
        var laid = closed["sets"]!.AsArray()[0]!;
        Assert.Equal((2, round.Counter), ((int)laid["status"]!, (long)laid["appliedCounter"]!));

        await world.SettleAsync(lease, round.Id, Ct);
        var settled = await BoardAsync(admin);
        var line = Assert.Single(settled["history"]!.AsArray())!;
        Assert.Equal(
            (round.Counter, (int)(short)wanted, (int)ResultSource.AdminSet, 1L, 10_000L, settlement.Paid),
            ((long)line["counter"]!, (int)line["result"]!, (int)line["source"]!, (long)line["players"]!, (long)line["stake"]!, (long)line["returned"]!));
        Assert.Equal(close.Shown.Blue, Cards(line["blue"]));
        Assert.Equal(settlement.Paid, (long)settled["bettors"]!.AsArray()[0]!["returned"]!);

        // A round of the history by its number: the same round, and a number no round has is no round.
        Assert.Equal(round.Counter, (long)JsonNode.Parse(await admin.TableAsync(round.Counter, Ct))!["round"]!["counter"]!);
        Assert.Null(JsonNode.Parse(await admin.TableAsync(round.Counter + 1, Ct))!["round"]);
    }

    /// <summary>
    /// A set replaces the one that waits and a clear cancels it, every one audited; and the page reads how many closes a standing order has
    /// been passed by (contract §8.3) — Long Tu's lever can miss, and the admin is told instead of left wondering.
    /// </summary>
    [Fact]
    public async Task A_set_replaces_the_one_that_waits_and_a_clear_cancels_it_all_audited()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new LongTuResultAdmin(backoffice, LongTuWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        var first = await admin.SetAsync(1, actor, "smokeadmin", null, Ip, Ct);
        var second = await admin.SetAsync(3, actor, "smokeadmin", "hoà đi", Ip, Ct);

        Assert.Equal((1, (string?)null), (first!.Result, first.Note));
        Assert.Equal((3, "admin:smokeadmin", "hoà đi", 0), (second!.Result, second.CreatedBy, second.Note, second.Missed));
        Assert.Equivalent(second, await admin.PendingAsync(Ct));
        Assert.Equal("1,3", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY status) FROM game.longtu_result_override"));
        Assert.Equal(3, await db.ScalarAsync<short>("SELECT result FROM game.longtu_result_override WHERE status = 1"));

        // The closes that passed the order by are the game host's to count; the page reads them beside it.
        await using (var missed = db.Admin.CreateCommand("UPDATE game.longtu_result_override SET missed = 2 WHERE status = 1"))
        {
            Assert.Equal(1, await missed.ExecuteNonQueryAsync(Ct));
        }

        Assert.Equal(2, (await admin.PendingAsync(Ct))!.Missed);
        Assert.Equal(2, (int)(await BoardAsync(admin))["pending"]!["missed"]!);

        Assert.True(await admin.ClearAsync(actor, Ip, Ct));
        Assert.False(await admin.ClearAsync(actor, Ip, Ct));
        Assert.Null(await admin.PendingAsync(Ct));
        Assert.Equal(
            "longtu.result.clear,longtu.result.set,longtu.result.set",
            await db.ScalarAsync<string>("SELECT string_agg(action, ',' ORDER BY action) FROM audit.event WHERE target = 'game:612'"));
        Assert.Equal(
            """{"result": 3}""",
            await db.ScalarAsync<string>("SELECT detail::text FROM audit.event WHERE action = 'longtu.result.set' ORDER BY id DESC LIMIT 1"));
    }

    [Fact]
    public async Task A_set_is_refused_and_audited_while_public_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var signUpOpen = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "true" }).Build();
        var admin = new LongTuResultAdmin(backoffice, signUpOpen);
        var actor = await InsertAdminAsync(db);

        Assert.Null(await admin.SetAsync(2, actor, "smokeadmin", null, Ip, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.longtu_result_override"));
        Assert.Equal(
            """{"reason": "sign_up_open", "result": 2}""",
            await db.ScalarAsync<string>("SELECT detail::text FROM audit.event WHERE action = 'longtu.result.set.refused' AND target = 'game:612'"));
    }

    /// <summary>A result is 1 blue, 2 red or 3 a draw: 0, 4 and −1 are none.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(-1)]
    public async Task Anything_but_a_result_is_refused_and_nothing_written(int result)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new LongTuResultAdmin(backoffice, LongTuWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        Assert.False(LongTuResultAdmin.IsSettable(result));
        Assert.False(LongTuResultAdmin.IsSettable(null));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => admin.SetAsync(result, actor, "smokeadmin", null, Ip, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => admin.PreviewAsync(result, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.longtu_result_override"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event"));
    }

    /// <summary>
    /// The admin host never reads Long Tu's rounds or bets itself — only through the board's definer function, which the game's own role
    /// may not run — and never marks a set applied or missed: only the game host's close does. 🔴 The round's KEY is granted to no role at
    /// all, the board's own included, so no edit of the board can publish the commitment before the round reveals it; the cards are granted
    /// to the board's role, which is why the slice is what keeps the fourth one (the test above). A game with no round: an empty board, and
    /// a result leaves nothing.
    /// </summary>
    [Fact]
    public async Task The_admin_host_reads_the_game_only_through_the_board_and_never_the_key()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new LongTuResultAdmin(backoffice, LongTuWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        foreach (var table in new[] { "game.longtu_round", "game.longtu_round_player", "game.longtu_bet" })
        {
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_table_privilege('backoffice_app', '{table}', 'SELECT')"), table);
        }

        const string Window = "game.longtu_admin_table(smallint, bigint)";
        Assert.True(await db.ScalarAsync<bool>($"SELECT has_function_privilege('backoffice_app', '{Window}', 'EXECUTE')"));
        Assert.False(await db.ScalarAsync<bool>($"SELECT has_function_privilege('platform_app', '{Window}', 'EXECUTE')"));
        Assert.Equal("admin_board_reader", await db.ScalarAsync<string>($"SELECT pg_get_userbyid(proowner) FROM pg_proc WHERE oid = '{Window}'::regprocedure"));

        // 🔴 The key to no role of the admin side: the game host alone reads it, to reveal it at the round's settlement (contract §7).
        foreach (var role in new[] { "admin_board_reader", "backoffice_app" })
        {
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_column_privilege('{role}', 'game.longtu_round', 'result_key', 'SELECT')"), role);
        }

        Assert.True(await db.ScalarAsync<bool>("SELECT has_column_privilege('platform_app', 'game.longtu_round', 'result_key', 'SELECT')"));

        // The cards and the result to the board's role (the check sees the grants, not an empty list).
        foreach (var column in new[] { "drawn_blue", "drawn_red", "shown_blue", "result" })
        {
            Assert.True(await db.ScalarAsync<bool>($"SELECT has_column_privilege('admin_board_reader', 'game.longtu_round', '{column}', 'SELECT')"), column);
        }

        // Nothing of a bet the board does not show: its request id and the login it came on.
        Assert.False(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.longtu_bet', 'request_id', 'SELECT')"));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.longtu_bet', 'login_id', 'SELECT')"));

        Assert.NotNull(await admin.SetAsync(2, actor, "smokeadmin", null, Ip, Ct));
        foreach (var write in new[] { "SET missed = 1", "SET status = 2, applied_round_id = 1, applied_at = now()" })
        {
            await using var command = backoffice.CreateCommand($"UPDATE game.longtu_result_override {write}");
            var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        var board = await BoardAsync(admin);
        Assert.Null(board["round"]);
        Assert.Empty(board["cells"]!.AsArray());
        Assert.Empty(board["bettors"]!.AsArray());
        Assert.Empty(board["history"]!.AsArray());
        var preview = await admin.PreviewAsync(1, Ct);
        Assert.Equal((0L, 0L, 0L, (bool?)null), (preview.Staked, preview.Returned, preview.HouseNet, preview.Reachable));
    }

    private static async Task<JsonNode> BoardAsync(LongTuResultAdmin admin) => JsonNode.Parse(await admin.TableAsync(null, Ct))!;

    /// <summary>The board's cell for a turn and a side.</summary>
    private static JsonNode CellOf(JsonNode board, int turn, BetSide side) =>
        board["cells"]!.AsArray().Single(cell => (int)cell!["turn"]! == turn && (int)cell["side"]! == (short)side)!;

    private static int[] Cards(JsonNode? cards) => cards is JsonArray array ? [.. array.Select(card => (int)card!)] : [];

    /// <summary>The board's bettors: id, whole stake, then the stake and the quote on each cell.</summary>
    private static string Bettors(JsonNode board) =>
        string.Join(',', board["bettors"]!.AsArray().Select(b =>
            $"{(long)b!["id"]!}:{(long)b["stake"]!}:{string.Join('|', b["cells"]!.AsArray().Select(c => $"{(int)c!["turn"]!}={(int)c["side"]!}@{(int)c["odds"]!}"))}"));

    /// <summary>
    /// 🔴 The board holds nothing a player may not see: neither side's fourth card, and never the round's key — under any name, at any
    /// depth. The two cards are looked for among the numbers of the board's card arrays, which is the only way it could hand one over, and
    /// the eight cards of a deal are all different, so a card up is never mistaken for one of them.
    /// </summary>
    private static void AssertHoldsNothingHidden(JsonNode board, int blueLast, int redLast, string key)
    {
        var text = board.ToJsonString();
        Assert.DoesNotContain(key, text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"drawn", text, StringComparison.Ordinal);
        Assert.DoesNotContain("result_key", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"key\"", text, StringComparison.Ordinal);
        int[] up = board["round"] is JsonObject round ? [.. Cards(round["blue"]), .. Cards(round["red"])] : [];
        Assert.NotEmpty(up);
        Assert.DoesNotContain(blueLast, up);
        Assert.DoesNotContain(redLast, up);
    }

    private static async Task<long> InsertAdminAsync(TestDatabase db)
    {
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForLongTuTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
            RETURNING id
            """);
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }
}
