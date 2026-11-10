using System.Text.Json.Nodes;
using Games.Qilin;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Qilin;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.Qilin;

/// <summary>
/// Kỳ Lân's jackpot on real PostgreSQL (docs/THIET-KE-QILIN.md §11, V293; docs/THIET-KE-HU.md version 2): an ask on a gate of the round
/// taking bets, decided at its close. 🔴 A round that pops stops the qilin on a tile that wins the gate, three gems of it beside, shares
/// the pool to everyone on the gate — the real players paid by the house, once, at the settlement and never before — and nothing of it
/// shows before its end. The admin's set tile comes first; auto-lose gives way to a pop; nobody on the gate cancels the ask.
/// </summary>
public sealed class QilinJackpotTests(PostgresFixture fixture)
{
    private const long Seed = 50_000_000;
    private const long GuestOnBlue = 9_000_000_001;
    private const long GuestOnRed = 9_000_000_002;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The game's first round starts on tile 1; the dice would have said tile 12 (Tím). Lam is asked: whatever throw lays it, its stop wins Lam.</summary>
    [Fact]
    public async Task A_pop_stops_the_qilin_on_its_gate_with_three_gems_and_pays_the_real_players_on_it_at_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct, QilinWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var other = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 10_000), (Gate.Odd, 5_000)), Ct)).Taken);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(other, round, (Gate.Blue, 30_000)), Ct)).Taken);
        Assert.True((await new QilinJackpotAsker(db.App).AskAsync(QilinWorld.GameId, (int)Gate.Blue, "admin:owner", null, Ct)).Stands);
        Assert.Equal(Seed, await world.History.ReadShownPoolAsync(Ct));

        var close = await CloseAsync(world, lease, round.Id, QilinWorld.DiceTo(1, 12), JackpotClose.Nothing);

        // The close: a stop that wins Lam, three Lam gems, a longer rest after the payout.
        var thrown = close.Throw!;
        Assert.Equal((QilinThrowSource.Jackpot, true, new SlotGems(Gate.Blue, Gate.Blue, Gate.Blue)), (thrown.Source, thrown.PopsJackpot, thrown.Gems));
        Assert.True(thrown.Walk.Wins(Gate.Blue));
        Assert.Equal(1, thrown.Walk.Start);
        Assert.Equal(JackpotPopStatus.Popped, close.Jackpot!.Status);
        var closed = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(thrown, closed.Throw);
        Assert.Equal(QilinWorld.Schedule.Rest + RoundSchedule.Default.JackpotRest, closed.Times.Ends - closed.Times.Settles);

        // The pool with the round's 45,000 in it, shared by stake on Lam to the coin, and back to its seed.
        var pool = Seed + (45_000L * 650 / 10_000);
        var playerShare = pool * 10_000 / 40_000;
        var otherShare = pool - playerShare;
        Assert.Equal($"2|{pool}|{{6,6,6}}", await db.ScalarAsync<string>("SELECT status || '|' || amount || '|' || results::text FROM game.jackpot_pop WHERE game_id = 508"));
        Assert.Equal(
            $"{other.Id}:30000:{otherShare}:t;{player.Id}:10000:{playerShare}:t",
            await db.ScalarAsync<string>("SELECT string_agg(player_id || ':' || stake || ':' || won || ':' || (CASE WHEN wallet THEN 't' ELSE 'f' END), ';' ORDER BY won DESC) FROM game.jackpot_share"));
        Assert.Equal(Seed, await PoolAsync(db));

        // 🔴 Nothing is paid while the qilin walks, a settlement asked too early pays nothing, the history waits for the end, and the
        // lobby's pool is what the round popped — not the seed the pop left, which would tell it popped.
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(85_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await PopTransactionsAsync(db));
        Assert.Equal(0, (await world.History.ReadJackpotPopsAsync(0, 5, Ct)).Count);
        Assert.Equal(pool, await world.History.ReadShownPoolAsync(Ct));

        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Reveal, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        // Each gate returns as any round's — ×1.5 on a triple —, and each real player on Lam has its share of the pool on top.
        long Back(Gate gate, long amount) => (long)Paytable.Returned(gate, amount, thrown.Walk);
        Assert.Equal(85_000 + Back(Gate.Blue, 10_000) + Back(Gate.Odd, 5_000) + playerShare, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(70_000 + Back(Gate.Blue, 30_000) + otherShare, await world.BalanceAsync(other.Main, Ct));
        Assert.Equal(1, await PopTransactionsAsync(db));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await world.AssertBooksBalanceAsync();
        await AssertReconcilesCleanAsync(db);

        Assert.Equal(Seed, await world.History.ReadShownPoolAsync(Ct));
        var (pops, count) = await world.History.ReadJackpotPopsAsync(0, 5, Ct);
        Assert.Equal(1, count);
        var pop = Assert.Single(pops);
        Assert.Equal((round.Gn, pool, Gate.Blue), (pop.Gn, pop.Amount, pop.Gate));
        Assert.Equal([(30_000L, otherShare), (10_000L, playerShare)], pop.Winners.Select(winner => (winner.Stake, winner.Won)));
    }

    /// <summary>
    /// The admin page's reads (V294) as the backoffice runs them over a round that popped and the round after it: the board with the
    /// newest round's players and the one that ended last - each gate, its return, its share of the pool, balance and lifetime net -
    /// and the history; the business day with each player's stake, return and share, the tiles landed and the round in the house's
    /// curve; a round as the history opens it, and the open one with no throw yet. Every statement of each one runs, so a grant the
    /// reader lacks fails here.
    /// </summary>
    [Fact]
    public async Task The_admin_board_day_and_round_show_who_bet_what_each_won_and_the_jackpot_share()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await QilinWorld.CreateAsync(db, Ct, QilinWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var other = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 10_000), (Gate.Odd, 5_000)), Ct)).Taken);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(other, round, (Gate.Blue, 30_000)), Ct)).Taken);
        Assert.True((await new QilinJackpotAsker(db.App).AskAsync(QilinWorld.GameId, (int)Gate.Blue, "admin:owner", null, Ct)).Stands);
        var walk = (await CloseAsync(world, lease, round.Id, QilinWorld.DiceTo(1, 12), JackpotClose.Nothing)).Throw!.Walk;
        await EndAsync(world, lease, round.Id);
        var next = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, next, (Gate.Red, 2_000)), Ct)).Taken);

        var pool = Seed + (45_000L * 650 / 10_000);
        var playerShare = pool * 10_000 / 40_000;
        var otherShare = pool - playerShare;
        long Back(Gate gate, long amount) => (long)Paytable.Returned(gate, amount, walk);
        var playerBack = Back(Gate.Blue, 10_000) + Back(Gate.Odd, 5_000);
        var otherBack = Back(Gate.Blue, 30_000);
        var playerBalance = 100_000 - 15_000 + playerBack + playerShare - 2_000;
        var otherBalance = 100_000 - 30_000 + otherBack + otherShare;

        var board = await ReadAsync(backoffice, "SELECT game.qilin_admin_table(508::smallint)::text");
        Assert.Null(board["bets"]);
        Assert.Null(board["autoLose"]);
        var bettor = Assert.Single(board["players"]!.AsArray())!;
        Assert.Equal((player.Id, 2_000L, 1, 1L), ((long)bettor["id"]!, (long)bettor["stake"]!, (int)bettor["effLabel"]!, (long)bettor["bets"]!));
        Assert.Null(bettor["returned"]);
        Assert.Null(bettor["jackpot"]);
        Assert.Equal("4:2000", string.Join(";", bettor["gates"]!.AsArray().Select(g => $"{(int)g!["gate"]!}:{(long)g["stake"]!}")));
        Assert.Equal(playerBalance, (long)bettor["balance"]!);

        var last = board["last"]!;
        Assert.Equal(
            (round.Gn, 3, 1, walk.End, 4, true),
            ((long)last["gn"]!, (int)last["status"]!, (int)last["start"]!, (int)last["end"]!, (int)last["source"]!, (bool)last["jackpot"]!));
        Assert.Equal((6, 6, 6), ((int)last["gem1"]!, (int)last["gem2"]!, (int)last["gem3"]!));
        Assert.Equal(
            $"{other.Id}:30000:{otherBack}:{otherShare}:{otherBalance}:6=30000;{player.Id}:15000:{playerBack}:{playerShare}:{playerBalance}:1=5000,6=10000",
            string.Join(";", last["players"]!.AsArray().Select(p =>
                $"{(long)p!["id"]!}:{(long)p["stake"]!}:{(long)p["returned"]!}:{(long)p["jackpot"]!}:{(long)p["balance"]!}:"
                + string.Join(",", p["gates"]!.AsArray().Select(g => $"{(int)g!["gate"]!}={(long)g["stake"]!}")))));
        Assert.All(last["players"]!.AsArray(), p => Assert.NotNull(p!["pnl"]));
        var history = Assert.Single(board["history"]!.AsArray())!;
        Assert.Equal(
            (round.Gn, walk.End, 45_000L, playerBack + otherBack, 2, pool),
            ((long)history["gn"]!, (int)history["end"]!, (long)history["stake"]!, (long)history["returned"]!, (int)history["players"]!, (long)history["jackpotPaid"]!));
        Assert.NotNull(history["endedAt"]);
        Assert.Equal((Seed, Seed, 650), ((long)board["jackpot"]!["amount"]!, (long)board["jackpot"]!["seed"]!, (int)board["jackpot"]!["contributionBps"]!));
        Assert.Null(board["jackpot"]!["cap"]);

        var day = await ReadAsync(backoffice, "SELECT game.qilin_admin_day(508::smallint, now() - interval '1 day')::text");
        var totals = day["totals"]!;
        Assert.Equal(
            (1, 0, 1, 1, 2, 45_000L, playerBack + otherBack, 0L, pool, 0, 0),
            ((int)totals["rounds"]!, (int)totals["voided"]!, (int)totals["pops"]!, (int)totals["roundsWithBets"]!, (int)totals["players"]!,
             (long)totals["stake"]!, (long)totals["returned"]!, (long)totals["refunded"]!, (long)totals["jackpotPaid"]!, (int)totals["steered"]!,
             (int)totals["autoLost"]!));
        Assert.Equal($"{walk.End}:1", string.Join(";", day["tiles"]!.AsArray().Select(t => $"{(int)t!["tile"]!}:{(int)t["rounds"]!}")));
        Assert.Equal(
            $"{other.Id}:1:1:0:30000:{otherBack}:{otherShare};{player.Id}:1:1:0:15000:{playerBack}:{playerShare}",
            string.Join(";", day["players"]!.AsArray().Select(p =>
                $"{(long)p!["id"]!}:{(int)p["rounds"]!}:{(int)p["wins"]!}:{(int)p["losses"]!}:{(long)p["stake"]!}:{(long)p["returned"]!}:{(long)p["jackpot"]!}")));
        var curve = Assert.Single(day["rounds"]!.AsArray())!;
        Assert.Equal(
            (round.Gn, walk.End, 45_000L, playerBack + otherBack, pool, true),
            ((long)curve["gn"]!, (int)curve["end"]!, (long)curve["stake"]!, (long)curve["returned"]!, (long)curve["jackpotPaid"]!, (bool)curve["jackpot"]!));

        // A day that starts after the round ended has none of it.
        var later = await ReadAsync(backoffice, "SELECT game.qilin_admin_day(508::smallint, now() + interval '1 minute')::text");
        Assert.Equal((0, 0L), ((int)later["totals"]!["rounds"]!, (long)later["totals"]!["stake"]!));
        Assert.Empty(later["players"]!.AsArray());
        Assert.Empty(later["tiles"]!.AsArray());

        var opened = await ReadAsync(backoffice, $"SELECT game.qilin_admin_round(508::smallint, {round.Gn})::text");
        Assert.Equal(
            (round.Gn, walk.End, 4, true),
            ((long)opened["round"]!["gn"]!, (int)opened["round"]!["end"]!, (int)opened["round"]!["source"]!, (bool)opened["round"]!["jackpot"]!));
        Assert.Equal("1:5000;6:40000", string.Join(";", opened["gates"]!.AsArray().Select(g => $"{(int)g!["gate"]!}:{(long)g["stake"]!}")));
        Assert.Equal(2, opened["players"]!.AsArray().Count);
        Assert.Empty(opened["levers"]!.AsArray());
        var ask = Assert.Single(opened["asks"]!.AsArray())!;
        Assert.Equal(
            (2, 6, pool, 2, 2, pool),
            ((int)ask["status"]!, (int)ask["gate"]!, (long)ask["amount"]!, (int)ask["shares"]!, (int)ask["realShares"]!, (long)ask["realPaid"]!));

        // 🔴 The round taking bets holds no throw: the page sees its money, nothing of its result.
        var open = await ReadAsync(backoffice, $"SELECT game.qilin_admin_round(508::smallint, {next.Gn})::text");
        Assert.Equal((1, walk.End), ((int)open["round"]!["status"]!, (int)open["round"]!["start"]!));
        Assert.Null(open["round"]!["end"]);
        Assert.Null(open["round"]!["d1"]);
        Assert.Null(open["round"]!["gem1"]);
        Assert.Equal(player.Id, (long)Assert.Single(open["players"]!.AsArray())!["id"]!);

        await using var none = backoffice.CreateCommand($"SELECT game.qilin_admin_round(508::smallint, {next.Gn + 100})::text");
        Assert.True(await none.ExecuteScalarAsync(Ct) is null or DBNull);
    }

    /// <summary>
    /// The virtual table's names on the popped gate share it beside the wallets, by one rule (docs/THIET-KE-HU.md version 2): the names
    /// shown, never paid; the wallets paid by the house. The guests' stakes grow the pool beside the players'; a guest on another gate
    /// shares nothing.
    /// </summary>
    [Fact]
    public async Task A_pop_is_shared_to_the_guests_on_its_gate_as_names_and_to_the_wallets_in_coins()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct, QilinWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 10_000)), Ct)).Taken);
        Assert.True((await new QilinJackpotAsker(db.App).AskAsync(QilinWorld.GameId, (int)Gate.Blue, "admin:owner", null, Ct)).Stands);
        var shown = new JackpotClose(50_000, new Dictionary<int, IReadOnlyList<JackpotStake>>
        {
            [(int)Gate.Blue] = [new JackpotStake(GuestOnBlue, "Khách lam", 30_000)],
            [(int)Gate.Red] = [new JackpotStake(GuestOnRed, "Khách đỏ", 20_000)],
        });

        var close = await CloseAsync(world, lease, round.Id, QilinWorld.DiceTo(1, 12), shown);

        Assert.Equal(QilinThrowSource.Jackpot, close.Throw!.Source);
        var pool = Seed + (60_000L * 650 / 10_000);
        var playerShare = pool * 10_000 / 40_000;
        Assert.Equal(
            $"{GuestOnBlue}:30000:{pool - playerShare}:f;{player.Id}:10000:{playerShare}:t",
            await db.ScalarAsync<string>("SELECT string_agg(player_id || ':' || stake || ':' || won || ':' || (CASE WHEN wallet THEN 't' ELSE 'f' END), ';' ORDER BY won DESC) FROM game.jackpot_share"));

        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Reveal, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000 + (long)Paytable.Returned(Gate.Blue, 10_000, close.Throw.Walk) + playerShare, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(playerShare, await db.ScalarAsync<long>($"SELECT coalesce(sum(e.amount), 0)::bigint FROM ledger.entry AS e JOIN ledger.\"transaction\" AS t ON t.id = e.transaction_id WHERE t.reference_kind = {LedgerReferenceKind.JackpotPop} AND e.amount > 0"));
        await AssertReconcilesCleanAsync(db);
    }

    /// <summary>
    /// The settlement pays the shares first, in a transaction of their own: a settlement that died right after it is sent again, and the
    /// shares — keyed by the pop — are paid once. A real player's share of another stake than it bet on the gate is reported.
    /// </summary>
    [Fact]
    public async Task A_settlement_that_died_after_paying_the_shares_pays_them_once_when_sent_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct, QilinWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 10_000)), Ct)).Taken);
        Assert.True((await new QilinJackpotAsker(db.App).AskAsync(QilinWorld.GameId, (int)Gate.Blue, "admin:owner", null, Ct)).Stands);
        var close = await CloseAsync(world, lease, round.Id, QilinWorld.DiceTo(1, 12), JackpotClose.Nothing);
        Assert.Equal(QilinThrowSource.Jackpot, close.Throw!.Source);
        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Reveal, Ct);
        var pool = Seed + 650;

        // The settlement's first step, and then it died: the shares are paid, the round is not settled.
        var paid = await JackpotStore.PayWalletSharesAsync(db.App, db.Ledger, QilinWorld.GameId, round.Id, Ct);
        Assert.Equal((pool, 1, true), (paid!.Paid, paid.Players, paid.AppliedNow));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        var again = await JackpotStore.PayWalletSharesAsync(db.App, db.Ledger, QilinWorld.GameId, round.Id, Ct);
        Assert.Equal((paid.TransactionId, false), (again!.TransactionId, again.AppliedNow));

        Assert.Equal(90_000 + (long)Paytable.Returned(Gate.Blue, 10_000, close.Throw.Walk) + pool, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1, await PopTransactionsAsync(db));
        await world.AssertBooksBalanceAsync();
        await AssertReconcilesCleanAsync(db);

        await CorruptAsync(db, "UPDATE game.jackpot_share SET stake = stake + 1 WHERE wallet");
        await AssertOnlyAsync(db, ReconciliationCheck.QilinPopSharedEveryWalletOnItsGate, paid.PopId);
    }

    /// <summary>
    /// Nobody on the asked gate: the ask is cancelled, the dice throw their own. A tile the admin set comes first and cancels the ask.
    /// Auto-lose gives way to an ask about to pop. Every round adds its stakes to the pool once.
    /// </summary>
    [Fact]
    public async Task An_ask_nobody_stands_on_or_a_set_tile_cancels_and_auto_lose_gives_way_to_a_pop()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct, QilinWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var asker = new QilinJackpotAsker(db.App);

        var nobody = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, nobody, (Gate.Blue, 10_000)), Ct)).Taken);
        Assert.True((await asker.AskAsync(QilinWorld.GameId, (int)Gate.Purple, "admin:owner", null, Ct)).Stands);
        var unpopped = await CloseAsync(world, lease, nobody.Id, QilinWorld.DiceTo(1, 12), JackpotClose.Nothing);
        Assert.Equal((12, QilinThrowSource.Dice), (unpopped.Throw!.Walk.End, unpopped.Throw.Source));
        Assert.Equal((JackpotPopStatus.Cancelled, JackpotStore.Reasons.NobodyOnTheGate(nobody.Gn)), (unpopped.Jackpot!.Status, unpopped.Jackpot.Reason));
        Assert.Equal(Seed + 650, await PoolAsync(db));
        await EndAsync(world, lease, nobody.Id);

        var set = await world.OpenAsync(lease, Ct);
        Assert.Equal(12, set.StartPosition);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, set, (Gate.Blue, 10_000)), Ct)).Taken);
        Assert.True((await asker.AskAsync(QilinWorld.GameId, (int)Gate.Blue, "admin:owner", null, Ct)).Stands);
        await world.SetResultAsync(20);
        var forced = await CloseAsync(world, lease, set.Id, QilinWorld.DiceTo(12, 16), JackpotClose.Nothing);
        Assert.Equal((20, QilinThrowSource.SetResult), (forced.Throw!.Walk.End, forced.Throw.Source));
        Assert.Equal((JackpotPopStatus.Cancelled, JackpotStore.Reasons.ForcedAtClose(set.Gn)), (forced.Jackpot!.Status, forced.Jackpot.Reason));
        Assert.Equal(Seed + 1_300, await PoolAsync(db));
        await EndAsync(world, lease, set.Id);

        await world.ArmAutoLoseAsync(100);
        var popping = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, popping, (Gate.Blue, 10_000)), Ct)).Taken);
        Assert.True((await asker.AskAsync(QilinWorld.GameId, (int)Gate.Blue, "admin:owner", null, Ct)).Stands);
        var popped = await CloseAsync(world, lease, popping.Id, QilinWorld.DiceTo(20, 24), JackpotClose.Nothing);
        Assert.Equal((QilinThrowSource.Jackpot, JackpotPopStatus.Popped), (popped.Throw!.Source, popped.Jackpot!.Status));
        Assert.True(popped.Throw.Walk.Wins(Gate.Blue));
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
        var world = await QilinWorld.CreateAsync(db, Ct, QilinWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var off = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, off, (Gate.Blue, 10_000)), Ct)).Taken);
        Assert.True((await new QilinJackpotAsker(db.App).AskAsync(QilinWorld.GameId, (int)Gate.Blue, "admin:owner", null, Ct)).Stands);

        var close = await CloseAsync(world, lease, off.Id, QilinWorld.DiceTo(1, 12), jackpot: null);

        Assert.Equal((12, QilinThrowSource.Dice, (JackpotPop?)null), (close.Throw!.Walk.End, close.Throw.Source, close.Jackpot));
        Assert.Equal(Seed, await PoolAsync(db));
        Assert.Equal(1, await db.ScalarAsync<short>("SELECT status FROM game.jackpot_pop WHERE game_id = 508"));
        await EndAsync(world, lease, off.Id);

        var on = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, on, (Gate.Red, 2_000)), Ct)).Taken);
        await CloseAsync(world, lease, on.Id, QilinWorld.DiceTo(12, 16), JackpotClose.Nothing);
        Assert.Equal(Seed + 130, await PoolAsync(db));
        Assert.Equal(
            $"3|Ván #{off.Gn} không khoá cược theo lệ (hoàn tiền hoặc lỗi) — lệnh nổ bị huỷ.",
            await db.ScalarAsync<string>("SELECT status || '|' || reason FROM game.jackpot_pop WHERE game_id = 508"));
    }

    /// <summary>
    /// V293's guards against the runtime role: a pop of 508 only at its round's close and as three gems of its gate; a round laid three
    /// alike only with its popped ask, on that gate; a round whose ask popped never closes, nor freezes, without its pop. From tile 1,
    /// 3-2-4 walks nine tiles to tile 10 (Lam, even), 1-2-3 six to tile 7 (Lam, odd).
    /// </summary>
    [Fact]
    public async Task The_runtime_role_cannot_lay_three_alike_without_a_popped_ask_nor_leave_a_popped_ask_without_its_pop()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 10_000)), Ct)).Taken);
        Assert.True((await new QilinJackpotAsker(db.App).AskAsync(QilinWorld.GameId, (int)Gate.Blue, "admin:owner", null, Ct)).Stands);
        var pop = $"UPDATE game.jackpot_pop SET status = 2, decided_at = clock_timestamp(), amount = 1, results = '{{6,6,6}}' WHERE game_id = 508 AND round_id = {round.Id}";

        // Before the round's close time, no pop.
        await AssertRefusedAsync("GAM02", ExecuteAsync(db.App, pop));
        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Betting, Ct);
        // Not three of its gate.
        await AssertRefusedAsync("GAM02", ExecuteAsync(db.App, pop.Replace("{6,6,6}", "{6,6,5}", StringComparison.Ordinal)));

        string Close(string dice, int end, string gems, bool jackpot, int source) =>
            $"""
            UPDATE game.qilin_round
               SET status = 2, closed_at = clock_timestamp(), settles_at = clock_timestamp() + interval '30 seconds',
                   ends_at = clock_timestamp() + interval '47 seconds', {dice}, end_position = {end}, {gems},
                   jackpot = {(jackpot ? "true" : "false")}, source = {source}
             WHERE id = {round.Id}
            """;

        const string ToTen = "d1 = 3, d2 = 2, d3 = 4";
        // Three alike with no popped ask; the pop closed without it; on another gate the stop wins (even); the round frozen to void instead.
        await AssertRefusedAsync("GAM02", ExecuteAsync(db.App, Close(ToTen, 10, "gem1 = 6, gem2 = 6, gem3 = 6", jackpot: true, source: 4)));
        await AssertRefusedAsync("GAM02", ExecuteAsync(db.App, pop, Close("d1 = 1, d2 = 2, d3 = 3", 7, "gem1 = 2, gem2 = 6, gem3 = 4", jackpot: false, source: 1)));
        await AssertRefusedAsync("GAM02", ExecuteAsync(db.App, pop, Close(ToTen, 10, "gem1 = 0, gem2 = 0, gem3 = 0", jackpot: true, source: 4)));
        await AssertRefusedAsync("GAM02", ExecuteAsync(db.App, pop, $"UPDATE game.qilin_round SET status = 5, closed_at = clock_timestamp() WHERE id = {round.Id}"));

        // The pop and its round's close, as the close lays them: taken.
        Assert.Equal(1, await ExecuteAsync(db.App, pop, Close(ToTen, 10, "gem1 = 6, gem2 = 6, gem3 = 6", jackpot: true, source: 4)));
    }

    [Fact]
    public async Task The_admins_ask_takes_a_gate_of_the_round_taking_bets_and_gives_way_to_a_set_tile()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct, QilinWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        Assert.Equal("closed", (string?)(await AskAsync(db, 6))["refused"]);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Equal("gate", (string?)(await AskAsync(db, -1))["refused"]);
        Assert.Equal("gate", (string?)(await AskAsync(db, 7))["refused"]);
        Assert.NotNull((await new QilinJackpotAsker(db.App).AskAsync(QilinWorld.GameId, 7, "admin:owner", null, Ct)).Refusal);

        await world.SetResultAsync(10);
        var forced = await AskAsync(db, 6);
        Assert.Equal(("forced", round.Gn), ((string?)forced["refused"], (long)forced["gn"]!));
        await ExecuteAsync(db.Admin, "UPDATE game.qilin_result_override SET status = 3, reason = 'Admin huỷ lệnh.' WHERE status = 1");

        var asked = await AskAsync(db, 0);
        Assert.Equal(round.Gn, (long)asked["gn"]!);
        Assert.Equal(("standing", round.Gn), ((string?)(await AskAsync(db, 5))["refused"], (long)(await AskAsync(db, 5))["gn"]!));
        Assert.Equal($"1|0|{round.Id}", await db.ScalarAsync<string>("SELECT status || '|' || gate || '|' || round_id FROM game.jackpot_pop WHERE game_id = 508"));

        // In the round's last second no ask: its close may be under way (said before any other refusal of a round).
        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Betting - TimeSpan.FromMilliseconds(500), Ct);
        Assert.Equal("closed", (string?)(await AskAsync(db, 6))["refused"]);
    }

    private static async Task<QilinClose> CloseAsync(QilinWorld world, QilinLease lease, long roundId, Dice dice, JackpotClose? jackpot)
    {
        await world.ShiftAsync(roundId, QilinWorld.Schedule.Betting, Ct);
        var close = await world.Store.CloseAsync(lease, roundId, dice, QilinWorld.Gems, QilinWorld.Schedule, jackpot, Ct);
        Assert.True(close.Closed);
        return close;
    }

    // Settled, and past its end (a popping round rests longer): the next round may open.
    private static async Task EndAsync(QilinWorld world, QilinLease lease, long roundId)
    {
        await world.ShiftAsync(roundId, QilinWorld.Schedule.Reveal, Ct);
        Assert.True(await world.Store.SettleAsync(lease, roundId, Ct));
        await world.ShiftAsync(roundId, QilinWorld.Schedule.Rest + RoundSchedule.Default.JackpotRest + TimeSpan.FromSeconds(1), Ct);
    }

    private static Task<long> PoolAsync(TestDatabase db) => db.ScalarAsync<long>("SELECT amount FROM game.jackpot_pool WHERE game_id = 508");

    private static async Task<JsonNode> ReadAsync(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        return JsonNode.Parse((string)(await command.ExecuteScalarAsync(Ct))!)!;
    }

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

    private static async Task<JsonNode> AskAsync(TestDatabase db, short gate)
    {
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        await using var command = backoffice.CreateCommand("SELECT game.admin_ask_qilin_jackpot(508::smallint, $1, 'admin:owner', NULL)::text");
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
