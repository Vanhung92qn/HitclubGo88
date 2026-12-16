using System.Text.Json.Nodes;
using Games.Aviator;
using Games.Aviator.Classic;
using Games.Aviator.SunPhung;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Aviator;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Aviator;

/// <summary>
/// Aviator Classic (2506, V573, V670; docs/cong/SO-LUAT-NHOM-A.md §23) beside Sun Phung (506) on one real database: brought in closed with
/// its lease and its pool; each version's store plays its own rounds on its own curve, as <see cref="AviatorVersions"/> gives it; and
/// what the store does for one game never touches the other's rows — not its bets, not the admin's order for its next take-off.
/// </summary>
public sealed class AviatorClassicTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Classic_is_brought_in_closed_with_its_lease_and_its_pool()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var classic = (await new GameSwitchStore(db.App).ReadAsync(AviatorVersions.ClassicGameId, Ct))!;
        Assert.False(classic.Open);
        Assert.Equal("migration V573", classic.ChangedBy);
        Assert.Equal("|0", await db.ScalarAsync<string>("SELECT coalesce(holder_host, '') || '|' || epoch FROM game.lease WHERE game_id = 2506"));
        // Its pool as Sun Phung's (V670: seed 50,000,000, 650 basis points, no cap); no bot settings (no crowd), not a card game.
        Assert.Equal("50000000|50000000|650|", await db.ScalarAsync<string>(
            "SELECT amount || '|' || seed || '|' || contribution_bps || '|' || coalesce(cap::text, '') FROM game.jackpot_pool WHERE game_id = 2506"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.bot_game_settings WHERE game_id = 2506"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_game WHERE game_id = 2506"));
        // The check sees what it looks for: Sun Phung has each.
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pool WHERE game_id = 506"));
        Assert.True(await db.ScalarAsync<long>("SELECT count(*) FROM game.bot_game_settings WHERE game_id = 506") > 0);

        // Closed, the opening is refused in its own statement, whoever holds the lease.
        var world = await AviatorWorld.CreateAsync(db, Ct, game: AviatorVersions.ClassicGameId, open: false);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        Assert.Null(await world.Store.OpenAsync(lease, RoundSchedule.Default, 42, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.aviator_round WHERE game_id = 2506"));
    }

    /// <summary>
    /// 🔴 Both versions' rounds at once, each from its own store: each reads back only its own, flies on its own curve and pays its own bets;
    /// Classic's jackpot off, it adds nothing to its pool. A table that gave 2506 Sun Phung's rules would fly it on the damped curve.
    /// </summary>
    [Fact]
    public async Task Each_version_plays_its_own_rounds_on_its_own_curve()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var sunPhung = await AviatorWorld.CreateAsync(db, Ct);
        var classic = await AviatorWorld.CreateAsync(db, Ct, game: AviatorVersions.ClassicGameId);
        var player = await sunPhung.Players.PlayerAsync(100_000, Ct);

        var sunPhungLease = await sunPhung.LeaseAsync(cancellationToken: Ct);
        var classicLease = await classic.LeaseAsync(cancellationToken: Ct);
        var sunPhungRound = await sunPhung.OpenAsync(sunPhungLease, Ct);
        var classicRound = await classic.OpenAsync(classicLease, Ct);
        Assert.Equal(1, sunPhungRound.Gn);
        Assert.Equal(1, classicRound.Gn);
        Assert.Null((await sunPhung.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 105), Ct)).Refusal);
        Assert.Null((await classic.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 20_000, 105), Ct)).Refusal);
        Assert.Equal(sunPhungRound.Id, (await sunPhung.Store.ReadLatestRoundAsync(Ct))!.Id);
        Assert.Equal(classicRound.Id, (await classic.Store.ReadLatestRoundAsync(Ct))!.Id);
        Assert.Equal(sunPhungRound.Id, await sunPhung.Store.ReadBettingRoundAsync(Ct));
        Assert.Equal(classicRound.Id, await classic.Store.ReadBettingRoundAsync(Ct));

        await sunPhung.LiftAsync(sunPhungLease, sunPhungRound.Id, 300, cancellationToken: Ct);
        await classic.LiftAsync(classicLease, classicRound.Id, 300, cancellationToken: Ct);
        Assert.Equal((int)SunPhungRules.Curve.MsOf(300), (await sunPhung.Store.ReadRoundAsync(sunPhungRound.Id, Ct))!.CrashMs);
        Assert.Equal((int)ClassicRules.Curve.MsOf(300), (await classic.Store.ReadRoundAsync(classicRound.Id, Ct))!.CrashMs);
        Assert.NotEqual(SunPhungRules.Curve.MsOf(300), ClassicRules.Curve.MsOf(300));

        await sunPhung.CrashAsync(sunPhungLease, sunPhungRound.Id, Ct);
        await classic.CrashAsync(classicLease, classicRound.Id, Ct);

        // Each bet paid at its automatic rate, in its own round; the books balance.
        Assert.Equal((AviatorBetStatus.CashedOut, 105), Fate(await sunPhung.BetRowAsync(sunPhungRound.Id, player.Id, 1, Ct)));
        Assert.Equal((AviatorBetStatus.CashedOut, 105), Fate(await classic.BetRowAsync(classicRound.Id, player.Id, 1, Ct)));
        Assert.Equal(100_000 - 30_000 + 10_500 + 21_000, await classic.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.aviator_bet WHERE round_id = {classicRound.Id}"));
        await classic.AssertBooksBalanceAsync();

        // Classic's jackpot off (no close handed to the take-off): its pool stays at its seed and nothing pops.
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop WHERE game_id = 2506"));
        Assert.Equal(50_000_000L, await db.ScalarAsync<long>("SELECT amount FROM game.jackpot_pool WHERE game_id = 2506"));
    }

    /// <summary>
    /// 🔴 The admin's order for Sun Phung's next take-off is Sun Phung's alone: a Classic round taking off neither flies to it nor cancels it
    /// as "another round's" (the cancel names the game); Sun Phung's round then flies to it.
    /// </summary>
    [Fact]
    public async Task An_order_for_sun_phung_waits_through_a_classic_take_off()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var sunPhung = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var classic = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, game: AviatorVersions.ClassicGameId);
        var sunPhungLease = await sunPhung.LeaseAsync(cancellationToken: Ct);
        var sunPhungRound = await sunPhung.OpenAsync(sunPhungLease, Ct);
        var order = await SetAsync(db, 250);
        Assert.Equal(sunPhungRound.Gn, (long)order["gn"]!);

        var classicLease = await classic.LeaseAsync(cancellationToken: Ct);
        var classicRound = await classic.OpenAsync(classicLease, Ct);
        await classic.LiftAsync(classicLease, classicRound.Id, 500, cancellationToken: Ct);

        Assert.Equal(500, (await classic.Store.ReadRoundAsync(classicRound.Id, Ct))!.CrashRate);
        Assert.Equal("1||", await OrderAsync(db, (long)order["id"]!));

        await sunPhung.LiftAsync(sunPhungLease, sunPhungRound.Id, 500, cancellationToken: Ct);
        Assert.Equal(250, (await sunPhung.Store.ReadRoundAsync(sunPhungRound.Id, Ct))!.CrashRate);
        Assert.Equal("2|500|", await OrderAsync(db, (long)order["id"]!));
    }

    /// <summary>
    /// 🔴 The Auto thua page's dial is each version's own (game.result_control by gid, the store reading its own): with one version's
    /// dial at 100 and the other's unset, both rounds drawn ×8.00 with a bet on automatic ×3.00, the dialled round is laid under that
    /// rate and its bet lost; the other flies as drawn and pays.
    /// </summary>
    [Theory]
    [InlineData(AviatorVersions.SunPhungGameId)]
    [InlineData(AviatorVersions.ClassicGameId)]
    public async Task Each_version_is_laid_by_its_own_auto_lose_dial_alone(short dialled)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var sunPhung = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed);
        var classic = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, game: AviatorVersions.ClassicGameId);
        var player = await classic.Players.PlayerAsync(100_000, Ct);
        await using (var dial = db.Admin.CreateCommand(
            $"INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by) VALUES ({dialled}, true, 100, 'admin:owner')"))
        {
            await dial.ExecuteNonQueryAsync(Ct);
        }

        foreach (var world in new[] { sunPhung, classic })
        {
            var lease = await world.LeaseAsync(cancellationToken: Ct);
            var round = await world.OpenAsync(lease, Ct);
            Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 300), Ct)).Refusal);
            await world.LiftAsync(lease, round.Id, 800, cancellationToken: Ct);
            await world.CrashAsync(lease, round.Id, Ct);

            var laid = world.Game == dialled;
            Assert.Equal(laid ? 299 : 800, (await world.Store.ReadRoundAsync(round.Id, Ct))!.CrashRate);
            Assert.Equal(laid ? (AviatorBetStatus.Lost, (int?)null) : (AviatorBetStatus.CashedOut, (int?)300), Fate(await world.BetRowAsync(round.Id, player.Id, 1, Ct)));
        }

        // One bet lost, one paid ×3.00: 100,000 - 20,000 + 30,000.
        Assert.Equal(110_000, await classic.BalanceAsync(player.Main, Ct));
        await classic.AssertBooksBalanceAsync();
    }

    /// <summary>
    /// 🔴 What Classic's narrator and commands read (docs/cong/go88/HOP-DONG-AVIATOR.md §5.1-§5.3): the view says the bird is down
    /// once its crash time has passed though no driver has settled it, so no moment past the crash is told; a player's own bets come
    /// back with their automatic rates and nobody else's; a cash-out, the first or one sent again, says what it staked.
    /// </summary>
    [Fact]
    public async Task Classic_reads_the_bird_down_before_the_settle_its_own_bets_only_and_the_stake_of_a_cash_out()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, game: AviatorVersions.ClassicGameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var other = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 20_000, 150), Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(other, 1, 7_000, 300), Ct);

        Assert.False((await world.Store.ReadLatestViewAsync(Ct))!.Down);
        Assert.Equal<AviatorOwnBet>(
            [new(1, 10_000, AviatorBetStatus.Open, null, null, null), new(2, 20_000, AviatorBetStatus.Open, null, null, 150)],
            await world.Store.ReadOwnBetsAsync(round.Id, player.Id, Ct));
        Assert.Equal<AviatorOwnBet>([new(1, 7_000, AviatorBetStatus.Open, null, null, 300)], await world.Store.ReadOwnBetsAsync(round.Id, other.Id, Ct));

        // 5 s into a flight to 2.00 (11.6 s on Classic's curve): in the air, the automatic 1.50 not yet reached (6.8 s).
        await world.LiftAsync(lease, round.Id, 200, flownMs: 5_000, Ct);
        var flying = await world.Store.ReadLatestViewAsync(Ct);
        Assert.True(flying!.IsFlying);
        Assert.False(flying.Down);

        var cashed = await world.Store.CashOutAsync(player.Id, 1, Ct);
        var again = await world.Store.CashOutAsync(player.Id, 1, Ct);
        Assert.Equal((AviatorCashOutFate.CashedOut, 10_000L), (cashed.Fate, cashed.Stake));
        Assert.Equal((AviatorCashOutFate.AlreadyCashedOut, 10_000L, cashed.Rate, cashed.Won), (again.Fate, again.Stake, again.Rate, again.Won));
        Assert.Equal(
            new AviatorOwnBet(1, 10_000, AviatorBetStatus.CashedOut, cashed.Rate, cashed.Won, null),
            (await world.Store.ReadOwnBetsAsync(round.Id, player.Id, Ct))[0]);

        // Past its crash time, no driver yet: still closed and flying in its status, and down.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(100), Ct);
        var late = await world.Store.ReadLatestViewAsync(Ct);
        Assert.True(late!.IsFlying);
        Assert.True(late.Down);

        // Settled: the automatic rate paid at the crash; down says nothing of a round that has ended.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.False((await world.Store.ReadLatestViewAsync(Ct))!.Down);
        Assert.Equal(
            new AviatorOwnBet(2, 20_000, AviatorBetStatus.CashedOut, 150, 30_000, 150),
            (await world.Store.ReadOwnBetsAsync(round.Id, player.Id, Ct))[1]);
    }

    private static (AviatorBetStatus Status, int? Rate) Fate(AviatorBetRow row) => (row.Status, row.CashRate);

    /// <summary>The set function as the admin host calls it for Sun Phung, its time the curve's for the rate.</summary>
    private static async Task<JsonNode> SetAsync(TestDatabase db, int crashRate)
    {
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        await using var command = backoffice.CreateCommand("SELECT game.admin_set_aviator_crash(506::smallint, $1, $2, 'admin:owner', NULL)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = crashRate });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (int)SunPhungRules.Curve.MsOf(crashRate) });
        return JsonNode.Parse((string)(await command.ExecuteScalarAsync(Ct))!)!;
    }

    private static Task<string?> OrderAsync(TestDatabase db, long id) => db.ScalarAsync<string?>(
        $"SELECT status || '|' || coalesce(from_rate::text, '') || '|' || coalesce(reason, '') FROM game.aviator_crash_order WHERE id = {id}");
}
