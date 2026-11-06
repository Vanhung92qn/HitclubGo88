using System.Text.Json.Nodes;
using Games.XiDach;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.XiDach;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.XiDach.XiDachWorld;

namespace Platform.Ledger.Tests.XiDach;

/// <summary>
/// The "Chỉnh cầu → Xì Hoàng Gia" board (V263's game.xidach_admin_table, with what XiDachResultAdmin adds by the rules), read as backoffice_app
/// through one round played by the real store: a set result pending on its table, applied by the deal, reached by the plan, and the settled
/// round in the history with the lever and what the house kept (docs/THIET-KE-XI-HOANG-GIA.md §18.6).
/// </summary>
public sealed class XiDachAdminBoardTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_board_follows_a_set_result_from_pending_to_reached_and_the_round_into_the_history()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, SignUpClosed);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new XiDachResultAdmin(backoffice, SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(1, Ct);
        var a = await world.SeatedAsync(table, 1_000_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, a, Command(), MainBet(10_000)));
        var order = await world.SetResultAsync(table, HandKind.Point, 20, pair: true, Ct);

        async Task<(JsonObject Board, JsonObject Table)> ReadAsync()
        {
            var board = JsonNode.Parse(await admin.TableAsync(Ct))!.AsObject();
            return (board, board["tables"]!.AsArray().Single(t => (long)t!["id"]! == table)!.AsObject());
        }

        // Taking bets: every public table listed; the set result pending on its table; the person and its stake.
        var (betting, open) = await ReadAsync();
        Assert.True((bool)betting["open"]!);
        Assert.Equal(6, betting["tables"]!.AsArray().Count(t => (int)t!["kind"]! == 1));
        Assert.Equal((0, 20, true), ((int)open["pending"]!["kind"]!, (int)open["pending"]!["points"]!, (bool)open["pending"]!["pair"]!));
        Assert.Equal(1, (int)open["round"]!["status"]!);
        var bettor = betting["bettors"]!.AsArray().Single()!;
        Assert.Equal((a.Id, 10_000L, table), ((long)bettor["id"]!, (long)bettor["stake"]!, (long)bettor["tableId"]!));
        Assert.Equal((order!.Value, 1), ((long)betting["orders"]![0]!["id"]!, (int)betting["orders"]![0]!["status"]!));

        // Dealt: the dealer's two a pair of twenty, counted by the rules; the lever is the set result's; nothing pending any more.
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, new ScriptedDeck("KC", "2C", "7R", "3C"), Ct));
        var (dealt, steered) = await ReadAsync();
        var shown = steered["round"]!.AsObject();
        Assert.Equal((2, true, "set"), ((int)shown["status"]!, (bool)shown["steered"]!, (string)shown["lever"]!));
        Assert.Equal((20, "20 điểm"), ((int)shown["dealerTotal"]!, (string)shown["dealerLabel"]!));
        var hand = shown["hands"]!.AsArray().Single()!;
        Assert.Equal((Card.Parse("KC").Index, "17 điểm"), ((int)hand["cards"]![0]!, (string)hand["label"]!));
        Assert.Null(steered["pending"]);
        var applied = dealt["orders"]![0]!;
        Assert.Equal((2, (await world.RoundAsync(round, Ct)).Gn), ((int)applied["status"]!, (long)applied["gn"]!));
        Assert.Null(applied["reached"]);

        // Laid and settled: the set result reached; the round in the history with its lever and what the house kept (A's 17 lost to 20).
        await world.ShiftAsync(round, TimeSpan.FromMinutes(2), Ct);
        Assert.True(await world.Store.PlanAsync(lease, round, new CryptoRandomSource(), Ct));
        await world.SettleAsync(lease, round, Ct);
        var (settled, _) = await ReadAsync();
        Assert.True((bool)settled["orders"]![0]!["reached"]!);
        var history = settled["history"]!.AsArray().Single()!;
        Assert.Equal(("set", true, 10_000L, "20 điểm"), ((string)history["lever"]!, (bool)history["order"]!["reached"]!, (long)history["houseNet"]!, (string)history["dealerLabel"]!));

        // The admin role reads the board through the function only: never the round table itself.
        await using var read = backoffice.CreateCommand("SELECT dealer_cards FROM game.xidach_round");
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => read.ExecuteScalarAsync(Ct))).SqlState);
    }

    [Fact]
    public async Task The_board_tells_a_guest_s_hand_from_a_player_s_and_counts_no_guest_among_the_money()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new XiDachResultAdmin(backoffice, SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(1, Ct);
        var a = await world.SeatedAsync(table, 1_000_000, Ct);
        var guest = await world.CrowdNameAsync("tuanngoc", Ct);
        var round = await world.BettingAsync(lease, table, Guests([guest], (guest, 7_000, 0)), Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, a, Command(), MainBet(10_000)));
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, Deal([(a.Id, "KC", "7R"), (guest, "9H", "8H")], ("2C", "3C")), Ct));

        var board = JsonNode.Parse(await admin.TableAsync(Ct))!.AsObject();
        var shown = board["tables"]!.AsArray().Single(t => (long)t!["id"]! == table)!.AsObject();
        Assert.Equal((1, 1), ((int)shown["seated"]!, (int)shown["guests"]!));

        // Both hands are on the board, the guest's with its shown bet; the money — positions and bettors — is the player's alone.
        var hands = shown["round"]!["hands"]!.AsArray();
        Assert.Equal(
            new[] { (a.Id, (long?)null), (guest, (long?)7_000) }.OrderBy(hand => hand.Item1),
            hands.Select(h => ((long)h!["playerId"]!, (long?)h["guestBet"])));
        Assert.Equal([a.Id], shown["round"]!["positions"]!.AsArray().Select(p => (long)p!["playerId"]!));
        Assert.Equal([a.Id], board["bettors"]!.AsArray().Select(b => (long)b!["id"]!));
    }
}
