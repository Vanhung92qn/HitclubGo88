using System.Text.Json.Nodes;
using Games.Keno;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.Keno;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Keno;

/// <summary>
/// Keno's chỉnh cầu board (game.keno_admin_table, V242) and what the admin host works out on it (<see cref="KenoResultAdmin"/>), as backoffice_app over live rounds on a real
/// PostgreSQL (docs/THIET-KE-KENO.md §4.13): 🔴 the balls only once the bets are closed; the gates, every ticket, the real bettors; the pending set and the one a close cancelled with
/// its reason; what ten balls would leave the house, by the game's own rules on the same money; the house's best of the fair draws, never one a jackpot ticket would hit in full.
/// </summary>
public sealed class KenoAdminBoardTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;
    private static readonly int[] Upper = [11, 12, 13, 14, 15, 16, 17, 18, 19, 20];
    private static readonly int[] OneToTen = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_board_runs_as_the_backoffice_and_shows_a_rounds_balls_only_once_its_bets_are_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await KenoWorld.CreateAsync(db, Ct, KenoWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 1, (KenoWorld.Tai, 3_000), (KenoWorld.Odd, 1_000)));
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 3, 17), KenoWorld.Line(2, 20_000, 21, 22, 23, 24, 25, 26));
        await world.SetResultAsync(Upper);

        var open = await BoardAsync(backoffice, round.Gn);
        Assert.Equal((round.Gn, 1), ((long)open["round"]!["gn"]!, (int)open["round"]!["status"]!));
        Assert.Null(open["round"]!["balls"]);
        Assert.Equal(1L, (long)open["round"]!["players"]!);
        Assert.Equal("1:3000:1,11:1000:1", string.Join(',', open["gates"]!.AsArray().Select(gate => $"{(int)gate!["gate"]!}:{(long)gate["stake"]!}:{(long)gate["players"]!}")));
        Assert.Equal(
            "1|3,17|10000;2|21,22,23,24,25,26|20000",
            string.Join(';', open["tickets"]!.AsArray().Select(t => $"{(int)t!["index"]!}|{string.Join(',', t["numbers"]!.AsArray().Select(n => (int)n!))}|{(long)t["amount"]!}")));
        var bettor = Assert.Single(open["bettors"]!.AsArray())!;
        Assert.Equal((player.Id, 34_000L, 2L, 30_000L, Funds - 34_000), ((long)bettor["id"]!, (long)bettor["stake"]!, (long)bettor["tickets"]!, (long)bettor["ticketStake"]!, (long)bettor["balance"]!));
        Assert.Equal("1:3000,11:1000", string.Join(',', bettor["gates"]!.AsArray().Select(gate => $"{(int)gate!["gate"]!}:{(long)gate["stake"]!}")));
        Assert.Equal(Upper, open["pending"]!["balls"]!.AsArray().Select(ball => (int)ball!));
        Assert.Empty(open["history"]!.AsArray());

        await world.CloseAsync(lease, round.Id, Ct);
        var locked = await BoardAsync(backoffice, round.Gn);
        var drawn = locked["round"]!["balls"]!.AsArray().Select(ball => (int)ball!).ToArray();
        Assert.Equal(Upper, drawn.Order());
        Assert.True((bool)locked["round"]!["steered"]!);
        Assert.Null(locked["pending"]);

        await world.SettleAsync(lease, round.Id, Ct);
        var settled = await BoardAsync(backoffice, round.Gn);
        var paid = Assert.Single(settled["bettors"]!.AsArray())!;
        Assert.Equal(await world.Db.ScalarAsync<long>($"SELECT returned FROM game.keno_round_player WHERE round_id = {round.Id}"), (long)paid["returned"]!);
        Assert.Equal((long)paid["returned"]! - 34_000, (long)paid["pnl"]!);
        var first = settled["history"]!.AsArray()[0]!;
        Assert.Equal((round.Gn, true), ((long)first["gn"]!, (bool)first["steered"]!));
        Assert.Equal(drawn, first["balls"]!.AsArray().Select(ball => (int)ball!));
    }

    /// <summary>A set a jackpot ticket would hit in full is cancelled by the close: the board tells it, with the reason, until a newer one.</summary>
    [Fact]
    public async Task A_set_the_close_cancelled_is_on_the_board_with_its_reason()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await KenoWorld.CreateAsync(db, Ct, KenoWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2, 3, 4, 5, 6));
        await world.SetResultAsync(OneToTen);

        await world.CloseAsync(lease, round.Id, Ct);

        var board = await BoardAsync(backoffice, round.Gn);
        Assert.Null(board["pending"]);
        Assert.Equal(KenoRoundStore.HitsAJackpot(round.Gn), (string)board["refused"]!["reason"]!);
        Assert.Equal(OneToTen, board["refused"]!["balls"]!.AsArray().Select(ball => (int)ball!));
        Assert.False((bool)board["round"]!["steered"]!);
    }

    /// <summary>
    /// What the page weighs a set by: the newest round's money settled on the ten balls by RoundRules itself (a gate, a ticket that pays, one that does not), and the
    /// house's best of the fair draws — at least what any one draw leaves it, and never a draw that hits a jackpot ticket in full.
    /// </summary>
    [Fact]
    public async Task Ten_balls_are_weighed_by_the_rules_on_the_rounds_money_and_the_best_draw_spares_the_jackpots()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = await KenoWorld.CreateAsync(db, Ct, KenoWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 1, (KenoWorld.Xiu, 2_000), (KenoWorld.Tai, 1_000)));
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 1, 2), KenoWorld.Line(2, 10_000, 1, 2, 3, 4, 5, 6), KenoWorld.Line(3, 10_000, 39, 40));
        var admin = new KenoResultAdmin(backoffice, KenoWorld.SignUpClosed);

        var preview = await admin.PreviewAsync(KenoWorld.GameId, OneToTen, Ct);

        // Total 55, Xỉu: 2,000 × 1.95; ticket 1 (2 of 2): 10,000 × 16.5; ticket 2 hit in full (paid apart, never a multiple); ticket 3 nothing.
        var expected = RoundRules.Settle(
            Draw.Of(OneToTen),
            [new PlacedBet(1, 0, KenoWorld.Xiu, 2_000), new PlacedBet(2, 0, KenoWorld.Tai, 1_000)],
            [new PlacedTicket(1, player.Id, 1, [1, 2], 10_000), new PlacedTicket(2, player.Id, 2, [1, 2, 3, 4, 5, 6], 10_000), new PlacedTicket(3, player.Id, 3, [39, 40], 10_000)]);
        Assert.Equal((55, 33_000L, 3_900L + 165_000L, expected.HouseNet, true), (preview.Total, preview.Staked, preview.Returned, preview.HouseNet, preview.HitsAJackpot));
        Assert.Equal(expected.TotalReturned, preview.Returned);
        Assert.Contains(KenoWorld.Xiu, preview.Wins);
        Assert.DoesNotContain(KenoWorld.Tai, preview.Wins);

        var best = await admin.BestForTheHouseAsync(KenoWorld.GameId, new CryptoRandomSource(), Ct);
        Assert.NotNull(best);
        Assert.False(best.HitsAJackpot);
        Assert.Equal(best.HouseNet, (await admin.PreviewAsync(KenoWorld.GameId, best.Balls, Ct)).HouseNet);
        Assert.Equal(10, best.Balls.Distinct().Count());

        // The board says what a closed round's balls left the house, by the same rules.
        await world.SetResultAsync(Upper);
        await world.CloseAsync(lease, round.Id, Ct);
        var board = JsonNode.Parse(await admin.TableAsync(KenoWorld.GameId, Ct))!;
        Assert.Equal((await admin.PreviewAsync(KenoWorld.GameId, Upper, Ct)).HouseNet, (long)board["round"]!["houseNet"]!);
        Assert.Equal(155, (int)board["round"]!["total"]!);
        Assert.Equal(1, (int)board["ticketKinds"]!.AsArray().Single(kind => (int)kind!["numbers"]! == 6)!["tickets"]!);
        Assert.Equal("Tài", (string)board["gates"]!.AsArray().Single(gate => (int)gate!["gate"]! == KenoWorld.Tai)!["name"]!);
        Assert.Equal(195, (int)board["gates"]!.AsArray().Single(gate => (int)gate!["gate"]! == KenoWorld.Tai)!["rate"]!);
    }

    private static async Task<JsonNode> BoardAsync(NpgsqlDataSource backoffice, long gn)
    {
        await using var command = backoffice.CreateCommand("SELECT game.keno_admin_table($1)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = KenoWorld.GameId });
        var board = JsonNode.Parse((string)(await command.ExecuteScalarAsync(Ct))!)!;
        Assert.Equal(gn, (long)board["round"]!["gn"]!);
        return board;
    }
}
