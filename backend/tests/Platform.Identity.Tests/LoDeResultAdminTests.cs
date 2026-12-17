using System.Text.Json;
using Games.LoDe;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.LoDe;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.LoDe;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin panel's Lô Đề page (LoDeResultAdmin over V134's game.lode_admin_board; docs/THIET-KE-LO-DE.md §20), connected as
/// backoffice_app: the board of a span of business days as the draws settled it, and the draws not settled yet.
/// </summary>
public sealed class LoDeResultAdminTests(PostgresFixture fixture)
{
    // The South's Đề Đặc Biệt row (V132).
    private const short SouthSpecial2Row = 10;

    private static readonly DateOnly Day = LoDeWorld.Day;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Lô Đề's board (V134): what a station's settled draw paid — in all, by kind, by station, by player —, the draw with its whole
    /// sheet and its station's name, and the draws not settled yet — one closed waiting for the state's results, one on sale for the
    /// next day —, never a set result.
    /// </summary>
    [Fact]
    public async Task Lo_de_s_board_tells_a_settled_draw_s_whole_sheet_and_station_and_the_draws_on_sale_or_awaiting_results()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var world = await LoDeWorld.CreateAsync(h.Db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var sold = await world.OpenAsync(lease, LoDeWorld.Plan(station: "cantho", region: Region.South), Ct);
        var waiting = await world.OpenAsync(lease, LoDeWorld.Plan(station: "dongnai", region: Region.South), Ct);
        var tomorrow = await world.OpenAsync(lease, LoDeWorld.Plan(Day.AddDays(1), "tayninh", Region.South), Ct);
        var player = await world.Players.PlayerAsync(10_000, Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, sold.Id, SouthSpecial2Row, 1_000, 1_000, "55"), Ct)).IsSold);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, tomorrow.Id, SouthSpecial2Row, 1_000, 2_000, "12", "34"), Ct)).IsSold);
        foreach (var draw in new[] { sold, waiting })
        {
            await world.MakeDueAsync(draw.Id, cancellationToken: Ct);
            Assert.True(await world.Store.CloseAsync(lease, draw.Id, chooser: null, Ct));
        }

        await world.Sheets.KeepSheetAsync("cantho", Region.South, Day, LoDeWorld.CanTho28Oct2026, LoDeSheetSource.Sources, Ct);
        Assert.True(await world.Store.WriteSheetAsync(lease, sold.Id, LoDeWorld.CanTho28Oct2026, LoDeSheetSource.Sources, Ct));
        Assert.True(await world.Store.SettleAsync(lease, sold.Id, Ct));

        using var board = JsonDocument.Parse(await h.Admin.BoardAsync(LoDeWorld.Classic, Day, Day.AddDays(1), Ct));
        var root = board.RootElement;
        // Settled: Cần Thơ's đề 55 (1,000 back 98,000). Waiting: Tây Ninh's two numbers on sale (2,000); Đồng Nai's draw sold none.
        Assert.Equal(
            """{"cost":1000,"draws":1,"players":1,"returned":98000,"tickets":1,"voidedCost":0,"voidedTickets":0,"waitingCost":2000,"waitingTickets":1}""",
            Canonical(root.GetProperty("totals")));
        var kind = Assert.Single(root.GetProperty("kinds").EnumerateArray());
        Assert.Equal((11, "Đề Đặc Biệt", 1000L, 98000L), (kind.GetProperty("betKind").GetInt32(), kind.GetProperty("name").GetString(), kind.GetProperty("cost").GetInt64(), kind.GetProperty("returned").GetInt64()));
        var who = Assert.Single(root.GetProperty("players").EnumerateArray());
        Assert.Equal((player.Id, 1000L, 98000L, false), (who.GetProperty("id").GetInt64(), who.GetProperty("cost").GetInt64(), who.GetProperty("returned").GetInt64(), who.GetProperty("test").GetBoolean()));
        var recent = Assert.Single(root.GetProperty("recent").EnumerateArray());
        Assert.Equal(
            ("cantho", "Cần Thơ", 3, "155455", 4, 98_000L),
            (recent.GetProperty("stream").GetString(), recent.GetProperty("name").GetString(), recent.GetProperty("region").GetInt32(),
             recent.GetProperty("special").GetString(), recent.GetProperty("from").GetInt32(), recent.GetProperty("returned").GetInt64()));
        Assert.Equal(LoDeWorld.CanTho28Oct2026.Numbers, recent.GetProperty("sheet").EnumerateArray().Select(n => n.GetString()!));
        var station = Assert.Single(root.GetProperty("streams").EnumerateArray());
        Assert.Equal(("cantho", "Cần Thơ", 3, 1), (station.GetProperty("stream").GetString(), station.GetProperty("name").GetString(), station.GetProperty("region").GetInt32(), station.GetProperty("draws").GetInt32()));
        Assert.Equal(
            $"dongnai Đồng Nai 3 {waiting.DrawKey} 2 0 0 | tayninh Tây Ninh 3 {tomorrow.DrawKey} 1 1 2000",
            string.Join(" | ", root.GetProperty("live").EnumerateArray().Select(d =>
                $"{d.GetProperty("stream").GetString()} {d.GetProperty("name").GetString()} {d.GetProperty("region").GetInt32()} {d.GetProperty("drawKey").GetString()} "
                + $"{d.GetProperty("status").GetInt32()} {d.GetProperty("tickets").GetInt32()} {d.GetProperty("cost").GetInt64()}")));
        Assert.Empty(root.GetProperty("overrides").EnumerateArray());
    }

    // An object's properties in name order: jsonb keeps its own order, not the one the function wrote.
    private static string Canonical(JsonElement element) =>
        "{" + string.Join(",", element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => $"\"{p.Name}\":{p.Value.GetRawText()}")) + "}";

    private sealed class Harness : IAsyncDisposable
    {
        private Harness(TestDatabase db)
        {
            Db = db;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            Admin = new LoDeResultAdmin(Backoffice);
        }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public LoDeResultAdmin Admin { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture) => new(await fixture.CreateDatabaseAsync());

        public async ValueTask DisposeAsync()
        {
            await Backoffice.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
