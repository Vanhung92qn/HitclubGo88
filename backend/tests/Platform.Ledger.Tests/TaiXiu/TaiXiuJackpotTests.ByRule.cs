using Games.TaiXiu;
using Games.TaiXiu.Classic;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Correctness;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// Tài Xỉu's jackpot popped by the round's own result (docs/THIET-KE-HU.md §13.8, the clients' rules image; the lead 2026-12-17): 1-1-1
/// when the bets the round's session detail (1007) lists on Xỉu are an even number, 6-6-6 when those on Tài are — a bet of a player or a
/// bot one, a crowd chunk as many as its shares, a bet given back whole one. The final dice decide, whoever laid them (the driver, a set
/// result, auto-lose); an admin's pop comes first, and a round pops once. Shared as an admin's pop is (by what each matched), a real
/// player's share paid by the house before the settlement. Expected numbers are worked by hand.
/// </summary>
public sealed partial class TaiXiuJackpotTests
{
    private static readonly Dice OneOneOne = new(1, 1, 1);
    private static readonly Dice SixSixSix = new(6, 6, 6);

    /// <summary>
    /// On Xỉu a real player (10,000) and a bot (10,000) — two bets —, on Tài a real player (20,000); the driver rolls 1-1-1. 20,000 matched a
    /// side: 400 in, 2,000,400 popped on Xỉu by the rule — a row born popped (origin 2), shared half and half, the pool back to its seed;
    /// the 1003 tells it as an admin's pop. The real player's share comes from the house before the settlement; the round settles as with
    /// no jackpot; the books and every check are clean.
    /// </summary>
    [Fact]
    public async Task One_one_one_with_two_bets_on_xiu_pops_xiu_by_the_rule_and_the_house_pays_its_real_player_before_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        var r = await table.World.PlayerAsync(1_000_000, Ct);
        var bot = await table.BotAsync(1_000_000);
        await table.BetAsync(round.Id, a, Side.Xiu, 10_000);
        await table.BetAsync(round.Id, bot, Side.Xiu, 10_000);
        await table.BetAsync(round.Id, r, Side.Tai, 20_000);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var houseBefore = await db.Ledger.GetBalanceAsync(house, Ct);

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, OneOneOne, Ct));

        Assert.Equal("2:1:1:1:20000", await db.ScalarAsync<string>($"SELECT status || ':' || die1 || ':' || die2 || ':' || die3 || ':' || matched FROM game.round WHERE id = {round.Id}"));
        var pop = await db.ScalarAsync<long>($"SELECT id FROM game.jackpot_pop WHERE game_id = {GameId} AND round_id = {round.Id}");
        Assert.Equal(
            $"2:2:{round.Sid}:2:{JackpotStore.RuleAskedBy}:2000400:{{1,1,1}}:-:-:true",
            await db.ScalarAsync<string>(
                $"""
                SELECT status || ':' || origin || ':' || gn || ':' || gate || ':' || asked_by || ':' || amount || ':' || results::text || ':'
                       || coalesce(reason, '-') || ':' || coalesce(note, '-') || ':' || (decided_at IS NOT NULL)
                  FROM game.jackpot_pop WHERE id = {pop}
                """));
        Assert.Equal(Lines($"{a.Id}:name{a.Id}:10000:1000200:true", $"{bot.Id}:name{bot.Id}:10000:1000200:false"), await SharesAsync(db, pop));
        Assert.Equal($"{Seed}:{round.Id}", await db.ScalarAsync<string>($"SELECT amount || ':' || last_round_id FROM game.jackpot_pool WHERE game_id = {GameId}"));
        Assert.Equal(new TaiXiuJackpotAtClose(Seed, 2_000_400), await table.Store.ReadJackpotAtCloseAsync(round.Id, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop}"));

        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));

        var payout = JackpotStore.PayoutKey(pop);
        Assert.Equal(Entries(((int)AccountKind.PlayerMain, a.Id, 1_000_200), ((int)AccountKind.HouseCapital, null, -1_000_200)), await EntriesAsync(db, payout));
        var settle = $"tx:settle:{round.Id}";
        Assert.True(await TransactionIdAsync(db, payout) < await TransactionIdAsync(db, settle));
        // 1-1-1 is Xỉu: a and the bot paid twice less 2%; r lost.
        Assert.Equal(Entries((1, a.Id, 19_800), (1, bot.Id, 19_800), (20, round.Id, -40_000), (30, null, 400)), await EntriesAsync(db, settle));
        Assert.Equal(1_000_000 - 10_000 + 19_800 + 1_000_200, await table.World.BalanceAsync(a.Main, Ct));
        Assert.Equal(houseBefore - 1_000_200, await db.Ledger.GetBalanceAsync(house, Ct));

        // The history (1013) lists it as any pop once its round is settled.
        var listed = Assert.Single((await table.Store.ReadJackpotPopsAsync(0, 100, Ct)).Pops);
        Assert.Equal((round.Sid, (short)Side.Xiu, 2_000_400L), (listed.Sid, listed.Gate, listed.Amount));

        // 5 coin issues (two players, a bot, two pools), 3 bets, the pop's transfer, the settlement.
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 10, Ct);
        var (reconciler, _) = Reconciler(db);
        var report = await reconciler.RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>
    /// The count is of bets, not of players: a real player betting Xỉu twice and a bot once are THREE bets — odd —, and 1-1-1 pops nothing.
    /// Not one row of game.jackpot_pop; the round adds to the pool as any round does.
    /// </summary>
    [Fact]
    public async Task One_one_one_with_three_bets_on_xiu_by_two_players_pops_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        var r = await table.World.PlayerAsync(1_000_000, Ct);
        var bot = await table.BotAsync(1_000_000);
        await table.BetAsync(round.Id, a, Side.Xiu, 10_000);
        await table.BetAsync(round.Id, bot, Side.Xiu, 5_000);
        await table.BetAsync(round.Id, a, Side.Xiu, 5_000);
        await table.BetAsync(round.Id, r, Side.Tai, 20_000);

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, OneOneOne, Ct));

        Assert.Equal("1:1:1", await db.ScalarAsync<string>($"SELECT die1 || ':' || die2 || ':' || die3 FROM game.round WHERE id = {round.Id}"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
        Assert.Equal($"{Pool + 400}:{round.Id}", await db.ScalarAsync<string>($"SELECT amount || ':' || last_round_id FROM game.jackpot_pool WHERE game_id = {GameId}"));
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop}"));
    }

    /// <summary>
    /// A crowd chunk is as many bets as the session detail shows it — its shares: ONE bet row of two names on Xỉu is two bets, and 1-1-1
    /// pops Xỉu to the two crowd names (never paid); the same with three names is three, and pops nothing. The count is what the session
    /// detail lists.
    /// </summary>
    [Fact]
    public async Task A_crowd_chunk_counts_as_its_shares_as_the_session_detail_lists_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var a = await table.World.PlayerAsync(1_000_000, Ct);

        var two = await table.OpenAsync();
        await table.CrowdAsync(two.Id, Side.Xiu, (801, 10_000), (802, 10_000));
        await table.BetAsync(two.Id, a, Side.Tai, 20_000);
        await table.World.MakeDueAsync(two.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, two.Id, OneOneOne, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.bet WHERE round_id = {two.Id} AND side = 2"));

        var pop = await db.ScalarAsync<long>($"SELECT id FROM game.jackpot_pop WHERE round_id = {two.Id} AND status = 2 AND origin = 2");
        // 20,000 matched a side: 400 in, 2,000,400 to the two names.
        Assert.Equal(Lines("801:crowdname801:10000:1000200:false", "802:crowdname802:10000:1000200:false"), await SharesAsync(db, pop));
        Assert.True(await table.Store.SettleAsync(table.Lease, two.Id, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop}"));
        var detail = await table.Store.ReadSessionDetailAsync(two.Sid, 20_000, Ct);
        Assert.Equal(2, detail!.Bets.Count(bet => bet.Side == Side.Xiu));

        var three = await table.OpenAsync();
        await table.CrowdAsync(three.Id, Side.Xiu, (801, 10_000), (802, 5_000), (803, 5_000));
        await table.BetAsync(three.Id, a, Side.Tai, 20_000);
        await table.World.MakeDueAsync(three.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, three.Id, OneOneOne, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.jackpot_pop WHERE round_id = {three.Id}"));
        Assert.True(await table.Store.SettleAsync(table.Lease, three.Id, Ct));
        Assert.Equal(3, (await table.Store.ReadSessionDetailAsync(three.Sid, 20_000, Ct))!.Bets.Count(bet => bet.Side == Side.Xiu));

        var (reconciler, _) = Reconciler(db);
        var report = await reconciler.RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>
    /// A bet given back whole is still a bet the session detail lists: Xỉu holds the bot's 10,000 and then b's 10,000 against Tài's 10,000 —
    /// b's whole bet comes back, and Xỉu has two bets. 1-1-1 pops Xỉu, shared to the bot alone (b matched nothing): no share for b, nothing
    /// paid by the house.
    /// </summary>
    [Fact]
    public async Task A_bet_given_back_whole_counts_and_shares_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        var b = await table.World.PlayerAsync(1_000_000, Ct);
        var bot = await table.BotAsync(1_000_000);
        await table.BetAsync(round.Id, a, Side.Tai, 10_000);
        await table.BetAsync(round.Id, bot, Side.Xiu, 10_000);
        await table.BetAsync(round.Id, b, Side.Xiu, 10_000);

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, OneOneOne, Ct));

        var pop = await db.ScalarAsync<long>($"SELECT id FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2 AND origin = 2");
        // 10,000 matched a side: 200 in.
        Assert.Equal(Lines($"{bot.Id}:name{bot.Id}:10000:2000200:false"), await SharesAsync(db, pop));
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop}"));
        Assert.Equal(1_000_000, await table.World.BalanceAsync(b.Main, Ct));
        var detail = await table.Store.ReadSessionDetailAsync(round.Sid, 20_000, Ct);
        Assert.Equal([(10_000L, 0L), (10_000L, 10_000L)], detail!.Bets.Where(bet => bet.Side == Side.Xiu).Select(bet => (bet.Amount, bet.Refund)));
    }

    /// <summary>
    /// The rule, round by round — each bet a bot's 10,000: the pattern of a side with an even number of bets there pops that side whatever
    /// the other side holds; an odd number, another triple, or a side nobody matched on pops nothing, and writes no row.
    /// </summary>
    [Theory]
    [InlineData(6, 6, 6, 2, 1, 1)]
    [InlineData(6, 6, 6, 3, 2, null)]
    [InlineData(1, 1, 1, 1, 4, 2)]
    [InlineData(1, 1, 1, 2, 3, null)]
    [InlineData(2, 2, 2, 2, 2, null)]
    [InlineData(5, 5, 5, 4, 4, null)]
    [InlineData(1, 1, 1, 0, 2, null)]
    public async Task The_final_dice_and_the_bets_on_the_side_decide_the_pop(int first, int second, int third, int taiBets, int xiuBets, int? popped)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        for (var i = 0; i < taiBets + xiuBets; i++)
        {
            await table.BetAsync(round.Id, await table.BotAsync(1_000_000), i < taiBets ? Side.Tai : Side.Xiu, 10_000);
        }

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, new Dice(first, second, third), Ct));

        Assert.Equal($"{first}:{second}:{third}", await db.ScalarAsync<string>($"SELECT die1 || ':' || die2 || ':' || die3 FROM game.round WHERE id = {round.Id}"));
        Assert.Equal(
            popped is { } gate ? $"{gate}:2:2" : "-",
            await db.ScalarAsync<string>($"SELECT coalesce(string_agg(gate || ':' || status || ':' || origin, ','), '-') FROM game.jackpot_pop WHERE round_id = {round.Id}"));
        Assert.Equal(popped is null ? Pool + (2 * 100 * Math.Min(taiBets, xiuBets)) : Seed, await db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pool WHERE game_id = {GameId}"));
    }

    /// <summary>
    /// An admin's pop and the rule on the same round: Xỉu asked, two bets there, the driver rolling 1-1-1 — the ask pops, and the rule, which
    /// would pop the same side, writes nothing: ONE pop, the admin's (origin 1).
    /// </summary>
    [Fact]
    public async Task An_admins_pop_comes_first_and_the_round_pops_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Xiu, "the tests", null, Ct)).Stands);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 20_000);

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, OneOneOne, Ct));

        Assert.Equal($"2:1:the tests:2000400", await db.ScalarAsync<string>($"SELECT string_agg(status || ':' || origin || ':' || asked_by || ':' || amount, ',') FROM game.jackpot_pop WHERE round_id = {round.Id}"));
        Assert.Equal($"{Seed}:{round.Id}", await db.ScalarAsync<string>($"SELECT amount || ':' || last_round_id FROM game.jackpot_pool WHERE game_id = {GameId}"));
    }

    /// <summary>
    /// A set result of 1-1-1 over an ask on Tài: the set result comes first and cancels the ask (as ever), and the round's own result —
    /// 1-1-1, two bets on Xỉu — pops Xiu by the rule: the cancelled ask (origin 1) and the pop (origin 2) side by side, the ask's reason
    /// saying the round popped by the rule (a set result the rule does not pop keeps the plain one: the test of a result set after the ask).
    /// </summary>
    [Fact]
    public async Task A_set_result_of_one_one_one_cancels_the_ask_and_pops_xiu_by_the_rule()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        var first = await table.BotAsync(1_000_000);
        var second = await table.BotAsync(1_000_000);
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Tai, "the tests", null, Ct)).Stands);
        await table.BetAsync(round.Id, a, Side.Tai, 10_000);
        await table.BetAsync(round.Id, first, Side.Xiu, 5_000);
        await table.BetAsync(round.Id, second, Side.Xiu, 5_000);
        await ExecuteAsync(db, "INSERT INTO game.taixiu_result_override (game_id, die1, die2, die3, created_by) VALUES (100, 1, 1, 1, 'admin:owner')");

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, Thirteen, Ct));

        Assert.Equal("1:1:1", await db.ScalarAsync<string>($"SELECT die1 || ':' || die2 || ':' || die3 FROM game.round WHERE id = {round.Id}"));
        Assert.Equal(
            $"1:3:1:{JackpotStore.Reasons.ForcedAtClosePoppedByRule(round.Sid)},2:2:2:-",
            await db.ScalarAsync<string>($"SELECT string_agg(gate || ':' || status || ':' || origin || ':' || coalesce(reason, '-'), ',' ORDER BY id) FROM game.jackpot_pop WHERE round_id = {round.Id}"));
        var pop = await db.ScalarAsync<long>($"SELECT id FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2");
        // 10,000 matched a side: 200 in, 2,000,200 half and half.
        Assert.Equal(Lines($"{first.Id}:name{first.Id}:5000:1000100:false", $"{second.Id}:name{second.Id}:5000:1000100:false"), await SharesAsync(db, pop));
    }

    /// <summary>
    /// Auto-lose at 100% over a real player on Tài forces Xỉu; its dice — laid here as 1-1-1 by the store's test seam — are the round's final
    /// dice, and with two bets on Xỉu the rule pops Xỉu.
    /// </summary>
    [Fact]
    public async Task Dice_auto_lose_lays_are_the_final_dice_the_rule_reads()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var store = new TaiXiuRoundStore(db.App, db.Ledger, TimeProvider.System, TaiXiuClassicGame.GameId, On) { AutoLoseDice = new Faces(1) };
        await ExecuteAsync(db, "INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES (100, true, 100, 'admin:owner')");
        var round = await table.OpenAsync();
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        await table.BetAsync(round.Id, a, Side.Tai, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 5_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 5_000);

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await store.CloseAsync(table.Lease, round.Id, Thirteen, Ct));

        Assert.Equal("1:1:1", await db.ScalarAsync<string>($"SELECT die1 || ':' || die2 || ':' || die3 FROM game.round WHERE id = {round.Id}"));
        Assert.Equal("2:2:2", await db.ScalarAsync<string>($"SELECT string_agg(gate || ':' || status || ':' || origin, ',') FROM game.jackpot_pop WHERE round_id = {round.Id}"));
    }

    /// <summary>Off, 1-1-1 with two bets on Xỉu pops nothing and touches no jackpot table.</summary>
    [Fact]
    public async Task Off_the_rule_pops_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db, Off);
        var round = await table.OpenAsync();
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 20_000);
        var row = await PoolRowAsync(db);

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, OneOneOne, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
        Assert.Equal(row, await PoolRowAsync(db));
    }

    /// <summary>
    /// A pop by the rule whose round's result does not pop its side is reported by its check alone: an admin's pop of Xỉu over ONE bet there
    /// (an admin pops whatever the count) passed off as the rule's — the count is odd.
    /// </summary>
    [Fact]
    public async Task A_pop_by_the_rule_on_an_odd_count_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Xiu, "the tests", null, Ct)).Stands);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 10_000);
        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, Nine, Ct));
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));
        var pop = await db.ScalarAsync<long>($"SELECT id FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2");
        await CorruptAsync(db, $"UPDATE game.jackpot_pop SET origin = 2, asked_by = '{JackpotStore.RuleAskedBy}' WHERE id = {pop}");
        var (reconciler, log) = Reconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.TaiXiuRulePopMatchesItsRound, pop);
    }

    /// <summary>
    /// A pop by the rule moved to the other side — the round shows 1-1-1, the pop says Tài (6-6-6) — is reported by its check alone (the bots'
    /// shares are no real player's: the wallets' check has nothing to say).
    /// </summary>
    [Fact]
    public async Task A_pop_by_the_rule_on_a_side_its_dice_do_not_pop_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 20_000);
        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, OneOneOne, Ct));
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));
        var pop = await db.ScalarAsync<long>($"SELECT id FROM game.jackpot_pop WHERE round_id = {round.Id} AND origin = 2");
        await CorruptAsync(db, $"UPDATE game.jackpot_pop SET gate = 1 WHERE id = {pop}");
        var (reconciler, log) = Reconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.TaiXiuRulePopMatchesItsRound, pop);
    }

    /// <summary>
    /// A pop by the rule of a game no rule pops — Tài Xỉu's moved to Bát Môn (601, a pool of its own) and to a round with no bet of Tài
    /// Xỉu's, so neither half of the read's filter keeps it but the game's — is reported by its check alone, as a game with no such rule
    /// (the bots' shares still add up to it; Bát Môn's own checks read their own rounds). Since V774 the database refuses such a row
    /// (ck_jackpot_pop_rule_game): the owner drops that CHECK first — the one way it can arise — and the check still tells it.
    /// </summary>
    [Fact]
    public async Task A_pop_by_the_rule_of_a_game_no_rule_pops_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 20_000);
        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, OneOneOne, Ct));
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));
        var pop = await db.ScalarAsync<long>($"SELECT id FROM game.jackpot_pop WHERE round_id = {round.Id} AND origin = 2");
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pool WHERE game_id = 601"));
        await ExecuteAsync(db, "ALTER TABLE game.jackpot_pop DROP CONSTRAINT ck_jackpot_pop_rule_game", rows: false);
        await CorruptAsync(db, $"UPDATE game.jackpot_pop SET game_id = 601, round_id = (SELECT max(id) + 1 FROM game.round) WHERE id = {pop}");
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.bet WHERE round_id = (SELECT round_id FROM game.jackpot_pop WHERE id = {pop})"));
        var (reconciler, log) = Reconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.TaiXiuRulePopMatchesItsRound, pop);
        Assert.EndsWith("(game 601, round " + (round.Id + 1) + ", side 2): no rule pops this game's jackpot", Assert.Single(report.Violations).Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A pop by the rule whose round its session detail cannot show — the crowd chunk of two names on Xỉu now names one nobody is — is
    /// reported by its check alone, as a round that cannot be counted (no other check reads a chunk's names).
    /// </summary>
    [Fact]
    public async Task A_pop_by_the_rule_whose_round_cannot_be_counted_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        await table.CrowdAsync(round.Id, Side.Xiu, (801, 10_000), (802, 10_000));
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 20_000);
        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, OneOneOne, Ct));
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));
        var pop = await db.ScalarAsync<long>($"SELECT id FROM game.jackpot_pop WHERE round_id = {round.Id} AND origin = 2");
        await CorruptAsync(db, $"UPDATE game.crowd_chunk SET identity_ids[1] = -1 WHERE round_id = {round.Id}");
        var (reconciler, log) = Reconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.TaiXiuRulePopMatchesItsRound, pop);
        Assert.Contains(": its round cannot be counted as its session detail shows it: ", Assert.Single(report.Violations).Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A pop by the rule over a bet whose refund is gone — its round settled, the refund wiped — is reported by its check as a round that
    /// cannot be counted (the round's own checks have their say too: only this check's line is asked for).
    /// </summary>
    [Fact]
    public async Task A_pop_by_the_rule_over_a_bet_with_no_refund_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Xiu, 10_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 20_000);
        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, OneOneOne, Ct));
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));
        var pop = await db.ScalarAsync<long>($"SELECT id FROM game.jackpot_pop WHERE round_id = {round.Id} AND origin = 2");
        var bet = await db.ScalarAsync<long>($"SELECT min(id) FROM game.bet WHERE round_id = {round.Id} AND side = 2");
        await CorruptAsync(db, $"UPDATE game.bet SET refund = NULL WHERE id = {bet}");
        var (reconciler, _) = Reconciler(db);

        var report = await reconciler.RunAsync(Ct);

        var violation = Assert.Single(report.Violations, v => v.Check == ReconciliationCheck.TaiXiuRulePopMatchesItsRound);
        Assert.Equal(pop, violation.Subject);
        Assert.EndsWith($": its round cannot be counted, its bet {bet} has no refund written", violation.Detail, StringComparison.Ordinal);
    }

    // One face, again and again.
    private sealed class Faces(int face) : IDieSource
    {
        public int NextFace() => face;
    }
}
