using Games.XocDia;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.XocDia;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.XocDia;

/// <summary>
/// The worker's <c>game-status</c> of Xóc Đĩa (game 14): its rounds are in game.xocdia_round — read without them, a running
/// Xóc Đĩa would say "no round" and the deploy's game probe fail on it once the game is opened, as Sicbo's once did. Its four
/// rooms number their rounds each from 1, so the game's newest round is the one opened last in ANY room — by id, not by gn.
/// </summary>
public sealed class XocDiaGameStatusTests(PostgresFixture fixture)
{
    private static readonly Coins FourRed = XocDiaWorld.CoinsWithWhiteCount(0);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_games_newest_round_is_the_one_opened_last_in_any_room_shown_by_its_rooms_number()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var switches = new GameSwitchStore(db.App);
        Assert.Null((await switches.ReadStatusAsync(XocDiaWorld.GameId, Ct))!.Round);

        // Room 0 plays a round to its end and opens its second: #2 of room 0.
        var first = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(FourRed), Ct);
        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, first.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, first.Id, Ct));
        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(5), Ct);
        var second = await world.OpenAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(FourRed), Ct);
        // Room 3 opens its first after it: #1 of room 3, the game's newest round.
        var newest = await world.OpenAsync(lease, XocDiaWorld.PhongBachHo, XocDiaWorld.Draw(FourRed), Ct);
        Assert.Equal((2L, 1L), (second.Gn, newest.Gn));
        Assert.True(newest.Id > second.Id);

        var status = await switches.ReadStatusAsync(XocDiaWorld.GameId, Ct);

        Assert.NotNull(status?.Round);
        Assert.Equal((1L, (short)1), (status.Round.Sid, status.Round.Status));
        // Just opened: 3 s of shaking and 20 of betting until it closes; the next round of its room is due at its end, 33 s on.
        Assert.InRange(status.Round.ClosesInSeconds, 21, 24);
        Assert.InRange(status.Round.NextMayOpenInSeconds, 31, 34);
        Assert.True(status.Lease!.Held);
        Assert.False(status.SwitchUnknownToDriver);
    }
}
