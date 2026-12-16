using System.Text.Json.Nodes;
using Games.XiDach;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.XiDach;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.XiDach.XiDachWorld;

namespace Platform.Ledger.Tests.XiDach;

/// <summary>
/// The Xì Dách "Chỉnh cầu" board (V263's game.xidach_admin_table, with what XiDachResultAdmin adds by the rules), read as backoffice_app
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
            var board = JsonNode.Parse(await admin.TableAsync(XiDachVariants.AutoDrawTo21GameId, Ct))!.AsObject();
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
    public async Task The_round_that_ended_last_the_day_and_a_round_opened_by_its_number_tell_each_hand_s_result_and_each_gate_s_money()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new XiDachResultAdmin(backoffice, SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var a = await world.SeatedAsync(table, 100_000, Ct);
        var b = await world.SeatedAsync(table, 100_000, Ct);
        var c = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, a, "a", MainBet(10_000), PlayerPair(1_000), DealerPair(1_000)));
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, b, "b", MainBet(20_000)));
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, c, "c", MainBet(5_000), Cross(a, 2_000)));

        // A: a pair of eights (16) · B: 17 · C: 14, draws to 16 · the dealer 15 (no pair) checks C alone, draws to 19, checks the rest —
        // A_public_round_is_paid_by_the_rules_in_one_transaction's round: the house gives 58,000 for 39,000 staked.
        var deck = new ScriptedDeck("8B", "MH", "9C", "9B", "8C", "7R", "5H", "6R", "2C", "4H");
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, deck, Ct));
        await world.DrawingAsync(round, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.Store.DrawAsync(round, c.Id, 0, Command(), deck, Ct));
        foreach (var player in new[] { a, b, c })
        {
            Assert.Equal(XiDachAnswer.Done, await world.Store.StandAsync(round, player.Id, Command(), Ct));
        }

        await world.PlanAsync(lease, round, deck, Ct);
        await world.SettleAsync(lease, round, Ct);
        var next = await world.BettingAsync(lease, table, Ct);

        // The board: the new round, who sits in the order they came, and the settled one as the round that ended last, read by the rules —
        // each hand's result against the dealer's cards at its check, the pairs, and every gate's stake and what it paid.
        var board = JsonNode.Parse(await admin.TableAsync(XiDachVariants.AutoDrawTo21GameId, Ct))!.AsObject();
        var shown = board["tables"]!.AsArray().Single(t => (long)t!["id"]! == table)!.AsObject();
        Assert.Equal(next, (long)shown["round"]!["id"]!);
        Assert.Equal(new[] { a.Id, b.Id, c.Id }, shown["seats"]!.AsArray().Select(s => (long)s!["playerId"]!));
        var last = shown["last"]!.AsObject();
        Assert.Equal((round, 4, "19 điểm", false), ((long)last["id"]!, (int)last["status"]!, (string)last["dealerLabel"]!, (bool)last["dealerPair"]!));
        Assert.Equal(
            $"{a.Id}:-1:True,{b.Id}:-1:False,{c.Id}:1:False",
            string.Join(',', last["hands"]!.AsArray().Select(h => $"{(long)h!["playerId"]!}:{(int)h["result"]!}:{(bool)h["pair"]!}")));
        Assert.Equal(
            "1:35000/3/10000/0,2:1000/1/0/0,3:1000/1/16000/0,4:2000/1/32000/0",
            string.Join(',', last["gates"]!.AsArray().Select(g => $"{(int)g!["gate"]!}:{(long)g["stake"]!}/{(int)g["bettors"]!}/{(long)g["returned"]!}/{(long)g["extra"]!}")));
        Assert.Equal(new[] { b.Id, a.Id, c.Id }, last["players"]!.AsArray().Select(p => (long)p!["id"]!));
        Assert.Equal(-19_000L, (long)board["history"]!.AsArray().Single()!["houseNet"]!);

        // The day: the round, its money, each gate's stake, the dealer's 19 and what the house gave on it.
        var day = JsonNode.Parse(await admin.DayAsync(XiDachVariants.AutoDrawTo21GameId, DateTimeOffset.UnixEpoch, Ct))!.AsObject();
        var totals = day["totals"]!;
        Assert.Equal((1, 39_000L, 58_000L, 3), ((int)totals["rounds"]!, (long)totals["stake"]!, (long)totals["returned"]!, (int)totals["players"]!));
        Assert.Equal("1:35000,2:1000,3:1000,4:2000", string.Join(',', day["gates"]!.AsArray().Select(g => $"{(int)g!["gate"]!}:{(long)g["stake"]!}")));
        var nineteen = day["outcomes"]!.AsArray().Single(o => (string)o!["key"]! == "19")!;
        Assert.Equal((1, -19_000L), ((int)nineteen["rounds"]!, (long)nineteen["houseNet"]!));
        Assert.Equal(1, day["outcomes"]!.AsArray().Sum(o => (int)o!["rounds"]!));
        var counted = day["rounds"]!.AsArray().Single()!;
        Assert.Equal((-19_000L, "19"), ((long)counted["houseNet"]!, (string)counted["outcome"]!));

        // One round by its number: the same reading, its people, its moves — C drew once, everyone stood; no such round is null.
        var gn = (long)last["gn"]!;
        var opened = JsonNode.Parse((await admin.RoundAsync(XiDachVariants.AutoDrawTo21GameId, gn, Ct))!)!.AsObject();
        Assert.Equal(last["gates"]!.ToJsonString(), opened["gates"]!.ToJsonString());
        Assert.Equal(3, opened["players"]!.AsArray().Count);
        Assert.Equal((1, 3), (
            opened["moves"]!.AsArray().Count(m => (int)m!["kind"]! == 1 && (long)m["playerId"]! == c.Id),
            opened["moves"]!.AsArray().Count(m => (int)m!["kind"]! == 2)));
        Assert.Null(await admin.RoundAsync(XiDachVariants.AutoDrawTo21GameId, gn + 1_000, Ct));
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

        var board = JsonNode.Parse(await admin.TableAsync(XiDachVariants.AutoDrawTo21GameId, Ct))!.AsObject();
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
