using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.LoadGen;
using Platform.Protocol.TienLen;

namespace Platform.GameHost.Tests;

/// <summary>
/// The load generator's seated players (TienLenLoad; docs/THIET-KE-P6.md §5.18) against the REAL game host with its card
/// tables switched on, on PostgreSQL: whatever the cards a real shuffle deals, every move a seat makes is one the rules
/// take, whole rounds are played and settled on the ledger, and at the run's end every seat has left — no table open, no
/// seat row open, no table money anywhere. What the database holds is the run's count of rounds, round for round.
/// </summary>
public sealed partial class LoadGeneratorTests
{
    [Fact]
    public async Task Seated_players_play_whole_rounds_at_tables_of_two_and_four_and_leave_nothing_behind()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = await new Seeder(IdentityOver(db)).SeedAsync(24, 3, Ct);
        await using var host = new TablesHostOver(db);
        await host.ServingAsync();
        // 24 seated, every third at a table of four, the others at one of two — a real shuffle, the quickest hands the
        // host's move budget takes — logged in by a ramp of 100 a second: a herd of joins of two pools, unless the seats'
        // first tiles are paced (TienLenLoadOptions.SeatsPerSecond; unpaced, joins read "busy").
        var options = Quick with
        {
            Steps = [24],
            MiniGame = false,
            FinalHold = TimeSpan.FromSeconds(30),
            TienLen = new TienLenLoadOptions
            {
                Players = 24,
                FourEvery = 3,
                ThinkLeast = TienLenLoadOptions.ThinkFloor,
                ThinkMost = TimeSpan.FromMilliseconds(300),
                WindDown = TimeSpan.FromSeconds(60),
            },
        };

        var report = await new LoadRun(options, ConnectorTo(host.Server), TimeProvider.System).RunAsync(players, Ct);

        // Not one move refused, not one table socket lost, not one tile unanswered — nor anything else; nor in the wind-down,
        // whose rounds are played out after the run's problems are counted.
        Assert.Empty(report.Problems());
        Assert.DoesNotContain(report.Phases.SelectMany(p => p.Events), e => e.Key.StartsWith("table.", StringComparison.Ordinal));
        Assert.Equal((24, 8), (report.Settings.Tables!.Players, report.Settings.Tables.AtFour));
        var tables = report.Phases.Select(p => p.Tables).ToArray();
        var hold = report.Phases.Single(p => p.Name == "hold-24").Tables;
        Assert.True(hold.Rounds >= 2, $"only {hold.Rounds} rounds ended in the hold");
        Assert.True(hold.Move.Count > 0 && hold.Deal.Count > 0, "no move or deal was timed in the hold");
        Assert.Empty(tables.SelectMany(t => t.Missed));
        Assert.Equal(0, tables.Sum(t => t.StoodUp));
        // At the end: every seat left as it asked to.
        Assert.Equal(24, tables.Sum(t => t.Left));

        // The database: every round the run saw end is a round settled, and nothing else — and nothing is left open.
        var rounds = tables.Sum(t => t.Rounds);
        Assert.Equal(rounds, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_round WHERE status = 2"));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.card_round WHERE status <> 2"));
        await TablesHostOver.UntilAsync(
            async () => await db.ScalarAsync<long>(
                "SELECT (SELECT count(*) FROM game.card_seat WHERE left_at IS NULL) + (SELECT count(*) FROM game.card_table WHERE status = 1)") == 0,
            "A seat row or a table was still open after every seat had left.");
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.account WHERE kind = 3 AND balance <> 0"));
    }

    /// <summary>
    /// The real game host on an in-memory server over the test database, its card tables switched on (<c>Tables:Slot</c> 1),
    /// on real time: the operator opens Tiến Lên and makes slot 1 serve, as staging does (stage.sh --tables).
    /// </summary>
    private sealed class TablesHostOver(TestDatabase db) : GameHostFactory
    {
        /// <summary>The slot claimed and swept, the game opened, the slot serving: new seats are taken.</summary>
        public async Task ServingAsync()
        {
            var tables = Services.GetRequiredService<TableHost>();
            await UntilAsync(() => Task.FromResult(tables.Serving is not null), "The host never claimed its slot.");
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(TienLenWire.GameId, open: true, "the operator", null, Ct));
            var store = new CardTableStore(db.App, db.Ledger, TimeProvider.System, NullLogger<CardTableStore>.Instance);
            var switched = await store.SwitchServingAsync(1, TimeSpan.FromMinutes(10), "test", Ct);
            Assert.True(switched is ServingSwitch.Switched or ServingSwitch.AlreadyServing, $"The switch to slot 1 answered {switched}.");
            await UntilAsync(() => Task.FromResult(tables.TakesNewSeats), "Slot 1 never served.");
            // The host's own read of the switch, every 2 s: what a new seat is let in on.
            await UntilAsync(() => Task.FromResult(Services.GetRequiredService<GameSwitchCache>().IsOpen(TienLenWire.GameId)), "The host never read the switch open.");
        }

        /// <summary>Until <paramref name="there"/>: a wait in real time, with patience and no meaning.</summary>
        public static async Task UntilAsync(Func<Task<bool>> there, string never)
        {
            var patience = System.Diagnostics.Stopwatch.StartNew();
            while (!await there())
            {
                Assert.True(patience.Elapsed < TimeSpan.FromSeconds(30), never);
                await Task.Delay(50, Ct);
            }
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", Grant.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.UseSetting(TableHostOptions.SlotKey, "1");
        }
    }
}
