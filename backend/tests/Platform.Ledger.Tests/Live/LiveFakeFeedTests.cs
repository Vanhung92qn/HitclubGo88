using Microsoft.Extensions.Configuration;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// The fake Dealer (LiveFakeFeed, docs/THIET-KE-LIVE.md §6.5): written only where it is allowed and no feed runs; its rounds take session
/// ids from the fake range, under 2^53; written through the mirror's own store, a fake round is a round the money layer opens, takes bets on
/// and settles like any other.
/// </summary>
public sealed class LiveFakeFeedTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("false", null, false)]
    [InlineData("true", "true", false)]
    [InlineData("true", "false", true)]
    [InlineData("true", null, true)]
    public void A_fake_round_is_written_only_where_it_is_allowed_and_no_feed_runs(string? allowed, string? liveEnabled, bool written)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [LiveFakeFeed.AllowedKey] = allowed, ["Live:Enabled"] = liveEnabled })
            .Build();

        Assert.Equal(written, LiveFakeFeed.Refusal(configuration) is null);
    }

    [Fact]
    public async Task A_fake_round_is_opened_bet_on_and_settled_by_the_money_layer_like_any_other()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var feed = new LiveFakeFeed(world.Mirror, TimeProvider.System);

        var session = feed.NextSessionId();
        Assert.True(LiveFakeFeed.IsFake(session) && session <= MoneyLimits.MaxAbsoluteAmount);
        await feed.OpenAsync(GameId, session, TimeSpan.FromMinutes(1), Ct);
        var round = await world.Store.OpenNextAsync(lease, Timing, Ct);
        Assert.Equal(session, round!.SessionId);
        await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)));
        await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(LiveSettleResult.Settled, (await feed.RevealAsync(GameId, session, "A", Ct)).Result);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(100_000 - 10_000 + 19_500, await world.BalanceAsync(alice.Main, Ct));
        // Out of the fake range, or for a game not of the nine: refused before anything is written.
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => feed.OpenAsync(GameId, 12_345, TimeSpan.FromMinutes(1), Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => feed.OpenAsync(507, feed.NextSessionId(), TimeSpan.FromMinutes(1), Ct));
    }

    [Fact]
    public async Task A_whole_fake_round_is_its_open_its_betting_time_and_its_result()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var feed = new LiveFakeFeed(world.Mirror, TimeProvider.System);

        var played = await feed.PlayAsync(GameId, "B", TimeSpan.FromSeconds(1), TimeSpan.Zero, Ct);

        Assert.Equal(LiveSettleResult.Settled, played.Outcome.Result);
        Assert.True(played.RevealedAt - played.OpenedAt >= TimeSpan.FromSeconds(1));
        Assert.Equal("2 B", await db.ScalarAsync<string>($"SELECT phase || ' ' || result_raw FROM game.live_round WHERE game_id = {GameId} AND session_id = {played.SessionId}"));
    }

    /// <summary>
    /// A Dealer round left in phase 1 with a higher number and its betting long over — an upstream round never finished, a fake round whose
    /// writer was stopped — holds none of the rounds after it: a round opens on the newest Dealer round still betting.
    /// </summary>
    [Fact]
    public async Task A_dealer_round_left_open_long_past_its_close_holds_none_of_the_rounds_after_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var feed = new LiveFakeFeed(world.Mirror, TimeProvider.System);
        var abandoned = feed.NextSessionId();
        await feed.OpenAsync(GameId, abandoned, TimeSpan.FromMinutes(1), Ct);
        await using (var age = db.Admin.CreateCommand(
            $"""
            UPDATE game.live_round
               SET first_seen_at = first_seen_at - interval '1 hour', bet_open_at = bet_open_at - interval '1 hour',
                   bet_close_at = bet_close_at - interval '1 hour'
             WHERE game_id = {GameId} AND session_id = {abandoned}
            """))
        {
            Assert.Equal(1, await age.ExecuteNonQueryAsync(Ct));
        }

        var round = await world.OpenAsync(lease, 5, Ct);

        Assert.Equal(5, round.SessionId);
    }
}
