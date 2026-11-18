using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.GameHost.Tests;

/// <summary>
/// A table's Dealer results as the lanes are handed them (live-core-2, the 305 lane through the lead): 200 kept — what the upstream sends
/// in 1950 — and never exactly 100, at which Tài Xỉu Live reads <c>d[-1]</c> and dies (TaiXiuLiveStreamController.ts:1199): a mirror that
/// holds exactly 100 is shown 99, the newest. Each with the time its round opened, and the newest Dealer round with its own.
/// </summary>
public sealed class LiveTablesResultsTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Opened = new(2026, 11, 12, 8, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Two_hundred_are_kept_and_exactly_a_hundred_is_never_shown()
    {
        Assert.Equal(200, LiveTables.ResultsKept);
        Assert.NotEqual(LiveTables.FatalResults, LiveTables.ResultsKept);
        var hundred = LiveTables.Shown(Results(100));
        Assert.Equal((99, 100L, 2L), (hundred.Count, hundred[0].SessionId, hundred[^1].SessionId));
        Assert.Equal(99, LiveTables.Shown(Results(99)).Count);
        Assert.Equal(101, LiveTables.Shown(Results(101)).Count);
        Assert.Empty(LiveTables.Shown(Results(0)));
    }

    [Theory]
    [InlineData(100, 99)]
    [InlineData(250, 200)]
    public async Task A_tables_results_as_read_are_never_exactly_a_hundred_and_carry_their_open_times(int inMirror, int shown)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var mirror = new LiveRoundStore(db.App);
        for (var session = 1; session <= inMirror; session++)
        {
            await mirror.SettleFromHistoryAsync(GameId, session, Opened.AddMinutes(session), "A", null, null, null, false, DateTimeOffset.UtcNow, Ct);
        }

        var tables = new LiveTables(world.Store, world.Catalog, TimeProvider.System, NullLogger<LiveTables>.Instance);
        await tables.ReadAllAsync(Ct);
        var view = tables.TableOf(GameId)!;

        Assert.Equal(shown, view.Results.Count);
        Assert.Equal(((long)inMirror, (DateTimeOffset?)Opened.AddMinutes(inMirror)), (view.Results[0].SessionId, view.Results[0].OpensAt));
        Assert.Equal(((long)inMirror, (DateTimeOffset?)Opened.AddMinutes(inMirror)), (view.Table.Dealer!.SessionId, view.Table.Dealer.OpensAt));
    }

    /// <summary>
    /// A result followed at once by the next round's opening — between two reads of the table, as the fake Dealer does — is in the table's
    /// results all the same: they are read again by the newest result, not by the newest round's phase (the 323 lane, live-core-3).
    /// </summary>
    [Fact]
    public async Task A_result_whose_next_round_opened_before_the_tables_read_is_among_its_results()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var mirror = new LiveRoundStore(db.App);
        for (var session = 1; session <= 3; session++)
        {
            await mirror.SettleFromHistoryAsync(GameId, session, Opened.AddMinutes(session), "A", null, null, null, false, DateTimeOffset.UtcNow, Ct);
        }

        var tables = new LiveTables(world.Store, world.Catalog, TimeProvider.System, NullLogger<LiveTables>.Instance);
        await tables.ReadAllAsync(Ct);
        Assert.Equal(3, tables.TableOf(GameId)!.Results[0].SessionId);

        await mirror.SettleAsync(GameId, 4, "B", null, null, null, false, DateTimeOffset.UtcNow, Ct);
        await mirror.OpenAsync(GameId, 5, Opened.AddMinutes(5), Opened.AddMinutes(6), 60, false, null, Ct);
        await tables.ReadAllAsync(Ct);

        var view = tables.TableOf(GameId)!;
        Assert.Equal((5L, false), (view.Table.Dealer!.SessionId, view.Table.Dealer.ResultIn));
        Assert.Equal([4L, 3L, 2L, 1L], view.Results.Select(r => r.SessionId));
    }

    /// <summary><paramref name="count"/> results, newest first, as a table holds them.</summary>
    private static List<LiveResult> Results(int count) =>
        [.. Enumerable.Range(1, count).Reverse().Select(session => new LiveResult(session, "A", Opened, Opened))];
}
