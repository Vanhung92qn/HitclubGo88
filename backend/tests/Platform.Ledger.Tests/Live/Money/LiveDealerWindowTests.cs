using Platform.Core.Live;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// The money core never takes bets on a Dealer round whose betting close is broken (docs/cong/THIET-KE-LIVE-DOI-B.md §4 L2e). PostgreSQL's
/// LEAST() passes a NULL over, so a round written with no close was bet on until its first sighting plus its window — and with the window
/// in milliseconds where seconds belong (the HITCLUB feed before L2c), for ~13 hours on a round the upstream had closed. Fails closed: no
/// round of ours opens on such a round, and none of ours takes a bet while its Dealer round is so.
/// </summary>
public sealed class LiveDealerWindowTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, 30, false)]                                    // no close, a window in seconds: LEAST() took first sighting + 30 s
    [InlineData(null, 48_000, false)]                                // no close, the window in ms: the ~13-hour hole
    [InlineData(30, 48_000, false)]                                  // a close, but a window that is no window
    [InlineData(30, LiveBetStore.MostTimeBetSeconds + 1, false)]     // just over the ceiling
    [InlineData(30, LiveBetStore.MostTimeBetSeconds, true)]          // the ceiling itself (a fake round of 10 minutes)
    [InlineData(30, 30, true)]                                       // Sunwin, C5, HITCLUB as they write
    [InlineData(30, null, true)]                                     // Volta: the match's kick-off, no window
    public async Task A_round_of_ours_opens_only_on_a_dealer_round_whose_close_is_known_and_whose_window_is_a_window(
        int? closesInSeconds, int? timeBet, bool opens)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await DealerWritesAsync(world, 7, closesInSeconds, timeBet);

        var round = await world.Store.OpenNextAsync(lease, Timing, Ct);

        Assert.Equal(opens, round is not null);
        Assert.Equal(opens ? 1L : 0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet_round WHERE game_id = {GameId}"));
    }

    [Fact]
    public async Task A_round_of_ours_takes_no_bet_while_its_dealer_round_says_no_close_or_a_window_over_the_ceiling_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await DealerWritesAsync(world, 8, 60, 60);
        var round = await world.Store.OpenNextAsync(lease, Timing, Ct);
        Assert.NotNull(round);
        var alice = await world.Players.PlayerAsync(Funds, Ct);

        // Sound: taken (so what refuses below is the window, nothing else).
        Assert.Null(await RefusalAsync(world, round.Id, alice));
        var balance = await world.BalanceAsync(alice.Main, Ct);
        var transactions = await world.TransactionsAsync(round.Id);
        Assert.Equal(Funds - 10_000, balance);

        // The feed of before L2c, reconnecting mid-round: its state frame overwrote the close with nothing.
        await DealerWritesAsync(world, 8, null, 60);
        Assert.Equal(LiveBetRefusal.RoundClosed, await RefusalAsync(world, round.Id, alice));

        // Its open frame: a close, and the window in milliseconds.
        await DealerWritesAsync(world, 8, 60, 60_000);
        Assert.Equal(LiveBetRefusal.RoundClosed, await RefusalAsync(world, round.Id, alice));

        Assert.Equal(balance, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(transactions, await world.TransactionsAsync(round.Id));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE round_id = {round.Id}"));

        // Sound again: taken again.
        await DealerWritesAsync(world, 8, 60, 60);
        Assert.Null(await RefusalAsync(world, round.Id, alice));
    }

    [Theory]
    [InlineData(305, 35)]    // Sunwin Tài Xỉu Live
    [InlineData(306, 30)]    // Sunwin Xóc Đĩa Live
    [InlineData(313, null)]  // Volta: a close, no window
    [InlineData(321, 30)]    // C5
    [InlineData(2305, 48)]   // HITCLUB on the portals (generation-B Tài Xỉu Live, V587)
    [InlineData(2306, 48)]   // generation-B Xóc Đĩa Live
    public async Task Every_live_game_as_its_feed_writes_its_rounds_still_opens_and_takes_bets(short game, int? timeBet)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, game: game);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await DealerWritesAsync(world, 9, 30, timeBet);

        var round = await world.Store.OpenNextAsync(lease, Timing, Ct);

        Assert.NotNull(round);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        Assert.Null(await RefusalAsync(world, round.Id, alice));
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(alice.Main, Ct));
    }

    [Fact]
    public void A_fake_round_s_longest_window_is_within_the_ceiling()
    {
        Assert.True(LiveFakeFeed.MostTime.TotalSeconds <= LiveBetStore.MostTimeBetSeconds);
    }

    /// <summary>The Dealer's round <paramref name="session"/>, as a feed writes it through its store: its close that many seconds from now (or none) and its window.</summary>
    private static Task DealerWritesAsync(LiveWorld world, long session, int? closesInSeconds, int? timeBet)
    {
        var now = DateTimeOffset.UtcNow;
        return world.Mirror.OpenAsync(
            world.Rules.GameId, session, now, closesInSeconds is { } seconds ? now.AddSeconds(seconds) : null, timeBet, false, "D", Ct);
    }

    private static async Task<LiveBetRefusal?> RefusalAsync(LiveWorld world, long roundId, TestPlayer player)
    {
        var request = Request(player, (A, 10_000));
        var outcome = await world.BetAsync(roundId, Ct, request);
        return outcome.Answers[request.RequestId].Refusal;
    }
}
