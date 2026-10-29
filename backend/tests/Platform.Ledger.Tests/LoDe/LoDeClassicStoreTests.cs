using Games.LoDe;
using Npgsql;
using Platform.Infrastructure.Games.LoDe;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.LoDe;

/// <summary>
/// What only Lô Đề (302) keeps (LoDeClassicStore, V132) against real PostgreSQL, as the RUNTIME role: a station's sheet of a day
/// kept once and for good, the log of the sources' readings — and what the draws hold to it: a draw is never voided once its
/// station's sheet of its day is kept (its write to that sheet alone: LoDeDrawStoreTests).
/// </summary>
public sealed class LoDeClassicStoreTests(PostgresFixture fixture)
{
    // The South's Đề Đặc Biệt (V132).
    private const short DeDacBiet = 10;

    private static readonly DateOnly Day = new(2026, 10, 28);

    /// <summary>Cần Thơ's sheet of 28 October 2026 as published (special 155455).</summary>
    private static readonly PrizeSheet CanTho = new(
        SheetLayout.CentralAndSouth,
        ["155455", "71298", "81976", "02541", "36560", "63510", "35884", "14690", "59504", "54504", "43938", "42228", "2295", "7001", "1504", "3205", "043", "59"]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_station_s_sheet_of_a_day_is_kept_once_and_another_offered_for_it_is_refused_with_nothing_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var classic = new LoDeClassicStore(db.App);
        Assert.Null(await classic.ReadSheetAsync("cantho", Day, Ct));
        Assert.Null(await classic.ReadLastSheetDayAsync(Ct));

        var kept = await classic.KeepSheetAsync("cantho", Region.South, Day, CanTho, LoDeSheetSource.Sources, Ct);
        var again = await classic.KeepSheetAsync("cantho", Region.South, Day, CanTho, LoDeSheetSource.Sources, Ct);

        Assert.Equal(new LoDeKeptSheet("cantho", Day, CanTho, LoDeSheetSource.Sources), kept);
        Assert.Equal(kept, again);
        var changed = new PrizeSheet(SheetLayout.CentralAndSouth, [.. CanTho.Numbers.Take(17), "60"]);
        await Assert.ThrowsAsync<LoDeSheetMismatchException>(() => classic.KeepSheetAsync("cantho", Region.South, Day, changed, LoDeSheetSource.Sources, Ct));
        Assert.Equal(kept, await classic.ReadSheetAsync("cantho", Day, Ct));
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM game.lode_sheet"));
        Assert.Equal(Day, await classic.ReadLastSheetDayAsync(Ct));
        Assert.Equal([kept], await classic.ReadSheetsOfDayAsync(Day, Ct));

        // Only the state's results are kept; and a sheet keeps its station's region (the layout it fits).
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => classic.KeepSheetAsync("tphcm", Region.South, Day, CanTho, LoDeSheetSource.Drawn, Ct));
        var elsewhere = await Assert.ThrowsAsync<PostgresException>(() => classic.KeepSheetAsync("cantho", Region.North, Day.AddDays(-7), LoDeWorld.North28Oct2026, LoDeSheetSource.Sources, Ct));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, elsewhere.SqlState);
    }

    [Fact]
    public async Task The_runtime_role_neither_changes_nor_deletes_a_kept_sheet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var classic = new LoDeClassicStore(db.App);
        await classic.KeepSheetAsync("cantho", Region.South, Day, CanTho, LoDeSheetSource.Sources, Ct);

        foreach (var sql in new[]
                 {
                     "UPDATE game.lode_sheet SET sheet_from = 5",
                     "DELETE FROM game.lode_sheet",
                     "UPDATE game.lode_sheet_fetch SET sheets = 0",
                     "DELETE FROM game.lode_sheet_fetch",
                 })
        {
            await using var command = db.App.CreateCommand(sql);
            var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        Assert.Equal(CanTho, (await classic.ReadSheetAsync("cantho", Day, Ct))!.Sheet);
    }

    [Fact]
    public async Task A_lo_de_draw_whose_station_s_sheet_of_its_day_is_kept_is_never_voided_with_tickets_or_without()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LoDeWorld.CreateAsync(db, Ct);
        var classic = new LoDeClassicStore(db.App);
        var lease = await world.LeaseAsync(LoDeWorld.Classic, cancellationToken: Ct);
        var sold = await world.OpenAsync(lease, Plan("cantho"), Ct);
        var empty = await world.OpenAsync(lease, Plan("tayninh", Day.AddDays(1)), Ct);
        var other = await world.OpenAsync(lease, Plan("dongnai"), Ct);
        var player = await world.Players.PlayerAsync(10_000, Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, sold.Id, DeDacBiet, 1_000, 1_000, "55") with { GameId = LoDeWorld.Classic }, Ct)).IsSold);
        foreach (var draw in new[] { sold, empty, other })
        {
            await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
            Assert.True(await world.Store.CloseAsync(lease, draw.Id, chooser: null, Ct));
        }

        await classic.KeepSheetAsync("cantho", Region.South, Day, CanTho, LoDeSheetSource.Sources, Ct);
        await classic.KeepSheetAsync("tayninh", Region.South, Day.AddDays(1), CanTho, LoDeSheetSource.Confirmed, Ct);

        Assert.False(await world.Store.VoidAsync(lease, sold.Id, Ct));
        Assert.False(await world.Store.VoidAsync(lease, empty.Id, Ct));
        Assert.Equal(LoDeDrawStatus.Closed, (await world.Store.ReadDrawAsync(sold.Id, Ct))!.Status);
        Assert.Equal(LoDeDrawStatus.Closed, (await world.Store.ReadDrawAsync(empty.Id, Ct))!.Status);
        Assert.Equal(1_000, await world.EscrowAsync(sold.Id, Ct));
        Assert.Equal("20:1", await world.TransactionsAsync(sold.Id));

        // Its sheet written, it is settled on it: Cần Thơ's special ends in 55.
        Assert.True(await world.Store.WriteSheetAsync(lease, sold.Id, CanTho, LoDeSheetSource.Sources, Ct));
        Assert.True(await world.Store.SettleAsync(lease, sold.Id, Ct));
        Assert.Equal(9_000 + 98_000, await world.BalanceAsync(player.Main, Ct));

        // A station of the same day whose sheet is not kept: voided as before.
        Assert.True(await world.Store.VoidAsync(lease, other.Id, Ct));
        Assert.Equal(LoDeDrawStatus.Voided, (await world.Store.ReadDrawAsync(other.Id, Ct))!.Status);
    }

    [Fact]
    public async Task Every_reading_of_a_source_is_logged_with_its_first_problems()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var classic = new LoDeClassicStore(db.App);
        var problems = Enumerable.Range(1, 12).Select(n => $"problem {n}").ToList();

        await classic.LogFetchAsync(new LoDeSheetFetch(1, Region.South, 200, new byte[32], 16, problems, null), Ct);
        await classic.LogFetchAsync(new LoDeSheetFetch(2, Region.North, 0, null, 0, [], "HttpRequestException: refused"), Ct);

        Assert.Equal(
            "1 3 200 32 16 10 problem 10 - | 2 1 0 - 0 0 - HttpRequestException: refused",
            await db.ScalarAsync<string>(
                """
                SELECT string_agg(concat_ws(' ', source, region, http_status, coalesce(length(body_sha256)::text, '-'), sheets,
                                            cardinality(problems), coalesce(problems[cardinality(problems)], '-'), coalesce(failure, '-')),
                                  ' | ' ORDER BY id)
                  FROM game.lode_sheet_fetch
                """));
    }

    /// <summary>A station's draw of <paramref name="day"/> (28 October by default), on sale since an hour ago, closing in five minutes.</summary>
    private static LoDeDrawPlan Plan(string station, DateOnly? day = null)
    {
        var now = DateTimeOffset.UtcNow;
        var of = day ?? Day;
        return new LoDeDrawPlan(station, of.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture), of, Region.South, now - TimeSpan.FromHours(1), now + TimeSpan.FromMinutes(5), now + TimeSpan.FromMinutes(5));
    }
}
