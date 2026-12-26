using System.Text.Json.Nodes;
using Games.BauCua;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.BauCua;

/// <summary>
/// Bầu Cua's admin page as the backoffice reads it (V982): the board of a round from its bets to its payment — the players' money and the
/// guests' apart, the result kept until the round is closed, the pop —, the business day, one round by its number.
/// </summary>
public sealed class BauCuaAdminBoardTests(PostgresFixture fixture)
{
    private const int Gourd = (int)Animal.Gourd;
    private const int Crab = (int)Animal.Crab;

    private static readonly DateTimeOffset LongAgo = DateTimeOffset.UnixEpoch;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_board_the_day_and_the_round_tell_who_bet_what_the_house_paid_and_the_pop()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new BauCuaResultAdmin(backoffice, new ConfigurationBuilder().Build());
        var shown = new VirtualTableStore(db.App);
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var b = await world.Players.PlayerAsync(50_000, Ct);
        var round = await world.BettingAsync(lease, new Dice(Animal.Crab, Animal.Crab, Animal.Deer), Ct);

        // a twice on Crab and once on Gourd, b on Crab: Crab holds two players, not three bets. The last round's guests are nobody's.
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(a, 1, (Crab, 1_000), (Gourd, 4_000)), BauCuaWorld.Request(b, 1, (Crab, 2_000)));
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(a, 2, (Crab, 3_000)));
        await shown.WriteAsync([new(BauCuaWorld.GameId, "", new VirtualTableShown(round.Id - 1, 40, [new VirtualGateShown(Crab, 9_000_000, 3)]))], Ct);

        var board = await BoardAsync(admin);
        Assert.Equal((round.Gn, 1L, 10_000L), ((long)board["round"]!["gn"]!, (long)board["round"]!["status"]!, (long)board["round"]!["stake"]!));
        Assert.Null(board["round"]!["die1"]);
        Assert.Null(board["guests"]);
        Assert.Equal("0:0/0+0/0 1:4000/1+0/0 2:0/0+0/0 3:0/0+0/0 4:6000/2+0/0 5:0/0+0/0", Gates(board));
        Assert.Equal(
            [(a.Id, 8_000L, 92_000L, "1:4000,4:4000"), (b.Id, 2_000L, 48_000L, "4:2000")],
            board["bettors"]!.AsArray().Select(bettor => ((long)bettor!["playerId"]!, (long)bettor["stake"]!, (long)bettor["balance"]!, Stakes(bettor))));

        await shown.WriteAsync([new(BauCuaWorld.GameId, "", new VirtualTableShown(round.Id, 41, [new VirtualGateShown(Crab, 7_000_000, 2)]))], Ct);
        board = await BoardAsync(admin);
        Assert.Equal(41L, (long)board["guests"]!);
        Assert.Equal("0:0/0+0/0 1:4000/1+0/0 2:0/0+0/0 3:0/0+0/0 4:6000/2+7000000/2 5:0/0+0/0", Gates(board));

        // The round running keeps its result from the search too.
        Assert.Null((await RoundAsync(admin, round.Gn))!["round"]!["die1"]);

        // Closed, its asked pop on Crab: 50,000,000 and the round's 650 ten-thousandths of 10,000, all to the two on it (no guest named).
        Assert.True((await new BauCuaJackpotAsker(db.App, [BauCuaWorld.GameId], [BauCuaWorld.GameId]).AskAsync(BauCuaWorld.GameId, Crab, "owner", null, Ct)).Stands);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.Equal(JackpotPopStatus.Popped, (await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct)).Jackpot!.Status);
        board = await BoardAsync(admin);
        Assert.Equal((Crab, Crab, 0), ((int)board["round"]!["die1"]!, (int)board["round"]!["die2"]!, (int)board["round"]!["die3"]!));
        Assert.Equal((Crab, 50_000_650L, 2L), ((int)board["pop"]!["gate"]!, (long)board["pop"]!["amount"]!, (long)board["pop"]!["shares"]!));
        Assert.Equal([a.Id, b.Id], board["pop"]!["real"]!.AsArray().Select(share => (long)share!["playerId"]!));

        // Paid: Crab twice gives three times the stake; the board keeps the round until the next one opens.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        board = await BoardAsync(admin);
        Assert.Equal((3L, 18_000L), ((long)board["round"]!["status"]!, (long)board["round"]!["returned"]!));
        var line = Assert.Single(board["history"]!.AsArray())!;
        Assert.Equal(
            (round.Gn, 10_000L, 18_000L, 2L, true, false),
            ((long)line["gn"]!, (long)line["stake"]!, (long)line["returned"]!, (long)line["players"]!, (bool)line["popped"]!, (bool)line["set"]!));
        var ask = Assert.Single(board["jackpot"]!["asks"]!.AsArray())!;
        Assert.Equal((2L, 2L, 50_000_650L), ((long)ask["status"]!, (long)ask["realShares"]!, (long)ask["realPaid"]!));
        Assert.False((bool)board["jackpot"]!["on"]!);

        var day = JsonNode.Parse(await admin.DayAsync(BauCuaWorld.GameId, LongAgo, Ct))!;
        Assert.Equal(
            (1L, 1L, 2L, 10_000L, 18_000L, 1L, 50_000_650L),
            ((long)day["totals"]!["rounds"]!, (long)day["totals"]!["roundsWithBets"]!, (long)day["totals"]!["players"]!, (long)day["totals"]!["stake"]!,
                (long)day["totals"]!["returned"]!, (long)day["totals"]!["pops"]!, (long)day["totals"]!["jackpotPaid"]!));
        Assert.Equal("1:0 0:4000 0:0 0:0 2:6000 0:0", string.Join(' ', day["gates"]!.AsArray().Select(gate => $"{gate!["shown"]}:{gate["stake"]}")));
        Assert.Equal([(a.Id, 8_000L, 12_000L, 1L), (b.Id, 2_000L, 6_000L, 1L)], day["players"]!.AsArray().Select(player =>
            ((long)player!["playerId"]!, (long)player["stake"]!, (long)player["returned"]!, (long)player["wins"]!)));
        Assert.Equal(0L, (long)JsonNode.Parse(await admin.DayAsync(BauCuaWorld.GameId, DateTimeOffset.UtcNow.AddHours(1), Ct))!["totals"]!["rounds"]!);

        var detail = (await RoundAsync(admin, round.Gn))!;
        Assert.Equal(Crab, (int)detail["round"]!["die1"]!);
        Assert.Equal(["1:4000,4:4000", "4:2000"], detail["bettors"]!.AsArray().Select(Stakes));
        Assert.Equal((50_000_650L, "owner"), ((long)detail["pop"]!["amount"]!, (string)detail["pop"]!["askedBy"]!));
        Assert.Null(await RoundAsync(admin, round.Gn + 1));
    }

    private static string Gates(JsonNode board) => string.Join(' ', board["gates"]!.AsArray().Select(gate =>
        $"{gate!["gate"]}:{gate["stake"]}/{gate["players"]}+{gate["virtualStake"]}/{gate["virtualPlayers"]}"));

    private static string Stakes(JsonNode? bettor) => string.Join(',', bettor!["gates"]!.AsArray().Select(gate => $"{gate!["gate"]}:{gate["amount"]}"));

    private static async Task<JsonNode> BoardAsync(BauCuaResultAdmin admin) => JsonNode.Parse(await admin.TableAsync(BauCuaWorld.GameId, Ct))!;

    private static async Task<JsonNode?> RoundAsync(BauCuaResultAdmin admin, long gn) =>
        await admin.RoundAsync(BauCuaWorld.GameId, gn, Ct) is { } text ? JsonNode.Parse(text) : null;
}
