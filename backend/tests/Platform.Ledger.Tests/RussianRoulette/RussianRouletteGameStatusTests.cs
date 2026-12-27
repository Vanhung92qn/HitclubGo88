using Platform.Infrastructure.Games;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.RussianRoulette;

/// <summary>
/// The worker's <c>game-status</c> of Cò Quay Nga (game 611). Its round has no end until the close writes one (V930): read as it stands, an
/// open round would say nothing of when the game moves next, and the deploy's game probe could not ask of the game at all.
/// </summary>
public sealed class RussianRouletteGameStatusTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_open_round_is_next_due_at_its_settlement_and_a_closed_one_at_the_end_its_close_wrote()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var switches = new GameSwitchStore(db.App);

        var open = await world.OpenAsync(lease, Ct);
        var betting = (await switches.ReadStatusAsync(RussianRouletteWorld.GameId, Ct))!.Round!;

        // Bets close 17 s after the open, and the settlement is at 20 s.
        Assert.Equal((open.Counter, (short)1), (betting.Sid, betting.Status));
        Assert.InRange(betting.ClosesInSeconds, 10, 17);
        Assert.InRange(betting.NextMayOpenInSeconds, 13, 20);

        await world.CloseAsync(lease, open.Id, Ct);
        var closed = (await switches.ReadStatusAsync(RussianRouletteWorld.GameId, Ct))!.Round!;

        // The settlement is 2 s away and the show lasts 28 to 48.5 s after it, by the chamber.
        Assert.Equal((open.Counter, (short)2), (closed.Sid, closed.Status));
        Assert.InRange(closed.NextMayOpenInSeconds, 22, 51);
    }
}
