using System.Text.Json.Nodes;
using Games.Aviator;
using Games.Aviator.Classic;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.Aviator;

/// <summary>
/// Aviator Classic's numbers and jackpot on real PostgreSQL (V670; docs/cong/go88/HOP-DONG-AVIATOR.md §4, §8): a round that does not pop
/// crashes at ×900 at most, and so does the admin's order; 🔴 a round that pops flies past ×1,000 and its open bets LOSE at its crash
/// (Sun Phung's win there), the pool shared to the wallets that bet; the database holds each version to its numbers, as the code has them.
/// </summary>
public sealed class AviatorClassicJackpotTests(PostgresFixture fixture)
{
    private const short Classic = AviatorVersions.ClassicGameId;
    private const long Seed = 50_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>🔴 What the guards read of each version (game.aviator_version) is what the code plays: every version, no other row.</summary>
    [Fact]
    public async Task The_databases_versions_are_the_codes()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var code = string.Join(",", AviatorVersions.All.Order().Select(gameId =>
        {
            var version = AviatorVersions.Of(gameId);
            return $"{gameId}:{version.Curve.Cap}:{version.OrdinaryCeiling}:{(version.Jackpot!.OpenBetsWinAtCrash ? "t" : "f")}";
        }));
        Assert.Equal("506:10000:10000:t,2506:200000:90000:f", code);
        Assert.Equal(code, await db.ScalarAsync<string>(
            """
            SELECT string_agg(game_id || ':' || curve_cap || ':' || ordinary_ceiling || ':' || CASE WHEN open_bets_win_on_pop THEN 't' ELSE 'f' END, ',' ORDER BY game_id)
              FROM game.aviator_version
            """));
    }

    /// <summary>A draw past ×900 flies at ×900 — the hand that never cashed out loses, an automatic rate under it is paid.</summary>
    [Fact]
    public async Task An_ordinary_round_crashes_at_nine_hundred_at_most()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, game: Classic);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 10_000, 9_999), Ct)).Refusal);

        await world.LiftAsync(lease, round.Id, 150_000, cancellationToken: Ct);

        var flown = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal((false, (int?)ClassicRules.OrdinaryCeiling, (int?)ClassicRules.Curve.MsOf(ClassicRules.OrdinaryCeiling)), (flown.Jackpot, flown.CrashRate, flown.CrashMs));

        // Its crash is 113 s into the flight: past it, then settled.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(100), Ct);
        await world.CrashAsync(lease, round.Id, Ct);
        Assert.Equal(AviatorBetStatus.Lost, (await world.BetRowAsync(round.Id, player.Id, 1, Ct)).Status);
        var auto = await world.BetRowAsync(round.Id, player.Id, 2, Ct);
        Assert.Equal((AviatorBetStatus.CashedOut, 9_999), (auto.Status, auto.CashRate!.Value));
        Assert.Equal(100_000 - 20_000 + 999_900, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await world.AssertBooksBalanceAsync();
        await AssertReconcilesCleanAsync(db);
    }

    /// <summary>
    /// 🔴 An asked round pops at its take-off: it flies past ×1,000 (no lower than ×1,000 + 3 s, whatever was drawn), rests 4 s longer,
    /// and at its crash every bet still open LOSES — the automatic rate the bird passed is paid as ever — while the pool, the round's
    /// stakes in it, is shared to the wallets that bet by stake, once the bird has died. The books balance and the reconciliation is clean.
    /// </summary>
    [Fact]
    public async Task A_pop_flies_past_a_thousand_its_open_bets_lose_and_the_wallets_share_the_pool()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, game: Classic);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await world.Players.PlayerAsync(100_000, Ct);
        var second = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(first, 1, 10_000), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(first, 2, 5_000, 150), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(second, 1, 30_000), Ct)).Refusal);
        Assert.True((await new AviatorJackpotAsker(db.App, Classic).AskAsync(Classic, 0, "admin:owner", null, Ct)).Stands);

        await TakeOffAsync(world, lease, round.Id, drawn: 500);

        var flown = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.True(flown.Jackpot);
        Assert.Equal(ClassicJackpotFlight.CrashFloor, flown.CrashRate);
        Assert.True(flown.CrashRate > ClassicJackpotFlight.JackpotRate);
        Assert.Equal((int)ClassicRules.Curve.MsOf(ClassicJackpotFlight.CrashFloor), flown.CrashMs);
        Assert.Equal(RoundSchedule.Default.Rest + ClassicRules.JackpotRest, TimeSpan.FromMilliseconds(flown.RestMs));

        // The pool with the round's stakes in it, shared by stake between the two wallets, to the coin, back to its seed.
        var pool = Seed + (45_000L * 650 / 10_000);
        var shares = JackpotShares.Split(pool, [new JackpotStake(first.Id, "first", 15_000, Wallet: true), new JackpotStake(second.Id, "second", 30_000, Wallet: true)]);
        Assert.Equal(pool, shares.Sum(share => share.Won));
        var firstShare = shares.Single(share => share.PlayerId == first.Id).Won;
        var secondShare = shares.Single(share => share.PlayerId == second.Id).Won;
        // 🔴 Its crash recorded in two parts a smallint holds (AviatorPopResults): x1,197.27 is {1197,27}, never wrapped.
        Assert.Equal($"2|{pool}|{{1197,27}}", await db.ScalarAsync<string>("SELECT status || '|' || amount || '|' || results::text FROM game.jackpot_pop WHERE game_id = 2506"));
        Assert.Equal(
            $"{second.Id}:30000:{secondShare}:t;{first.Id}:15000:{firstShare}:t",
            await db.ScalarAsync<string>("SELECT string_agg(player_id || ':' || stake || ':' || won || ':' || (CASE WHEN wallet THEN 't' ELSE 'f' END), ';' ORDER BY won DESC) FROM game.jackpot_share"));
        Assert.Equal(Seed, await db.ScalarAsync<long>("SELECT amount FROM game.jackpot_pool WHERE game_id = 2506"));

        // 🔴 Nothing is paid while the bird flies (118 s to its crash); past it, settled.
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(100_000 - 30_000, await world.BalanceAsync(second.Main, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(100), Ct);
        await world.CrashAsync(lease, round.Id, Ct);

        // 🔴 The hands open at the crash lose (Sun Phung would pay them at it); the automatic rate the bird passed is paid.
        var hand = await world.BetRowAsync(round.Id, first.Id, 1, Ct);
        Assert.Equal((AviatorBetStatus.Lost, false), (hand.Status, hand.Jackpot));
        var auto = await world.BetRowAsync(round.Id, first.Id, 2, Ct);
        Assert.Equal((AviatorBetStatus.CashedOut, 150, true, false), (auto.Status, auto.CashRate!.Value, auto.Auto, auto.Jackpot));
        Assert.Equal(AviatorBetStatus.Lost, (await world.BetRowAsync(round.Id, second.Id, 1, Ct)).Status);
        Assert.Equal(100_000 - 15_000 + 7_500 + firstShare, await world.BalanceAsync(first.Main, Ct));
        Assert.Equal(100_000 - 30_000 + secondShare, await world.BalanceAsync(second.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));

        // The jackpot's history reads the crash back whole, its round ended.
        var (pops, count) = await world.History.ReadJackpotPopsAsync(0, 10, Ct);
        Assert.Equal(1, count);
        Assert.Equal((round.Gn, pool, ClassicJackpotFlight.CrashFloor), (pops[0].Gn, pops[0].Amount, pops[0].CrashRate));
        await world.AssertBooksBalanceAsync();
        await AssertReconcilesCleanAsync(db);
    }

    /// <summary>
    /// 🔴 Whatever the code decided, the database holds a take-off to its version: past the ordinary ceiling no round flies that does not
    /// pop (Classic ×900, Sun Phung ×100 — the table's CHECK alone now lets ×2,000), and a game no version names flies nothing.
    /// </summary>
    [Fact]
    public async Task No_round_flies_past_its_versions_ceiling_whatever_the_code_decided()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var classic = await ClosedRoundAsync(db, Classic);
        var sunPhung = await ClosedRoundAsync(db, AviatorVersions.SunPhungGameId);

        Assert.Equal("GAM02", (await Assert.ThrowsAsync<PostgresException>(() => RolledBackAsync(db.App, Fly(classic, 90_001)))).SqlState);
        Assert.Equal("GAM02", (await Assert.ThrowsAsync<PostgresException>(() => RolledBackAsync(db.App, Fly(sunPhung, 10_001)))).SqlState);
        Assert.Equal(1, await RolledBackAsync(db.App, Fly(sunPhung, 10_000)));

        // A game no version names: the guard finds no row and refuses (the owner's statements, rolled back with the row they took away).
        Assert.Equal("GAM02", (await Assert.ThrowsAsync<PostgresException>(() => RolledBackAsync(
            db.Admin, "DELETE FROM game.aviator_version WHERE game_id = 2506", Fly(classic, 200)))).SqlState);
        Assert.Equal(1, await RolledBackAsync(db.App, Fly(classic, 90_000)));
    }

    /// <summary>
    /// 🔴 The runtime role at a popped Classic round's settlement, past the code: an open bet may be lost (Sun Phung's may not), and may
    /// never be paid at the crash by the jackpot (Sun Phung's is). Statements of the runtime role, the round settled in the same
    /// transaction, then rolled back.
    /// </summary>
    [Fact]
    public async Task A_classic_pop_loses_its_open_bets_and_pays_none_at_the_crash_whatever_the_code_decided()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, game: Classic);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
        Assert.True((await new AviatorJackpotAsker(db.App, Classic).AskAsync(Classic, 0, "admin:owner", null, Ct)).Stands);
        await TakeOffAsync(world, lease, round.Id, drawn: 500);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(200), Ct);
        var bet = (await world.BetRowAsync(round.Id, player.Id, 1, Ct)).Id;
        var crash = ClassicJackpotFlight.CrashFloor;
        var settle = $"UPDATE game.aviator_round SET status = 3, settled_at = clock_timestamp() WHERE id = {round.Id}";

        Assert.Equal(1, await RolledBackAsync(db.App, settle, $"UPDATE game.aviator_bet SET status = 3 WHERE id = {bet}"));
        var paid = await Assert.ThrowsAsync<PostgresException>(() => RolledBackAsync(
            db.App,
            settle,
            $"UPDATE game.aviator_bet SET status = 2, jackpot = true, cash_rate = {crash}, won = {Payout.Won(10_000, crash, ClassicRules.Version)}, cashed_at = clock_timestamp() WHERE id = {bet}"));
        Assert.Equal("GAM04", paid.SqlState);
    }

    /// <summary>A Classic bet marked paid by the jackpot — a corruption no role can write — is reported; the pop's lost bets are not.</summary>
    [Fact]
    public async Task A_classic_bet_paid_at_the_crash_by_the_jackpot_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, game: Classic);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
        Assert.True((await new AviatorJackpotAsker(db.App, Classic).AskAsync(Classic, 0, "admin:owner", null, Ct)).Stands);
        await TakeOffAsync(world, lease, round.Id, drawn: 500);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(100), Ct);
        await world.CrashAsync(lease, round.Id, Ct);
        await AssertReconcilesCleanAsync(db);

        var bet = await world.BetRowAsync(round.Id, player.Id, 1, Ct);
        Assert.Equal(AviatorBetStatus.Lost, bet.Status);
        var crash = ClassicJackpotFlight.CrashFloor;
        await CorruptAsync(
            db,
            $"UPDATE game.aviator_bet SET status = 2, jackpot = true, cash_rate = {crash}, won = {Payout.Won(10_000, crash, ClassicRules.Version)}, cashed_at = now() WHERE id = {bet.Id}");

        var log = new RecordingLogger<LedgerReconciler>();
        var reconciler = new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }), log);
        var violations = (await reconciler.RunAsync(Ct)).Violations;
        Assert.Contains(violations, violation => violation.Check == ReconciliationCheck.AviatorCashOutIsWithinTheFlight && violation.Subject == bet.Id);
    }

    /// <summary>🔴 The admin's crash lever: at most the game's ordinary ceiling (Classic ×900, Sun Phung ×100); a game no version names is refused.</summary>
    [Fact]
    public async Task The_admins_order_is_held_to_the_games_ordinary_ceiling()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var classic = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, game: Classic);
        var lease = await classic.LeaseAsync(cancellationToken: Ct);
        var round = await classic.OpenAsync(lease, Ct);

        Assert.Equal("rate", (string?)(await SetAsync(db, Classic, 90_001))["refused"]);
        Assert.Equal("rate", (string?)(await SetAsync(db, AviatorVersions.SunPhungGameId, 10_001))["refused"]);
        Assert.Equal("rate", (string?)(await SetAsync(db, 999, 200))["refused"]);
        Assert.Equal("closed", (string?)(await SetAsync(db, AviatorVersions.SunPhungGameId, 10_000))["refused"]);

        var order = await SetAsync(db, Classic, 90_000);
        Assert.Equal(("ground", round.Gn), ((string?)order["phase"], (long)order["gn"]!));

        await classic.LiftAsync(lease, round.Id, 500, cancellationToken: Ct);
        Assert.Equal(90_000, (await classic.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate);
    }

    // Closes the round and takes off with the drawn crash, the jackpot on and nothing shown beside the wallets: the take-off decides the ask.
    /// <summary>
    /// The generation-B lobby's row (docs/cong/go88/HOP-DONG-AVIATOR.md §8): the pool as the game has told it — 🔴 a round in the air that
    /// popped shows the pool its take-off made, never the seed its pop left — and only while the game is open, its switch read in the same
    /// statement.
    /// </summary>
    [Fact]
    public async Task The_lobbys_row_shows_the_pool_as_the_game_told_it_and_only_while_the_game_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, game: Classic);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Equal(Seed, await world.History.ReadLobbyPoolAsync(Ct));
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
        Assert.True((await new AviatorJackpotAsker(db.App, Classic).AskAsync(Classic, 0, "admin:owner", null, Ct)).Stands);
        await TakeOffAsync(world, lease, round.Id, drawn: 500);

        // In the air, popped: the pool is back at its seed, and the row shows what the round popped.
        var popped = Seed + (10_000L * 650 / 10_000);
        Assert.Equal(Seed, await db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pool WHERE game_id = {Classic}"));
        Assert.Equal(popped, await world.History.ReadLobbyPoolAsync(Ct));

        // The game closed: no row, whatever its pool.
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Classic, open: false, "the tests", "closed for the tests", Ct));
        Assert.Null(await world.History.ReadLobbyPoolAsync(Ct));
        Assert.Equal(popped, await world.History.ReadShownPoolAsync(Ct));
    }

    private static async Task TakeOffAsync(AviatorWorld world, AviatorLease lease, long roundId, int drawn)
    {
        await world.ShiftAsync(roundId, TimeSpan.FromSeconds(12), Ct);
        Assert.True(await world.Store.CloseAsync(lease, roundId, Ct));
        Assert.True(await world.Store.FlyAsync(lease, roundId, new AviatorFlightDraw(drawn, 0), JackpotClose.Nothing, Ct));
    }

    // A round of the game, closed and due to fly.
    private static async Task<long> ClosedRoundAsync(TestDatabase db, short game)
    {
        var world = await AviatorWorld.CreateAsync(db, Ct, game: game);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(12), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        return round.Id;
    }

    // The take-off's UPDATE as the store writes it, at the given crash, not popping.
    // One reading of the clock: the table's CHECK holds crash_at to flying_at + crash_ms to the microsecond, and two readings differ by one
    // whenever a microsecond passes between them.
    private static string Fly(long roundId, int crashRate) =>
        $"UPDATE game.aviator_round SET flying_at = now.at, crash_ms = 1000, crash_rate = {crashRate}, crash_at = now.at + interval '1 second' FROM (SELECT clock_timestamp() AS at) AS now WHERE id = {roundId}";

    // The statements in one transaction, rolled back: the rows the last one changed.
    private static async Task<int> RolledBackAsync(NpgsqlDataSource source, params string[] statements)
    {
        await using var connection = await source.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        var rows = 0;
        foreach (var sql in statements)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            rows = await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.RollbackAsync(Ct);
        return rows;
    }

    private static async Task<JsonNode> SetAsync(TestDatabase db, short game, int crashRate)
    {
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        await using var command = backoffice.CreateCommand("SELECT game.admin_set_aviator_crash($1, $2, $3, 'admin:owner', NULL)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = crashRate });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (int)ClassicRules.Curve.MsOf(Math.Min(crashRate, ClassicRules.Curve.Cap)) });
        return JsonNode.Parse((string)(await command.ExecuteScalarAsync(Ct))!)!;
    }

    private static async Task AssertReconcilesCleanAsync(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        var reconciler = new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }), log);
        var report = await reconciler.RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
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
}
