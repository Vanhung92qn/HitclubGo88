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
    // The catalog rows of V132 these tests buy: the South's Đề Đặc Biệt, and the North's and the Centre's.
    private const short SouthSpecial2Row = 10;

    private const short NorthAnyPrize2Row = 1;

    private const short NorthSpecial2Row = 9;

    private const short NorthSpecial3Row = 10;

    private const short CentralAnyPrize2Row = 1;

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

    /// <summary>
    /// The money of every draw not settled yet, number by number (V852's groups, mapped by Games.LoDe.Exposure): a draw of each
    /// region with tickets of its own — the North's đề, lô 2 số and 3 càng, the Centre's lô 2 số, the South's đề —, each one's
    /// stake and what it pays if the special prize ends in that number; a draw nobody bought a ticket of carries no map; none of
    /// it is cut short.
    /// </summary>
    [Fact]
    public async Task The_board_maps_the_money_of_each_draw_not_settled_yet_number_by_number()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var world = await LoDeWorld.CreateAsync(h.Db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var north = await world.OpenAsync(lease, LoDeWorld.Plan(station: LoDeWorld.North, region: Region.North), Ct);
        var centre = await world.OpenAsync(lease, LoDeWorld.Plan(station: "hue", region: Region.Central), Ct);
        var south = await world.OpenAsync(lease, LoDeWorld.Plan(station: "cantho", region: Region.South), Ct);
        var empty = await world.OpenAsync(lease, LoDeWorld.Plan(station: "dongnai", region: Region.South), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);

        // North: đề đặc biệt 45 (1 ăn 98), lô 2 số 45 (27 numbers of the sheet, 1 ăn 98 a match), 3 càng 345 (1 ăn 950).
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, north.Id, NorthSpecial2Row, 1_000, 1_000, "45"), Ct)).IsSold);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, north.Id, NorthAnyPrize2Row, 1_000, 27_000, "45"), Ct)).IsSold);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, north.Id, NorthSpecial3Row, 1_000, 1_000, "345"), Ct)).IsSold);
        // The Centre's sheet has 18 numbers: the same lô 2 số costs 18 units.
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, centre.Id, CentralAnyPrize2Row, 1_000, 18_000, "07"), Ct)).IsSold);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, south.Id, SouthSpecial2Row, 2_000, 2_000, "55"), Ct)).IsSold);
        await world.MakeDueAsync(south.Id, cancellationToken: Ct);
        Assert.True(await world.Store.CloseAsync(lease, south.Id, chooser: null, Ct));

        using var board = JsonDocument.Parse(await h.Admin.BoardAsync(LoDeWorld.Classic, Day, Day, Ct));
        var live = board.RootElement.GetProperty("live").EnumerateArray().ToList();
        JsonElement Draw(string stream) => live.Single(d => d.GetProperty("stream").GetString() == stream);

        // Nobody bought a ticket of Đồng Nai's draw: nothing to map.
        Assert.Equal("dongnai", empty.Stream);
        Assert.False(Draw(empty.Stream).TryGetProperty("exposure", out _));

        var mapped = Draw(LoDeWorld.North).GetProperty("exposure");
        Assert.Equal(
            (3, 29_000L, 1_000L, 1_000L, false),
            (mapped.GetProperty("tickets").GetInt32(), mapped.GetProperty("cost").GetInt64(), mapped.GetProperty("specialCost").GetInt64(),
             mapped.GetProperty("tripleCost").GetInt64(), mapped.GetProperty("partial").GetBoolean()));
        Assert.Equal(
            """{"loPaysPerMatch":98000,"loStaked":27000,"number":"45","paysIfSpecial":98000,"staked":1000}""",
            Canonical(Assert.Single(mapped.GetProperty("numbers").EnumerateArray())));
        Assert.Equal(
            """{"number":"345","paysIfSpecial":950000,"staked":1000}""",
            Canonical(Assert.Single(mapped.GetProperty("triples").EnumerateArray())));
        Assert.Equal(
            "1 1 27000 | 11 1 1000 | 14 1 1000",
            string.Join(" | ", mapped.GetProperty("kinds").EnumerateArray().Select(k =>
                $"{k.GetProperty("kind").GetInt32()} {k.GetProperty("tickets").GetInt32()} {k.GetProperty("cost").GetInt64()}")));

        // The Centre: a lô 2 số alone — nothing staked on the special prize, so nothing is paid if it ends in 07.
        var central = Draw("hue").GetProperty("exposure");
        Assert.Equal((1, 18_000L, 0L), (central.GetProperty("tickets").GetInt32(), central.GetProperty("cost").GetInt64(), central.GetProperty("specialCost").GetInt64()));
        Assert.Equal(
            """{"loPaysPerMatch":98000,"loStaked":18000,"number":"07","paysIfSpecial":0,"staked":0}""",
            Canonical(Assert.Single(central.GetProperty("numbers").EnumerateArray())));

        // The South's draw is closed, waiting for the state's results: its tickets are frozen and still mapped.
        var southern = Draw("cantho").GetProperty("exposure");
        Assert.Equal(2, Draw("cantho").GetProperty("status").GetInt32());
        Assert.Equal(
            """{"loPaysPerMatch":0,"loStaked":0,"number":"55","paysIfSpecial":196000,"staked":2000}""",
            Canonical(Assert.Single(southern.GetProperty("numbers").EnumerateArray())));
        Assert.Empty(southern.GetProperty("triples").EnumerateArray());

        // The cap is the function's (V852's p_rows): asked for one group of the North's three, it gives the dearest and still says
        // how many the draw has — which is what makes the page say "đang cắt" instead of showing a part as the whole.
        await using var cut = h.Backoffice.CreateCommand(
            "SELECT bet_kind, cost, draw_groups, draw_tickets FROM game.lode_admin_exposure_classic(1) WHERE stream = 'mienbac'");
        await using var reader = await cut.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        Assert.Equal((1, 27_000L, 3L, 3L), (reader.GetInt16(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3)));
        Assert.False(await reader.ReadAsync(Ct));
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
