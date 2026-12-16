using System.Text.Json;
using Games.Aviator;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Ledger.Tests.Aviator;

namespace Platform.Identity.Tests;

/// <summary>
/// Aviator Classic's bet history (<c>vgmn_221</c>; docs/cong/go88/HOP-DONG-AVIATOR.md §10, §10.2) through the real API of a hitclub portal,
/// its rounds played through the real store of 2506: a row a bet of a round that ended — cashed out, lost or refunded —, none of a round
/// still being played; its <c>game_your_bet</c> the JSON string the cell parses unguarded (LCI:35-50). 🔴 Each row's <c>jackpot</c> is that
/// bet's own share of the pop: the player's share split between its bets by stake, the rows adding up to it to the coin.
/// </summary>
public sealed partial class GenBBetHistoryTests
{
    private const short AviatorClassicGameId = AviatorVersions.ClassicGameId;

    [Fact]
    public async Task Aviator_classic_s_history_is_a_row_a_bet_of_an_ended_round_each_with_its_own_share_of_the_pop()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var me = await SignUpAsync(api, "histavc01", "histshowav1");
        var other = await SignUpAsync(api, "histavc02", "histshowav2");
        var mine = await BettorAsync(api, me.PlayerId);
        var theirs = await BettorAsync(api, other.PlayerId);
        var world = await AviatorWorld.CreateAsync(api.Db, Ct, AviatorWorld.SignUpClosed, game: AviatorClassicGameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var start = await world.BalanceAsync(mine.Main, Ct);

        // A, popped: mine 100,000 by hand (lost at the crash, Classic's rule) and 200,000 at x1.50 (reached: paid), theirs 50,000 by hand.
        var popped = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(mine, 1, 100_000), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(mine, 2, 200_000, 150), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(theirs, 1, 50_000), Ct)).Refusal);
        Assert.True((await new AviatorJackpotAsker(api.Db.App, AviatorClassicGameId).AskAsync(AviatorClassicGameId, 0, "admin:owner", null, Ct)).Stands);
        await world.ShiftAsync(popped.Id, TimeSpan.FromSeconds(12), Ct);
        Assert.True(await world.Store.CloseAsync(lease, popped.Id, Ct));
        Assert.True(await world.Store.FlyAsync(lease, popped.Id, new AviatorFlightDraw(500, 0), JackpotClose.Nothing, Ct));
        await world.ShiftAsync(popped.Id, TimeSpan.FromSeconds(100), Ct);
        await EndAviatorAsync(world, lease, popped.Id);

        // B, ordinary: mine 10,000 at x1.20, reached.
        var ordinary = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(mine, 1, 10_000, 120), Ct)).Refusal);
        await world.LiftAsync(lease, ordinary.Id, 150, cancellationToken: Ct);
        await EndAviatorAsync(world, lease, ordinary.Id);

        // C, refunded: mine 5,000 back.
        var refunded = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(mine, 1, 5_000), Ct)).Refusal);
        Assert.True(await world.Store.FreezeForDrainAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        await world.ShiftAsync(refunded.Id, TimeSpan.FromSeconds(60), Ct);

        // D, taking bets: in no history yet.
        await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(mine, 1, 1_000), Ct)).Refusal);

        // The pool A popped, 50,000,000 and 350,000 x 6.5 %, shared by the core between the two players: 42,876,642.86 and 7,146,107.14,
        // the coin left to the larger remainder. Mine split between my two bets by stake: 14,292,214.33 and 28,584,428.67, the coin to
        // eid 2 — the same rule (contract §10.2).
        Assert.Equal(50_022_750, await api.Db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pop WHERE game_id = {AviatorClassicGameId}"));
        var myShare = await ShareAsync(api, me.PlayerId);
        Assert.Equal((42_876_643L, 7_146_107L), (myShare, await ShareAsync(api, other.PlayerId)));
        // The ledger paid it: A nets 0 (-100,000, +100,000), B +2,000, C 0, D -1,000 held.
        Assert.Equal(start + myShare + 2_000 - 1_000, await world.BalanceAsync(mine.Main, Ct));

        using var page = await HistoryAsync(client, me.Session, from: 0, size: 5, "vgmn_221");
        var (rows, total) = AssertPage(page);
        Assert.Equal(4, total);
        // Newest bet first.
        AssertAviatorRow(rows[0], refunded.Gn, 5_000, 0, "REFUND", $$"""{"sessionId":{{refunded.Gn}}}""");
        AssertAviatorRow(rows[1], ordinary.Gn, 10_000, 2_000, "Win", $$"""{"sessionId":{{ordinary.Gn}},"pEOd":1.2}""");
        AssertAviatorRow(rows[2], popped.Gn, 200_000, 100_000, "Win", $$"""{"sessionId":{{popped.Gn}},"pEOd":1.5,"jackpot":28584429}""");
        AssertAviatorRow(rows[3], popped.Gn, 100_000, -100_000, "Lose", $$"""{"sessionId":{{popped.Gn}},"jackpot":14292214}""");
        // 🔴 The rows of a round add up to the share the ledger paid, to the coin.
        Assert.Equal(myShare, JackpotOf(rows[2]) + JackpotOf(rows[3]));
        Assert.Equal(
            await api.Db.ScalarAsync<long>(
                $"SELECT floor(extract(epoch FROM placed_at) * 1000)::bigint FROM game.aviator_bet WHERE player_id = {me.PlayerId} AND round_id = {refunded.Id}"),
            rows[0].GetProperty("_source").GetProperty("created_time_ts").GetInt64());

        // A page of one, skipping one: the ordinary round's, the same total.
        using var second = await HistoryAsync(client, me.Session, from: 1, size: 1, "vgmn_221");
        var (secondRows, secondTotal) = AssertPage(second);
        Assert.Equal(4, secondTotal);
        Assert.Equal(ordinary.Gn, Assert.Single(secondRows).GetProperty("_source").GetProperty("id").GetInt64());

        // The other player's own: its one bet lost, the share whole.
        using var theirPage = await HistoryAsync(client, other.Session, from: 0, size: 5, "vgmn_221");
        var (theirRows, theirTotal) = AssertPage(theirPage);
        Assert.Equal(1, theirTotal);
        AssertAviatorRow(Assert.Single(theirRows), popped.Gn, 50_000, -50_000, "Lose", $$"""{"sessionId":{{popped.Gn}},"jackpot":7146107}""");
    }

    /// <summary>A row of Aviator Classic: every key the cell reads and no other (no <c>amount_after</c>: "-"), its round's number, the amounts, the bet.</summary>
    private static void AssertAviatorRow(JsonElement row, long gn, long stake, long net, string ticket, string yourBet)
    {
        AssertKeys(row, "_source");
        var source = row.GetProperty("_source");
        AssertKeys(source, "id", "created_time_ts", "game_stake", "game_winlost", "game_your_bet", "game_ticket_status");
        Assert.Equal(
            (gn, stake, net, ticket, yourBet),
            (source.GetProperty("id").GetInt64(), source.GetProperty("game_stake").GetInt64(), source.GetProperty("game_winlost").GetInt64(),
                source.GetProperty("game_ticket_status").GetString(), source.GetProperty("game_your_bet").GetString()));
    }

    private static long JackpotOf(JsonElement row)
    {
        using var yourBet = JsonDocument.Parse(row.GetProperty("_source").GetProperty("game_your_bet").GetString()!);
        return yourBet.RootElement.GetProperty("jackpot").GetInt64();
    }

    /// <summary>The player's share of 2506's pop, as the store wrote it and the ledger paid it.</summary>
    private static async Task<long> ShareAsync(ApiOverDatabase api, long playerId) =>
        await api.Db.ScalarAsync<long>(
            $"""
            SELECT s.won FROM game.jackpot_share AS s JOIN game.jackpot_pop AS p ON p.id = s.pop_id
             WHERE p.game_id = {AviatorClassicGameId} AND s.player_id = {playerId} AND s.wallet
            """);

    private static async Task EndAviatorAsync(AviatorWorld world, AviatorLease lease, long roundId)
    {
        await world.CrashAsync(lease, roundId, Ct);
        await world.ShiftAsync(roundId, TimeSpan.FromSeconds(60), Ct);
    }
}
