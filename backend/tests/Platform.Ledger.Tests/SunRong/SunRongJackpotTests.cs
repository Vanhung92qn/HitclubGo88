using System.Text.Json.Nodes;
using Games.SunRong;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.SunRong;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.SunRong;

/// <summary>
/// Sun Rồng's jackpot on real PostgreSQL (docs/THIET-KE-SUN-RONG.md §10, V233; docs/THIET-KE-HU.md version 2): an ask on a colour of the
/// round taking bets, decided at its close. 🔴 A round that pops lays one of the colour's segments with three of its gems, shares the
/// pool to everyone on the colour — the real players paid by the house, once, at the settlement and never before — and nothing of it
/// shows before its end. The admin's set colour comes first; auto-lose gives way to a pop; nobody on the colour cancels the ask.
/// </summary>
public sealed class SunRongJackpotTests(PostgresFixture fixture)
{
    // The pool's numbers (V235, the owner's of 2026-11-08): its seed, and the basis points of every round's stakes it adds.
    private const long Seed = 10_000_000;
    private const long Bps = 100;
    private const long GuestOnRed = 9_000_000_001;
    private const long GuestOnWhite = 9_000_000_002;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_pop_lays_its_colour_with_three_gems_and_pays_the_real_players_on_it_at_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct, SunRongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var other = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 10_000), (Gem.White, 5_000)), Ct)).Taken);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(other, round, (Gem.Red, 30_000)), Ct)).Taken);
        Assert.True((await new SunRongJackpotAsker(db.App).AskAsync(SunRongWorld.GameId, (int)Gem.Red, "admin:owner", null, Ct)).Stands);
        Assert.Equal(Seed, await world.History.ReadShownPoolAsync(Ct));

        var close = await CloseAsync(world, lease, round.Id, SunRongWorld.On(Gem.White), JackpotClose.Nothing);

        // The close: one of Red's segments, three red gems, a longer rest after the result.
        Assert.Equal((Gem.Red, SunRongTurnSource.Jackpot, true), (close.Turn!.Gem, close.Turn.Source, close.Turn.Spin.PopsJackpot));
        Assert.Contains(close.Turn.Spin.Segment, Wheel.SegmentsOf(Gem.Red));
        Assert.Equal(JackpotPopStatus.Popped, close.Jackpot!.Status);
        var closed = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(close.Turn, closed.Turn);
        Assert.Equal(SunRongWorld.Schedule.Result + RoundSchedule.JackpotRest, closed.Times.Ends - closed.Times.Settles);

        // The pool with the round's 45,000 in it, shared by stake on Red to the coin, and back to its seed.
        var pool = Seed + Grown(45_000);
        var playerShare = pool * 10_000 / 40_000;
        var otherShare = pool - playerShare;
        Assert.Equal($"2|{pool}|{{3,3,3}}", await db.ScalarAsync<string>("SELECT status || '|' || amount || '|' || results::text FROM game.jackpot_pop WHERE game_id = 501"));
        Assert.Equal(
            $"{other.Id}:30000:{otherShare}:t;{player.Id}:10000:{playerShare}:t",
            await db.ScalarAsync<string>("SELECT string_agg(player_id || ':' || stake || ':' || won || ':' || (CASE WHEN wallet THEN 't' ELSE 'f' END), ';' ORDER BY won DESC) FROM game.jackpot_share"));
        Assert.Equal(Seed, await db.ScalarAsync<long>("SELECT amount FROM game.jackpot_pool WHERE game_id = 501"));

        // 🔴 Nothing is paid while the wheel turns, a settlement asked too early pays nothing, the history waits for the end, and the
        // lobby's pool is what the round popped — not the seed the pop left, which would tell it popped.
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(85_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await PopTransactionsAsync(db));
        Assert.Equal(0, (await world.History.ReadJackpotPopsAsync(0, 5, Ct)).Count);
        Assert.Equal(pool, await world.History.ReadShownPoolAsync(Ct));

        await world.ShiftAsync(round.Id, RoundSchedule.LongestSpin, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        // Red returns 18 x its stake, and each real player on Red has its share of the pool on top.
        Assert.Equal(85_000 + 180_000 + playerShare, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(70_000 + 540_000 + otherShare, await world.BalanceAsync(other.Main, Ct));
        Assert.Equal(1, await PopTransactionsAsync(db));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await world.AssertBooksBalanceAsync();
        await AssertReconcilesCleanAsync(db);

        Assert.Equal(Seed, await world.History.ReadShownPoolAsync(Ct));
        var (pops, count) = await world.History.ReadJackpotPopsAsync(0, 5, Ct);
        Assert.Equal(1, count);
        var pop = Assert.Single(pops);
        Assert.Equal((round.Gn, pool, Gem.Red), (pop.Gn, pop.Amount, pop.Gem));
        Assert.Equal([(30_000L, otherShare), (10_000L, playerShare)], pop.Winners.Select(winner => (winner.Stake, winner.Won)));
    }

    /// <summary>
    /// The admin page's reads (V234) as the backoffice runs them over a round that popped and the round after it: the board with the
    /// newest round's players and the one that ended last - each colour, its return, its share of the pool, balance and lifetime net -
    /// and the history; the business day with each player's stake, return and share, the colours landed and the round in the house's
    /// curve; a round as the history opens it, and the open one with no turn yet. Every statement of each one runs, so a grant the
    /// reader lacks fails here.
    /// </summary>
    [Fact]
    public async Task The_admin_board_day_and_round_show_who_bet_what_each_won_and_the_jackpot_share()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await SunRongWorld.CreateAsync(db, Ct, SunRongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var other = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 10_000), (Gem.White, 5_000)), Ct)).Taken);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(other, round, (Gem.Red, 30_000)), Ct)).Taken);
        Assert.True((await new SunRongJackpotAsker(db.App).AskAsync(SunRongWorld.GameId, (int)Gem.Red, "admin:owner", null, Ct)).Stands);
        await CloseAsync(world, lease, round.Id, SunRongWorld.On(Gem.White), JackpotClose.Nothing);
        await EndAsync(world, lease, round.Id);
        var next = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, next, (Gem.Blue, 2_000)), Ct)).Taken);

        var pool = Seed + Grown(45_000);
        var playerShare = pool * 10_000 / 40_000;
        var otherShare = pool - playerShare;

        var board = await ReadAsync(backoffice, "SELECT game.sunrong_admin_table(501::smallint)::text");
        Assert.Null(board["bets"]);
        Assert.Null(board["autoLose"]);
        var bettor = Assert.Single(board["players"]!.AsArray())!;
        Assert.Equal((player.Id, 2_000L, 1, 1L), ((long)bettor["id"]!, (long)bettor["stake"]!, (int)bettor["effLabel"]!, (long)bettor["bets"]!));
        Assert.Null(bettor["returned"]);
        Assert.Null(bettor["jackpot"]);
        Assert.Equal("5:2000", string.Join(";", bettor["gates"]!.AsArray().Select(g => $"{(int)g!["gem"]!}:{(long)g["stake"]!}")));
        Assert.Equal(263_000 + playerShare, (long)bettor["balance"]!);

        var last = board["last"]!;
        Assert.Equal((round.Gn, 3, 3, 4, true), ((long)last["gn"]!, (int)last["status"]!, (int)last["gem"]!, (int)last["source"]!, (bool)last["jackpot"]!));
        Assert.Equal(
            $"{other.Id}:30000:540000:{otherShare}:{610_000 + otherShare}:3=30000;{player.Id}:15000:180000:{playerShare}:{263_000 + playerShare}:3=10000,7=5000",
            string.Join(";", last["players"]!.AsArray().Select(p =>
                $"{(long)p!["id"]!}:{(long)p["stake"]!}:{(long)p["returned"]!}:{(long)p["jackpot"]!}:{(long)p["balance"]!}:"
                + string.Join(",", p["gates"]!.AsArray().Select(g => $"{(int)g!["gem"]!}={(long)g["stake"]!}")))));
        Assert.All(last["players"]!.AsArray(), p => Assert.NotNull(p!["pnl"]));
        var history = Assert.Single(board["history"]!.AsArray())!;
        Assert.Equal(
            (round.Gn, 45_000L, 720_000L, 2, pool),
            ((long)history["gn"]!, (long)history["stake"]!, (long)history["returned"]!, (int)history["players"]!, (long)history["jackpotPaid"]!));
        Assert.Equal((Seed, Seed, 100), ((long)board["jackpot"]!["amount"]!, (long)board["jackpot"]!["seed"]!, (int)board["jackpot"]!["contributionBps"]!));
        Assert.Null(board["jackpot"]!["cap"]);

        var day = await ReadAsync(backoffice, "SELECT game.sunrong_admin_day(501::smallint, now() - interval '1 day')::text");
        var totals = day["totals"]!;
        Assert.Equal(
            (1, 0, 1, 1, 2, 45_000L, 720_000L, 0L, pool, 0, 0),
            ((int)totals["rounds"]!, (int)totals["voided"]!, (int)totals["pops"]!, (int)totals["roundsWithBets"]!, (int)totals["players"]!,
             (long)totals["stake"]!, (long)totals["returned"]!, (long)totals["refunded"]!, (long)totals["jackpotPaid"]!, (int)totals["steered"]!,
             (int)totals["autoLost"]!));
        Assert.Equal("3:1", string.Join(";", day["gems"]!.AsArray().Select(g => $"{(int)g!["gem"]!}:{(int)g["rounds"]!}")));
        Assert.Equal(
            $"{other.Id}:1:1:0:30000:540000:{otherShare};{player.Id}:1:1:0:15000:180000:{playerShare}",
            string.Join(";", day["players"]!.AsArray().Select(p =>
                $"{(long)p!["id"]!}:{(int)p["rounds"]!}:{(int)p["wins"]!}:{(int)p["losses"]!}:{(long)p["stake"]!}:{(long)p["returned"]!}:{(long)p["jackpot"]!}")));
        var curve = Assert.Single(day["rounds"]!.AsArray())!;
        Assert.Equal(
            (round.Gn, 3, 45_000L, 720_000L, pool, true),
            ((long)curve["gn"]!, (int)curve["gem"]!, (long)curve["stake"]!, (long)curve["returned"]!, (long)curve["jackpotPaid"]!, (bool)curve["jackpot"]!));

        // A day that starts after the round ended has none of it.
        var later = await ReadAsync(backoffice, "SELECT game.sunrong_admin_day(501::smallint, now() + interval '1 minute')::text");
        Assert.Equal((0, 0L), ((int)later["totals"]!["rounds"]!, (long)later["totals"]!["stake"]!));
        Assert.Empty(later["players"]!.AsArray());
        Assert.Empty(later["gems"]!.AsArray());

        var opened = await ReadAsync(backoffice, $"SELECT game.sunrong_admin_round(501::smallint, {round.Gn})::text");
        Assert.Equal(
            (round.Gn, 3, 4, true),
            ((long)opened["round"]!["gn"]!, (int)opened["round"]!["gem"]!, (int)opened["round"]!["source"]!, (bool)opened["round"]!["jackpot"]!));
        Assert.Equal("3:40000;7:5000", string.Join(";", opened["gates"]!.AsArray().Select(g => $"{(int)g!["gem"]!}:{(long)g["stake"]!}")));
        Assert.Equal(2, opened["players"]!.AsArray().Count);
        Assert.Empty(opened["levers"]!.AsArray());
        var ask = Assert.Single(opened["asks"]!.AsArray())!;
        Assert.Equal(
            (2, 3, pool, 2, 2, pool),
            ((int)ask["status"]!, (int)ask["gem"]!, (long)ask["amount"]!, (int)ask["shares"]!, (int)ask["realShares"]!, (long)ask["realPaid"]!));

        // 🔴 The round taking bets holds no turn: the page sees its money, nothing of its result.
        var open = await ReadAsync(backoffice, $"SELECT game.sunrong_admin_round(501::smallint, {next.Gn})::text");
        Assert.Equal(1, (int)open["round"]!["status"]!);
        Assert.Null(open["round"]!["segment"]);
        Assert.Null(open["round"]!["gem"]);
        Assert.Equal(player.Id, (long)Assert.Single(open["players"]!.AsArray())!["id"]!);

        await using var none = backoffice.CreateCommand($"SELECT game.sunrong_admin_round(501::smallint, {next.Gn + 100})::text");
        Assert.True(await none.ExecuteScalarAsync(Ct) is null or DBNull);
    }

    /// <summary>
    /// The virtual table's names on the popped colour share it beside the wallets, by one rule (docs/THIET-KE-HU.md version 2): the names shown, never
    /// paid; the wallets paid by the house. The guests' stakes grow the pool beside the players'; a guest on another colour shares nothing.
    /// </summary>
    [Fact]
    public async Task A_pop_is_shared_to_the_guests_on_its_colour_as_names_and_to_the_wallets_in_coins()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct, SunRongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 10_000)), Ct)).Taken);
        Assert.True((await new SunRongJackpotAsker(db.App).AskAsync(SunRongWorld.GameId, (int)Gem.Red, "admin:owner", null, Ct)).Stands);
        var shown = new JackpotClose(50_000, new Dictionary<int, IReadOnlyList<JackpotStake>>
        {
            [(int)Gem.Red] = [new JackpotStake(GuestOnRed, "Khách đỏ", 30_000)],
            [(int)Gem.White] = [new JackpotStake(GuestOnWhite, "Khách trắng", 20_000)],
        });

        var close = await CloseAsync(world, lease, round.Id, SunRongWorld.On(Gem.White), shown);

        Assert.Equal((Gem.Red, SunRongTurnSource.Jackpot), (close.Turn!.Gem, close.Turn.Source));
        var pool = Seed + Grown(60_000);
        var playerShare = pool * 10_000 / 40_000;
        Assert.Equal(
            $"{GuestOnRed}:30000:{pool - playerShare}:f;{player.Id}:10000:{playerShare}:t",
            await db.ScalarAsync<string>("SELECT string_agg(player_id || ':' || stake || ':' || won || ':' || (CASE WHEN wallet THEN 't' ELSE 'f' END), ';' ORDER BY won DESC) FROM game.jackpot_share"));

        await world.ShiftAsync(round.Id, RoundSchedule.LongestSpin, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000 + 180_000 + playerShare, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(playerShare, await db.ScalarAsync<long>($"SELECT coalesce(sum(e.amount), 0)::bigint FROM ledger.entry AS e JOIN ledger.\"transaction\" AS t ON t.id = e.transaction_id WHERE t.reference_kind = {LedgerReferenceKind.JackpotPop} AND e.amount > 0"));
        await AssertReconcilesCleanAsync(db);
    }

    /// <summary>
    /// The settlement pays the shares first, in a transaction of their own: a settlement that died right after it is sent again, and the
    /// shares — keyed by the pop — are paid once. A real player's share of another stake than it bet on the colour is reported.
    /// </summary>
    [Fact]
    public async Task A_settlement_that_died_after_paying_the_shares_pays_them_once_when_sent_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct, SunRongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 10_000)), Ct)).Taken);
        Assert.True((await new SunRongJackpotAsker(db.App).AskAsync(SunRongWorld.GameId, (int)Gem.Red, "admin:owner", null, Ct)).Stands);
        Assert.Equal(SunRongTurnSource.Jackpot, (await CloseAsync(world, lease, round.Id, SunRongWorld.On(Gem.White), JackpotClose.Nothing)).Turn!.Source);
        await world.ShiftAsync(round.Id, RoundSchedule.LongestSpin, Ct);
        var pool = Seed + Grown(10_000);

        // The settlement's first step, and then it died: the shares are paid, the round is not settled.
        var paid = await JackpotStore.PayWalletSharesAsync(db.App, db.Ledger, SunRongWorld.GameId, round.Id, Ct);
        Assert.Equal((pool, 1, true), (paid!.Paid, paid.Players, paid.AppliedNow));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        var again = await JackpotStore.PayWalletSharesAsync(db.App, db.Ledger, SunRongWorld.GameId, round.Id, Ct);
        Assert.Equal((paid.TransactionId, false), (again!.TransactionId, again.AppliedNow));

        Assert.Equal(90_000 + 180_000 + pool, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1, await PopTransactionsAsync(db));
        await world.AssertBooksBalanceAsync();
        await AssertReconcilesCleanAsync(db);

        await CorruptAsync(db, "UPDATE game.jackpot_share SET stake = stake + 1 WHERE wallet");
        await AssertOnlyAsync(db, ReconciliationCheck.SunRongPopSharedEveryWalletOnItsColour, paid.PopId);
    }

    /// <summary>
    /// Nobody on the asked colour: the ask is cancelled, the wheel turns its own. A colour the admin set comes first and cancels the ask.
    /// Auto-lose gives way to an ask about to pop. Every round adds its stakes to the pool once.
    /// </summary>
    [Fact]
    public async Task An_ask_nobody_stands_on_or_a_set_colour_cancels_and_auto_lose_gives_way_to_a_pop()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct, SunRongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var asker = new SunRongJackpotAsker(db.App);

        var nobody = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, nobody, (Gem.Red, 10_000)), Ct)).Taken);
        Assert.True((await asker.AskAsync(SunRongWorld.GameId, (int)Gem.Purple, "admin:owner", null, Ct)).Stands);
        var unpopped = await CloseAsync(world, lease, nobody.Id, SunRongWorld.On(Gem.White), JackpotClose.Nothing);
        Assert.Equal((Gem.White, SunRongTurnSource.Wheel), (unpopped.Turn!.Gem, unpopped.Turn.Source));
        Assert.Equal((JackpotPopStatus.Cancelled, JackpotStore.Reasons.NobodyOnTheGate(nobody.Gn)), (unpopped.Jackpot!.Status, unpopped.Jackpot.Reason));
        Assert.Equal(Seed + Grown(10_000), await PoolAsync(db));
        await EndAsync(world, lease, nobody.Id);

        var set = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, set, (Gem.Red, 10_000)), Ct)).Taken);
        Assert.True((await asker.AskAsync(SunRongWorld.GameId, (int)Gem.Red, "admin:owner", null, Ct)).Stands);
        await world.SetResultAsync(Gem.Green);
        var forced = await CloseAsync(world, lease, set.Id, SunRongWorld.On(Gem.White), JackpotClose.Nothing);
        Assert.Equal((Gem.Green, SunRongTurnSource.SetResult), (forced.Turn!.Gem, forced.Turn.Source));
        Assert.Equal((JackpotPopStatus.Cancelled, JackpotStore.Reasons.ForcedAtClose(set.Gn)), (forced.Jackpot!.Status, forced.Jackpot.Reason));
        Assert.Equal(Seed + Grown(10_000) * 2, await PoolAsync(db));
        await EndAsync(world, lease, set.Id);

        await world.ArmAutoLoseAsync(100);
        var popping = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, popping, (Gem.Red, 10_000)), Ct)).Taken);
        Assert.True((await asker.AskAsync(SunRongWorld.GameId, (int)Gem.Red, "admin:owner", null, Ct)).Stands);
        var popped = await CloseAsync(world, lease, popping.Id, SunRongWorld.On(Gem.White), JackpotClose.Nothing);
        Assert.Equal((Gem.Red, SunRongTurnSource.Jackpot, JackpotPopStatus.Popped), (popped.Turn!.Gem, popped.Turn.Source, popped.Jackpot!.Status));
        Assert.DoesNotContain(await world.OrdersAsync(), order => order.RoundId == popping.Id);
        Assert.Equal(Seed, await PoolAsync(db));
        await EndAsync(world, lease, popping.Id);
        await AssertReconcilesCleanAsync(db);
    }

    /// <summary>The jackpot off (its switch, or sign-up open): a close grows nothing and decides nothing; the next close that runs it cancels the ask.</summary>
    [Fact]
    public async Task With_the_jackpot_off_a_close_grows_nothing_and_decides_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct, SunRongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var off = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, off, (Gem.Red, 10_000)), Ct)).Taken);
        Assert.True((await new SunRongJackpotAsker(db.App).AskAsync(SunRongWorld.GameId, (int)Gem.Red, "admin:owner", null, Ct)).Stands);

        var close = await CloseAsync(world, lease, off.Id, SunRongWorld.On(Gem.White), jackpot: null);

        Assert.Equal((Gem.White, SunRongTurnSource.Wheel, (JackpotPop?)null), (close.Turn!.Gem, close.Turn.Source, close.Jackpot));
        Assert.Equal(Seed, await PoolAsync(db));
        Assert.Equal(1, await db.ScalarAsync<short>("SELECT status FROM game.jackpot_pop WHERE game_id = 501"));
        await EndAsync(world, lease, off.Id);

        var on = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, on, (Gem.White, 2_000)), Ct)).Taken);
        await CloseAsync(world, lease, on.Id, SunRongWorld.On(Gem.White), JackpotClose.Nothing);
        Assert.Equal(Seed + Grown(2_000), await PoolAsync(db));
        Assert.Equal(
            $"3|Ván #{off.Gn} không khoá cược theo lệ (hoàn tiền hoặc lỗi) — lệnh nổ bị huỷ.",
            await db.ScalarAsync<string>("SELECT status || '|' || reason FROM game.jackpot_pop WHERE game_id = 501"));
    }

    /// <summary>
    /// V233's guards against the runtime role: a pop of 501 only at its round's close and as three gems of its colour; a round laid
    /// three alike only with its popped ask, on that colour; a round whose ask popped never closes, nor freezes, without its pop.
    /// </summary>
    [Fact]
    public async Task The_runtime_role_cannot_lay_three_alike_without_a_popped_ask_nor_leave_a_popped_ask_without_its_pop()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 10_000)), Ct)).Taken);
        Assert.True((await new SunRongJackpotAsker(db.App).AskAsync(SunRongWorld.GameId, (int)Gem.Red, "admin:owner", null, Ct)).Stands);
        var pop = $"UPDATE game.jackpot_pop SET status = 2, decided_at = clock_timestamp(), amount = 1, results = '{{3,3,3}}' WHERE game_id = 501 AND round_id = {round.Id}";

        // Before the round's close time, no pop.
        await AssertRefusedAsync("GAM02", ExecuteAsync(db.App, pop));
        await world.ShiftAsync(round.Id, SunRongWorld.Schedule.Betting, Ct);
        // Not three of its colour.
        await AssertRefusedAsync("GAM02", ExecuteAsync(db.App, pop.Replace("{3,3,3}", "{3,3,4}", StringComparison.Ordinal)));

        var red = Wheel.SegmentsOf(Gem.Red)[0];
        var pink = Wheel.SegmentsOf(Gem.Pink)[0];
        var white = Wheel.SegmentsOf(Gem.White)[0];
        string Close(int segment, int gem, string gems, bool jackpot, int source) =>
            $"""
            UPDATE game.sunrong_round
               SET status = 2, closed_at = clock_timestamp(), settles_at = clock_timestamp() + interval '30 seconds',
                   ends_at = clock_timestamp() + interval '47 seconds', segment = {segment}, gem = {gem}, stop_style = 1, {gems},
                   jackpot = {(jackpot ? "true" : "false")}, source = {source}
             WHERE id = {round.Id}
            """;

        // Three alike with no popped ask; the pop closed without it; on another colour; the round frozen to void instead.
        await AssertRefusedAsync("GAM02", ExecuteAsync(db.App, Close(red, 3, "gem1 = 3, gem2 = 3, gem3 = 3", jackpot: true, source: 4)));
        await AssertRefusedAsync("GAM02", ExecuteAsync(db.App, pop, Close(white, 7, "gem1 = 1, gem2 = 2, gem3 = 3", jackpot: false, source: 1)));
        await AssertRefusedAsync("GAM02", ExecuteAsync(db.App, pop, Close(pink, 2, "gem1 = 2, gem2 = 2, gem3 = 2", jackpot: true, source: 4)));
        await AssertRefusedAsync("GAM02", ExecuteAsync(db.App, pop, $"UPDATE game.sunrong_round SET status = 5, closed_at = clock_timestamp() WHERE id = {round.Id}"));

        // The pop and its round's close, as the close lays them: taken.
        Assert.Equal(1, await ExecuteAsync(db.App, pop, Close(red, 3, "gem1 = 3, gem2 = 3, gem3 = 3", jackpot: true, source: 4)));
    }

    [Fact]
    public async Task The_admins_ask_takes_a_colour_of_the_round_taking_bets_and_gives_way_to_a_set_colour()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct, SunRongWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        Assert.Equal("closed", (string?)(await AskAsync(db, 3))["refused"]);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Equal("gate", (string?)(await AskAsync(db, 0))["refused"]);
        Assert.Equal("gate", (string?)(await AskAsync(db, 8))["refused"]);
        Assert.NotNull((await new SunRongJackpotAsker(db.App).AskAsync(SunRongWorld.GameId, 0, "admin:owner", null, Ct)).Refusal);

        await world.SetResultAsync(Gem.Green);
        var forced = await AskAsync(db, 3);
        Assert.Equal(("forced", round.Gn), ((string?)forced["refused"], (long)forced["gn"]!));
        await ExecuteAsync(db.Admin, "UPDATE game.sunrong_result_override SET status = 3, reason = 'Admin huỷ lệnh.' WHERE status = 1");

        var asked = await AskAsync(db, 3);
        Assert.Equal(round.Gn, (long)asked["gn"]!);
        Assert.Equal(("standing", round.Gn), ((string?)(await AskAsync(db, 5))["refused"], (long)(await AskAsync(db, 5))["gn"]!));
        Assert.Equal($"1|3|{round.Id}", await db.ScalarAsync<string>("SELECT status || '|' || gate || '|' || round_id FROM game.jackpot_pop WHERE game_id = 501"));

        // In the round's last second no ask: its close may be under way (said before any other refusal of a round).
        await world.ShiftAsync(round.Id, SunRongWorld.Schedule.Betting - TimeSpan.FromMilliseconds(500), Ct);
        Assert.Equal("closed", (string?)(await AskAsync(db, 3))["refused"]);
    }

    private static async Task<SunRongClose> CloseAsync(SunRongWorld world, SunRongLease lease, long roundId, Spin drawn, JackpotClose? jackpot)
    {
        await world.ShiftAsync(roundId, SunRongWorld.Schedule.Betting, Ct);
        var close = await world.Store.CloseAsync(lease, roundId, drawn, SunRongWorld.Schedule, jackpot, Ct);
        Assert.True(close.Closed);
        return close;
    }

    // Settled, and past its end (a popping round rests longer): the next round may open.
    private static async Task EndAsync(SunRongWorld world, SunRongLease lease, long roundId)
    {
        await world.ShiftAsync(roundId, RoundSchedule.LongestSpin, Ct);
        Assert.True(await world.Store.SettleAsync(lease, roundId, Ct));
        await world.ShiftAsync(roundId, SunRongWorld.Schedule.Result + RoundSchedule.JackpotRest + TimeSpan.FromSeconds(1), Ct);
    }

    // What a round of this much stake adds to the pool.
    private static long Grown(long staked) => staked * Bps / 10_000;

    private static Task<long> PoolAsync(TestDatabase db) => db.ScalarAsync<long>("SELECT amount FROM game.jackpot_pool WHERE game_id = 501");

    private static Task<long> PopTransactionsAsync(TestDatabase db) =>
        db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop} AND kind = {(short)TransactionKind.Transfer}");

    private static async Task AssertReconcilesCleanAsync(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        var reconciler = new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }), log);
        var report = await reconciler.RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    private static async Task AssertOnlyAsync(TestDatabase db, ReconciliationCheck check, long subject)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        var reconciler = new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }), log);
        var violation = Assert.Single((await reconciler.RunAsync(Ct)).Violations);
        Assert.Equal((check, (long?)subject), (violation.Check, violation.Subject));
    }

    // As the owner, the triggers off: a corruption no role could write.
    private static async Task CorruptAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var corrupt = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.True(await corrupt.ExecuteNonQueryAsync(Ct) >= 1);
        }

        await transaction.CommitAsync(Ct);
    }

    private static async Task<JsonNode> ReadAsync(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        return JsonNode.Parse((string)(await command.ExecuteScalarAsync(Ct))!)!;
    }

    private static async Task<JsonNode> AskAsync(TestDatabase db, short gate)
    {
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        await using var command = backoffice.CreateCommand("SELECT game.admin_ask_sunrong_jackpot(501::smallint, $1, 'admin:owner', NULL)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gate });
        return JsonNode.Parse((string)(await command.ExecuteScalarAsync(Ct))!)!;
    }

    // The statements in one transaction, committed: the rows the last one changed.
    private static async Task<int> ExecuteAsync(NpgsqlDataSource source, params string[] statements)
    {
        await using var connection = await source.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        var rows = 0;
        foreach (var sql in statements)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            rows = await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
        return rows;
    }

    private static async Task AssertRefusedAsync(string sqlState, Task<int> statement)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() => statement);
        Assert.Equal(sqlState, refused.SqlState);
    }
}
