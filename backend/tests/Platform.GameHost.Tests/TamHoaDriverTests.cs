using Games.TamHoa;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.TamHoa;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TamHoa;
using Platform.Protocol.TamHoa;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tam Hoa (602) in the host (docs/cong/go88/HOP-DONG-TAM-HOA.md §4, §15): its parts registered once; its rounds on the contract's rhythm;
/// no round while its switch is closed; and, open, its driver plays a round to its settlement — paid at 2.94 on the result its open drew and
/// committed to — and opens the next with the next number. Real time on a short schedule.
/// </summary>
public sealed class TamHoaDriverTests(PostgresFixture fixture)
{
    /// <summary>Bets for 3 s, the payment at 4 s, the next round at 5 s.</summary>
    private static readonly RoundSchedule Short = new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(5));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Every_part_of_tam_hoa_is_registered_once()
    {
        var services = new ServiceCollection().AddTamHoa(new ConfigurationBuilder().Build());

        Type[] parts =
        [
            typeof(TamHoaMetrics), typeof(ITamHoaRoundStore), typeof(TamHoaDriver), typeof(TamHoaRoundView), typeof(ITamHoaTableFigures),
            typeof(TamHoaNarrator), typeof(TamHoaBets), typeof(TamHoaCommands), typeof(TamHoaBotOptions), typeof(TamHoaCrowd),
            typeof(TamHoaVirtualTable),
        ];
        foreach (var part in parts)
        {
            Assert.Single(services, descriptor => descriptor.ServiceType == part);
        }
    }

    [Fact]
    public void Its_rounds_are_played_on_the_contracts_rhythm()
    {
        var game = RoundSchedule.Game;

        // §4: the close as the client locks (tFB − tFD), the 11006 as its countdown ends (tFB), the next 11005 after the show (tFP).
        Assert.Equal(TimeSpan.FromSeconds(10), game.Closes);
        Assert.Equal(TimeSpan.FromMilliseconds(TamHoaWire.BettingMilliseconds - TamHoaWire.DenyMilliseconds), game.Closes);
        Assert.Equal(TimeSpan.FromMilliseconds(TamHoaWire.BettingMilliseconds), game.Settles);
        Assert.Equal(TimeSpan.FromSeconds(43), game.Ends);
        Assert.Equal(TimeSpan.FromMilliseconds(TamHoaWire.ShowMilliseconds), game.Ends - game.Settles);
    }

    [Fact]
    public async Task With_its_switch_closed_no_round_opens()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new TamHoaRoundStore(db.App, db.Ledger, TimeProvider.System) { Schedule = Short };
        await using var driver = Driver(store, new GameSwitchStore(db.App));
        await driver.StartAsync(Ct);

        await Task.Delay(TimeSpan.FromSeconds(2), Ct);

        Assert.Null(await store.ReadLatestRoundAsync(Ct));
    }

    [Fact]
    public async Task With_its_switch_open_a_round_is_played_to_its_settlement_paid_on_its_committed_result_and_the_next_one_opens()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TamHoaWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(TamHoaGame.GameId, open: true, "the tests", "open for the tests", Ct));
        var store = new TamHoaRoundStore(db.App, db.Ledger, TimeProvider.System) { Schedule = Short };
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        await using var driver = Driver(store, new GameSwitchStore(db.App));
        await driver.StartAsync(Ct);

        var round = await RoundAsync(store, null, r => r.Status == TamHoaRoundStatus.Open);
        Assert.Null(round.Reveal);
        (int Gate, long Amount)[] stakes = [(1, 1_000), (2, 2_000), (3, 4_000)];
        var taken = await store.PlaceBetAsync(TamHoaWorld.Request(round.Id, player, stakes), Ct);
        Assert.Equal(TamHoaBetVerdict.Taken, taken.Verdict);

        var settled = await RoundAsync(store, round.Id, r => r.Status == TamHoaRoundStatus.Settled);
        var reveal = settled.Reveal!;
        Assert.Equal(ResultSource.Drawn, reveal.Source);
        Assert.Equal(round.Md5, Commitment.HashOf(reveal.ResultText(round.Counter)));
        var returned = stakes.Single(stake => stake.Gate == reveal.Result).Amount * 294 / 100;
        Assert.Equal(1_000_000 - 7_000 + returned, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));

        var next = await RoundAsync(store, null, r => r.Id != round.Id);
        Assert.Equal(round.Counter + 1, next.Counter);
        Assert.NotEqual(round.Md5, next.Md5);
    }

    private static TamHoaDriver Driver(TamHoaRoundStore store, IGameSwitches switches) =>
        new(store, TimeProvider.System, TamHoaMetrics.Unread, new RoundDriverHarness.DriverLog("host-a"), "host-a", RoundDriverHarness.Fast, switches);

    private static async Task<TamHoaRoundRecord> RoundAsync(TamHoaRoundStore store, long? roundId, Func<TamHoaRoundRecord, bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        TamHoaRoundRecord? last = null;
        try
        {
            while (true)
            {
                last = roundId is { } id ? await store.ReadRoundAsync(id, Ct) : await store.ReadLatestRoundAsync(Ct);
                if (last is { } round && condition(round))
                {
                    return round;
                }

                await Task.Delay(50, timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            throw new Xunit.Sdk.XunitException($"The round never got there. Last read: {last}" + Environment.NewLine + RoundDriverHarness.DriverLog.Lines);
        }
    }
}
