using System.Globalization;
using Games.TaiXiu;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.Reconciliation;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// Tài Xỉu's virtual jackpot (docs/THIET-KE-HU.md §13.8, LAB ONLY; Pha 3 step 4b, C4a) through the real store on PostgreSQL: a
/// round's close decides an ask in its own transaction — the set result first, then the pop, then auto-lose — and a pop lays its
/// side's pattern (Tài 6-6-6, Xỉu 1-1-1) and shares the pool among everyone who matched something on that side, by what they
/// matched: real players (identity.player.kind = 1) with their wallets, paid before the round's settlement under one key; bots
/// under their own names and the crowd under the names and amounts its chunk shows in the session detail, never paid. A step the
/// database refuses leaves the round as it would be with no jackpot. Off — the switch, or sign-up open —, a close touches no
/// jackpot table. Expected numbers are worked by hand.
/// </summary>
public sealed partial class TaiXiuJackpotTests(PostgresFixture fixture)
{
    private const short GameId = TaiXiuClassicGame.GameId;

    // The pool every test starts from (set as the OWNER): seed 1,000,000, 2,000,000 in it, 1% of every matched coin, no cap.
    private const long Seed = 1_000_000;
    private const long Pool = 2_000_000;

    private static readonly Dice Nine = new(1, 3, 5);
    private static readonly Dice Thirteen = new(2, 5, 6);
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 1, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The whole rule over one round: an ask on Tài; on Tài a real player (30,000), a bot (10,000), a crowd chunk of two names
    /// (40,000 + 20,000) and a second real player (20,000) last; on Xỉu a real player (70,000). Balancing gives Tài's 50,000 surplus
    /// back from its last bet: the second real player's 20,000 whole, then 30,000 of the chunk — its last name's 20,000 whole and
    /// 10,000 of the first. So on Tài the real player matched 30,000, the bot 10,000, the first crowd name 30,000: 70,000. The round
    /// matched 140,000 — 1,400 to the pool: 2,001,400 pops. Shares by stake (floors 857,742 / 285,914 / 857,742, two coins left to
    /// the largest remainders — equal, then the larger stake, then the lower id: the crowd name 801 and the real player).
    /// </summary>
    [Fact]
    public async Task A_pop_lays_six_six_six_and_shares_the_pool_by_what_each_name_matched_paying_only_the_real_players_before_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        var b = await table.World.PlayerAsync(1_000_000, Ct);
        var r = await table.World.PlayerAsync(1_000_000, Ct);
        var bot = await table.BotAsync(1_000_000);
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Tai, "the tests", "thử", Ct)).Stands);
        await table.BetAsync(round.Id, a, Side.Tai, 30_000);
        await table.BetAsync(round.Id, bot, Side.Tai, 10_000);
        await table.CrowdAsync(round.Id, Side.Tai, (801, 40_000), (802, 20_000));
        await table.BetAsync(round.Id, b, Side.Tai, 20_000);
        await table.BetAsync(round.Id, r, Side.Xiu, 70_000);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var houseBefore = await db.Ledger.GetBalanceAsync(house, Ct);

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, Nine, Ct));

        // The pattern, whatever dice the driver rolled; the round matched 70,000 a side.
        Assert.Equal("2:6:6:6:70000", await db.ScalarAsync<string>($"SELECT status || ':' || die1 || ':' || die2 || ':' || die3 || ':' || matched FROM game.round WHERE id = {round.Id}"));
        var pop = await db.ScalarAsync<long>($"SELECT id FROM game.jackpot_pop WHERE game_id = {GameId} AND round_id = {round.Id} AND status = 2");
        Assert.Equal("2001400:{6,6,6}:-", await db.ScalarAsync<string>($"SELECT amount || ':' || results::text || ':' || coalesce(reason, '-') FROM game.jackpot_pop WHERE id = {pop}"));
        Assert.Equal(
            Lines(
                $"801:crowdname801:30000:857743:false",
                $"{a.Id}:name{a.Id}:30000:857743:true",
                $"{bot.Id}:name{bot.Id}:10000:285914:false"),
            await SharesAsync(db, pop));
        // The pool back to its seed, the round in.
        Assert.Equal($"{Seed}:{round.Id}", await db.ScalarAsync<string>($"SELECT amount || ':' || last_round_id FROM game.jackpot_pool WHERE game_id = {GameId}"));
        // Nothing paid before the round may be settled.
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop}"));

        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));

        // The real player's share: one transfer from the house's capital, keyed and referenced to the pop, BEFORE the settlement.
        var payout = JackpotStore.PayoutKey(pop);
        Assert.Equal($"{(int)TransactionKind.Transfer}:{LedgerReferenceKind.JackpotPop}:{pop}", await TransactionAsync(db, payout));
        Assert.Equal(Entries(((int)AccountKind.PlayerMain, a.Id, 857_743), ((int)AccountKind.HouseCapital, null, -857_743)), await EntriesAsync(db, payout));
        var settle = string.Create(CultureInfo.InvariantCulture, $"tx:settle:{round.Id}");
        Assert.True(await TransactionIdAsync(db, payout) < await TransactionIdAsync(db, settle));
        // The settlement as with no jackpot: 6-6-6 is Tài — a, the bot and the crowd's 30,000 paid twice less 2%; b's 20,000 back,
        // and the crowd's 30,000 back; r lost.
        Assert.Equal(
            Entries((1, a.Id, 59_400), (1, bot.Id, 19_800), (1, table.TaiPool.Id, 89_400), (1, b.Id, 20_000), (20, round.Id, -190_000), (30, null, 1_400)),
            await EntriesAsync(db, settle));
        Assert.Equal(1_000_000 - 30_000 + 59_400 + 857_743, await table.World.BalanceAsync(a.Main, Ct));
        Assert.Equal(1_000_000 - 10_000 + 19_800, await table.World.BalanceAsync(bot.Main, Ct));
        Assert.Equal(1_000_000, await table.World.BalanceAsync(b.Main, Ct));
        Assert.Equal(houseBefore - 857_743, await db.Ledger.GetBalanceAsync(house, Ct));

        // Every name shared as the session detail (1007) shows it on the popped side: what each matched there.
        var detail = await table.Store.ReadSessionDetailAsync(round.Sid, 20_000, Ct);
        Assert.Equal(
            detail!.Bets
                .Where(bet => bet.Side == Side.Tai && bet.Amount > bet.Refund)
                .GroupBy(bet => bet.DisplayName)
                .Select(name => $"{name.Key}:{name.Sum(bet => bet.Amount - bet.Refund)}")
                .Order(StringComparer.Ordinal),
            (await db.ScalarAsync<string>($"SELECT string_agg(display_name || ':' || stake, ',') FROM game.jackpot_share WHERE pop_id = {pop}")).Split(',').Order(StringComparer.Ordinal));

        // 6 coin issues (three players, a bot, two pools), 5 bets, the pop's transfer, the settlement.
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 13, Ct);
        var (reconciler, _) = Reconciler(db);
        var report = await reconciler.RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>A result set after the ask comes first (THIET-KE-HU §7): its dice, the ask cancelled with its reason — the round still adds to the pool.</summary>
    [Fact]
    public async Task A_result_set_after_the_ask_lays_its_dice_and_cancels_the_ask_the_round_still_adding_to_the_pool()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        var bot = await table.BotAsync(1_000_000);
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Tai, "the tests", null, Ct)).Stands);
        await table.BetAsync(round.Id, a, Side.Tai, 10_000);
        await table.BetAsync(round.Id, bot, Side.Xiu, 10_000);
        await ExecuteAsync(db, "INSERT INTO game.taixiu_result_override (game_id, die1, die2, die3, created_by) VALUES (100, 1, 2, 3, 'admin:owner')");

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, Thirteen, Ct));

        Assert.Equal("1:2:3", await db.ScalarAsync<string>($"SELECT die1 || ':' || die2 || ':' || die3 FROM game.round WHERE id = {round.Id}"));
        Assert.Equal(2, await db.ScalarAsync<short>("SELECT status FROM game.taixiu_result_override WHERE game_id = 100"));
        Assert.Equal(
            $"3:{JackpotStore.Reasons.ForcedAtClose(round.Sid)}",
            await db.ScalarAsync<string>($"SELECT status || ':' || reason FROM game.jackpot_pop WHERE game_id = {GameId} AND round_id = {round.Id}"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_share"));
        // 20,000 matched: 200 in.
        Assert.Equal(Pool + 200, await db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pool WHERE game_id = {GameId}"));
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop}"));
    }

    /// <summary>
    /// Auto-lose at 100% forces the real player's side to lose — a round without an ask, then the same round with one on that side:
    /// the pop comes first, and auto-lose does not strike a round that pops.
    /// </summary>
    [Fact]
    public async Task Auto_lose_strikes_a_round_without_a_pop_and_never_one_that_pops()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        await ExecuteAsync(db, "INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES (100, true, 100, 'admin:owner')");
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        var bot = await table.BotAsync(1_000_000);

        var plain = await table.OpenAsync();
        await table.BetAsync(plain.Id, a, Side.Tai, 10_000);
        await table.BetAsync(plain.Id, bot, Side.Xiu, 10_000);
        await table.World.MakeDueAsync(plain.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, plain.Id, Thirteen, Ct));
        Assert.True(await db.ScalarAsync<int>($"SELECT (die1 + die2 + die3)::int FROM game.round WHERE id = {plain.Id}") <= 10);
        Assert.True(await table.Store.SettleAsync(table.Lease, plain.Id, Ct));

        var popping = await table.OpenAsync();
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Tai, "the tests", null, Ct)).Stands);
        await table.BetAsync(popping.Id, a, Side.Tai, 10_000);
        await table.BetAsync(popping.Id, bot, Side.Xiu, 10_000);
        await table.World.MakeDueAsync(popping.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, popping.Id, Thirteen, Ct));

        Assert.Equal("6:6:6", await db.ScalarAsync<string>($"SELECT die1 || ':' || die2 || ':' || die3 FROM game.round WHERE id = {popping.Id}"));
        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT status FROM game.jackpot_pop WHERE round_id = {popping.Id}"));
    }

    /// <summary>An ask on a side nobody matched anything on is cancelled with its reason; the round rolls as given and adds nothing (nothing matched).</summary>
    [Fact]
    public async Task An_ask_on_a_side_nobody_matched_is_cancelled_and_the_round_rolls_as_given()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Xiu, "the tests", null, Ct)).Stands);
        await table.BetAsync(round.Id, a, Side.Tai, 10_000);

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, Thirteen, Ct));

        Assert.Equal("2:5:6", await db.ScalarAsync<string>($"SELECT die1 || ':' || die2 || ':' || die3 FROM game.round WHERE id = {round.Id}"));
        Assert.Equal(
            $"3:{JackpotStore.Reasons.NobodyOnTheGate(round.Sid)}",
            await db.ScalarAsync<string>($"SELECT status || ':' || reason FROM game.jackpot_pop WHERE round_id = {round.Id}"));
        Assert.Equal($"{Pool}:{round.Id}", await db.ScalarAsync<string>($"SELECT amount || ':' || last_round_id FROM game.jackpot_pool WHERE game_id = {GameId}"));
    }

    /// <summary>
    /// The real players' payment, sent before a settlement that died before its own transaction, then the round settled by another
    /// host under a new lease — twice — and the payment sent again: one transfer under the pop's key, the share in the balance once.
    /// </summary>
    [Fact]
    public async Task A_pops_real_player_is_paid_once_however_often_and_by_whomever_the_round_is_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var (round, a, _, pop) = await table.PopAsync();
        // 20,000 matched: 200 in, 2,000,200 to a, alone on Tài.
        Assert.Equal($"{a.Id}:2000200:true", await db.ScalarAsync<string>($"SELECT player_id || ':' || won || ':' || wallet FROM game.jackpot_share WHERE pop_id = {pop}"));

        var first = await JackpotStore.PayWalletSharesAsync(db.App, db.Ledger, GameId, round.Id, Ct);
        Assert.True(first!.AppliedNow);

        await table.World.ExpireLeaseAsync(Ct);
        var other = new TaiXiuRoundStore(db.App, db.Ledger, TimeProvider.System, TaiXiuClassicGame.GameId, On);
        var lease = await other.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct) ?? throw new InvalidOperationException("The lease is held.");
        Assert.True(await other.SettleAsync(lease, round.Id, Ct));
        Assert.True(await other.SettleAsync(lease, round.Id, Ct));
        var again = await JackpotStore.PayWalletSharesAsync(db.App, db.Ledger, GameId, round.Id, Ct);

        Assert.Equal((false, first.TransactionId, 2_000_200L), (again!.AppliedNow, again.TransactionId, again.Paid));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop} AND reference_id = {pop}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'tx:settle:{round.Id}'"));
        Assert.Equal(1_000_000 - 10_000 + 19_800 + 2_000_200, await table.World.BalanceAsync(a.Main, Ct));
    }

    /// <summary>
    /// The same round played with the jackpot off, then on (no ask): the same ledger — the bets, the settlement, entry for entry —
    /// and, on, only the pool grows, by 1% of the 60,000 matched; off, its row is as it was.
    /// </summary>
    [Fact]
    public async Task On_or_off_a_round_writes_the_same_ledger_and_only_on_does_the_pool_grow()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db, Off);
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        var r = await table.World.PlayerAsync(1_000_000, Ct);
        var bot = await table.BotAsync(1_000_000);
        var row = await PoolRowAsync(db);

        var transactions = await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction");
        var off = await PlayAsync(table.Store, table.Lease);
        var offTransactions = await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction") - transactions;
        Assert.Equal(row, await PoolRowAsync(db));

        await table.World.ExpireLeaseAsync(Ct);
        var on = new TaiXiuRoundStore(db.App, db.Ledger, TimeProvider.System, TaiXiuClassicGame.GameId, On);
        var lease = await on.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct) ?? throw new InvalidOperationException("The lease is held.");
        transactions = await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction");
        var played = await PlayAsync(on, lease);

        Assert.Equal(offTransactions, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction") - transactions);
        var names = new Dictionary<long, string> { [a.Id] = "a", [r.Id] = "r", [bot.Id] = "bot", [off.Id] = "round", [played.Id] = "round" };
        Assert.Equal(Named(await EntriesAsync(db, $"tx:settle:{off.Id}"), names), Named(await EntriesAsync(db, $"tx:settle:{played.Id}"), names));
        Assert.Equal($"{Pool + 600}:{played.Id}", await db.ScalarAsync<string>($"SELECT amount || ':' || last_round_id FROM game.jackpot_pool WHERE game_id = {GameId}"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));

        // Tài 30,000 (a) against Xỉu 20,000 (r) + 15,000 (the bot, last): 5,000 back to the bot; 30,000 a side.
        async Task<RoundRecord> PlayAsync(TaiXiuRoundStore store, TaiXiuLease held)
        {
            await table.World.MakePaidAsync(Ct);
            var round = await store.OpenAsync(held, TaiXiuWorld.Parameters, Ct) ?? throw new InvalidOperationException("The round did not open.");
            await table.BetAsync(round.Id, a, Side.Tai, 30_000);
            await table.BetAsync(round.Id, r, Side.Xiu, 20_000);
            await table.BetAsync(round.Id, bot, Side.Xiu, 15_000);
            await table.World.MakeDueAsync(round.Id, Ct);
            Assert.True(await store.CloseAsync(held, round.Id, Thirteen, Ct));
            Assert.True(await store.SettleAsync(held, round.Id, Ct));
            return round;
        }
    }

    /// <summary>
    /// With no cap — the owner's numbers (V577) — a pool grows up to the most a client's JavaScript holds (2^53 − 1, CLAUDE.md rule 13;
    /// ck_jackpot_pool_amount) and no further: a close that would add past it lands on it, never refused by the row's CHECK (which would
    /// roll the jackpot step back to its savepoint and leave the round as with no jackpot), and the next close adds nothing. The rule
    /// alone: JackpotRulesTests (JackpotStore.Grown with no cap).
    /// </summary>
    [Fact]
    public async Task A_pool_with_no_cap_grows_up_to_the_most_a_client_holds_and_no_further()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        var r = await table.World.PlayerAsync(1_000_000, Ct);
        await ExecuteAsync(db, $"UPDATE game.jackpot_pool SET amount = {JackpotStore.MostAmount - 150} WHERE game_id = {GameId} AND cap IS NULL");

        // 10,000 matched a side: 1% of 20,000 is 200, 50 past the most.
        var round = await CloseOneAsync();
        Assert.Equal($"{JackpotStore.MostAmount}:{round.Id}", await db.ScalarAsync<string>($"SELECT amount || ':' || last_round_id FROM game.jackpot_pool WHERE game_id = {GameId}"));
        Assert.Equal(new TaiXiuJackpotAtClose(JackpotStore.MostAmount, null), await table.Store.ReadJackpotAtCloseAsync(round.Id, Ct));

        var next = await CloseOneAsync();
        Assert.Equal($"{JackpotStore.MostAmount}:{next.Id}", await db.ScalarAsync<string>($"SELECT amount || ':' || last_round_id FROM game.jackpot_pool WHERE game_id = {GameId}"));

        async Task<RoundRecord> CloseOneAsync()
        {
            var opened = await table.OpenAsync();
            await table.BetAsync(opened.Id, a, Side.Tai, 10_000);
            await table.BetAsync(opened.Id, r, Side.Xiu, 10_000);
            await table.World.MakeDueAsync(opened.Id, Ct);
            Assert.True(await table.Store.CloseAsync(table.Lease, opened.Id, Nine, Ct));
            Assert.True(await table.Store.SettleAsync(table.Lease, opened.Id, Ct));
            return opened;
        }
    }

    /// <summary>
    /// A close that fails after its jackpot step — the database refuses the round's own update — keeps nothing of it: the pool as it
    /// was, the ask still standing, the round still open. Closed again, the round adds to the pool once and its ask pops once.
    /// </summary>
    [Fact]
    public async Task A_close_that_fails_after_its_jackpot_step_keeps_none_of_it_and_the_next_close_adds_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        var bot = await table.BotAsync(1_000_000);
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Tai, "the tests", null, Ct)).Stands);
        await table.BetAsync(round.Id, a, Side.Tai, 10_000);
        await table.BetAsync(round.Id, bot, Side.Xiu, 10_000);
        var row = await PoolRowAsync(db);
        await ExecuteAsync(db, """
            CREATE FUNCTION game.tests_refuse_close() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'the test refuses this close'; END $$;
            CREATE TRIGGER tests_refuse_close BEFORE UPDATE ON game.round FOR EACH ROW WHEN (NEW.status = 2) EXECUTE FUNCTION game.tests_refuse_close();
            """, rows: false);

        await table.World.MakeDueAsync(round.Id, Ct);
        await Assert.ThrowsAsync<PostgresException>(() => table.Store.CloseAsync(table.Lease, round.Id, Thirteen, Ct));

        Assert.Equal(row, await PoolRowAsync(db));
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.jackpot_pop WHERE round_id = {round.Id}"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_share"));
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.round WHERE id = {round.Id}"));

        await ExecuteAsync(db, "DROP TRIGGER tests_refuse_close ON game.round", rows: false);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, Thirteen, Ct));

        // 20,000 matched: 200 in, once — the pop of 2,000,200 the round's only one.
        Assert.Equal("2:2000200", await db.ScalarAsync<string>($"SELECT string_agg(status || ':' || amount, ',') FROM game.jackpot_pop WHERE round_id = {round.Id}"));
        Assert.Equal($"{Seed}:{round.Id}", await db.ScalarAsync<string>($"SELECT amount || ':' || last_round_id FROM game.jackpot_pool WHERE game_id = {GameId}"));
    }

    /// <summary>
    /// The database refuses the jackpot step AFTER the pop was decided — its shares written, the pool's update refused: the step is
    /// undone alone (its savepoint), told at Error, and the round closes as with no jackpot — the driver's dice gone to auto-lose at
    /// 100%, which strikes the real player's side, never the pattern. Nothing shared or paid, the pool as it was, the ask still
    /// standing; the next close cancels it as an orphan.
    /// </summary>
    [Fact]
    public async Task A_jackpot_step_the_database_refuses_leaves_the_round_as_with_no_jackpot_and_the_next_close_cancels_the_ask()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var log = new RecordingLogger<TaiXiuRoundStore>();
        var table = await TableAsync(db, On, log);
        await ExecuteAsync(db, "INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES (100, true, 100, 'admin:owner')");
        var round = await table.OpenAsync();
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        var bot = await table.BotAsync(1_000_000);
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Tai, "the tests", null, Ct)).Stands);
        await table.BetAsync(round.Id, a, Side.Tai, 10_000);
        await table.BetAsync(round.Id, bot, Side.Xiu, 10_000);
        var row = await PoolRowAsync(db);
        await ExecuteAsync(db, """
            CREATE FUNCTION game.tests_refuse_pool() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'the test refuses the pool'; END $$;
            CREATE TRIGGER tests_refuse_pool BEFORE UPDATE ON game.jackpot_pool FOR EACH ROW EXECUTE FUNCTION game.tests_refuse_pool();
            """, rows: false);

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, Thirteen, Ct));

        Assert.Equal(2, await db.ScalarAsync<short>($"SELECT status FROM game.round WHERE id = {round.Id}"));
        Assert.True(await db.ScalarAsync<int>($"SELECT (die1 + die2 + die3)::int FROM game.round WHERE id = {round.Id}") <= 10);
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.jackpot_pop WHERE round_id = {round.Id}"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_share"));
        Assert.Equal(row, await PoolRowAsync(db));
        var told = Assert.Single(log.Records);
        Assert.Equal(LogLevel.Error, told.Level);
        Assert.Contains(round.Id.ToString(CultureInfo.InvariantCulture), told.Message, StringComparison.Ordinal);
        Assert.IsType<PostgresException>(told.Exception);
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop}"));

        await ExecuteAsync(db, "DROP TRIGGER tests_refuse_pool ON game.jackpot_pool", rows: false);
        var next = await table.OpenAsync();
        await table.World.MakeDueAsync(next.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, next.Id, Thirteen, Ct));

        Assert.Equal("3:true", await db.ScalarAsync<string>($"SELECT status || ':' || (reason LIKE '%không khoá cược theo lệ%') FROM game.jackpot_pop WHERE round_id = {round.Id}"));
        Assert.Equal($"{Pool}:{next.Id}", await db.ScalarAsync<string>($"SELECT amount || ':' || last_round_id FROM game.jackpot_pool WHERE game_id = {GameId}"));
    }

    /// <summary>A round that popped is closed: it cannot be frozen to void, nor moved to frozen or voided by hand (GAM01) — it is settled, its share paid.</summary>
    [Fact]
    public async Task A_round_that_popped_cannot_be_voided()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var (round, a, _, _) = await table.PopAsync();

        Assert.False(await table.Store.FreezeForVoidAsync(table.Lease, round.Id, Ct));
        Assert.False(await table.Store.VoidAsync(table.Lease, round.Id, Ct));
        foreach (var status in new[] { 5, 4 })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db, $"UPDATE game.round SET status = {status} WHERE id = {round.Id}"));
            Assert.Equal("GAM01", refused.SqlState);
        }

        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));
        Assert.Equal(1_000_000 - 10_000 + 19_800 + 2_000_200, await table.World.BalanceAsync(a.Main, Ct));
    }

    /// <summary>
    /// Off — its switch off, or on while public sign-up is open (JackpotSwitch) —, a close touches no jackpot table: an ask written
    /// all the same (the worker's ask reads no switch) stays as it is, the dice are the driver's, the pool row is as it was.
    /// </summary>
    [Theory]
    [InlineData("false", "false")]
    [InlineData("true", "true")]
    public async Task Off_or_with_sign_up_open_a_close_neither_adds_to_the_pool_nor_pops(string enabled, string signUpOpen)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db, Settings(enabled, signUpOpen));
        var round = await table.OpenAsync();
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        var bot = await table.BotAsync(1_000_000);
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Tai, "the tests", null, Ct)).Stands);
        await table.BetAsync(round.Id, a, Side.Tai, 10_000);
        await table.BetAsync(round.Id, bot, Side.Xiu, 10_000);
        var row = await PoolRowAsync(db);

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, Nine, Ct));
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));

        Assert.Equal("1:3:5", await db.ScalarAsync<string>($"SELECT die1 || ':' || die2 || ':' || die3 FROM game.round WHERE id = {round.Id}"));
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.jackpot_pop WHERE round_id = {round.Id}"));
        Assert.Equal(row, await PoolRowAsync(db));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop}"));
    }

    /// <summary>
    /// The worker's jackpot-pop for 100 (docs/VAN-HANH.md §20): off, exit 3 saying why, nothing asked; on, a gate past Xỉu exits 4 with
    /// the gates, eid 0 is refused with the sides (exit 5, written cancelled as every refusal of an asker is), and a side is asked —
    /// undecided within a short wait (exit 6), the ask standing for the round's close.
    /// </summary>
    [Fact]
    public async Task The_workers_pop_of_100_is_refused_while_off_and_asks_a_side_while_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();

        var (code, line, _) = await RunPopAsync(db, Off, ["100", "--gate", "1", "--by", "owner"]);
        Assert.Equal((JackpotCommands.NoJackpot, """{"ok":false,"game":100,"off":"Jackpot:Games:100:Enabled is not true"}"""), (code, line));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));

        (code, _, var errors) = await RunPopAsync(db, On, ["100", "--gate", "3", "--by", "owner"]);
        Assert.Equal((JackpotCommands.CouldNotRun, "jackpot-pop: game 100 has gates 0 to 2"), (code, errors.TrimEnd()));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));

        (code, line, _) = await RunPopAsync(db, On, ["100", "--gate", "0", "--by", "owner"]);
        Assert.Equal(JackpotCommands.Refused, code);
        Assert.Contains("1 Tài (ra 6-6-6) · 2 Xỉu (ra 1-1-1)", line, StringComparison.Ordinal);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop WHERE status = 1"));

        (code, _, _) = await RunPopAsync(db, On, ["100", "--gate", "2", "--by", "owner"], TimeSpan.FromSeconds(1));
        Assert.Equal(JackpotCommands.Undecided, code);
        Assert.Equal($"{round.Id}:2", await db.ScalarAsync<string>("SELECT round_id || ':' || gate FROM game.jackpot_pop WHERE status = 1"));
    }

    /// <summary>
    /// A pop whose side holds a real player and a bot reconciles clean — checked first, before the shares: a bot paid as a wallet is
    /// what the books check reports (only kind 1 has a wallet) — and the bot's share is a name, never paid.
    /// </summary>
    [Fact]
    public async Task A_pop_shared_with_a_bot_on_its_side_reconciles_clean_and_pays_the_real_player_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var round = await table.OpenAsync();
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        var r = await table.World.PlayerAsync(1_000_000, Ct);
        var bot = await table.BotAsync(1_000_000);
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Tai, "the tests", null, Ct)).Stands);
        await table.BetAsync(round.Id, a, Side.Tai, 10_000);
        await table.BetAsync(round.Id, bot, Side.Tai, 10_000);
        await table.BetAsync(round.Id, r, Side.Xiu, 20_000);
        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, Nine, Ct));
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));

        var (reconciler, _) = Reconciler(db);
        var report = await reconciler.RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        // 40,000 matched: 400 in, 2,000,400 shared half and half.
        var pop = await db.ScalarAsync<long>($"SELECT id FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2");
        Assert.Equal(Lines($"{a.Id}:name{a.Id}:10000:1000200:true", $"{bot.Id}:name{bot.Id}:10000:1000200:false"), await SharesAsync(db, pop));
        Assert.Equal(Entries(((int)AccountKind.PlayerMain, a.Id, 1_000_200), ((int)AccountKind.HouseCapital, null, -1_000_200)), await EntriesAsync(db, JackpotStore.PayoutKey(pop)));
    }

    /// <summary>A real player's share that does not hold what it matched on the popped side (the transfer still matches the share) is reported by Tài Xỉu's check alone.</summary>
    [Fact]
    public async Task A_real_players_share_that_is_not_what_it_matched_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var (round, a, _, pop) = await table.PopAsync();
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));
        await CorruptAsync(db, $"UPDATE game.jackpot_share SET stake = stake + 1 WHERE pop_id = {pop} AND player_id = {a.Id}");
        var (reconciler, log) = Reconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.TaiXiuPopSharedEveryRealPlayerOnItsSide, pop);
    }

    /// <summary>
    /// A real player shown as a name that is never paid — here one who matched nothing — is reported by Tài Xỉu's check alone: shown
    /// so before the settlement pays the pop, the pool split with it too (<see cref="JackpotResharing"/>).
    /// </summary>
    [Fact]
    public async Task A_real_player_shown_as_a_name_that_is_never_paid_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        var stranger = await table.World.PlayerAsync(1_000, Ct);
        var (round, _, _, pop) = await table.PopAsync();
        await CorruptAsync(db, $"INSERT INTO game.jackpot_share (pop_id, player_id, display_name, stake, won, wallet) VALUES ({pop}, {stranger.Id}, 'stranger', 1000, 0, false)");
        var (reshare, rows) = await JackpotResharing.SqlAsync(db, pop);
        await CorruptAsync(db, reshare, rows);
        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));
        var (reconciler, log) = Reconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.TaiXiuPopSharedEveryRealPlayerOnItsSide, pop);
    }

    // The jackpot on, sign-up closed (the lab), as compose writes it once the owner turns it on.
    private static readonly IConfiguration On = Settings("true", "false");

    private static readonly IConfiguration Off = Settings("false", "false");

    private static IConfiguration Settings(string enabled, string signUpOpen) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Identity:RegistrationOpen"] = signUpOpen,
                [$"Jackpot:Games:{GameId}:Enabled"] = enabled,
            })
            .Build();

    /// <summary>
    /// A table of Tài Xỉu over the database: a store built with <paramref name="settings"/> (on by default) holding the lease, the
    /// crowd's two pools (kind 3) and three crowd identities (801–803), and the pool set to <see cref="Pool"/> over <see cref="Seed"/>.
    /// </summary>
    private static async Task<Table> TableAsync(TestDatabase db, IConfiguration? settings = null, ILogger<TaiXiuRoundStore>? logger = null)
    {
        var world = new TaiXiuWorld(db);
        var store = new TaiXiuRoundStore(db.App, db.Ledger, TimeProvider.System, TaiXiuClassicGame.GameId, settings ?? On, logger);
        var taiPool = await world.PlayerAsync(10_000_000, Ct);
        var xiuPool = await world.PlayerAsync(10_000_000, Ct);
        await ExecuteAsync(db, $"UPDATE identity.player SET kind = 3 WHERE id IN ({taiPool.Id}, {xiuPool.Id})");
        await ExecuteAsync(db, $"INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (100, 1, {taiPool.Id}), (100, 2, {xiuPool.Id})");
        foreach (var identity in new long[] { 801, 802, 803 })
        {
            await ExecuteAsync(db,
                $"INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path) VALUES ({identity}, 3, 'crowd{identity}', 'crowdname{identity}', repeat('h', 20), '{InviteCode(identity)}', '{identity}')");
        }

        await ExecuteAsync(db, $"UPDATE game.jackpot_pool SET amount = {Pool}, seed = {Seed}, contribution_bps = 100, cap = NULL WHERE game_id = {GameId}");
        var lease = await store.TryAcquireLeaseAsync("host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct) ?? throw new InvalidOperationException("The lease is held.");
        return new Table(db, world, store, lease, taiPool, xiuPool);
    }

    // An invite code of the allowed alphabet (no 0 or 1), unique per id.
    private static string InviteCode(long id) => "zz" + string.Concat(id.ToString("D3", CultureInfo.InvariantCulture).Select(d => "abcdefghjk"[d - '0'])) + "mmm";

    private sealed record Table(TestDatabase Db, TaiXiuWorld World, TaiXiuRoundStore Store, TaiXiuLease Lease, TestPlayer TaiPool, TestPlayer XiuPool)
    {
        public async Task<RoundRecord> OpenAsync()
        {
            await World.MakePaidAsync(Ct);
            return await Store.OpenAsync(Lease, TaiXiuWorld.Parameters, Ct) ?? throw new InvalidOperationException("The round did not open.");
        }

        public async Task<TestPlayer> BotAsync(long funds)
        {
            var bot = await World.PlayerAsync(funds, Ct);
            await ExecuteAsync(Db, $"UPDATE identity.player SET kind = 2 WHERE id = {bot.Id}");
            return bot;
        }

        public async Task BetAsync(long roundId, TestPlayer player, Side side, long amount) =>
            Assert.Empty((await Store.PostBetBatchAsync(TaiXiuWorld.Batch(roundId, TaiXiuWorld.Bet(player, side, amount)), Ct)).Refused);

        /// <summary>A crowd chunk of <paramref name="shares"/> written and its bet placed by the side's pool.</summary>
        public async Task CrowdAsync(long roundId, Side side, params (long Identity, long Amount)[] shares)
        {
            var pools = new CrowdPools(new CrowdPool(TaiPool.Id, TaiPool.LoginId), new CrowdPool(XiuPool.Id, XiuPool.LoginId));
            var chunk = await new TaiXiuClassicCrowdStore(Db.App).WriteChunkAsync(
                roundId, pools, side, 1_000_000_000, _ => new CrowdShares([.. shares.Select(s => s.Identity)], [.. shares.Select(s => s.Amount)]), Now, Ct);
            var pool = side == Side.Tai ? TaiPool : XiuPool;
            Assert.Empty((await Store.PostBetBatchAsync(TaiXiuWorld.Batch(roundId, new BetRequest(chunk!.RequestId, pool.LoginId, pool.Id, side, chunk.Amount)), Ct)).Refused);
        }

        /// <summary>A round that popped an ask of Tài: a real player 10,000 there against a bot's 10,000 on Xỉu — 200 in, 2,000,200 to the player.</summary>
        public async Task<(RoundRecord Round, TestPlayer Player, TestPlayer Bot, long Pop)> PopAsync()
        {
            var round = await OpenAsync();
            var player = await World.PlayerAsync(1_000_000, Ct);
            var bot = await BotAsync(1_000_000);
            Assert.True((await new TaiXiuClassicJackpotAsker(Db.App).AskAsync(GameId, (int)Side.Tai, "the tests", null, Ct)).Stands);
            await BetAsync(round.Id, player, Side.Tai, 10_000);
            await BetAsync(round.Id, bot, Side.Xiu, 10_000);
            await World.MakeDueAsync(round.Id, Ct);
            Assert.True(await Store.CloseAsync(Lease, round.Id, Nine, Ct));
            var pop = await Db.ScalarAsync<long>($"SELECT id FROM game.jackpot_pop WHERE round_id = {round.Id} AND status = 2");
            return (round, player, bot, pop);
        }
    }

    // The pool row of 100, every column: compared before and after.
    private static Task<string> PoolRowAsync(TestDatabase db) =>
        db.ScalarAsync<string>(
            """
            SELECT amount || ':' || seed || ':' || contribution_bps || ':' || coalesce(cap::text, '-') || ':' || last_round_id || ':' || updated_at
              FROM game.jackpot_pool WHERE game_id = 100
            """);

    private static Task<string> SharesAsync(TestDatabase db, long pop) =>
        db.ScalarAsync<string>($"SELECT string_agg(player_id || ':' || display_name || ':' || stake || ':' || won || ':' || wallet, ',' ORDER BY player_id) FROM game.jackpot_share WHERE pop_id = {pop}");

    private static string Lines(params string[] lines) => string.Join(',', lines);

    private static Task<string> TransactionAsync(TestDatabase db, string key) =>
        db.ScalarAsync<string>($"SELECT string_agg(kind || ':' || reference_kind || ':' || reference_id, ';') FROM ledger.transaction WHERE idempotency_key = '{key}'");

    private static Task<long> TransactionIdAsync(TestDatabase db, string key) =>
        db.ScalarAsync<long>($"SELECT id FROM ledger.transaction WHERE idempotency_key = '{key}'");

    // Every entry of a key's transaction as account kind : owner : amount, in one order.
    private static Task<string> EntriesAsync(TestDatabase db, string key) =>
        db.ScalarAsync<string>(
            $"""
            SELECT string_agg(a.kind || ':' || coalesce(a.owner_id::text, '-') || ':' || e.amount, ',' ORDER BY a.kind, a.owner_id, e.amount)
              FROM ledger.entry AS e
              JOIN ledger.account AS a ON a.id = e.account_id
              JOIN ledger.transaction AS t ON t.id = e.transaction_id
             WHERE t.idempotency_key = '{key}'
            """);

    private static string Entries(params (int Kind, long? Owner, long Amount)[] entries) =>
        string.Join(
            ',',
            entries
                .OrderBy(entry => entry.Kind)
                .ThenBy(entry => entry.Owner)
                .ThenBy(entry => entry.Amount)
                .Select(entry => string.Create(CultureInfo.InvariantCulture, $"{entry.Kind}:{(entry.Owner is { } owner ? owner.ToString(CultureInfo.InvariantCulture) : "-")}:{entry.Amount}")));

    // Entries with their owners named: two rounds' settlements compared entry for entry.
    private static IEnumerable<string> Named(string entries, Dictionary<long, string> names) =>
        entries.Split(',')
            .Select(entry => entry.Split(':'))
            .Select(part => $"{part[0]}:{(part[1] == "-" ? "-" : names[long.Parse(part[1], CultureInfo.InvariantCulture)])}:{part[2]}")
            .Order(StringComparer.Ordinal);

    private static async Task ExecuteAsync(TestDatabase db, string sql, bool rows = true)
    {
        await using var command = db.Admin.CreateCommand(sql);
        var written = await command.ExecuteNonQueryAsync(Ct);
        if (rows)
        {
            Assert.True(written > 0, sql);
        }
    }

    // The worker's command over Tài Xỉu's asker: its exit code, its one stdout line and stderr.
    private static async Task<(int Code, string Line, string Errors)> RunPopAsync(TestDatabase db, IConfiguration settings, string[] arguments, TimeSpan? wait = null)
    {
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var code = await JackpotCommands.PopAsync(
            settings, new JackpotStore(db.App), [new TaiXiuClassicJackpotAsker(db.App)], arguments, output, errors, wait ?? TimeSpan.FromSeconds(30), TimeProvider.System, Ct);
        return (code, output.ToString().TrimEnd('\r', '\n'), errors.ToString());
    }

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) Reconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        // A threshold no test reaches: no relay runs here, and the outbox fills with the rounds' balance changes.
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        return (new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), log), log);
    }

    /// <summary>Rewrites <paramref name="rows"/> rows as the database owner, triggers off — the only way such a state can arise.</summary>
    private static async Task CorruptAsync(TestDatabase db, string sql, int rows = 1)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(rows, await command.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    private static void AssertOnly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, ReconciliationCheck check, long subject)
    {
        var violation = Assert.Single(report.Violations);
        Assert.Equal((check, (long?)subject), (violation.Check, violation.Subject));
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal));
    }
}
