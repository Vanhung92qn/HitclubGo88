using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Live.Volta;
using Platform.Infrastructure.Games.Volta;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;

namespace Platform.Ledger.Tests.Volta;

/// <summary>
/// From the provider's frame to the money, on the real database with the real catalog (Volta 313's rules): the feed opens the match in the
/// mirror closing at its start; the live money's driver lays a round of ours on it, its close the start less the margin; bets go in; the
/// feed writes the result the provider gives; the round settles at 1.98 the stake included; the reconciliation is clean.
/// </summary>
public sealed class VoltaFeedMoneyTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_match_the_feed_opens_takes_bets_until_its_start_less_the_margin_and_settles_on_its_golden_goal()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, game: 313); // opens 313's switch; its players and clock shifts are the tests'.
        var store = new LiveBetStore(db.App, db.Ledger, new LiveRulesCatalog(), TimeProvider.System);
        var lease = await store.TryAcquireLeaseAsync(313, "host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct)
            ?? throw new InvalidOperationException("The lease is held elsewhere.");
        var course = new VoltaFeedCourse(313, new LiveRoundStore(db.App), new VoltaMatchStore(db.App), TimeProvider.System, NullLogger.Instance);

        // The provider shows the next match 34–35 s before its start (the capture): here 40 s, on the database's clock.
        var start = new DateTimeOffset(await db.ScalarAsync<DateTime>("SELECT date_trunc('second', clock_timestamp() + interval '40 seconds')"), TimeSpan.Zero);
        var pre = VoltaFeedFrames.ReadClassicCurrent(VoltaGoldenFrames.ClassicData("pre")).Single() with { StartsAt = start };
        await course.MatchAsync(pre, Ct);

        var round = await store.OpenNextAsync(lease, LiveRoundTiming.Default, Ct);
        Assert.NotNull(round);
        Assert.Equal(VoltaGoldenFrames.ClassicMatch, round.SessionId);
        Assert.Equal(start, round.DealerClosesAt);
        Assert.Equal(start - LiveRoundTiming.Default.CloseMargin, round.ClosesAt);

        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var bob = await world.Players.PlayerAsync(Funds, Ct);
        var away = LiveWorld.Request(alice, (2, 50_000));
        var home = LiveWorld.Request(bob, (1, 20_000));
        var both = LiveWorld.Request(alice, (1, 1_000));
        var outcome = await store.PostBetBatchAsync(LiveWorld.Batch(round.Id, away, home, both), Ct);
        Assert.Equal(LiveBetFate.Taken, outcome.Answers[away.RequestId].Fate);
        Assert.Equal(LiveBetFate.Taken, outcome.Answers[home.RequestId].Fate);
        Assert.Equal(LiveBetRefusal.ExclusiveGate, outcome.Answers[both.RequestId].Refusal);

        // The match starts: our round closes (its window moved into the past); the provider gives the result after it.
        await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(2), Ct);
        Assert.Equal(1, await store.CloseDueAsync(lease, Ct));
        var result = VoltaFeedFrames.ReadClassicCurrent(VoltaGoldenFrames.ClassicData("result")).Single() with { StartsAt = start };
        await course.MatchAsync(result, Ct);
        Assert.True(await store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal("Portugal\tEngland\t0\t1", await db.ScalarAsync<string>($"SELECT result_raw FROM game.live_bet_round WHERE id = {round.Id}"));
        Assert.Equal(Funds - 50_000 + 99_000, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(Funds - 20_000, await world.BalanceAsync(bob.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));

        var report = await new LedgerReconciler(
            db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, new LiveRulesCatalog()).RunAsync(Ct);
        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal)
                                                       || v.Check == ReconciliationCheck.NoRoundTransactionOutlivesItsRound);

        // The profile's play history: "Volta", VT and the provider's match, the gate and the result in the rules' words (Q-V10).
        var history = new GameHistory(db.App, new LiveRulesCatalog());
        Assert.Equal(
            [("Volta", $"#VT{VoltaGoldenFrames.ClassicMatch} - Đặt Đội khách(50,000), Kết quả : Portugal 0-1 England, Thắng 49,000", 49_000L)],
            (await history.ReadPageAsync(alice.Id, 0, 50, Ct)).Select(line => (line.Service, line.Description, line.Change)));
        Assert.Equal(
            [("Volta", $"#VT{VoltaGoldenFrames.ClassicMatch} - Đặt Đội nhà(20,000), Kết quả : Portugal 0-1 England, Thua 20,000", -20_000L)],
            (await history.ReadPageAsync(bob.Id, 0, 50, Ct)).Select(line => (line.Service, line.Description, line.Change)));

        // And the pages' row of the match: teams, start, the clip-less sighting then the result's finish and code.
        var match = Assert.Single(await new VoltaMatchStore(db.App).ReadNewestAsync(313, 5, Ct));
        Assert.Equal(("Portugal", "England", start), (match.Home, match.Away, match.StartsAt));
        Assert.NotNull(match.FinishesAt);
        Assert.Contains("_{0,1}_", match.ResultCode, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_match_first_seen_after_its_start_is_kept_in_the_mirror_but_never_opens_a_round_of_ours()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        _ = await LiveWorld.CreateAsync(db, Ct, game: 313);
        var store = new LiveBetStore(db.App, db.Ledger, new LiveRulesCatalog(), TimeProvider.System);
        var lease = await store.TryAcquireLeaseAsync(313, "host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct)
            ?? throw new InvalidOperationException("The lease is held elsewhere.");
        var course = new VoltaFeedCourse(313, new LiveRoundStore(db.App), null, TimeProvider.System, NullLogger.Instance);

        // A feed that connects while the match plays (its start passed): the betting is over.
        var start = new DateTimeOffset(await db.ScalarAsync<DateTime>("SELECT date_trunc('second', clock_timestamp() - interval '5 seconds')"), TimeSpan.Zero);
        await course.MatchAsync(VoltaFeedFrames.ReadClassicCurrent(VoltaGoldenFrames.ClassicData("live")).Single() with { StartsAt = start }, Ct);

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_round WHERE game_id = 313 AND phase = 1"));
        Assert.Null(await store.OpenNextAsync(lease, LiveRoundTiming.Default, Ct));
    }
}
