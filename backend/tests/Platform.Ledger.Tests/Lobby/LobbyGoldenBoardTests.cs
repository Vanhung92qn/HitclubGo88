using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Sicbo;
using Platform.Ledger.Tests.TaiXiu;
using SicboDice = Games.Sicbo.Dice;
using TaiXiuDice = Games.TaiXiu.Dice;
using TaiXiuSide = Games.TaiXiu.Side;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The daily golden board (News &amp; Mail lane, Phase 2c; V485, lead's option E) against real PostgreSQL, over rounds settled by the games'
/// own stores: the person-by-person scan reads a day's ended rounds; at 00:05 the day before's board is published once — Tài Xỉu's own
/// ranking and the real players of the other games, a Tài Xỉu player never twice, a test account never — until the next board; not
/// before 00:05, not when off, caught up within its day and never after it; an empty board is not rebuilt every pass.
/// </summary>
public sealed class LobbyGoldenBoardTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>Tài: 2 + 5 + 6 = 13.</summary>
    private static readonly TaiXiuDice Thirteen = new(2, 5, 6);

    [Fact]
    public async Task The_scan_reads_a_days_ended_rounds_with_their_game_and_net()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var day = await PlayAsync(db);
        var history = new GameHistory(db.App);

        var rounds = await history.ReadRoundsAsync(day.Tai, Calendar.StartOf(day.Day), Calendar.StartOf(day.Day.AddDays(1)), Ct);
        var round = Assert.Single(rounds);
        Assert.Equal((LedgerReferenceKind.GameRound, "Tài Xỉu", 2_940L), (round.Kind, round.Service, round.Net));

        var sicbo = Assert.Single(await history.ReadRoundsAsync(day.SicboWinner, Calendar.StartOf(day.Day), Calendar.StartOf(day.Day.AddDays(1)), Ct));
        Assert.Equal(("Sicbo", day.SicboNet), (sicbo.Service, sicbo.Net));

        // Another day: nothing.
        Assert.Empty(await history.ReadRoundsAsync(day.Tai, Calendar.StartOf(day.Day.AddDays(1)), Calendar.StartOf(day.Day.AddDays(2)), Ct));
    }

    [Fact]
    public async Task At_five_past_midnight_the_day_befores_board_is_published_once_and_lives_until_the_next()
    {
        // The day's marker (game.lobby_golden_board) is the exactly-once guarantee: dropping its PK turns the race RED.
        await using var db = await fixture.CreateDatabaseAsync();
        var day = await PlayAsync(db);
        var next = Calendar.StartOf(day.Day.AddDays(1));
        var time = new FakeTimeProvider(next + TimeSpan.FromMinutes(4));
        var service = Service(db, time, new TaiXiuRankingStore(db.App));

        // Off by default; on, but before 00:05: nothing yet.
        Assert.Equal(0, await service.PassAsync(Ct));
        await GoldenOnAsync(db);
        Assert.Equal(0, await service.PassAsync(Ct));

        time.SetUtcNow(next + TimeSpan.FromMinutes(6));
        Assert.Equal(1, await service.PassAsync(Ct));
        Assert.Equal(0, await service.PassAsync(Ct)); // once a day.

        var (title, content, source, retractAt) = await BoardAsync(db);
        Assert.Equal(GoldenBoard.Title(day.Day), title);
        Assert.Equal(3, source);
        Assert.Equal(Calendar.StartOf(day.Day.AddDays(2)) + TimeSpan.FromMinutes(5), retractAt); // until the next board

        // Tài Xỉu's line is its ranking's, and only once (its rounds are not counted again by the scan); the Sicbo player's is the
        // scan's; the test account's is nowhere.
        var ranked = await new TaiXiuRankingStore(db.App).ReadNetWinningsAsync(Calendar.StartOf(day.Day), next, 0, 100, Ct);
        var taiNet = ranked.Players.Single(player => player.PlayerId == day.Tai).Net;
        var taiLine = $"name{day.Tai} thắng {taiNet.ToString("#,0", Vietnamese)}đ ở Tài Xỉu";
        Assert.Single(content.Split('\n'), line => line.EndsWith(taiLine, StringComparison.Ordinal));
        Assert.Single(content.Split('\n'), line => line.Contains($"name{day.Tai} ", StringComparison.Ordinal));
        Assert.Contains($"name{day.SicboWinner} thắng {day.SicboNet.ToString("#,0", Vietnamese)}đ ở Sicbo", content, StringComparison.Ordinal);
        Assert.DoesNotContain($"name{day.TestAccount} ", content, StringComparison.Ordinal);
        Assert.DoesNotContain("name" + day.Xiu + " ", content, StringComparison.Ordinal); // lost: not a winner
        Assert.DoesNotContain("xu ", content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_tai_xiu_pop_share_counts_on_the_board_as_its_jackpot_and_its_amount()
    {
        // The lane's finding (2026-12-18): the scan read a pop through the history popup's words, which name no Tài Xỉu pop (100) — a
        // paid share of one threw, and the day had no board. A share is the pop's own ledger transaction, read with its game's service,
        // and on the board it is the jackpot's line, never "Tài Xỉu" (the lead, 2026-12-18).
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await (await SicboWorld.CreateAsync(db, Ct)).Players.PlayerAsync(1_000, Ct);
        await PayTaiXiuShareAsync(db, player.Id, 910001, 3_000_000);
        var now = new DateTimeOffset(DateTime.SpecifyKind(await db.ScalarAsync<DateTime>("SELECT clock_timestamp()"), DateTimeKind.Utc));

        var board = await new LobbyGoldenBoardStore(db.App, new TaiXiuRankingStore(db.App), new GameHistory(db.App))
            .BuildAsync(now - TimeSpan.FromHours(1), now + TimeSpan.FromHours(1), Ct);
        Assert.Equal([new GoldenEntry($"name{player.Id}", GoldenBoard.TaiXiuJackpot, 3_000_000)], board);
    }

    [Fact]
    public async Task A_tai_xiu_winner_paid_a_pop_share_is_two_lines_never_two_tai_xiu_ones()
    {
        // The ranking names the round's winner "ở Tài Xỉu"; the share they were paid is the jackpot's line beside it — one person, one
        // line a game (the lead's d2, 2026-12-18).
        await using var db = await fixture.CreateDatabaseAsync();
        var day = await PlayAsync(db);
        await PayTaiXiuShareAsync(db, day.Tai, 910002, 3_000_000);

        var board = await new LobbyGoldenBoardStore(db.App, new TaiXiuRankingStore(db.App), new GameHistory(db.App))
            .BuildAsync(Calendar.StartOf(day.Day), Calendar.StartOf(day.Day.AddDays(1)), Ct);
        var tai = board.Where(entry => entry.Name == $"name{day.Tai}").ToArray();
        Assert.Equal(
            [(GoldenBoard.TaiXiuJackpot, 3_000_000L), (GoldenBoard.TaiXiu, 2_940L)],
            tai.Select(entry => (entry.Game, entry.Amount)).ToArray());
        Assert.Equal(board.Count, board.Select(entry => (entry.Name, entry.Game)).Distinct().Count());
    }

    [Fact]
    public async Task Two_passes_racing_publish_a_day_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LobbyGoldenBoardStore(db.App, new TaiXiuRankingStore(db.App), new GameHistory(db.App));
        var day = new DateOnly(2026, 11, 22);
        var until = DateTimeOffset.UtcNow.AddDays(1);

        Assert.True(await store.PublishAsync(day, GoldenBoard.Title(day), "1. a thắng 1.000đ ở Sicbo", until, Ct));
        Assert.False(await store.PublishAsync(day, GoldenBoard.Title(day), "1. a thắng 1.000đ ở Sicbo", until, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.news WHERE source = 3"));
    }

    [Fact]
    public async Task A_missed_board_is_caught_up_within_its_day_and_never_after_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var day = await PlayAsync(db);
        await GoldenOnAsync(db);

        // The worker was down at 00:05 and back two days later: the board of the day before THAT day is built (empty: no rounds), and
        // the missed one is never published.
        var later = new FakeTimeProvider(Calendar.StartOf(day.Day.AddDays(2)) + TimeSpan.FromHours(10));
        Assert.Equal(0, await Service(db, later, new TaiXiuRankingStore(db.App)).PassAsync(Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.lobby_golden_board"));

        // Back within its day: caught up, once.
        var within = new FakeTimeProvider(Calendar.StartOf(day.Day.AddDays(1)) + TimeSpan.FromHours(10));
        Assert.Equal(1, await Service(db, within, new TaiXiuRankingStore(db.App)).PassAsync(Ct));
        Assert.Equal(
            day.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            await db.ScalarAsync<string>("SELECT to_char(business_day, 'YYYY-MM-DD') FROM game.lobby_golden_board"));
    }

    [Fact]
    public async Task An_empty_board_is_not_rebuilt_every_pass()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await GoldenOnAsync(db);
        var counting = new CountingRanking(new TaiXiuRankingStore(db.App));
        var time = new FakeTimeProvider(Calendar.StartOf(Calendar.BusinessDayOf(DateTimeOffset.UtcNow)) + TimeSpan.FromMinutes(6));
        var service = Service(db, time, counting);

        Assert.Equal(0, await service.PassAsync(Ct)); // no rounds yesterday: an empty board
        Assert.Equal(1, counting.Reads);
        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(0, await service.PassAsync(Ct));
        Assert.Equal(1, counting.Reads); // within the retry: not rebuilt
        time.Advance(LobbyAutoNewsService.GoldenBoardRetry);
        Assert.Equal(0, await service.PassAsync(Ct));
        Assert.Equal(2, counting.Reads);
    }

    // ---------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------

    private sealed record PlayedDay(DateOnly Day, long Tai, long Xiu, long SicboWinner, long SicboNet, long TestAccount);

    /// <summary>
    /// A Tài Xỉu round (Tài 6,000 against Xỉu 3,000, Tài wins: +2,940) and two Sicbo winners (2, 2, 5), the second a test account — every
    /// round settled now, by the games' own stores.
    /// </summary>
    private static async Task<PlayedDay> PlayAsync(TestDatabase db)
    {
        var sicbo = await SicboWorld.CreateAsync(db, Ct);
        var taiXiu = sicbo.Players;

        var txLease = await taiXiu.LeaseAsync(cancellationToken: Ct);
        var tai = await taiXiu.PlayerAsync(100_000, Ct);
        var xiu = await taiXiu.PlayerAsync(100_000, Ct);
        var round = await taiXiu.OpenAsync(txLease, Ct);
        await taiXiu.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(tai, TaiXiuSide.Tai, 6_000), TaiXiuWorld.Bet(xiu, TaiXiuSide.Xiu, 3_000)), Ct);
        await taiXiu.MakeDueAsync(round.Id, Ct);
        Assert.True(await taiXiu.Store.CloseAsync(txLease, round.Id, Thirteen, Ct));
        Assert.True(await taiXiu.Store.SettleAsync(txLease, round.Id, Ct));

        var sbLease = await sicbo.LeaseAsync(cancellationToken: Ct);
        var winner = await taiXiu.PlayerAsync(100_000, Ct);
        var tester = await taiXiu.PlayerAsync(100_000, Ct);
        var table = await sicbo.BettingAsync(sbLease, SicboWorld.Draw(new SicboDice(2, 2, 5)), Ct);
        await sicbo.BetAsync(table.Id, Ct, SicboWorld.Request(winner, 1, (4, 2_000)));
        await sicbo.BetAsync(table.Id, Ct, SicboWorld.Request(tester, 1, (4, 2_000)));
        await sicbo.ShiftAsync(table.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await sicbo.Store.CloseAsync(sbLease, table.Id, Ct));
        await sicbo.ShiftAsync(table.Id, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await sicbo.Store.SettleAsync(sbLease, table.Id, Ct));
        var net = await sicbo.BalanceAsync(winner.Main, Ct) - 100_000;
        Assert.True(net > 0);

        // A test account is the harness's only (V011's ck_player_test_account_is_harness: username e2e + 9 digits).
        await using (var mark = db.Admin.CreateCommand(
            $"UPDATE identity.player SET username = 'e2e' || lpad(id::text, 9, '0'), is_test_account = true WHERE id = {tester.Id}"))
        {
            await mark.ExecuteNonQueryAsync(Ct);
        }

        return new PlayedDay(Calendar.BusinessDayOf(DateTimeOffset.UtcNow), tai.Id, xiu.Id, winner.Id, net, tester.Id);
    }

    /// <summary>A Tài Xỉu pop (100) of round <paramref name="round"/> paying <paramref name="won"/> into the player's wallet, paid now.</summary>
    private static async Task PayTaiXiuShareAsync(TestDatabase db, long playerId, long round, long won)
    {
        await using (var pop = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, updated_at) VALUES (100, 1, 1, 0, now()) ON CONFLICT (game_id) DO NOTHING;
            WITH popped AS (
                INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, amount, results)
                VALUES (100, {round}, 7, 1, now(), 'test', 2, now(), {won}, ARRAY[6,6,6]::smallint[])
                RETURNING id)
            INSERT INTO game.jackpot_share (pop_id, player_id, display_name, stake, won, wallet)
            SELECT id, {playerId}, 'n', 1000, {won}, true FROM popped
            """))
        {
            await pop.ExecuteNonQueryAsync(Ct);
        }

        Assert.NotNull(await JackpotStore.PayWalletSharesAsync(db.App, db.Ledger, 100, round, Ct));
    }

    private static LobbyAutoNewsService Service(TestDatabase db, TimeProvider time, ITaiXiuRanking ranking) =>
        new(
            new LobbyNews(db.App),
            new LobbyAutoNewsStore(db.App),
            new SlotVirtualBoards(db.App, time, Calendar),
            new LobbyGoldenBoardStore(db.App, ranking, new GameHistory(db.App)),
            Calendar,
            time,
            NullLogger<LobbyAutoNewsService>.Instance);

    private static async Task GoldenOnAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand("UPDATE game.lobby_auto_news_settings SET golden_board_on = true WHERE only_row");
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<(string Title, string Content, short Source, DateTimeOffset RetractAt)> BoardAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand(
            "SELECT n.title, n.content, n.source, n.auto_retract_at FROM lobby.news AS n JOIN game.lobby_golden_board AS g ON g.news_id = n.id");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        return (reader.GetString(0), reader.GetString(1), reader.GetInt16(2), reader.GetFieldValue<DateTimeOffset>(3));
    }

    /// <summary>The ranking store, counting the board's reads of it.</summary>
    private sealed class CountingRanking(ITaiXiuRanking inner) : ITaiXiuRanking
    {
        public int Reads { get; private set; }

        public Task<RankingDelta> ReadNetWinningsAsync(DateTimeOffset settledFrom, DateTimeOffset settledUntil, long afterSid, int maxRounds, CancellationToken cancellationToken)
        {
            Reads++;
            return inner.ReadNetWinningsAsync(settledFrom, settledUntil, afterSid, maxRounds, cancellationToken);
        }
    }
}
