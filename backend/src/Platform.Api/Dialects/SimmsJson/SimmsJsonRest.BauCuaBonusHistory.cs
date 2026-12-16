using System.Text.Json.Nodes;
using Games.BauCua.Bonus;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.BauCua.Bonus;
using Platform.Protocol.BauCua.Bonus;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// Bầu Cua Bonus's bet history and ranking (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §10): the game is 97 to its client and runs as 3012.
/// <list type="bullet">
/// <item>History (C7a): its popup asks <c>GET {bet_history_url}/?from=&amp;size=5&amp;game_id=vgmn_97</c> (BMM:21-25, BPM:29-34) — one row a
/// round the player bet in, settled or refunded, newest first. Its cell parses <c>game_your_bet</c> under a <c>try</c> (BHI:36-40) and
/// writes "Kết quả …. Đặt Bầu(x<c>pm</c>): …. Nhận …." from it (BU:146-217).</item>
/// <item>Ranking (C7c): <c>top/vgmn_97/{daily|weekly}/win</c> (PXH:416-427), the real players' net winnings of the version's settled
/// rounds — the family's read (<see cref="BauCuaHistoryStore.ReadTopWinnersAsync"/>), under 3012. The popup hides its jackpot board for
/// 97 (PXH:428-441): its <c>top-jp</c> is the empty list of a game not served.</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>Bầu Cua Bonus: its menu shows the history of "vgmn_97" (BMM:21-25) and the ranking of 97 (BMM:52-56, PXH:237-238).</summary>
    private const string BauCuaBonusHistory = "vgmn_97";

    /// <summary>A refunded round's status: the cell writes "0" in white (BHI:75-83).</summary>
    private const string Refund = "REFUND";

    private static async Task<BetHistoryReply> BauCuaBonusBetsAsync(BauCuaBonusHistoryStore store, long playerId, int skip, int take, CancellationToken ct)
    {
        var page = await store.ReadPlayerHistoryAsync(playerId, skip, take, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. page.Rounds.Select(round => new BetHistoryRow(
            new BetHistorySource(
                round.Gn, round.FirstBetAt.ToUnixTimeMilliseconds(), round.Stake, round.Net, BauCuaBonusYourBet(round), round.Refunded ? Refund : TicketOf(round.Net)),
            null))], page.Total);
    }

    /// <summary>
    /// A round's <c>game_your_bet</c>, a JSON string (contract §10): <c>{sid, rs: {d}, bse, bs: [{eid, b}], tW}</c> for a settled round — its
    /// dice, its cells, the player's stake on each gate it bet on, and what it got back, stake included —; <c>{sid, pBS: [{eid, b}]}</c> for a
    /// refunded one, which has no result (BU:166-180). Every animal as the client's eid (<see cref="BauCuaBonusWire.EidOf"/>).
    /// </summary>
    internal static string BauCuaBonusYourBet(BauCuaBonusPlayerRound round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var stakes = new JsonArray();
        foreach (var gate in round.Gates.OrderBy(gate => BauCuaBonusWire.EidOf(gate.Gate)))
        {
            stakes.Add(new JsonObject { ["eid"] = BauCuaBonusWire.EidOf(gate.Gate), ["b"] = gate.Stake });
        }

        if (round.Dice is not { } dice)
        {
            return new JsonObject { ["sid"] = round.Gn, ["pBS"] = stakes }.ToJsonString();
        }

        var cells = new JsonArray();
        foreach (var cell in round.Cells)
        {
            cells.Add(new JsonObject { ["eid"] = BauCuaBonusWire.EidOf((int)cell.Gate), ["mc"] = cell.Dice, ["pm"] = cell.Payout });
        }

        return new JsonObject
        {
            ["sid"] = round.Gn,
            ["rs"] = new JsonObject
            {
                ["d"] = new JsonArray(BauCuaBonusWire.EidOf((int)dice.First), BauCuaBonusWire.EidOf((int)dice.Second), BauCuaBonusWire.EidOf((int)dice.Third)),
            },
            ["bse"] = cells,
            ["bs"] = stakes,
            ["tW"] = round.Returned,
        }.ToJsonString();
    }

    /// <summary>The version's own reads: its history, and the family's reads under its game id (the ranking).</summary>
    private static void AddBauCuaBonusHistory(IServiceCollection services)
    {
        services.AddSingleton(provider => new BauCuaBonusHistoryStore(provider.GetRequiredService<Npgsql.NpgsqlDataSource>(), BauCuaBonusGame.GameId));
        services.AddKeyedSingleton(
            BauCuaBonusGame.GameId, (provider, _) => new BauCuaHistoryStore(provider.GetRequiredService<Npgsql.NpgsqlDataSource>(), BauCuaBonusGame.GameId));
    }

    /// <summary>The "Tổng thắng" tab of 97: the real players' net winnings of the rounds of 3012 settled in [<paramref name="from"/>, <paramref name="until"/>).</summary>
    private static async Task<TopReply> BauCuaBonusWinnersAsync(BauCuaHistoryStore store, DateTimeOffset from, DateTimeOffset until, CancellationToken ct) =>
        new(Ok, OkCode, "", [.. (await store.ReadTopWinnersAsync(from, until, RankingMostRows, ct)).Select(winner => TopRowOf(winner.PlayerId, winner.DisplayName, winner.Net))]);
}
