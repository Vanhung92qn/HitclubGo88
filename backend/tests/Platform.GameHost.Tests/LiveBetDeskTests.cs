using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Live;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.GameHost.Tests;

/// <summary>
/// The betting desk and the tables the live lanes use (docs/THIET-KE-LIVE.md §6.1), on real PostgreSQL: a table is read in one statement
/// and seen changing by whoever waits on it; a bet at the desk lands on the round of ours now open, through the bet writer; what a player
/// holds and what the round paid them reads back; with no round open the desk sends nothing.
/// </summary>
public sealed class LiveBetDeskTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_bet_at_the_desk_lands_on_the_open_round_and_the_table_shows_it_to_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var tables = new LiveTables(world.Store, world.Catalog, TimeProvider.System, NullLogger<LiveTables>.Instance);
        await using var writer = new LiveBetWriter(world.Store, RetryJitter.None, TimeProvider.System, NullLogger<LiveBetWriter>.Instance);
        await writer.StartAsync(Ct);
        var desk = new LiveBetDesk(tables, writer, world.Store);
        Assert.Equal(GameId, Assert.Single(tables.Games));

        // No round of ours yet: nothing is sent.
        await tables.ReadAllAsync(Ct);
        Assert.True((await desk.BetAsync(GameId, alice.Id, alice.LoginId, [new LiveBetLine(A, 10_000)], Ct)).NoRound);

        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        await tables.ReadAllAsync(Ct);
        var opened = desk.TableOf(GameId)!;
        Assert.Equal((round.Id, LiveBetRoundStatus.Open, 7L, false), (opened.Table.Round!.Id, opened.Table.Round.Status, opened.Table.Dealer!.SessionId, opened.Table.Dealer.ResultIn));

        var answer = await desk.BetAsync(GameId, alice.Id, alice.LoginId, [new LiveBetLine(A, 6_000), new LiveBetLine(Tie, 1_000)], Ct);
        Assert.Equal(round.Id, answer.RoundId);
        Assert.Equal(LiveBetFate.Taken, answer.Placement.Answer!.Fate);

        // A watcher of the table sees the change, the totals in it.
        var waiting = desk.WaitForChangeAsync(GameId, opened.Version, Ct);
        await tables.ReadAllAsync(Ct);
        var bet = await waiting;
        Assert.True(bet.Version > opened.Version);
        Assert.Equal((6_000L, 1_000L), (bet.Table.Totals[A], bet.Table.Totals[Tie]));
        Assert.Equal(7_000, (await desk.StandingAsync(round.Id, alice.Id, Ct)).Stake);

        await world.CloseAndSettleOnAsync(lease, round, "A", Ct);
        await tables.ReadAllAsync(Ct);
        var settled = desk.TableOf(GameId)!;
        Assert.Equal(LiveBetRoundStatus.Settled, settled.Table.Round!.Status);
        Assert.Equal((7L, "A"), (settled.Results[0].SessionId, settled.Results[0].ResultRaw));
        Assert.Equal(11_700, (await desk.StandingAsync(round.Id, alice.Id, Ct)).Returned);
        Assert.Equal(100_000 - 7_000 + 11_700, await world.BalanceAsync(alice.Main, Ct));

        // Read again with nothing changed: the same view, the same version.
        await tables.ReadAllAsync(Ct);
        Assert.Equal(settled.Version, desk.TableOf(GameId)!.Version);
    }
}
