using Games.Sicbo;
using Platform.Infrastructure.Games;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Sicbo;

/// <summary>
/// The worker's <c>game-status</c> of Sicbo (game 407): its rounds are in game.sicbo_round, not game.round. Read without
/// them, a running Sicbo said "no round", and the deploy's game probe failed on it once the game was opened (2026-10-12).
/// </summary>
public sealed class SicboGameStatusTests(PostgresFixture fixture)
{
    private static readonly Dice Nine = new(2, 2, 5);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_running_sicbo_round_is_its_games_newest_round_with_its_number_status_and_schedule()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var switches = new GameSwitchStore(db.App);

        var open = await world.BettingAsync(lease, SicboWorld.Draw(Nine), Ct);
        var betting = await switches.ReadStatusAsync(407, Ct);

        Assert.NotNull(betting);
        Assert.NotNull(betting.Round);
        Assert.Equal((open.Gn, (short)1), (betting.Round.Sid, betting.Round.Status));
        // Betting started a second ago: 31 s of it left; the next round is due at this one's end, 58.05 s after it opened.
        Assert.InRange(betting.Round.ClosesInSeconds, 29, 32);
        Assert.InRange(betting.Round.NextMayOpenInSeconds, 50, 53);
        Assert.True(betting.Lease!.Held);
        Assert.False(betting.SwitchUnknownToDriver);

        await world.ShiftAsync(open.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, open.Id, Ct));
        await world.ShiftAsync(open.Id, TimeSpan.FromSeconds(14), Ct);
        Assert.True(await world.Store.SettleAsync(lease, open.Id, Ct));
        var settled = await switches.ReadStatusAsync(407, Ct);

        // Settled at its settlement time: the next round is due at its end, 8 s later, less what the settlement itself took.
        Assert.Equal((open.Gn, (short)3), (settled!.Round!.Sid, settled.Round.Status));
        Assert.InRange(settled.Round.NextMayOpenInSeconds, 0, 9);
        Assert.InRange(settled.Round.AgeSeconds, 0, 5);
    }

    [Fact]
    public async Task Tai_xiu_reads_its_own_rounds_as_before_and_a_game_without_rounds_has_none()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var switches = new GameSwitchStore(db.App);

        var sicbo = await switches.ReadStatusAsync(407, Ct);
        var taiXiu = await switches.ReadStatusAsync(100, Ct);

        Assert.Null(sicbo!.Round);
        Assert.Null(taiXiu!.Round);
    }
}
