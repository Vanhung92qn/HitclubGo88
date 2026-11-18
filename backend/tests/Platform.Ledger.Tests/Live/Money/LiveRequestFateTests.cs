using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// What became of one request, read from the database (live-core-12, LiveBetStore.ReadRequestFateAsync), on real PostgreSQL: taken
/// whenever a line of it is in the round, whatever the round became; not taken ONLY once the round no longer takes bets; not known while
/// it still does, or when the round is not there — never "not taken" for a request that may yet go in (CLAUDE.md rule 10).
/// </summary>
public sealed class LiveRequestFateTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_request_is_taken_when_in_the_round_and_not_taken_only_once_the_round_takes_no_more_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var bob = await world.Players.PlayerAsync(Funds, Ct);
        var taken = Request(alice, (A, 10_000), (Tie, 1_000));
        var refused = Request(bob, (A, 1_000), (B, 1_000));
        var outcome = await world.BetAsync(round.Id, Ct, taken, refused);
        Assert.Equal((LiveBetFate.Taken, LiveBetFate.Refused), (outcome.Answers[taken.RequestId].Fate, outcome.Answers[refused.RequestId].Fate));
        var neverSent = Guid.NewGuid();

        // Open: a request not in it may still come (the writer sends a batch again under its key) — not known, whatever was answered.
        Assert.Equal(
            [LiveRequestFate.Taken, LiveRequestFate.Unknown, LiveRequestFate.Unknown],
            await FatesAsync(world, round.Id, [(alice, taken.RequestId), (bob, refused.RequestId), (alice, neverSent)]));

        // Closed, then settled: nothing can come any more.
        await world.CloseAsync(lease, round.Id, Ct);
        Assert.Equal(
            [LiveRequestFate.Taken, LiveRequestFate.NotTaken, LiveRequestFate.NotTaken],
            await FatesAsync(world, round.Id, [(alice, taken.RequestId), (bob, refused.RequestId), (alice, neverSent)]));
        await world.DealerResultAsync(7, "A", Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(
            [LiveRequestFate.Taken, LiveRequestFate.NotTaken, LiveRequestFate.NotTaken],
            await FatesAsync(world, round.Id, [(alice, taken.RequestId), (bob, refused.RequestId), (alice, neverSent)]));

        // Asked wrong — another round, open or not, another player, another game, a round not there (P7b compacts a round's bets with
        // it): never "not taken" for a request that is in (review of live-core-12).
        var next = await world.OpenAsync(lease, 8, Ct);
        Assert.Equal(LiveRequestFate.Unknown, await world.Store.ReadRequestFateAsync(GameId, alice.Id, next.Id, taken.RequestId, Ct));
        await world.CloseAsync(lease, next.Id, Ct);
        Assert.Equal(LiveRequestFate.Unknown, await world.Store.ReadRequestFateAsync(GameId, alice.Id, next.Id, taken.RequestId, Ct));
        Assert.Equal(LiveRequestFate.Unknown, await world.Store.ReadRequestFateAsync(GameId, bob.Id, round.Id, taken.RequestId, Ct));
        Assert.Equal(LiveRequestFate.Unknown, await world.Store.ReadRequestFateAsync(305, alice.Id, round.Id, taken.RequestId, Ct));
        Assert.Equal(LiveRequestFate.Unknown, await world.Store.ReadRequestFateAsync(GameId, alice.Id, next.Id + 1_000, taken.RequestId, Ct));
    }

    [Fact]
    public async Task A_refunded_rounds_bets_were_taken_and_its_other_requests_were_not()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var taken = Request(alice, (A, 10_000));
        await world.BetAsync(round.Id, Ct, taken);
        await world.DealerResultAsync(7, "A", Ct);

        Assert.True(await world.Store.FreezeAsync(lease, round.Id, LiveVoidReason.ResultBeforeClose, Timing, null, Ct));
        Assert.Equal([LiveRequestFate.Taken, LiveRequestFate.NotTaken], await FatesAsync(world, alice, round.Id, taken.RequestId, Guid.NewGuid()));
        Assert.True(await world.Store.RefundAsync(lease, round.Id, Ct));
        Assert.Equal([LiveRequestFate.Taken, LiveRequestFate.NotTaken], await FatesAsync(world, alice, round.Id, taken.RequestId, Guid.NewGuid()));
        Assert.Equal(Funds, await world.BalanceAsync(alice.Main, Ct));
    }

    /// <summary>Each request's fate as its own player asks it, the first request's player asking for the others.</summary>
    private static async Task<LiveRequestFate[]> FatesAsync(LiveWorld world, TestPlayer asker, long roundId, params Guid[] requests)
    {
        var fates = new LiveRequestFate[requests.Length];
        for (var i = 0; i < requests.Length; i++)
        {
            fates[i] = await world.Store.ReadRequestFateAsync(GameId, asker.Id, roundId, requests[i], Ct);
        }

        return fates;
    }

    private static async Task<LiveRequestFate[]> FatesAsync(LiveWorld world, long roundId, (TestPlayer Player, Guid Request)[] asked)
    {
        var fates = new LiveRequestFate[asked.Length];
        for (var i = 0; i < asked.Length; i++)
        {
            fates[i] = await world.Store.ReadRequestFateAsync(GameId, asked[i].Player.Id, roundId, asked[i].Request, Ct);
        }

        return fates;
    }
}
