using Games.Aviator.Classic;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Aviator;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Aviator;

/// <summary>
/// Aviator Classic (2506, V573, V670; docs/cong/SO-LUAT-NHOM-A.md §23) on a real database: brought in closed with its lease and its pool;
/// what its narrator and commands read of a round.
/// </summary>
public sealed class AviatorClassicTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Classic_is_brought_in_closed_with_its_lease_and_its_pool()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var classic = (await new GameSwitchStore(db.App).ReadAsync(ClassicRules.GameId, Ct))!;
        Assert.False(classic.Open);
        Assert.Equal("migration V573", classic.ChangedBy);
        Assert.Equal("|0", await db.ScalarAsync<string>("SELECT coalesce(holder_host, '') || '|' || epoch FROM game.lease WHERE game_id = 2506"));
        // Its pool (V670: seed 50,000,000, 650 basis points, no cap); no bot settings (no crowd), not a card game.
        Assert.Equal("50000000|50000000|650|", await db.ScalarAsync<string>(
            "SELECT amount || '|' || seed || '|' || contribution_bps || '|' || coalesce(cap::text, '') FROM game.jackpot_pool WHERE game_id = 2506"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.bot_game_settings WHERE game_id = 2506"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_game WHERE game_id = 2506"));
        // The check sees what it looks for: Tài Xỉu (100) has a pool, Lô Đề (302) bot settings.
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pool WHERE game_id = 100"));
        Assert.True(await db.ScalarAsync<long>("SELECT count(*) FROM game.bot_game_settings WHERE game_id = 302") > 0);

        // Closed, the opening is refused in its own statement, whoever holds the lease.
        var world = await AviatorWorld.CreateAsync(db, Ct, game: ClassicRules.GameId, open: false);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        Assert.Null(await world.Store.OpenAsync(lease, ClassicRules.Schedule, 42, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.aviator_round WHERE game_id = 2506"));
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
        var world = await AviatorWorld.CreateAsync(db, Ct, game: ClassicRules.GameId);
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
}
