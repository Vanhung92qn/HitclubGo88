using System.Net;
using System.Text.Json.Nodes;
using Games.HacHong;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.HacHong;

/// <summary>
/// Hắc Hồng's chỉnh cầu (game.hachong_admin_table and game.admin_ask_hachong_jackpot, V922, and <see cref="HacHongResultAdmin"/>) as
/// backoffice_app over rounds played through the real store on a real PostgreSQL, Tam Hoa's board (TamHoaAdminTests) for a model: 🔴 a
/// round's cards and the lever they came from only once its bets are closed, and never the cards drawn at its open, its key or its hash,
/// whatever the board is made to read; the real money per entry with what it would pay, and the real bettors; a set laid by the next close
/// and marked; a set behind the lab gate, replaced, cleared, every one audited; the jackpot ask on a SUIT entry alone, laid by the round's
/// close — while a straight flush SET by hand pays and pops nothing; the admin host reading the game only through its two windows.
/// </summary>
public sealed class HacHongAdminTests(PostgresFixture fixture)
{
    private const long Funds = 300_000_000;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.7");

    /// <summary>A♠ 2♣ 4♦: two black cards, no straight, no pair, no flush — black and the three suits in it pay, red and hearts do not.</summary>
    private static readonly int[] Hand = [0, 5, 14];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_board_shows_a_rounds_cards_only_once_its_bets_are_closed_and_the_set_the_close_laid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await HacHongWorld.CreateAsync(db, Ct, HacHongWorld.SignUpClosed);
        var admin = new HacHongResultAdmin(backoffice, HacHongWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, first, Ct, (1, 3_000), (0, 1_000));
        await world.TakeAsync(round.Id, second, Ct, (1, 2_000));
        Assert.NotNull(await admin.SetAsync(Hand, actor, "smokeadmin", null, Ip, Ct));

        var open = await BoardAsync(admin);
        Assert.Equal((round.Counter, 1), ((long)open["round"]!["counter"]!, (int)open["round"]!["status"]!));
        Assert.Null(open["round"]!["cards"]);
        Assert.Null(open["round"]!["lever"]);
        Assert.Null(open["round"]!["houseNet"]);
        Assert.Null(open["virtual"]);
        Assert.Equal(2L, (long)open["round"]!["players"]!);
        // Red holds 1,000 of one player and black 5,000 of two; what each would pay if it came is the rules', not the page's.
        Assert.Equal("0:1000:1:2000,1:5000:2:10000", Entries(open));
        Assert.Equal($"{first.Id}:4000:0=1000|1=3000,{second.Id}:2000:1=2000", Bettors(open));
        Assert.Equal(Funds - 4_000, (long)open["bettors"]!.AsArray()[0]!["balance"]!);
        // The set that waits, weighed on the round's money: black and the three suits in the hand, and 6,000 taken against 10,000 paid.
        Assert.Equal(Hand, Ints(open["pending"]!["cards"]!.AsArray()));
        Assert.Equal([1, 5, 6, 7], Ints(open["pending"]!["winningEntries"]!.AsArray()));
        Assert.False((bool)open["pending"]!["straightFlush"]!);
        Assert.Equal(6_000L - 10_000L, (long)open["pending"]!["houseNet"]!);
        Assert.Empty(open["history"]!.AsArray());
        Assert.Equal((50_000_000L, 100), ((long)open["jackpot"]!["amount"]!, (int)open["jackpot"]!["contributionBps"]!));
        // 🔴 Nothing of the commitment: not under any name the board has.
        AssertNoDraw(open);

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal((Outcome.Of(Hand), (ResultSource?)ResultSource.AdminSet), (close.Cards, close.Source));
        var closed = await BoardAsync(admin);
        Assert.Equal(Hand, Ints(closed["round"]!["cards"]!.AsArray()));
        Assert.Equal((int)ResultSource.AdminSet, (int)closed["round"]!["lever"]!);
        Assert.Equal([1, 5, 6, 7], Ints(closed["round"]!["winningEntries"]!.AsArray()));
        Assert.False((bool)closed["round"]!["straightFlush"]!);
        Assert.Equal(6_000L - 10_000L, (long)closed["round"]!["houseNet"]!);
        Assert.Null(closed["pending"]);
        AssertNoDraw(closed);

        await world.SettleAsync(lease, round.Id, Ct);
        var settled = await BoardAsync(admin);
        Assert.Equal(6_000L, (long)settled["bettors"]!.AsArray()[0]!["returned"]!);
        var line = Assert.Single(settled["history"]!.AsArray())!;
        Assert.Equal(
            (round.Counter, (int)ResultSource.AdminSet, 2L, 6_000L, 10_000L),
            ((long)line["counter"]!, (int)line["lever"]!, (long)line["players"]!, (long)line["stake"]!, (long)line["returned"]!));
        Assert.Equal(Hand, Ints(line["cards"]!.AsArray()));
        Assert.Equal([1, 5, 6, 7], Ints(line["winningEntries"]!.AsArray()));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.hachong_result_override WHERE status = 2"));
        AssertNoDraw(settled);

        // A round of the history by its number: the same round, and a number no round has is no round.
        Assert.Equal(round.Counter, (long)JsonNode.Parse(await admin.TableAsync(round.Counter, Ct))!["round"]!["counter"]!);
        Assert.Null(JsonNode.Parse(await admin.TableAsync(round.Counter + 1, Ct))!["round"]);
    }

    /// <summary>
    /// What a hand would do to the round's real money, worked out by the game's own rules over the board's entries: 150,000,000 of two
    /// players on black (over what one player may hold on an entry, which the page cuts into bets the rules take), 1,000 on red, 7,000 on
    /// hearts — by hand here from the paytable (black 2, the suits 1.68, the straight 28, the flush 19), and equal to the rules' settlement
    /// of the real bets. 🔴 A straight flush set by hand is a hand like any other: it pays four entries and says so.
    /// </summary>
    [Fact]
    public async Task A_hand_is_weighed_on_the_rounds_money_by_the_games_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await HacHongWorld.CreateAsync(db, Ct, HacHongWorld.SignUpClosed);
        var admin = new HacHongResultAdmin(backoffice, HacHongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var first = await world.Players.PlayerAsync(Funds, Ct);
        var second = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, first, Ct, (1, 100_000_000), (0, 1_000));
        await world.TakeAsync(round.Id, second, Ct, (1, 50_000_000), (8, 7_000));
        PlacedBet[] bets =
        [
            new(first.Id, BetEntry.Black, 100_000_000), new(first.Id, BetEntry.Red, 1_000),
            new(second.Id, BetEntry.Black, 50_000_000), new(second.Id, BetEntry.Heart, 7_000),
        ];

        // A♠ 2♣ 4♦: black pays twice over, hearts nothing. 5♥ 6♥ 7♥: a straight flush — red, the straight, the flush and hearts.
        var hands = new (int[] Cards, bool StraightFlush, int[] Won, long Returned)[]
        {
            (Hand, false, [1, 5, 6, 7], 300_000_000L),
            ([19, 23, 27], true, [0, 2, 4, 8], (1_000L * 200 / 100) + (7_000L * 168 / 100)),
        };
        foreach (var (cards, straightFlush, won, returned) in hands)
        {
            var preview = await admin.PreviewAsync(cards, Ct);
            Assert.Equal(cards, preview.Cards);
            Assert.Equal(won, preview.WinningEntries);
            Assert.Equal(straightFlush, preview.StraightFlush);
            Assert.Equal((150_008_000L, returned, 150_008_000L - returned), (preview.Staked, preview.Returned, preview.HouseNet));
            var rules = RoundRules.Settle(Outcome.Of(cards), bets);
            Assert.Equal((rules.Paid, rules.HouseNet), (preview.Returned, preview.HouseNet));
        }

        Assert.Equal(round.Counter, (long)(await BoardAsync(admin))["round"]!["counter"]!);
    }

    [Fact]
    public async Task A_set_replaces_the_one_that_waits_and_a_clear_cancels_it_all_audited()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new HacHongResultAdmin(backoffice, HacHongWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        var first = await admin.SetAsync(Hand, actor, "smokeadmin", null, Ip, Ct);
        var second = await admin.SetAsync([19, 23, 27], actor, "smokeadmin", "ván sau", Ip, Ct);

        Assert.Equal(Hand, first!.Cards);
        Assert.Equal([19, 23, 27], second!.Cards);
        Assert.Equal(("admin:smokeadmin", "ván sau"), (second.CreatedBy, second.Note));
        Assert.Equivalent(second, await admin.PendingAsync(Ct));
        Assert.Equal("1,3", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY status) FROM game.hachong_result_override"));
        Assert.Equal("{19,23,27}", await db.ScalarAsync<string>("SELECT result::text FROM game.hachong_result_override WHERE status = 1"));

        Assert.True(await admin.ClearAsync(actor, Ip, Ct));
        Assert.False(await admin.ClearAsync(actor, Ip, Ct));
        Assert.Null(await admin.PendingAsync(Ct));
        Assert.Equal(
            "hachong.result.clear,hachong.result.set,hachong.result.set",
            await db.ScalarAsync<string>("SELECT string_agg(action, ',' ORDER BY action) FROM audit.event WHERE target = 'game:610'"));
        Assert.Equal(
            """{"cards": [19, 23, 27]}""",
            await db.ScalarAsync<string>("SELECT detail::text FROM audit.event WHERE action = 'hachong.result.set' ORDER BY id DESC LIMIT 1"));
    }

    [Fact]
    public async Task A_set_is_refused_and_audited_while_public_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var signUpOpen = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "true" }).Build();
        var admin = new HacHongResultAdmin(backoffice, signUpOpen);
        var actor = await InsertAdminAsync(db);

        Assert.Null(await admin.SetAsync(Hand, actor, "smokeadmin", null, Ip, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.hachong_result_override"));
        Assert.Equal(
            """{"cards": [0, 5, 14], "reason": "sign_up_open"}""",
            await db.ScalarAsync<string>("SELECT detail::text FROM audit.event WHERE action = 'hachong.result.set.refused' AND target = 'game:610'"));
    }

    /// <summary>A result is three DIFFERENT cards of the one deck: a pair of the same card, two cards, four, or a card off the deck is none.</summary>
    [Fact]
    public async Task Anything_but_three_different_cards_is_refused_and_nothing_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new HacHongResultAdmin(backoffice, HacHongWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        Assert.False(HacHongResultAdmin.IsSettable(null));
        foreach (var cards in new int[][] { [0, 0, 5], [0, 5], [0, 5, 14, 19], [0, 5, 52], [0, 5, -1], [] })
        {
            Assert.False(HacHongResultAdmin.IsSettable(cards), string.Join(',', cards));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => admin.SetAsync(cards, actor, "smokeadmin", null, Ip, Ct));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => admin.PreviewAsync(cards, Ct));
        }

        Assert.True(HacHongResultAdmin.IsSettable(Hand));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.hachong_result_override"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event"));
    }

    /// <summary>
    /// The admin's ask (V922) as the backoffice over the round taking bets: 🔴 a SUIT entry alone, 5 to 8 — red, black, the straight, the pair
    /// and the flush are refused 'gate' like 9 and null, because the pop's straight flush pays four entries the round would not name.
    /// Refused while a set result waits (it comes first, §8.3), written once it is cleared, a second refused; the board shows the ask; the
    /// round's close lays a straight flush of the suit asked, marked as the jackpot's. And the other way is not a way: a straight flush SET by
    /// hand closes as the admin's set result and pops nothing.
    /// </summary>
    [Fact]
    public async Task The_admins_jackpot_ask_takes_a_suit_alone_and_the_rounds_close_pops_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await HacHongWorld.CreateAsync(db, Ct, HacHongWorld.JackpotOn);
        var admin = new HacHongResultAdmin(backoffice, HacHongWorld.JackpotOn);
        var actor = await InsertAdminAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (8, 10_000));
        static string Refused(string gate) => $"SELECT game.admin_ask_hachong_jackpot($1, {gate}, 'admin:owner', NULL) ->> 'refused'";

        foreach (var gate in new[] { "0::smallint", "1::smallint", "2::smallint", "3::smallint", "4::smallint", "9::smallint", "NULL::smallint" })
        {
            Assert.Equal("gate", await ScalarAsync<string>(backoffice, Refused(gate)));
        }

        Assert.NotNull(await admin.SetAsync(Hand, actor, "smokeadmin", null, Ip, Ct));
        Assert.Equal("forced", await ScalarAsync<string>(backoffice, Refused("8::smallint")));
        Assert.True(await admin.ClearAsync(actor, Ip, Ct));

        var asked = JsonNode.Parse((await ScalarAsync<string>(backoffice, "SELECT game.admin_ask_hachong_jackpot($1, 8::smallint, 'admin:owner', 'thử')::text"))!)!;
        Assert.Equal(round.Counter, (long)asked["gn"]!);
        Assert.Equal("standing", await ScalarAsync<string>(backoffice, Refused("5::smallint")));
        var ask = Assert.Single((await BoardAsync(admin))["jackpot"]!["asks"]!.AsArray())!;
        Assert.Equal(((long)asked["id"]!, 8, 1, "thử"), ((long)ask["id"]!, (int)ask["gate"]!, (int)ask["status"]!, (string)ask["note"]!));

        var close = await world.CloseAsync(lease, round.Id, Ct);
        Assert.True(close.Popped);
        Assert.Equal((ResultSource?)ResultSource.Jackpot, close.Source);
        Assert.True(close.Cards!.IsStraightFlush);
        Assert.All(close.Cards.Cards, card => Assert.Equal(Suit.Heart, Deck.SuitOf(card)));
        var popped = await BoardAsync(admin);
        Assert.Equal((int)ResultSource.Jackpot, (int)popped["round"]!["lever"]!);
        Assert.True((bool)popped["round"]!["straightFlush"]!);
        Assert.Equal([0, 2, 4, 8], Ints(popped["round"]!["winningEntries"]!.AsArray()));
        Assert.Equal(2, (int)popped["jackpot"]!["asks"]!.AsArray()[0]!["status"]!);

        // 🔴 The other way is not a way: a straight flush of spades laid by hand pays its four entries and pops nothing.
        await world.SettleAsync(lease, round.Id, Ct);
        await world.PastEndAsync(round.Id, Ct);
        var next = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(next.Id, player, Ct, (5, 10_000));
        Assert.NotNull(await admin.SetAsync([16, 20, 24], actor, "smokeadmin", null, Ip, Ct));
        var byHand = await world.CloseAsync(lease, next.Id, Ct);
        Assert.Equal((ResultSource?)ResultSource.AdminSet, byHand.Source);
        Assert.False(byHand.Popped);
        Assert.True(byHand.Cards!.IsStraightFlush);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
        var set = await BoardAsync(admin);
        Assert.Equal((int)ResultSource.AdminSet, (int)set["round"]!["lever"]!);
        Assert.True((bool)set["round"]!["straightFlush"]!);

        // The round after it, a second from its close: no round takes an ask.
        await world.SettleAsync(lease, next.Id, Ct);
        await world.PastEndAsync(next.Id, Ct);
        var last = await world.OpenAsync(lease, Ct);
        await world.ShiftAsync(last.Id, TimeSpan.FromMilliseconds(11_500), Ct);
        Assert.Equal("closed", await ScalarAsync<string>(backoffice, Refused("8::smallint")));
    }

    /// <summary>
    /// The admin host never reads Hắc Hồng's rounds or bets itself — only through the board's definer function, which the game's own role may
    /// not run —, never marks a set applied (only the game host's close does), and asks a pop only through its own ask function. 🔴 Neither
    /// window's role may read the cards drawn at a round's open, its key or its hash (contract §7): a board edited to read them is refused by
    /// the database, whatever the edit.
    /// </summary>
    [Fact]
    public async Task The_admin_host_reads_the_game_only_through_the_board_and_never_the_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new HacHongResultAdmin(backoffice, HacHongWorld.SignUpClosed);
        var actor = await InsertAdminAsync(db);

        foreach (var table in new[] { "game.hachong_round", "game.hachong_round_player", "game.hachong_bet" })
        {
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_table_privilege('backoffice_app', '{table}', 'SELECT')"), table);
        }

        foreach (var (function, owner) in new[]
        {
            ("game.hachong_admin_table(smallint, bigint)", "admin_board_reader"),
            ("game.admin_ask_hachong_jackpot(smallint, smallint, text, text)", "jackpot_asker"),
        })
        {
            Assert.True(await db.ScalarAsync<bool>($"SELECT has_function_privilege('backoffice_app', '{function}', 'EXECUTE')"), function);
            Assert.False(await db.ScalarAsync<bool>($"SELECT has_function_privilege('platform_app', '{function}', 'EXECUTE')"), function);
            Assert.Equal(owner, await db.ScalarAsync<string>($"SELECT pg_get_userbyid(proowner) FROM pg_proc WHERE oid = '{function}'::regprocedure"));
        }

        // 🔴 The commitment to no window's role and not to the admin host; and the board's role reads the round's other columns (the check
        // sees the grants, not an empty list).
        foreach (var role in new[] { "admin_board_reader", "jackpot_asker", "backoffice_app" })
        {
            foreach (var column in new[] { "drawn", "result_key", "md5" })
            {
                Assert.False(await db.ScalarAsync<bool>($"SELECT has_column_privilege('{role}', 'game.hachong_round', '{column}', 'SELECT')"), $"{role} {column}");
            }
        }

        Assert.True(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.hachong_round', 'result', 'SELECT')"));

        // Nothing of a bet the board does not show: its request id and the login it came on.
        Assert.False(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.hachong_bet', 'request_id', 'SELECT')"));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_column_privilege('admin_board_reader', 'game.hachong_bet', 'login_id', 'SELECT')"));

        Assert.NotNull(await admin.SetAsync(Hand, actor, "smokeadmin", null, Ip, Ct));
        await using var command = backoffice.CreateCommand("UPDATE game.hachong_result_override SET status = 2, applied_round_id = 1, applied_at = now()");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);

        // A game with no round: an empty board, and a hand leaves nothing.
        var board = await BoardAsync(admin);
        Assert.Null(board["round"]);
        Assert.Empty(board["entries"]!.AsArray());
        Assert.Empty(board["bettors"]!.AsArray());
        var preview = await admin.PreviewAsync(Hand, Ct);
        Assert.Equal((0L, 0L, 0L), (preview.Staked, preview.Returned, preview.HouseNet));
    }

    private static async Task<JsonNode> BoardAsync(HacHongResultAdmin admin) => JsonNode.Parse(await admin.TableAsync(null, Ct))!;

    /// <summary>🔴 The board names nothing of the commitment: no "drawn", no key, no hash, anywhere in it.</summary>
    private static void AssertNoDraw(JsonNode board)
    {
        var text = board.ToJsonString();
        Assert.DoesNotContain("\"drawn\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"key\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("result_key", text, StringComparison.Ordinal);
        Assert.DoesNotContain("md5", text, StringComparison.Ordinal);
    }

    /// <summary>The board's entries: entry, stake, players, what it pays if it comes.</summary>
    private static string Entries(JsonNode board) =>
        string.Join(',', board["entries"]!.AsArray().Select(e => $"{(int)e!["entry"]!}:{(long)e["stake"]!}:{(long)e["players"]!}:{(long)e["pays"]!}"));

    /// <summary>The board's bettors: id, whole stake, the stake on each entry.</summary>
    private static string Bettors(JsonNode board) =>
        string.Join(',', board["bettors"]!.AsArray().Select(b =>
            $"{(long)b!["id"]!}:{(long)b["stake"]!}:{string.Join('|', b["entries"]!.AsArray().Select(e => $"{(int)e!["entry"]!}={(long)e["stake"]!}"))}"));

    private static int[] Ints(JsonArray array) => [.. array.Select(item => (int)item!)];

    private static async Task<T?> ScalarAsync<T>(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = HacHongWorld.GameId });
        return (T?)await command.ExecuteScalarAsync(Ct);
    }

    private static async Task<long> InsertAdminAsync(TestDatabase db)
    {
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForHacHongTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
            RETURNING id
            """);
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }
}
