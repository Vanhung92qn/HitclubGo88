using System.Text.Json.Nodes;
using Games.TaiXiu;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.TaiXiu.Classic;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.TaiXiu;

public sealed partial class TaiXiuJackpotTests
{
    /// <summary>
    /// The admin page's board, day and round (V970), read as backoffice_app over one round with real players, a bot and the crowd on it, and
    /// an ask that pops: while it takes bets, each gate's real money and people apart from the rest, and what the house keeps on each side's
    /// win; closed, what it did keep — the very number the board said for the side that won —; settled, the whole round with what each real
    /// player got back and the jackpot's share; then the day, and no round where there is none.
    /// </summary>
    [Fact]
    public async Task The_admins_board_day_and_round_tell_the_real_money_from_the_crowds_and_what_the_house_keeps()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var table = await TableAsync(db);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new GameResultAdmin(backoffice, On);
        var round = await table.OpenAsync();
        var a = await table.World.PlayerAsync(1_000_000, Ct);
        var b = await table.World.PlayerAsync(1_000_000, Ct);
        var r = await table.World.PlayerAsync(1_000_000, Ct);
        Assert.True((await new TaiXiuClassicJackpotAsker(db.App).AskAsync(GameId, (int)Side.Tai, "the tests", "thử", Ct)).Stands);
        await table.BetAsync(round.Id, a, Side.Tai, 30_000);
        await table.BetAsync(round.Id, await table.BotAsync(1_000_000), Side.Tai, 10_000);
        await table.CrowdAsync(round.Id, Side.Tai, (801, 40_000), (802, 20_000));
        await table.BetAsync(round.Id, b, Side.Tai, 20_000);
        await table.BetAsync(round.Id, r, Side.Xiu, 70_000);

        // Tài 120,000 against 70,000: balancing gives b's 20,000 back whole and 30,000 of the crowd's; a's 30,000 and r's 70,000 meet.
        var open = await BoardAsync();
        Assert.Equal((round.Sid, 1), ((long)open["round"]!["sid"]!, (int)open["live"]!["status"]!));
        Assert.Equal("1:50000:2:2:70000:3,2:70000:1:1:0:0", Gates(open["live"]!));
        Assert.Equal((40_600L, -38_600L), ((long)open["live"]!["house"]!["tai"]!, (long)open["live"]!["house"]!["xiu"]!));
        Assert.Null(open["live"]!["bets"]);
        Assert.Null(open["last"]);

        await table.World.MakeDueAsync(round.Id, Ct);
        Assert.True(await table.Store.CloseAsync(table.Lease, round.Id, Nine, Ct));
        var closed = await BoardAsync();
        Assert.Equal((2, 40_600L), ((int)closed["live"]!["status"]!, (long)closed["live"]!["net"]!));
        Assert.Null(closed["live"]!["house"]);

        Assert.True(await table.Store.SettleAsync(table.Lease, round.Id, Ct));
        var settled = await BoardAsync();
        Assert.Null(settled["live"]);
        var last = settled["last"]!;
        Assert.Equal((round.Sid, 3, "6-6-6"), ((long)last["sid"]!, (int)last["status"]!, $"{last["die1"]}-{last["die2"]}-{last["die3"]}"));
        Assert.Equal(
            $"{r.Id}:2:70000:0:0:0,{a.Id}:1:30000:0:59400:857743,{b.Id}:1:20000:20000:0:0",
            string.Join(',', last["people"]!.AsArray().Select(p => $"{p!["id"]}:{p["side"]}:{p["stake"]}:{p["refund"]}:{p["payout"]}:{p["jackpot"]}")));
        Assert.Equal((1, 2_001_400L, 857_743L), ((int)last["pop"]!["gate"]!, (long)last["pop"]!["amount"]!, (long)last["pop"]!["realPaid"]!));
        Assert.Equal(last.ToJsonString(), JsonNode.Parse((await admin.RoundAsync(GameId, round.Sid, Ct))!)!.ToJsonString());
        Assert.Null(await admin.RoundAsync(GameId, round.Sid + 1, Ct));

        var day = JsonNode.Parse(await admin.DayAsync(GameId, DateTimeOffset.UtcNow.AddHours(-1), Ct))!;
        Assert.Equal(
            """{"set":0,"tai":1,"pops":1,"rounds":1,"staked":120000,"players":3,"returned":79400,"realRounds":1,"jackpotPaid":857743}""",
            day["day"]!.ToJsonString());
        var row = Assert.Single(day["rounds"]!.AsArray())!;
        Assert.Equal((round.Sid, 3, 120_000L, 79_400L, false, 1), ((long)row["sid"]!, (int)row["players"]!, (long)row["stake"]!, (long)row["returned"]!, (bool)row["set"]!, (int)row["pop"]!["gate"]!));
        // A day that has not begun: nothing of it, the newest rounds still there.
        var tomorrow = JsonNode.Parse(await admin.DayAsync(GameId, DateTimeOffset.UtcNow.AddDays(1), Ct))!;
        Assert.Equal((0, 0L, 1), ((int)tomorrow["day"]!["rounds"]!, (long)tomorrow["day"]!["staked"]!, tomorrow["rounds"]!.AsArray().Count));

        async Task<JsonNode> BoardAsync() => JsonNode.Parse(await admin.BoardAsync(GameId, Ct))!;

        static string Gates(JsonNode live) => string.Join(',', live["gates"]!.AsArray().Select(g =>
            $"{g!["side"]}:{g["realStake"]}:{g["realPlayers"]}:{g["realBets"]}:{g["crowdStake"]}:{g["crowdPlayers"]}"));
    }
}
