using Games.BauCua;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.BauCua;

/// <summary>
/// The worker's <c>game-status</c> of Bầu Cua (game 2012): its rounds are in game.baucua_round, not game.round. Read without
/// them, a running Bầu Cua said "no round", and the deploy's game probe failed on it once the game was opened (2026-10-15).
/// Times are <see cref="BauCuaWorld.Schedule"/>'s: betting from 1 s to 21 s after the open, settled from 31 s, ended at 33 s.
/// </summary>
public sealed class BauCuaGameStatusTests(PostgresFixture fixture)
{
    private static readonly Dice DeerDeerCrab = new(Animal.Deer, Animal.Deer, Animal.Crab);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_running_bau_cua_round_is_its_games_newest_round_with_its_number_status_and_schedule()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var switches = new GameSwitchStore(db.App);

        var open = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        var betting = await switches.ReadStatusAsync(BauCuaWorld.GameId, Ct);

        Assert.NotNull(betting);
        Assert.NotNull(betting.Round);
        Assert.Equal((open.Gn, (short)1), (betting.Round.Sid, betting.Round.Status));
        // Two seconds after the open: 19 s of betting left; the next round is due at this one's end, 33 s after the open.
        Assert.InRange(betting.Round.ClosesInSeconds, 17, 20);
        Assert.InRange(betting.Round.NextMayOpenInSeconds, 29, 32);
        Assert.True(betting.Lease!.Held);
        Assert.False(betting.SwitchUnknownToDriver);

        await world.ShiftAsync(open.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, open.Id, Ct));
        await world.ShiftAsync(open.Id, TimeSpan.FromSeconds(8), Ct);
        Assert.True(await world.Store.SettleAsync(lease, open.Id, Ct));
        var settled = await switches.ReadStatusAsync(BauCuaWorld.GameId, Ct);

        // Settled 32 s after the open: the next round is due at its end, about a second later.
        Assert.Equal((open.Gn, (short)3), (settled!.Round!.Sid, settled.Round.Status));
        Assert.InRange(settled.Round.NextMayOpenInSeconds, -1, 2);
        Assert.InRange(settled.Round.AgeSeconds, 0, 5);
    }

    [Fact]
    public async Task Bau_cua_before_its_first_round_has_none()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var status = await new GameSwitchStore(db.App).ReadStatusAsync(BauCuaWorld.GameId, Ct);

        Assert.NotNull(status);
        Assert.Null(status.Round);
    }
}
