using Games.RongHo;
using Games.RongHo.Ktek;
using Platform.Core.Ledger;
using Platform.GameHost.Games.RongHo;
using Platform.GameHost.Games.RongHo.Ktek;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.RongHo;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.RongHo;

namespace Platform.GameHost.Tests;

/// <summary>
/// Rồng Hổ's round driver over the real store, on the Ktek bundle (2507): it deals and opens a round — its MD5 published
/// before any bet —, closes it at its time, settles it at the result phase's end (paying what the bets won) and opens the
/// next once it has ended; it waits while the game's switch is closed; with nobody to take its lease at a stop it ends the
/// round. Real time on short schedules, waits with room.
/// </summary>
public sealed class RongHoDriverTests(PostgresFixture fixture)
{
    /// <summary>A round of about four seconds: 0.5 start, 1.5 betting, 0.3 lock, 0.6 result, 0.5 finish.</summary>
    private static readonly RongHoOptions Short = new(
        RongHoWorld.KtekGameId,
        new RoundSchedule(
            start: TimeSpan.FromMilliseconds(500),
            betting: TimeSpan.FromMilliseconds(1_500),
            locked: TimeSpan.FromMilliseconds(300),
            reveal: TimeSpan.FromMilliseconds(600),
            finish: TimeSpan.FromMilliseconds(500)),
        RongHoKtekVariant.MinimumStake,
        RongHoKtekVariant.Limits);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_is_opened_closed_settled_and_followed_by_the_next_and_its_bets_are_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct, version: RongHoWorld.KtekGameId);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, "host-a");

        // The Dragon's card is black or red, so one of the two colour gates pays whichever side wins; the other loses.
        var request = RongHoWorld.KtekRequest(player, 1, (RongHoKtekGate.DragonBlack, 10_000), (RongHoKtekGate.DragonRed, 10_000));
        RongHoRoundRecord round;
        for (var asked = 1L; ; asked = round.Gn + 1)
        {
            round = await RoundAsync(world, r => r.Status == RongHoRoundStatus.Open && r.Gn >= asked);
            await RoundDriverHarness.ReachedAsync(db, round.Times.Betting);
            var answer = (await world.BetAsync(round.Id, Ct, request)).Answers[request.RequestId];
            if (answer.Fate == RongHoBetFate.Taken)
            {
                break;
            }

            // On a loaded machine the bet can reach the database after so short a betting is over: refused as it must be, and the
            // next round is asked. Refused for anything else, or before the close, is a failure.
            var now = await db.ScalarAsync<DateTime>("SELECT clock_timestamp()");
            Assert.True(
                answer.Refusal == BetRefusal.BettingClosed && now >= round.Times.Closes && round.Gn < 5,
                $"the bet was {answer.Fate} ({answer.Refusal}) by {now:O}, round #{round.Gn} betting from {round.Times.Betting:O} to {round.Times.Closes:O}");
        }

        var settled = await RoundAsync(world, round.Id, r => r.Status == RongHoRoundStatus.Settled);
        var paid = RongHoKtekPaytable.Returned(RongHoKtekGate.DragonBlack, settled.Coup, 10_000)
                   + RongHoKtekPaytable.Returned(RongHoKtekGate.DragonRed, settled.Coup, 10_000);
        Assert.Equal(100_000 - 20_000 + paid, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.True(settled.SettledAt >= settled.Times.Settles, "settled before the result phase was over on the database's clock");

        var next = await RoundAsync(world, r => r.Gn == round.Gn + 1);
        Assert.True(next.Times.Opens >= settled.Times.Ends, "the next round opened before the last one ended");
        // The hash on the table opens with the key and the cards the round was dealt: what the client checks.
        var commitment = next.Commitment!.Value;
        Assert.Equal(commitment.Md5, RongHoKtekCommitment.Md5Of(next.Coup, commitment.Key, commitment.KeyIndex));
    }

    [Fact]
    public async Task While_the_switch_is_closed_no_round_opens_and_the_first_after_it_does()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var switches = new GameSwitchStore(db.App);
        var store = new RongHoRoundStore(db.App, db.Ledger, TimeProvider.System, RongHoWorld.KtekGameId, RongHoKtekBoard.Instance);
        await using (var game = db.Admin.CreateCommand(
            $"""
            INSERT INTO game.lease (game_id) VALUES ({RongHoWorld.KtekGameId}) ON CONFLICT (game_id) DO NOTHING;
            INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
            VALUES ({RongHoWorld.KtekGameId}, false, now(), 'the tests', 'brought in closed, as its migration brought it')
            ON CONFLICT (game_id) DO NOTHING;
            """))
        {
            await game.ExecuteNonQueryAsync(Ct);
        }

        await using var driver = new RongHoDriver(
            store, Short, RongHoKtekDeal.Instance, new CryptoRandomSource(), TimeProvider.System, RongHoMetrics.Unread,
            new RoundDriverHarness.DriverLog("host-a"), "host-a", RoundDriverHarness.Fast, switches);
        await driver.StartAsync(Ct);

        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.Null(await store.ReadLatestRoundAsync(Ct));

        Assert.NotNull(await switches.SetAsync(RongHoWorld.KtekGameId, open: true, "the tests", null, Ct));
        var world = await RongHoWorld.CreateAsync(db, Ct, version: RongHoWorld.KtekGameId);
        Assert.Equal(1, (await RoundAsync(world, r => true)).Gn);
    }

    [Fact]
    public async Task A_stop_with_nobody_to_take_the_lease_leaves_no_round_live()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct, version: RongHoWorld.KtekGameId);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, "host-a");
        var round = await RoundAsync(world, r => r.Status == RongHoRoundStatus.Open);
        await RoundDriverHarness.ReachedAsync(db, round.Times.Betting);
        await world.BetAsync(round.Id, Ct, RongHoWorld.KtekRequest(player, 1, (RongHoKtekGate.Dragon, 10_000)));

        using var drainTime = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        drainTime.CancelAfter(TimeSpan.FromSeconds(30));
        await driver.DrainAsync(drainTime.Token);

        var ended = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.NotNull(ended);
        Assert.True(ended.Status is RongHoRoundStatus.Settled or RongHoRoundStatus.Voided, $"left {ended.Status}");
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        var latest = await world.Store.ReadLatestRoundAsync(Ct);
        Assert.False(latest!.IsLive, $"round #{latest.Gn} left {latest.Status}");
    }

    /// <summary>A drain asked twice hands the round over once: the second call waits for the first (the family's drain gate).</summary>
    [Fact]
    public async Task A_drain_asked_twice_runs_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct, version: RongHoWorld.KtekGameId);
        await using var driver = await StartedAsync(world, "host-a");
        await RoundAsync(world, r => r.Status == RongHoRoundStatus.Open);

        using var drainTime = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        drainTime.CancelAfter(TimeSpan.FromSeconds(30));
        await Task.WhenAll(driver.DrainAsync(drainTime.Token), driver.DrainAsync(drainTime.Token));

        var latest = await world.Store.ReadLatestRoundAsync(Ct);
        Assert.False(latest!.IsLive, $"round #{latest.Gn} left {latest.Status}");
    }

    private static async Task<RongHoDriver> StartedAsync(RongHoWorld world, string host)
    {
        var driver = new RongHoDriver(
            world.Store, Short, RongHoKtekDeal.Instance, new CryptoRandomSource(), TimeProvider.System, RongHoMetrics.Unread,
            new RoundDriverHarness.DriverLog(host), host, RoundDriverHarness.Fast, new GameSwitchStore(world.Db.App));
        await driver.StartAsync(Ct);
        return driver;
    }

    private static async Task<RongHoRoundRecord> RoundAsync(RongHoWorld world, Func<RongHoRoundRecord, bool> condition) =>
        await WaitAsync(() => world.Store.ReadLatestRoundAsync(Ct), condition, "the newest round");

    private static async Task<RongHoRoundRecord> RoundAsync(RongHoWorld world, long roundId, Func<RongHoRoundRecord, bool> condition) =>
        await WaitAsync(() => world.Store.ReadRoundAsync(roundId, Ct), condition, $"round {roundId}");

    private static async Task<RongHoRoundRecord> WaitAsync(Func<Task<RongHoRoundRecord?>> read, Func<RongHoRoundRecord, bool> condition, string what)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        RongHoRoundRecord? last = null;
        try
        {
            while (true)
            {
                last = await read();
                if (last is { } round && condition(round))
                {
                    return round;
                }

                await Task.Delay(50, timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            throw new Xunit.Sdk.XunitException($"{what} never got there. Last read: {last}" + Environment.NewLine + "Drivers:" + Environment.NewLine + RoundDriverHarness.DriverLog.Lines);
        }
    }
}
