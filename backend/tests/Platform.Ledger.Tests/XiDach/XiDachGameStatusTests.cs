using Platform.Infrastructure.Games;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.XiDach.XiDachWorld;

namespace Platform.Ledger.Tests.XiDach;

/// <summary>
/// The worker's <c>game-status</c> of Xì Hoàng Gia (game 422): its rounds are in game.xidach_round, not game.round. Read without them, an
/// open game 422 would say "no round" and the deploy's game probe would fail on it (as Bầu Cua's did, 2026-10-15). Its codes are told as
/// the others': 1 betting is open, 2 drawing and 3 the dealer's turn are closed, 4 settled and 5 nobody staked are settled, 6 voided.
/// A public round's betting closes 17 s after its open (XiDachTimings.HoangGia: 2 s, then 15 s of betting).
/// </summary>
public sealed class XiDachGameStatusTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_running_xi_dach_round_is_its_games_newest_round_with_its_number_status_and_schedule()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var switches = new GameSwitchStore(db.App);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);

        var round = await world.BettingAsync(lease, table, Ct);
        var betting = await switches.ReadStatusAsync(GameId, Ct);

        Assert.NotNull(betting?.Round);
        Assert.Equal(((await world.RoundAsync(round, Ct)).Gn, (short)1), (betting.Round.Sid, betting.Round.Status));
        // Three seconds after the open: 14 s of betting left, and nothing is due before betting closes.
        Assert.InRange(betting.Round.ClosesInSeconds, 12, 15);
        Assert.InRange(betting.Round.NextMayOpenInSeconds, 12, 15);
        Assert.True(betting.Lease!.Held);
        Assert.False(betting.SwitchUnknownToDriver);

        // 9♣ 7♦ against the dealer's Xì Bàng: dealt, the dealer's turn laid, settled.
        await world.BetAsync(round, table, player, Command(), MainBet(5_000));
        var deck = new ScriptedDeck("9C", "AB", "7R", "AR");
        await world.DealAsync(lease, round, deck, Ct);
        Assert.Equal((short)2, (await switches.ReadStatusAsync(GameId, Ct))!.Round!.Status);
        await world.PlanAsync(lease, round, deck, Ct);
        Assert.Equal((short)2, (await switches.ReadStatusAsync(GameId, Ct))!.Round!.Status);
        await world.SettleAsync(lease, round, Ct);
        var settled = await switches.ReadStatusAsync(GameId, Ct);

        // Its end is behind it (the test moved its times back): the next round may open now.
        Assert.Equal((short)3, settled!.Round!.Status);
        Assert.True(settled.Round.NextMayOpenInSeconds <= 0, $"next in {settled.Round.NextMayOpenInSeconds} s");
        Assert.InRange(settled.Round.AgeSeconds, 0, 5);

        // The next round: nobody stakes on it — told as settled, the one after due at once.
        await world.ShiftAsync(round, TimeSpan.FromMinutes(1), Ct);
        var empty = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(Platform.Infrastructure.Games.XiDach.XiDachDealOutcome.Empty, await world.DealAsync(lease, empty, new ScriptedDeck(), Ct));
        var ended = await switches.ReadStatusAsync(GameId, Ct);
        Assert.Equal(((await world.RoundAsync(empty, Ct)).Gn, (short)3), (ended!.Round!.Sid, ended.Round.Status));
        Assert.InRange(ended.Round.NextMayOpenInSeconds, -2, 1);

        // And a refunded one: told as voided.
        await world.ShiftAsync(empty, TimeSpan.FromMinutes(1), Ct);
        var voided = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(voided, table, player, Command(), MainBet(5_000));
        Assert.True(await world.Store.VoidAsync(lease, voided, Ct));
        var refunded = await switches.ReadStatusAsync(GameId, Ct);
        Assert.Equal(((await world.RoundAsync(voided, Ct)).Gn, (short)4), (refunded!.Round!.Sid, refunded.Round.Status));
        Assert.InRange(refunded.Round.NextMayOpenInSeconds, -2, 1);
    }

    [Fact]
    public async Task Xi_dach_before_its_first_round_has_none()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var status = await new GameSwitchStore(db.App).ReadStatusAsync(GameId, Ct);

        Assert.NotNull(status);
        Assert.False(status.Switch.Open);
        Assert.Null(status.Round);
    }
}
