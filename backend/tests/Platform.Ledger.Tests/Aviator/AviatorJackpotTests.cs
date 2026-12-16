using System.Text.Json.Nodes;
using Games.Aviator;
using Games.Aviator.SunPhung;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.Reconciliation;

namespace Platform.Ledger.Tests.Aviator;

/// <summary>
/// Aviator's jackpot on real PostgreSQL (docs/THIET-KE-AVIATOR.md §17, V203; docs/THIET-KE-HU.md version 2): an ask of the round taking
/// bets, decided at its take-off. 🔴 A round that pops shares the pool to everyone who bet — the real players paid by the house, once, and
/// only once the bird has died — loses no bet, and nothing of it shows before its end.
/// </summary>
public sealed class AviatorJackpotTests(PostgresFixture fixture)
{
    private const long Seed = 50_000_000;
    private const long GuestId = 9_000_000_001;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_pop_shares_the_pool_to_everyone_who_bet_pays_the_real_ones_after_the_crash_and_loses_no_bet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 5_000, 150), Ct)).Refusal);
        Assert.True((await new AviatorJackpotAsker(db.App, AviatorWorld.GameId).AskAsync(AviatorWorld.GameId, 0, "admin:owner", null, Ct)).Stands);

        await TakeOffAsync(world, lease, round.Id, drawn: 120, Guest(30_000));

        // The take-off: the round marked popping, its crash raised past the fifth feather, its rest longer.
        var flown = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        var crash = SunPhungJackpotFlight.Crash(120, SunPhungFlightScript.Of(42, jackpot: true));
        Assert.True(flown.Jackpot);
        Assert.True(crash > 120);
        Assert.Equal(crash, flown.CrashRate);
        // Sunwin's own JACKPOT_TIME, 7 s (AviatorController.ts:95), written out: not Sun Phung's number read back.
        Assert.Equal(RoundSchedule.Default.Rest + TimeSpan.FromMilliseconds(7_000), TimeSpan.FromMilliseconds(flown.RestMs));

        // The pool with the round's stakes in it (15,000 of the wallet, 30,000 of the guest), shared by stake to the coin, back to its seed.
        var pool = Seed + (45_000L * 650 / 10_000);
        Assert.Equal($"2|{pool}|{crash}", await db.ScalarAsync<string>("SELECT status || '|' || amount || '|' || results[1] FROM game.jackpot_pop WHERE game_id = 506"));
        Assert.Equal(
            $"{GuestId}:30000:{pool * 2 / 3}:f;{player.Id}:15000:{pool - (pool * 2 / 3)}:t",
            await db.ScalarAsync<string>("SELECT string_agg(player_id || ':' || stake || ':' || won || ':' || (CASE WHEN wallet THEN 't' ELSE 'f' END), ';' ORDER BY won DESC) FROM game.jackpot_share"));
        Assert.Equal(Seed, await db.ScalarAsync<long>("SELECT amount FROM game.jackpot_pool WHERE game_id = 506"));

        // 🔴 Nothing is paid while the bird flies, and a settlement asked too early pays nothing.
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(100_000 - 15_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await PopTransactionsAsync(db));

        await world.CrashAsync(lease, round.Id, Ct);

        var share = pool - (pool * 2 / 3);
        Assert.Equal(100_000 - 15_000 + share + Payout.Won(10_000, crash, SunPhungRules.Version) + 7_500, await world.BalanceAsync(player.Main, Ct));
        var hand = await world.BetRowAsync(round.Id, player.Id, 1, Ct);
        Assert.Equal((AviatorBetStatus.CashedOut, crash, false, true), (hand.Status, hand.CashRate!.Value, hand.Auto, hand.Jackpot));
        var auto = await world.BetRowAsync(round.Id, player.Id, 2, Ct);
        Assert.Equal((AviatorBetStatus.CashedOut, 150, true, false), (auto.Status, auto.CashRate!.Value, auto.Auto, auto.Jackpot));
        Assert.Equal(1, await PopTransactionsAsync(db));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await world.AssertBooksBalanceAsync();
        await AssertReconcilesCleanAsync(db);
    }

    /// <summary>
    /// The admin page's reads (V204) as the backoffice runs them over a round that popped: the board with the round's real share and each
    /// bet's player; the business day with the player's stake, payout and share, and the round in the house's curve; the round as the
    /// history opens it — its bets, its share, its pop. Every statement of each one runs, so a grant the reader lacks fails here.
    /// </summary>
    [Fact]
    public async Task The_admin_board_day_and_round_show_who_bet_what_each_won_and_the_jackpot_share()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var name = await db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {player.Id}");
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 5_000, 150), Ct)).Refusal);
        Assert.True((await new AviatorJackpotAsker(db.App, AviatorWorld.GameId).AskAsync(AviatorWorld.GameId, 0, "admin:owner", null, Ct)).Stands);
        await TakeOffAsync(world, lease, round.Id, drawn: 120, Guest(30_000));
        await world.CrashAsync(lease, round.Id, Ct);

        var crash = (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate!.Value;
        var pool = Seed + (45_000L * 650 / 10_000);
        var share = pool - (pool * 2 / 3);
        var won = Payout.Won(10_000, crash, SunPhungRules.Version) + 7_500;

        var board = await ReadAsync(backoffice, "SELECT game.aviator_admin_table(506::smallint)::text");
        Assert.Equal([player.Id, player.Id], board["bets"]!.AsArray().Select(bet => (long)bet!["playerId"]!));
        Assert.Equal([1, 1], board["bets"]!.AsArray().Select(bet => (int)bet!["label"]!));
        var boardShare = Assert.Single(board["shares"]!.AsArray())!;
        Assert.Equal((player.Id, 15_000L, share), ((long)boardShare["playerId"]!, (long)boardShare["stake"]!, (long)boardShare["won"]!));
        var history = Assert.Single(board["history"]!.AsArray())!;
        Assert.Equal((1, share), ((int)history["players"]!, (long)history["jackpotPaid"]!));

        var day = await ReadAsync(backoffice, "SELECT game.aviator_admin_day(506::smallint, now() - interval '1 day')::text");
        var totals = day["totals"]!;
        Assert.Equal(
            (1, 1, 1, 2, 15_000L, won, share, 0L),
            ((int)totals["rounds"]!, (int)totals["pops"]!, (int)totals["players"]!, (int)totals["bets"]!, (long)totals["stake"]!, (long)totals["won"]!,
             (long)totals["jackpotPaid"]!, (long)totals["refunded"]!));
        var row = Assert.Single(day["players"]!.AsArray())!;
        Assert.Equal(
            (player.Id, name, 1, 2, 2, 15_000L, won, share, Math.Max(crash, 150)),
            ((long)row["playerId"]!, (string)row["name"]!, (int)row["rounds"]!, (int)row["bets"]!, (int)row["wins"]!, (long)row["stake"]!, (long)row["won"]!,
             (long)row["jackpot"]!, (int)row["bestRate"]!));
        var curve = Assert.Single(day["rounds"]!.AsArray())!;
        Assert.Equal((round.Gn, 15_000L, won, share, true), ((long)curve["gn"]!, (long)curve["stake"]!, (long)curve["won"]!, (long)curve["jackpotPaid"]!, (bool)curve["jackpot"]!));

        // A day that starts after the round ended has none of it.
        var later = await ReadAsync(backoffice, "SELECT game.aviator_admin_day(506::smallint, now() + interval '1 minute')::text");
        Assert.Equal((0, 0L), ((int)later["totals"]!["rounds"]!, (long)later["totals"]!["stake"]!));
        Assert.Empty(later["players"]!.AsArray());

        var opened = await ReadAsync(backoffice, $"SELECT game.aviator_admin_round(506::smallint, {round.Gn})::text");
        Assert.Equal((round.Gn, crash, true), ((long)opened["round"]!["gn"]!, (int)opened["round"]!["crashRate"]!, (bool)opened["round"]!["jackpot"]!));
        Assert.Equal(2, opened["bets"]!.AsArray().Count);
        Assert.Equal(share, (long)Assert.Single(opened["shares"]!.AsArray())!["won"]!);
        Assert.Equal((pool, 2, 1), ((long)opened["pop"]!["amount"]!, (int)opened["pop"]!["shares"]!, (int)opened["pop"]!["realShares"]!));
        Assert.Empty(opened["levers"]!.AsArray());

        await using var none = backoffice.CreateCommand($"SELECT game.aviator_admin_round(506::smallint, {round.Gn + 100})::text");
        Assert.True(await none.ExecuteScalarAsync(Ct) is null or DBNull);
    }

    [Fact]
    public async Task A_settlement_sent_again_after_the_shares_were_paid_pays_them_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 20_000), Ct)).Refusal);
        Assert.True((await new AviatorJackpotAsker(db.App, AviatorWorld.GameId).AskAsync(AviatorWorld.GameId, 0, "admin:owner", null, Ct)).Stands);
        await TakeOffAsync(world, lease, round.Id, drawn: 300, Guest(20_000));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(100), Ct);

        // A settlement that died between the share's commit and its own: the shares are paid, the round not settled yet.
        var first = await JackpotStore.PayWalletSharesAsync(db.App, db.Ledger, AviatorWorld.GameId, round.Id, Ct);
        Assert.True(first!.AppliedNow);
        var paidOnce = await world.BalanceAsync(player.Main, Ct);

        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        var again = await JackpotStore.PayWalletSharesAsync(db.App, db.Ledger, AviatorWorld.GameId, round.Id, Ct);

        Assert.False(again!.AppliedNow);
        Assert.Equal(first.TransactionId, again.TransactionId);
        Assert.Equal(1, await PopTransactionsAsync(db));
        Assert.Equal(paidOnce + Payout.Won(20_000, (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate!.Value, SunPhungRules.Version), await world.BalanceAsync(player.Main, Ct));
        await AssertReconcilesCleanAsync(db);
    }

    [Fact]
    public async Task A_round_refunded_after_it_popped_still_pays_its_real_players_their_shares()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
        Assert.True((await new AviatorJackpotAsker(db.App, AviatorWorld.GameId).AskAsync(AviatorWorld.GameId, 0, "admin:owner", null, Ct)).Stands);
        await TakeOffAsync(world, lease, round.Id, drawn: 500, JackpotClose.Nothing);

        // The host stops in flight with nobody to take over: the round is refunded, the pop it decided stays decided.
        Assert.True(await world.Store.FreezeForDrainAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(100_000 + (Seed + (10_000L * 650 / 10_000)), await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(AviatorBetStatus.Refunded, (await world.BetRowAsync(round.Id, player.Id, 1, Ct)).Status);
        Assert.Equal(1, await PopTransactionsAsync(db));
        await AssertReconcilesCleanAsync(db);
    }

    [Fact]
    public async Task A_crash_set_for_the_round_cancels_its_ask_and_auto_lose_gives_way_to_a_pop()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);

        // An ask, then the admin sets the round's crash: the set result first.
        var set = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 1_000), Ct)).Refusal);
        Assert.True((await new AviatorJackpotAsker(db.App, AviatorWorld.GameId).AskAsync(AviatorWorld.GameId, 0, "admin:owner", null, Ct)).Stands);
        Assert.Equal("ground", (string?)(await SetCrashAsync(db, 300))["phase"]);
        await TakeOffAsync(world, lease, set.Id, drawn: 900, Guest(5_000));

        var record = (await world.Store.ReadRoundAsync(set.Id, Ct))!;
        Assert.Equal((300, false), (record.CrashRate!.Value, record.Jackpot));
        Assert.Equal($"3|{JackpotStore.Reasons.ForcedAtClose(set.Gn)}", await db.ScalarAsync<string>($"SELECT status || '|' || reason FROM game.jackpot_pop WHERE round_id = {set.Id}"));
        await world.CrashAsync(lease, set.Id, Ct);
        await world.ShiftAsync(set.Id, TimeSpan.FromSeconds(60), Ct);

        // Auto-lose at 100 %, and an ask: the pop's floor holds, the dial does not run.
        await AutoLoseAsync(db, 100);
        var popped = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 1_000), Ct)).Refusal);
        Assert.True((await new AviatorJackpotAsker(db.App, AviatorWorld.GameId).AskAsync(AviatorWorld.GameId, 0, "admin:owner", null, Ct)).Stands);
        await TakeOffAsync(world, lease, popped.Id, drawn: 900, Guest(5_000));

        record = (await world.Store.ReadRoundAsync(popped.Id, Ct))!;
        Assert.Equal((SunPhungJackpotFlight.Crash(900, SunPhungFlightScript.Of(42, jackpot: true)), true), (record.CrashRate!.Value, record.Jackpot));
        Assert.Equal(0, await db.ScalarAsync<long>($"SELECT count(*) FROM game.aviator_crash_order WHERE round_id = {popped.Id}"));
    }

    [Fact]
    public async Task Neither_the_history_nor_the_lobbys_pool_shows_the_pop_of_the_round_in_the_air()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 3_000), Ct)).Refusal);
        Assert.True((await new AviatorJackpotAsker(db.App, AviatorWorld.GameId).AskAsync(AviatorWorld.GameId, 0, "admin:owner", null, Ct)).Stands);
        Assert.Equal(Seed, await world.History.ReadShownPoolAsync(Ct));
        await TakeOffAsync(world, lease, round.Id, drawn: 250, Guest(6_000));

        // 🔴 Decided, with its crash and its winners, and not shown: the bird still flies. The pool is back at its seed, and the lobby's
        // list shows what the round popped — the pool as a take-off without a pop would have left it.
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop WHERE status = 2"));
        var inTheAir = await world.History.ReadJackpotPopsAsync(0, 5, Ct);
        Assert.Equal(0, inTheAir.Count);
        Assert.Empty(inTheAir.Pops);
        Assert.Equal([], await world.History.ReadResultsAsync(10, Ct));
        Assert.Equal(Seed, await db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pool WHERE game_id = {AviatorWorld.GameId}"));
        Assert.Equal(Seed + (9_000L * 650 / 10_000), await world.History.ReadShownPoolAsync(Ct));

        await world.CrashAsync(lease, round.Id, Ct);

        var ended = await world.History.ReadJackpotPopsAsync(0, 5, Ct);
        var pop = Assert.Single(ended.Pops);
        var crash = (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate!.Value;
        Assert.Equal((1L, round.Gn, Seed + (9_000L * 650 / 10_000), crash), (ended.Count, pop.Gn, pop.Amount, pop.CrashRate));
        var name = await db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {player.Id}");
        Assert.Equal(["Khách", name], pop.Winners.Select(winner => winner.DisplayName));
        Assert.Equal([crash + AviatorHistoryStore.JackpotMark], await world.History.ReadResultsAsync(10, Ct));
        Assert.Equal(Seed, await world.History.ReadShownPoolAsync(Ct));
    }

    [Fact]
    public async Task The_runtime_role_cannot_pay_a_bet_by_the_jackpot_nor_mark_a_round_popping_outside_its_take_off()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 1_000), Ct)).Refusal);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(12), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));

        // A take-off by hand that marks the round popping, with its longer rest, without a popped ask: refused.
        await AssertRefusedAsync("GAM02", ExecuteAsync(
            db.App,
            $"UPDATE game.aviator_round SET flying_at = now(), crash_ms = 3000, crash_rate = {SunPhungRules.Curve.AtMs(3_000)}, crash_at = now() + interval '3 seconds', jackpot = true, rest_ms = rest_ms + 7000 WHERE id = {round.Id}"));
        Assert.True(await world.Store.FlyAsync(lease, round.Id, new AviatorFlightDraw(200, 99), Ct));
        Assert.False((await world.Store.ReadRoundAsync(round.Id, Ct))!.Jackpot);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(100), Ct);

        // A round that did not pop: no bet is paid at its crash by the jackpot, whatever the role writes — not even in the settlement's
        // own transaction, where the round has just settled and the bet is still open.
        var bet = (await world.BetRowAsync(round.Id, player.Id, 1, Ct)).Id;
        await AssertRefusedAsync("GAM04", ExecuteAsync(
            db.App,
            $"UPDATE game.aviator_round SET status = 3, settled_at = clock_timestamp() WHERE id = {round.Id}",
            $"UPDATE game.aviator_bet SET status = 2, cash_rate = 200, won = 2000, cashed_at = clock_timestamp(), jackpot = true WHERE id = {bet}"));
        // Nor is a round marked popping, or given a longer rest, but at its take-off: not with its settlement either.
        const string settle = "status = 3, settled_at = clock_timestamp()";
        await AssertRefusedAsync("GAM02", ExecuteAsync(db.App, $"UPDATE game.aviator_round SET {settle}, jackpot = true WHERE id = {round.Id}"));
        await AssertRefusedAsync("GAM02", ExecuteAsync(db.App, $"UPDATE game.aviator_round SET {settle}, rest_ms = rest_ms + 7000 WHERE id = {round.Id}"));

        await world.CrashAsync(lease, round.Id, Ct);
        Assert.Equal(AviatorBetStatus.Lost, (await world.BetRowAsync(round.Id, player.Id, 1, Ct)).Status);
    }

    [Fact]
    public async Task The_admins_ask_takes_the_round_taking_bets_on_gate_0_and_the_crash_lever_leaves_a_popping_flight_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);

        Assert.Equal("closed", (string?)(await AskAsync(db, 0))["refused"]);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 1_000), Ct)).Refusal);
        Assert.Equal("gate", (string?)(await AskAsync(db, 1))["refused"]);
        var asked = await AskAsync(db, 0);
        Assert.Equal(round.Gn, (long)asked["gn"]!);
        Assert.Equal("standing", (string?)(await AskAsync(db, 0))["refused"]);

        await TakeOffAsync(world, lease, round.Id, drawn: 400, JackpotClose.Nothing);
        Assert.True((await world.Store.ReadRoundAsync(round.Id, Ct))!.Jackpot);
        Assert.Equal("jackpot", (string?)(await SetCrashAsync(db, 5_000, 60_000))["refused"]);

        // The next round: a crash set first, then the ask is refused.
        await world.CrashAsync(lease, round.Id, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(60), Ct);
        var next = await world.OpenAsync(lease, Ct);
        Assert.Equal("ground", (string?)(await SetCrashAsync(db, 250))["phase"]);
        var forced = await AskAsync(db, 0);
        Assert.Equal(("forced", next.Gn), ((string?)forced["refused"], (long)forced["gn"]!));
    }

    [Fact]
    public async Task A_real_players_share_of_another_stake_than_it_bet_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 4_000), Ct)).Refusal);
        Assert.True((await new AviatorJackpotAsker(db.App, AviatorWorld.GameId).AskAsync(AviatorWorld.GameId, 0, "admin:owner", null, Ct)).Stands);
        await TakeOffAsync(world, lease, round.Id, drawn: 300, Guest(4_000));
        await AssertReconcilesCleanAsync(db);
        var pop = await db.ScalarAsync<long>("SELECT id FROM game.jackpot_pop WHERE status = 2");

        // Shared by another stake before the crash pays it: the pool split by that stake (JackpotResharing), the payment following
        // the share — the shares still the pool's split, the wallet's stake no longer its bet.
        await CorruptAsync(db, (await JackpotResharing.SqlAsync(db, pop, (player.Id, 4_001))).Sql);
        await world.CrashAsync(lease, round.Id, Ct);

        await AssertOnlyAsync(db, ReconciliationCheck.AviatorPopSharedEveryWallet, pop);
    }

    [Fact]
    public async Task A_round_marked_popping_without_a_pop_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 4_000), Ct)).Refusal);
        await TakeOffAsync(world, lease, round.Id, drawn: 300, Guest(4_000));
        await world.CrashAsync(lease, round.Id, Ct);
        await AssertReconcilesCleanAsync(db);

        await CorruptAsync(db, $"UPDATE game.aviator_round SET jackpot = true WHERE id = {round.Id}");

        await AssertOnlyAsync(db, ReconciliationCheck.AviatorPopRoundIsItsPopAndLosesNoBet, round.Id);
    }

    /// <summary>
    /// A version without a jackpot (Classic's, until its jackpot is decided: SO-LUAT A20), its table showing a stake and an ask standing:
    /// its take-off flies what was drawn, adds nothing to the pool, leaves the ask as it stands, marks no pop and rests no longer.
    /// </summary>
    [Fact]
    public async Task A_version_without_a_jackpot_takes_off_without_feeding_the_pool_deciding_the_ask_or_popping()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var plain = new AviatorRoundStore(db.App, db.Ledger, TimeProvider.System, AviatorWorld.GameId, new AviatorVersion(SunPhungRules.Curve, RoundSchedule.Default, SunPhungRules.Curve.Cap, jackpot: null));
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await plain.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
        Assert.True((await new AviatorJackpotAsker(db.App, AviatorWorld.GameId).AskAsync(AviatorWorld.GameId, 0, "admin:owner", null, Ct)).Stands);
        const string Pops = "SELECT string_agg(status::text, ',' ORDER BY id) FROM game.jackpot_pop WHERE game_id = 506";
        Assert.Equal("1", await db.ScalarAsync<string>(Pops));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(12), Ct);
        Assert.True(await plain.CloseAsync(lease, round.Id, Ct));
        Assert.True(await plain.FlyAsync(lease, round.Id, new AviatorFlightDraw(120, 0), Guest(30_000), Ct));

        var flown = (await plain.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal((false, 120, RoundSchedule.Default.Rest), (flown.Jackpot, flown.CrashRate, TimeSpan.FromMilliseconds(flown.RestMs)));
        Assert.Equal(Seed, await db.ScalarAsync<long>("SELECT amount FROM game.jackpot_pool WHERE game_id = 506"));
        Assert.Equal("1", await db.ScalarAsync<string>(Pops));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_share"));
    }

    // Closes the round and takes off with the drawn crash and what the virtual table showed: the take-off decides the ask.
    private static async Task TakeOffAsync(AviatorWorld world, AviatorLease lease, long roundId, int drawn, JackpotClose shown)
    {
        await world.ShiftAsync(roundId, TimeSpan.FromSeconds(12), Ct);
        Assert.True(await world.Store.CloseAsync(lease, roundId, Ct));
        Assert.True(await world.Store.FlyAsync(lease, roundId, new AviatorFlightDraw(drawn, 0), shown, Ct));
    }

    private static JackpotClose Guest(long stake) =>
        new(stake, new Dictionary<int, IReadOnlyList<JackpotStake>> { [AviatorRoundStore.JackpotGate] = [new JackpotStake(GuestId, "Khách", stake)] });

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

    private static async Task AutoLoseAsync(TestDatabase db, int percent)
    {
        await using var command = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES (506, {(percent > 0 ? "true" : "false")}, {percent}, 'admin:owner')
            ON CONFLICT (game_id) DO UPDATE SET auto_lose = EXCLUDED.auto_lose, auto_lose_percent = EXCLUDED.auto_lose_percent
            """);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<JsonNode> ReadAsync(NpgsqlDataSource backoffice, string sql)
    {
        await using var command = backoffice.CreateCommand(sql);
        return JsonNode.Parse((string)(await command.ExecuteScalarAsync(Ct))!)!;
    }

    private static async Task<JsonNode> AskAsync(TestDatabase db, short gate)
    {
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        await using var command = backoffice.CreateCommand("SELECT game.admin_ask_aviator_jackpot(506::smallint, $1, 'admin:owner', NULL)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gate });
        return JsonNode.Parse((string)(await command.ExecuteScalarAsync(Ct))!)!;
    }

    private static async Task<JsonNode> SetCrashAsync(TestDatabase db, int crashRate, int? crashMs = null)
    {
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        await using var command = backoffice.CreateCommand("SELECT game.admin_set_aviator_crash(506::smallint, $1, $2, 'admin:owner', NULL)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = crashRate });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = crashMs ?? (int)SunPhungRules.Curve.MsOf(crashRate) });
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
