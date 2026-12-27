using Games.Slots.MiniPoker;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Slots;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Ledger.Tests.XocDia;
using static Platform.Ledger.Tests.Lobby.QuestTesting;
using TaiXiuDice = Games.TaiXiu.Dice;
using TaiXiuSide = Games.TaiXiu.Side;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The generation-B quests (<see cref="QuestStore"/>; V775; ticket C, C3b; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.8) against real PostgreSQL, as
/// the runtime role. What each quest counts — over rounds played through each game's own store, read as the all-games history reads them: a
/// round that ended, on the business day of its END —, and its reward: one ledger transfer out of the promotion budget, once a player, quest
/// and period, decided under the ledger's locks; refused, nothing written, when the budget is short.
/// </summary>
public sealed class QuestStoreTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

    /// <summary>Tiến Lên Miền Nam of the generation-B portals: a hold per round (V584), D4's and one of N3's.</summary>
    private const short TienLen = 3001;

    /// <summary>Xóc Đĩa's Chẵn: four red coins win it.</summary>
    private const int Even = 2;

    /// <summary>Tài: 2 + 5 + 6 = 13.</summary>
    private static readonly TaiXiuDice Thirteen = new(2, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- The catalog ----

    /// <summary>
    /// V775 brings the eight quests the owner chose, the day's first; the runtime role reads them and may not change one, nor a counted round
    /// or a claim; the CHECKs hold the catalog to what the client can draw (the code the client special-cases, a text that would draw a top-up
    /// button, a reward of nothing).
    /// </summary>
    [Fact]
    public async Task The_catalog_is_the_eight_quests_and_neither_it_nor_a_round_or_a_claim_is_the_runtimes_to_change()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(Funds, Ct);

        Assert.Equal(
            "D1 t 1 20 20000 vgmn_100,D2 t 2 1000000 10000 vgmn_101,D3 t 1 50 10000 vgmn_199,D4 t 1 10 15000 vgcg_11,D5 t 3 5 20000 vgcg_9,"
            + "N1 f 1 100 50000 vgmn_100,N2 f 2 100000000 200000 -,N3 f 3 50 100000 -",
            await db.ScalarAsync<string>(
                """
                SELECT string_agg(concat_ws(' ', code, CASE WHEN daily THEN 't' ELSE 'f' END, measure, target, reward, coalesce(lobby_game_id, '-')),
                                  ',' ORDER BY daily DESC, position, id)
                  FROM lobby.quest WHERE enabled
                """));
        Assert.Equal("t f t", await db.ScalarAsync<string>(
            "SELECT concat_ws(' ', bool_or(card_tables) FILTER (WHERE code = 'D4'), bool_or(card_tables) FILTER (WHERE code = 'N2'), bool_or(card_tables) FILTER (WHERE code = 'N3')) FROM lobby.quest"));
        Assert.Equal(Codes, (await StoreOver(db).BoardAsync(player.Id, Ct)).Select(quest => quest.Code));

        await CountedAsync(db, player.Id, LedgerReferenceKind.GameRound, 100, 1);
        await db.Ledger.EnsureAccountAsync(AccountKind.PromoBudget, null, Ct);
        await ExecuteAsync(db, $"INSERT INTO lobby.quest_claim (player_id, quest_id, daily, period, amount) VALUES ({player.Id}, 6, false, 'once', 50000)");
        foreach (var change in new[]
                 {
                     "UPDATE lobby.quest SET reward = 1 WHERE code = 'D1'",
                     "INSERT INTO lobby.quest (id, code, daily, title, content, measure, target, reward, position) VALUES (9, 'X1', true, 'x', 'x', 1, 1, 1, 9)",
                     $"UPDATE lobby.quest_round SET net = 5 WHERE player_id = {player.Id}",
                     $"DELETE FROM lobby.quest_round WHERE player_id = {player.Id}",
                     $"UPDATE lobby.quest_claim SET amount = 1 WHERE player_id = {player.Id}",
                     $"DELETE FROM lobby.quest_claim WHERE player_id = {player.Id}",
                 })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await using var command = db.App.CreateCommand(change);
                await command.ExecuteNonQueryAsync(Ct);
            });
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        // Not even the owner changes a counted round or a claim.
        foreach (var change in new[]
                 {
                     $"UPDATE lobby.quest_round SET net = 5 WHERE player_id = {player.Id}",
                     $"DELETE FROM lobby.quest_claim WHERE player_id = {player.Id}",
                 })
        {
            Assert.Equal("QST01", (await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db, change))).SqlState);
        }

        foreach (var wrong in new[]
                 {
                     "UPDATE lobby.quest SET reward = 0 WHERE code = 'D1'",
                     "UPDATE lobby.quest SET code = 'KDG01' WHERE code = 'D1'",
                     "UPDATE lobby.quest SET content = 'Nạp qua thẻ cào' WHERE code = 'N2'",
                     "UPDATE lobby.quest SET games = '{}' WHERE code = 'D1'",
                 })
        {
            Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db, wrong))).SqlState);
        }
    }

    // ---- What a quest counts ----

    /// <summary>
    /// One player's rounds of each quest's games, played through each game's store: Tài Xỉu (100) won and lost, one refunded whole (no round)
    /// and one still taking bets (none yet — once it has ended, it is one); Tài Xỉu MD5 (2100), Mini Poker (199, a spin lost and one won: its
    /// stake from its own row, the ledger nets it with the win), Tiến Lên at a table (3001, won), Xóc Đĩa (2009, won). Each quest counts its own: rounds, the stake, the rounds won; N2 every game's stake but the card tables'.
    /// A second read counts nothing again.
    /// </summary>
    [Fact]
    public async Task Each_quest_counts_the_ended_rounds_of_its_games_as_their_stores_played_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var tx = new TaiXiuWorld(db);
        var me = await tx.PlayerAsync(Funds, Ct);
        var other = await tx.PlayerAsync(Funds, Ct);
        var store = StoreOver(db);

        // Tài Xỉu: won (Tài 10,000 against 10,000), lost (Xỉu 5,000 against 5,000).
        var lease = await tx.LeaseAsync(cancellationToken: Ct);
        await PlayTaiXiuAsync(tx, lease, (me, TaiXiuSide.Tai, 10_000), (other, TaiXiuSide.Xiu, 10_000));
        await PlayTaiXiuAsync(tx, lease, (me, TaiXiuSide.Xiu, 5_000), (other, TaiXiuSide.Tai, 5_000));
        // Refunded whole: no round.
        var refunded = await tx.OpenAsync(lease, Ct);
        await tx.Store.PostBetBatchAsync(TaiXiuWorld.Batch(refunded.Id, TaiXiuWorld.Bet(me, TaiXiuSide.Tai, 2_000)), Ct);
        Assert.True(await tx.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await tx.Store.VoidAsync(lease, refunded.Id, Ct));

        // Tài Xỉu MD5: 10,000 staked.
        var md5 = new TaiXiuMd5World(db);
        var md5Lease = await md5.StartAsync(Ct);
        var md5Round = await md5.OpenAsync(md5Lease, Ct);
        Assert.Single((await md5.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(md5Round.Id, TaiXiuMd5World.Bet(me, TaiXiuSide.Tai, 10_000)), Ct)).Taken);
        await md5.CloseAsync(md5Lease, md5Round.Id, Ct);
        Assert.True(await md5.Store.SettleAsync(md5Lease, md5Round.Id, Ct));

        // Mini Poker: two spins of 100, one lost, one won (a pair of queens, 250): a spin is ONE ledger transaction, its stake and its win netted
        // on the main account — the won one moved nothing out of it, and is a spin staked all the same.
        var slots = await SlotWorld.CreateAsync(db, Ct);
        await slots.OrderAsync(me, MiniPokerMachine.Gid, SlotWorld.NothingHand, Ct);
        Assert.NotNull((await slots.SpinAsync(me, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken);
        await slots.OrderAsync(me, MiniPokerMachine.Gid, SlotWorld.QueensHand, Ct);
        Assert.Equal(250, (await slots.SpinAsync(me, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken!.Won);

        // Tiến Lên (3001) at a table of 1,000: won 7,000.
        var cards = await CardTableWorld.CreateAsync(db);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(TienLen, open: true, "the tests", "open for the tests", Ct));
        var table = await cards.TableAsync(seats: 2, game: TienLen);
        await cards.SitAsync(table, 0, me);
        await cards.SitAsync(table, 1, other);
        var cardRound = await cards.RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await cards.Store.HoldAsync(cards.HoldOf(cardRound, table, me, other) with { GameId = TienLen }, Ct));
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await cards.Store.SettleAsync(cards.SettlementOf(cardRound, 7_000, 7_000, -7_000), Ct));

        // Xóc Đĩa (2009): Chẵn 10,000 on four red coins, won.
        var xocDia = await XocDiaWorld.CreateAsync(db, Ct);
        var xocDiaLease = await xocDia.LeaseAsync(cancellationToken: Ct);
        var xocDiaRound = await xocDia.BettingAsync(xocDiaLease, XocDiaWorld.Table100, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        await xocDia.BetAsync(xocDiaRound.Id, Ct, XocDiaWorld.Request(me, (Even, 10_000)));
        await xocDia.ShiftAsync(xocDiaRound.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await xocDia.Store.CloseAsync(xocDiaLease, xocDiaRound.Id, Ct));
        Assert.True(await xocDia.Store.SettleAsync(xocDiaLease, xocDiaRound.Id, Ct));

        // Still taking bets: alone on Tài.
        var inPlay = await tx.OpenAsync(lease, Ct);
        await tx.Store.PostBetBatchAsync(TaiXiuWorld.Batch(inPlay.Id, TaiXiuWorld.Bet(me, TaiXiuSide.Tai, 1_000)), Ct);

        var board = await store.BoardAsync(me.Id, Ct);
        // N2: 10,000 + 5,000 (Tài Xỉu) + 10,000 (MD5) + 200 (Mini Poker) + 10,000 (Xóc Đĩa) — not the table's stake.
        Assert.Equal(
            [("D1", 2L), ("D2", 10_000L), ("D3", 2L), ("D4", 1L), ("D5", 1L), ("N1", 2L), ("N2", 35_200L), ("N3", 1L)],
            board.Select(quest => (quest.Code, quest.Progress)));
        Assert.All(board, quest => Assert.Equal(QuestStatus.Started, quest.Status));
        // The rounds the read wrote: the seven that ended, each once.
        Assert.Equal(7L, await db.ScalarAsync<long>($"SELECT count(*) FROM lobby.quest_round WHERE player_id = {me.Id}"));
        Assert.Equal(
            $"{LedgerReferenceKind.TableRound} {TienLen} 1000 6860",
            await db.ScalarAsync<string>($"SELECT concat_ws(' ', reference_kind, game_id, stake, net) FROM lobby.quest_round WHERE player_id = {me.Id} AND reference_kind = {LedgerReferenceKind.TableRound} AND round_id = {cardRound}"));

        // The other player: the two Tài Xỉu rounds and the table it lost.
        Assert.Equal(
            [("D1", 2L), ("D4", 1L), ("N2", 15_000L), ("N3", 0L)],
            (await store.BoardAsync(other.Id, Ct)).Where(quest => quest.Code is "D1" or "D4" or "N2" or "N3").Select(quest => (quest.Code, quest.Progress)));

        // Read again: nothing counted twice. The round taking bets ends: counted at the next read — alone on Tài, so the balancing gave its
        // stake back and it played nothing: a round of D1's and N1's, 0 of N2's stake (package 1b).
        Assert.Equal(2, Quest(await store.BoardAsync(me.Id, Ct), "D1").Progress);
        await tx.MakeDueAsync(inPlay.Id, Ct);
        Assert.True(await tx.Store.CloseAsync(lease, inPlay.Id, Thirteen, Ct));
        Assert.True(await tx.Store.SettleAsync(lease, inPlay.Id, Ct));
        board = await store.BoardAsync(me.Id, Ct);
        Assert.Equal((3L, 3L, 35_200L), (Quest(board, "D1").Progress, Quest(board, "N1").Progress, Quest(board, "N2").Progress));
        Assert.Equal(8L, await db.ScalarAsync<long>($"SELECT count(*) FROM lobby.quest_round WHERE player_id = {me.Id}"));
    }

    /// <summary>
    /// A round whose stake came back inside it is a round played that staked NOTHING (the lead, 2026-12-27, the lead's own example): alone on
    /// Tài for 1,000,000, settled — the balancing gives the whole stake back, nobody held the other side. D1 and N1 count the round, N2 counts
    /// 0 of its stake, and lobby.quest_round holds it with stake 0. Counted, that lone bet would finish a stake quest and take its reward out
    /// of the promotion budget for money that never stood against anything — N2's target here brought down to it to show it refused.
    /// </summary>
    [Fact]
    public async Task A_round_given_back_whole_is_a_round_played_that_staked_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var tx = new TaiXiuWorld(db);
        var me = await tx.PlayerAsync(Funds, Ct);
        var store = StoreOver(db);
        await FundAsync(db, 1_000_000);
        await ExecuteAsync(db, "UPDATE lobby.quest SET target = 1000000 WHERE code = 'N2'");

        var lease = await tx.LeaseAsync(cancellationToken: Ct);
        var alone = await PlayTaiXiuAsync(tx, lease, (me, TaiXiuSide.Tai, 1_000_000));
        Assert.Equal(Funds, await tx.BalanceAsync(me.Main, Ct));

        var board = await store.BoardAsync(me.Id, Ct);
        Assert.Equal(
            [("D1", 1L, QuestStatus.Started), ("N1", 1L, QuestStatus.Started), ("N2", 0L, QuestStatus.Started)],
            board.Where(quest => quest.Code is "D1" or "N1" or "N2").Select(quest => (quest.Code, quest.Progress, quest.Status)));
        // The row: the round is there, its stake 0 (the CHECK allowed 1 and up before V840) and its net 0.
        Assert.Equal(
            "0 0",
            await db.ScalarAsync<string>($"SELECT concat_ws(' ', stake, net) FROM lobby.quest_round WHERE player_id = {me.Id} AND round_id = {alone}"));
        Assert.Equal(new QuestClaimOutcome.Refused(QuestRefusal.NotFinished), await store.ClaimAsync(me.Id, "N2", "normal", Ct));
        Assert.Equal(1_000_000, await BudgetAsync(db));
    }

    /// <summary>
    /// What each quest counts, its games and its measure, over counted rounds: a daily quest today's alone, a standing one every day's; D2 the
    /// stake, at most its target; N2 every game's stake — Bắn Cá (2400) and Xì Dách (2422) too (the lead, C3b Q3) — but a card table's
    /// (reference kinds 3 and 9); N3 the rounds won at the card tables of its six games, Liêng's table-stack rounds among them.
    /// </summary>
    [Fact]
    public async Task Each_quest_counts_its_own_games_by_its_own_measure_on_its_own_days()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var me = await new TaiXiuWorld(db).PlayerAsync(Funds, Ct);
        var yesterday = Calendar.StartOf(Calendar.BusinessDayOf(DateTimeOffset.UtcNow)) - TimeSpan.FromMinutes(1);

        await CountedAsync(db, me.Id, LedgerReferenceKind.GameRound, 100, 3, net: -1_000);
        await CountedAsync(db, me.Id, LedgerReferenceKind.GameRound, 100, 2, endedAt: yesterday);
        await CountedAsync(db, me.Id, LedgerReferenceKind.GameRound, 2100, 2, stake: 600_000);
        await CountedAsync(db, me.Id, LedgerReferenceKind.SlotSpin, 199, 4);
        await CountedAsync(db, me.Id, LedgerReferenceKind.TableRound, TienLen, 1, net: 500);
        await CountedAsync(db, me.Id, LedgerReferenceKind.TableRound, TienLen, 1, net: -500);
        await CountedAsync(db, me.Id, LedgerReferenceKind.TableRound, 1, 1, net: 500);
        await CountedAsync(db, me.Id, LedgerReferenceKind.TableStackRound, 2005, 1, net: 2_000);
        await CountedAsync(db, me.Id, LedgerReferenceKind.XocDiaRound, 2009, 2, net: 1_000);
        await CountedAsync(db, me.Id, LedgerReferenceKind.XocDiaRound, 2009, 1, net: -1_000);
        await CountedAsync(db, me.Id, LedgerReferenceKind.BanCaSession, 2400, 1, stake: 5_000);
        await CountedAsync(db, me.Id, LedgerReferenceKind.XiDachRound, 2422, 1, stake: 7_000);

        var board = await StoreOver(db).BoardAsync(me.Id, Ct);
        // N2: 3,000 + 2,000 (100, today's and yesterday's) + 1,200,000 (2100) + 4,000 (199) + 3,000 (2009) + 5,000 (2400) + 7,000 (2422).
        Assert.Equal(
            [
                ("D1", 3L, QuestStatus.Started), ("D2", 1_000_000L, QuestStatus.Finished), ("D3", 4L, QuestStatus.Started), ("D4", 2L, QuestStatus.Started),
                ("D5", 2L, QuestStatus.Started), ("N1", 5L, QuestStatus.Started), ("N2", 1_224_000L, QuestStatus.Started), ("N3", 2L, QuestStatus.Started),
            ],
            board.Select(quest => (quest.Code, quest.Progress, quest.Status)));
    }

    /// <summary>
    /// A round's day is the business day (Asia/Ho_Chi_Minh) of its END — its last ledger transaction —, never of its loser's last movement, which is
    /// the bet: a Tài Xỉu round bet at 23:59:30 and settled at 00:00:30 is a round of the new day; one bet and settled before midnight is the old
    /// day's, counted by the standing quest alone.
    /// </summary>
    [Fact]
    public async Task A_round_counts_on_the_business_day_it_ended_not_on_the_day_its_loser_last_moved()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var tx = new TaiXiuWorld(db);
        var lease = await tx.LeaseAsync(cancellationToken: Ct);
        var me = await tx.PlayerAsync(Funds, Ct);
        var other = await tx.PlayerAsync(Funds, Ct);
        // The last midnight in Vietnam on the database's clock: the day the rounds are moved around.
        var midnight = Calendar.StartOf(Calendar.BusinessDayOf(new DateTimeOffset(await db.ScalarAsync<DateTime>("SELECT now()"), TimeSpan.Zero)));

        var before = await PlayTaiXiuAsync(tx, lease, (me, TaiXiuSide.Xiu, 3_000), (other, TaiXiuSide.Tai, 3_000));
        var across = await PlayTaiXiuAsync(tx, lease, (me, TaiXiuSide.Xiu, 4_000), (other, TaiXiuSide.Tai, 4_000));
        await MoveRoundAsync(db, before, me.Main, bet: midnight - TimeSpan.FromMinutes(5), end: midnight - TimeSpan.FromMinutes(4));
        await MoveRoundAsync(db, across, me.Main, bet: midnight - TimeSpan.FromSeconds(30), end: midnight + TimeSpan.FromSeconds(30));
        // Read last ten minutes before midnight (an hour before the mark): both rounds are met.
        await ExecuteAsync(
            db,
            $"INSERT INTO lobby.quest_scan (player_id, scanned_to) VALUES ({me.Id}, '{(midnight - TimeSpan.FromMinutes(10) + QuestStore.LookBack).UtcDateTime:O}')");

        var board = await StoreOver(db, new FakeTimeProvider(midnight + TimeSpan.FromMinutes(1))).BoardAsync(me.Id, Ct);

        Assert.Equal((1L, 2L), (Quest(board, "D1").Progress, Quest(board, "N1").Progress));
        Assert.Equal(
            midnight + TimeSpan.FromSeconds(30),
            new DateTimeOffset(await db.ScalarAsync<DateTime>($"SELECT ended_at FROM lobby.quest_round WHERE player_id = {me.Id} AND reference_kind = {LedgerReferenceKind.GameRound} AND round_id = {across}"), TimeSpan.Zero));
    }

    /// <summary>
    /// Two reads of one player at once — two list calls of two tabs — each meet the same rounds: each round is counted once (the primary key of
    /// lobby.quest_round), whoever writes it first.
    /// </summary>
    [Fact]
    public async Task Two_reads_of_one_player_count_each_of_its_rounds_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var tx = new TaiXiuWorld(db);
        var lease = await tx.LeaseAsync(cancellationToken: Ct);
        var me = await tx.PlayerAsync(Funds, Ct);
        var other = await tx.PlayerAsync(Funds, Ct);
        for (var i = 0; i < 3; i++)
        {
            await PlayTaiXiuAsync(tx, lease, (me, TaiXiuSide.Tai, 1_000), (other, TaiXiuSide.Xiu, 1_000));
        }

        var store = StoreOver(db);
        var first = await store.ReadNewRoundsAsync(me.Id, Ct);
        var second = await store.ReadNewRoundsAsync(me.Id, Ct);
        Assert.Equal(3, first.Count);
        Assert.Equal(first, second);
        await store.RecordAsync(me.Id, first, DateTimeOffset.UtcNow, Ct);
        await store.RecordAsync(me.Id, second, DateTimeOffset.UtcNow, Ct);

        Assert.Equal(3L, await db.ScalarAsync<long>($"SELECT count(*) FROM lobby.quest_round WHERE player_id = {me.Id}"));
        // And ten lists at once: still three.
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(() => store.BoardAsync(me.Id, Ct), Ct)));
        Assert.Equal(3, Quest(await store.BoardAsync(me.Id, Ct), "D1").Progress);
        Assert.Equal(3L, await db.ScalarAsync<long>($"SELECT count(*) FROM lobby.quest_round WHERE player_id = {me.Id}"));
    }

    // ---- A claim ----

    /// <summary>
    /// D1 done and claimed: one transfer of its reward out of the promotion budget into the player's main account, keyed by the player, the quest
    /// and the day, referenced as the quest's reward; the board shows it received. Claimed again (an answer that never came): the same OK, paid once.
    /// </summary>
    [Fact]
    public async Task A_finished_quest_is_paid_once_out_of_the_budget_and_shown_received()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var me = await new TaiXiuWorld(db).PlayerAsync(Funds, Ct);
        await FundAsync(db, 1_000_000);
        await DailyTaiXiuDoneAsync(db, me.Id);
        var store = StoreOver(db);
        Assert.Equal(QuestStatus.Finished, Quest(await store.BoardAsync(me.Id, Ct), "D1").Status);

        Assert.Equal(new QuestClaimOutcome.Paid(20_000, Funds + 20_000), await store.ClaimAsync(me.Id, "D1", "daily", Ct));

        Assert.Equal(Funds + 20_000, await db.Ledger.GetBalanceAsync(me.Main, Ct));
        Assert.Equal(980_000, await BudgetAsync(db));
        var day = QuestStore.PeriodOf(daily: true, Calendar.BusinessDayOf(DateTimeOffset.UtcNow));
        Assert.Equal(
            $"{(short)TransactionKind.Transfer} quest:{me.Id}:D1:{day} 2",
            await db.ScalarAsync<string>(
                $"""
                SELECT concat_ws(' ', t.kind, t.idempotency_key, (SELECT count(*) FROM ledger.entry AS e WHERE e.transaction_id = t.id))
                  FROM ledger.transaction AS t WHERE t.reference_kind = {LedgerReferenceKind.QuestReward} AND t.reference_id = 1
                """));
        Assert.Equal($"{me.Id} 1 {day} 20000", await db.ScalarAsync<string>("SELECT concat_ws(' ', player_id, quest_id, period, amount) FROM lobby.quest_claim"));
        var received = Quest(await store.BoardAsync(me.Id, Ct), "D1");
        Assert.Equal((QuestStatus.Received, 20L), (received.Status, received.Progress));

        Assert.Equal(new QuestClaimOutcome.AlreadyPaid(20_000), await store.ClaimAsync(me.Id, "D1", "daily", Ct));
        Assert.Equal(Funds + 20_000, await db.Ledger.GetBalanceAsync(me.Main, Ct));
        Assert.Equal(980_000, await BudgetAsync(db));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.QuestReward}"));
    }

    /// <summary>Claims of one quest sent at once (a double tap, two tabs): one is paid, the others told OK as paid before — one transaction, one claim.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(10)]
    public async Task Claims_of_one_quest_sent_at_once_pay_it_once(int claims)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var me = await new TaiXiuWorld(db).PlayerAsync(Funds, Ct);
        await FundAsync(db, 1_000_000);
        await DailyTaiXiuDoneAsync(db, me.Id);
        var store = StoreOver(db);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, claims).Select(_ => Task.Run(() => store.ClaimAsync(me.Id, "D1", "daily", Ct), Ct)));

        Assert.Single(outcomes.OfType<QuestClaimOutcome.Paid>());
        Assert.Equal(claims - 1, outcomes.OfType<QuestClaimOutcome.AlreadyPaid>().Count());
        Assert.Equal(Funds + 20_000, await db.Ledger.GetBalanceAsync(me.Main, Ct));
        Assert.Equal(980_000, await BudgetAsync(db));
        Assert.Equal("1 1", await db.ScalarAsync<string>(
            $"SELECT (SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.QuestReward}) || ' ' || (SELECT count(*) FROM lobby.quest_claim)"));
    }

    /// <summary>
    /// Two quests of one player claimed at once, the budget holding one reward: the budget is read under its lock, by each claim in turn — one is
    /// paid, the other refused as the budget's, nothing written for it.
    /// </summary>
    [Fact]
    public async Task Two_quests_claimed_at_once_with_a_budget_for_one_pay_one_and_refuse_the_other()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var me = await new TaiXiuWorld(db).PlayerAsync(Funds, Ct);
        await FundAsync(db, 30_000);
        await DailyTaiXiuDoneAsync(db, me.Id);
        await DailyXocDiaWonAsync(db, me.Id);
        var store = StoreOver(db);

        var outcomes = await Task.WhenAll(
            Task.Run(() => store.ClaimAsync(me.Id, "D1", "daily", Ct), Ct),
            Task.Run(() => store.ClaimAsync(me.Id, "D5", "daily", Ct), Ct));

        Assert.Single(outcomes.OfType<QuestClaimOutcome.Paid>());
        Assert.Equal(new QuestClaimOutcome.Refused(QuestRefusal.BudgetEmpty), Assert.Single(outcomes, outcome => outcome is not QuestClaimOutcome.Paid));
        Assert.Equal(10_000, await BudgetAsync(db));
        Assert.Equal(Funds + 20_000, await db.Ledger.GetBalanceAsync(me.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.quest_claim"));
    }

    /// <summary>
    /// Ten players claiming D1 at once, the budget holding three rewards: three are paid, seven refused as the budget's — never a claim that
    /// reached the budget's own floor (an unknown) for a budget read before its lock.
    /// </summary>
    [Fact]
    public async Task Players_claiming_at_once_are_paid_while_the_budget_lasts_and_refused_as_the_budgets_after()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var players = new List<TestPlayer>();
        for (var i = 0; i < 10; i++)
        {
            var player = await world.PlayerAsync(Funds, Ct);
            await DailyTaiXiuDoneAsync(db, player.Id);
            players.Add(player);
        }

        await FundAsync(db, 60_000);
        var store = StoreOver(db);

        var outcomes = await Task.WhenAll(players.Select(player => Task.Run(() => store.ClaimAsync(player.Id, "D1", "daily", Ct), Ct)));

        Assert.Equal(3, outcomes.OfType<QuestClaimOutcome.Paid>().Count());
        Assert.Equal(7, outcomes.Count(outcome => outcome == new QuestClaimOutcome.Refused(QuestRefusal.BudgetEmpty)));
        Assert.Equal(0, await BudgetAsync(db));
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.quest_claim"));
    }

    /// <summary>
    /// The budget short of the reward: refused with the budget's words, nothing written — no claim, no transaction, the key unused —, the quest
    /// still done; once the budget is filled, the same claim is paid.
    /// </summary>
    [Fact]
    public async Task A_budget_short_of_the_reward_refuses_the_claim_writes_nothing_and_leaves_the_quest_done()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var me = await new TaiXiuWorld(db).PlayerAsync(Funds, Ct);
        await FundAsync(db, 19_999);
        await DailyTaiXiuDoneAsync(db, me.Id);
        var store = StoreOver(db);
        var transactions = await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction");

        Assert.Equal(new QuestClaimOutcome.Refused(QuestRefusal.BudgetEmpty), await store.ClaimAsync(me.Id, "D1", "daily", Ct));

        Assert.Equal(transactions, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.quest_claim"));
        Assert.Equal((Funds, 19_999L), (await db.Ledger.GetBalanceAsync(me.Main, Ct), await BudgetAsync(db)));
        Assert.Equal(QuestStatus.Finished, Quest(await store.BoardAsync(me.Id, Ct), "D1").Status);

        await FundAsync(db, 1);
        Assert.IsType<QuestClaimOutcome.Paid>(await store.ClaimAsync(me.Id, "D1", "daily", Ct));
        Assert.Equal(0, await BudgetAsync(db));
    }

    /// <summary>
    /// The key of a claim paid once, sent again for another reward (the quest's reward changed since): the ledger refuses the key's other
    /// intent; the claim is unknown — never paid again, never compensated.
    /// </summary>
    [Fact]
    public async Task A_claim_paid_once_and_sent_again_for_another_reward_is_unknown_and_never_paid_twice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var me = await new TaiXiuWorld(db).PlayerAsync(Funds, Ct);
        await FundAsync(db, 1_000_000);
        await DailyTaiXiuDoneAsync(db, me.Id);
        var store = StoreOver(db);
        Assert.IsType<QuestClaimOutcome.Paid>(await store.ClaimAsync(me.Id, "D1", "daily", Ct));

        await ExecuteAsync(db, "UPDATE lobby.quest SET reward = 25000 WHERE code = 'D1'");

        Assert.IsType<QuestClaimOutcome.Unknown>(await store.ClaimAsync(me.Id, "D1", "daily", Ct));
        Assert.Equal((Funds + 20_000, 980_000L), (await db.Ledger.GetBalanceAsync(me.Main, Ct), await BudgetAsync(db)));
        Assert.Equal("1 1", await db.ScalarAsync<string>(
            $"SELECT (SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.QuestReward}) || ' ' || (SELECT count(*) FROM lobby.quest_claim)"));
    }

    /// <summary>
    /// A quest not done, a code the catalog has not, a code of the other group, a group the client does not send, a quest turned off: refused,
    /// nothing written.
    /// </summary>
    [Fact]
    public async Task A_quest_not_done_unknown_off_or_of_the_other_group_is_refused_with_nothing_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var me = await new TaiXiuWorld(db).PlayerAsync(Funds, Ct);
        await FundAsync(db, 1_000_000);
        await CountedAsync(db, me.Id, LedgerReferenceKind.GameRound, 100, 19);
        await DailyXocDiaWonAsync(db, me.Id);
        await ExecuteAsync(db, "UPDATE lobby.quest SET enabled = false WHERE code = 'D5'");
        var store = StoreOver(db);
        var transactions = await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction");

        Assert.Equal(new QuestClaimOutcome.Refused(QuestRefusal.NotFinished), await store.ClaimAsync(me.Id, "D1", "daily", Ct));
        Assert.Equal(new QuestClaimOutcome.Refused(QuestRefusal.NotFinished), await store.ClaimAsync(me.Id, "N2", "normal", Ct));
        foreach (var (code, type) in new (string?, string?)[] { ("X9", "daily"), ("D1", "normal"), ("N1", "daily"), ("D1", "DAILY"), ("D5", "daily"), (null, "daily"), ("D1", null), ("KDG01", "daily") })
        {
            Assert.Equal(new QuestClaimOutcome.Refused(QuestRefusal.NoSuchQuest), await store.ClaimAsync(me.Id, code, type, Ct));
        }

        Assert.Equal(transactions, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.quest_claim"));
        Assert.DoesNotContain("D5", (await store.BoardAsync(me.Id, Ct)).Select(quest => quest.Code));
    }

    /// <summary>
    /// A daily quest is counted again from 00:00 Vietnam time — yesterday's, done and paid or done and never claimed, is gone (the lead, C3b Q4) —;
    /// a standing one is paid once an account, its claim received for good.
    /// </summary>
    [Fact]
    public async Task A_daily_quest_starts_again_at_midnight_and_a_standing_one_is_paid_once_for_good()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var me = await new TaiXiuWorld(db).PlayerAsync(Funds, Ct);
        await FundAsync(db, 1_000_000);
        await CountedAsync(db, me.Id, LedgerReferenceKind.GameRound, 100, 100);
        await DailyXocDiaWonAsync(db, me.Id);
        var now = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var store = StoreOver(db, now);
        Assert.Equal(new QuestClaimOutcome.Paid(20_000, Funds + 20_000), await store.ClaimAsync(me.Id, "D1", "daily", Ct));
        Assert.Equal(new QuestClaimOutcome.Paid(50_000, Funds + 70_000), await store.ClaimAsync(me.Id, "N1", "normal", Ct));

        now.Advance(TimeSpan.FromDays(1));

        var board = await store.BoardAsync(me.Id, Ct);
        Assert.Equal(
            [("D1", QuestStatus.Started, 0L), ("D5", QuestStatus.Started, 0L), ("N1", QuestStatus.Received, 100L)],
            board.Where(quest => quest.Code is "D1" or "D5" or "N1").Select(quest => (quest.Code, quest.Status, quest.Progress)));
        Assert.Equal(new QuestClaimOutcome.Refused(QuestRefusal.NotFinished), await store.ClaimAsync(me.Id, "D1", "daily", Ct));
        Assert.Equal(new QuestClaimOutcome.Refused(QuestRefusal.NotFinished), await store.ClaimAsync(me.Id, "D5", "daily", Ct));
        Assert.Equal(new QuestClaimOutcome.AlreadyPaid(50_000), await store.ClaimAsync(me.Id, "N1", "normal", Ct));
        Assert.Equal(Funds + 70_000, await db.Ledger.GetBalanceAsync(me.Main, Ct));
    }

    /// <summary>The transition "not paid → paid" is lobby.quest_claim's primary key: a second claim of one player, quest and period is refused by it.</summary>
    [Fact]
    public async Task A_second_claim_of_one_player_quest_and_period_is_refused_by_the_claims_primary_key()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var me = await new TaiXiuWorld(db).PlayerAsync(Funds, Ct);
        const string Claim = "INSERT INTO lobby.quest_claim (player_id, quest_id, daily, period, amount) VALUES ($1, 1, true, '2026-12-24', 20000)";
        await using (var first = db.App.CreateCommand(Claim))
        {
            first.Parameters.AddWithValue(me.Id);
            Assert.Equal(1, await first.ExecuteNonQueryAsync(Ct));
        }

        await using var second = db.App.CreateCommand(Claim);
        second.Parameters.AddWithValue(me.Id);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => second.ExecuteNonQueryAsync(Ct));
        Assert.Equal((PostgresErrorCodes.UniqueViolation, "pk_quest_claim"), (refused.SqlState, refused.ConstraintName));
    }

    /// <summary>A Tài Xỉu round of these bets, settled on 13 (Tài): its id.</summary>
    private static async Task<long> PlayTaiXiuAsync(TaiXiuWorld world, TaiXiuLease lease, params (TestPlayer Player, TaiXiuSide Side, long Amount)[] bets)
    {
        var round = await world.OpenAsync(lease, Ct);
        foreach (var (player, side, amount) in bets)
        {
            await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(player, side, amount)), Ct);
        }

        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        return round.Id;
    }

    /// <summary>
    /// A round's transactions moved in time, as the owner: the one that moved <paramref name="loser"/>'s account (its bet) to <paramref name="bet"/>,
    /// every other to <paramref name="end"/>; their entries with them.
    /// </summary>
    private static Task MoveRoundAsync(TestDatabase db, long roundId, AccountId loser, DateTimeOffset bet, DateTimeOffset end) =>
        AsOwnerAsync(
            db,
            $"""
            UPDATE ledger.transaction AS t
               SET created_at = CASE WHEN EXISTS (SELECT 1 FROM ledger.entry AS e WHERE e.transaction_id = t.id AND e.account_id = {loser.Value})
                                     THEN '{bet.UtcDateTime:O}'::timestamptz ELSE '{end.UtcDateTime:O}'::timestamptz END
             WHERE t.reference_kind = {LedgerReferenceKind.GameRound} AND t.reference_id = {roundId};
            UPDATE ledger.entry AS e SET created_at = t.created_at
              FROM ledger.transaction AS t
             WHERE e.transaction_id = t.id AND t.reference_kind = {LedgerReferenceKind.GameRound} AND t.reference_id = {roundId};
            """);
}
