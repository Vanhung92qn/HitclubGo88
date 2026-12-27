using Games.RussianRoulette;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.RussianRoulette;

/// <summary>
/// What Russian Roulette's narrator and the lobby read of its rounds (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §6, §7, §8.4): the newest round with the
/// database's clock, the road of settled rounds, the jackpot's history — 🔴 never a pop before its round is paid — and the lobby's pool, on
/// real PostgreSQL through the runtime role. Amounts are worked out by hand from the contract (1 % of the stakes into the pool, the pool
/// shared by the stakes on the chamber that popped).
/// </summary>
public sealed class RussianRouletteRoundReadsTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_view_reads_the_newest_round_with_the_databases_clock_and_no_round_before_the_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var none = await world.Store.ReadLatestRoundSeenAsync(Ct);
        var round = await world.OpenAsync(lease, Ct);
        var seen = await world.Store.ReadLatestRoundSeenAsync(Ct);

        Assert.Null(none.Round);
        Assert.Equal((round.Id, RussianRouletteRoundStatus.Open, round.Md5), (seen.Round!.Id, seen.Round.Status, seen.Round.Md5));
        Assert.Null(seen.Round.Reveal);
        Assert.InRange(seen.Clock, round.OpensAt, round.ClosesAt);
        Assert.True(seen.Clock >= none.Clock);
    }

    [Fact]
    public async Task The_road_holds_the_settled_rounds_newest_first_and_no_round_in_play_or_refunded()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var first = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(first.Id, player, Ct, (1, 1_000));
        await world.CloseAndSettleOnAsync(lease, first.Id, Entries.Green, 2, Ct);
        await world.PastEndAsync(first.Id, Ct);
        var refunded = await world.OpenAsync(lease, Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        var third = await world.OpenAsync(lease, Ct);
        await world.CloseAndSettleOnAsync(lease, third.Id, Entries.Red, 3, Ct);
        await world.PastEndAsync(third.Id, Ct);
        var playing = await world.OpenAsync(lease, Ct);
        await world.CloseAsync(lease, playing.Id, Ct);

        var road = await world.Store.ReadPaidRoundsAsync(20, Ct);

        Assert.Equal(
            [(third.Id, 3L, Outcome.Of(Entries.Red, 3)), (first.Id, 1L, Outcome.Of(Entries.Green, 2))],
            road.Select(paid => (paid.Id, paid.Counter, paid.Outcome)));
        Assert.Equal(third.Id, Assert.Single(await world.Store.ReadPaidRoundsAsync(1, Ct)).Id);
        Assert.Equal(4, playing.Counter);
    }

    /// <summary>
    /// A pop is decided and written at its round's close, three seconds before the 8006 tells the round's result — its three reels — so the
    /// history (8011) lists it only once its round is settled; the lobby's row and the table's pool (8000 tJpV, 8006 tJpV) show what it
    /// popped until then, never the seed the pool went back to — the table's whatever the game's switch says.
    /// </summary>
    [Fact]
    public async Task A_pop_is_in_the_jackpot_history_only_once_its_round_is_settled_and_the_pool_shows_what_it_popped_until_then()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RussianRouletteWorld.CreateAsync(db, Ct, RussianRouletteWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var (drawn, _) = await world.CommitmentAsync(round.Id);
        var popped = Outcome.Of(drawn.Starter, 2);
        var a = await world.Players.PlayerAsync(Funds, Ct);
        var b = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, a, Ct, (2, 30_000));
        await world.TakeAsync(round.Id, b, Ct, (2, 10_000));
        Assert.True((await world.AskAsync(2, Ct)).Stands);

        // Betting: the pool as it stands — a round's 1 % goes in at its close.
        Assert.Equal(50_000_000, await world.Store.ReadLobbyPoolAsync(Ct));
        Assert.Equal(50_000_000, await world.Store.ReadShownPoolAsync(Ct));
        var close = await world.CloseAsync(lease, round.Id, Ct);

        // Closed, popped — the pool with the round's 1 % of the 40,000 —, not paid: the pool is back at its seed, yet neither the history
        // nor the lobby nor the table says so.
        Assert.True(close.Popped);
        Assert.Equal(50_000_000, await world.PoolAsync());
        Assert.Empty(await world.Store.ReadJackpotHistoryAsync(50, 25, Ct));
        Assert.Equal(50_000_400, await world.Store.ReadLobbyPoolAsync(Ct));
        Assert.Equal(50_000_400, await world.Store.ReadShownPoolAsync(Ct));

        await world.SettleAsync(lease, round.Id, Ct);

        // Paid: the pop listed with the round's number, its three reels and the shares, the largest first; the pool shows the seed.
        var line = Assert.Single(await world.Store.ReadJackpotHistoryAsync(50, 25, Ct));
        Assert.Equal((close.Jackpot!.Id, round.Id, round.Counter, 50_000_400L), (line.PopId, line.RoundId, line.Counter, line.Amount));
        Assert.Equal(popped, line.Outcome);
        Assert.Equal(JackpotReels.Pop(popped), line.Reels);
        Assert.InRange(line.DecidedAt, round.OpensAt, DateTimeOffset.UtcNow.AddMinutes(1));
        Assert.Equal(
            [(a.Id, 30_000L, 37_500_300L, true), (b.Id, 10_000L, 12_500_100L, true)],
            line.Winners.Select(share => (share.PlayerId, share.Stake, share.Won, share.Wallet)));
        Assert.Equal(a.Id, Assert.Single(Assert.Single(await world.Store.ReadJackpotHistoryAsync(50, 1, Ct)).Winners).PlayerId);
        Assert.Equal(50_000_000, await world.Store.ReadLobbyPoolAsync(Ct));
        Assert.Equal(50_000_000, await world.Store.ReadShownPoolAsync(Ct));

        // The game closed: no row at all in the lobby; a table still shows its pool.
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(RussianRouletteWorld.GameId, open: false, "the tests", "closed for the tests", Ct));
        Assert.Null(await world.Store.ReadLobbyPoolAsync(Ct));
        Assert.Equal(50_000_000, await world.Store.ReadShownPoolAsync(Ct));
    }
}
