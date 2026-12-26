using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Bots;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.XocDia;

/// <summary>
/// The admin board of a Xóc Đĩa room (game.xocdia_admin_table, V975) as the backoffice reads it: the real money and the real players by
/// gate, the virtual table's apart from them — its stakes of the round on the table alone, never the last one's.
/// </summary>
public sealed class XocDiaAdminTableTests(PostgresFixture fixture)
{
    private const short Phoenix = 9;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_board_tells_real_people_and_virtual_money_apart_by_gate()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new XocDiaResultAdmin(backoffice, new ConfigurationBuilder().Build());
        var shown = new VirtualTableStore(db.App);
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Phoenix, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(2)), Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var b = await world.Players.PlayerAsync(100_000, Ct);

        // a twice on Chẵn and once on Lẻ, b on Chẵn: Chẵn holds two people, not three bets.
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(a, (2, 1_000), (5, 4_000)), XocDiaWorld.Request(b, (2, 2_000)));
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(a, (2, 3_000)));

        // Before any host told the room: no virtual table.
        var board = await BoardAsync(admin);
        Assert.Null(board["virtual"]);
        Assert.Equal(2L, (long)board["bettors"]!);
        Assert.Equal(
            """[{"gate":2,"stake":6000,"people":2},{"gate":5,"stake":4000,"people":1}]""",
            new JsonArray([.. board["gates"]!.AsArray().Select(gate => (JsonNode)new JsonObject { ["gate"] = (long)gate!["gate"]!, ["stake"] = (long)gate["stake"]!, ["people"] = (long)gate["people"]! })]).ToJsonString());

        // The last round's figures: the guests are still there, their stakes are not this round's.
        await shown.WriteAsync([new(XocDiaWorld.GameId, "9", new VirtualTableShown(round.Id - 1, 40, [new VirtualGateShown(2, 9_000_000, 3)]))], Ct);
        board = await BoardAsync(admin);
        Assert.Equal(40L, (long)board["virtual"]!["people"]!);
        Assert.Empty(board["virtual"]!["gates"]!.AsArray());

        await shown.WriteAsync([new(XocDiaWorld.GameId, "9", new VirtualTableShown(round.Id, 41, [new VirtualGateShown(5, 7_000_000, 2)]))], Ct);
        board = await BoardAsync(admin);
        var gate = Assert.Single(board["virtual"]!["gates"]!.AsArray())!;
        Assert.Equal((5L, 7_000_000L, 2L), ((long)gate["gate"]!, (long)gate["stake"]!, (long)gate["people"]!));

        // The real money is as it was: nothing shown is counted in it.
        Assert.Equal([6_000L, 4_000L], board["gates"]!.AsArray().Select(real => (long)real!["stake"]!));
    }

    private static async Task<JsonNode> BoardAsync(XocDiaResultAdmin admin) =>
        JsonNode.Parse(await admin.TableAsync(XocDiaWorld.GameId, Phoenix, Ct))!;
}
