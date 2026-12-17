using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Protocol.TamHoa;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// Tam Hoa's bet history and ranking (docs/cong/go88/HOP-DONG-TAM-HOA.md §10): the game is 89 to its client and runs as 602.
/// <list type="bullet">
/// <item>History (C7a): its popup asks <c>GET {bet_history_url}/?from=&amp;size=6&amp;game_id=vgmn_89</c> (DPM:68-73; SLC:57-76) — one row a
/// round the player bet in, settled or refunded, newest first. Its cell parses <c>game_your_bet</c> (DHI:37-57): the round, the stakes of its
/// gates, the result, what came back.</item>
/// <item>Ranking (C7c): <c>top/vgmn_89/daily/win</c> (DBX:25-38), the real players' net winnings of the rounds settled in the period, each
/// row <c>{fullname, total}</c> as its popup reads them (DBX:39-45; DXI:20-41) — not the other games' <see cref="TopRow"/>.</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>Tam Hoa: its controller shows the history of "vgmn_89" (DPM:68-73) and its ranking popup asks for "vgmn_89" (DBX:25-28).</summary>
    private const string TamHoaHistory = "vgmn_89";

    private static async Task<BetHistoryReply> TamHoaBetsAsync(TamHoaHistoryStore store, long playerId, int skip, int take, CancellationToken ct)
    {
        var page = await store.ReadPlayerHistoryAsync(playerId, skip, take, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. page.Rounds.Select(round => new BetHistoryRow(
            new BetHistorySource(
                round.Counter, round.FirstBetAt.ToUnixTimeMilliseconds(), round.Stake, round.Net, TamHoaYourBet(round), round.Refunded ? Refund : TicketOf(round.Net)),
            null))], page.Total);
    }

    /// <summary>
    /// A round's <c>game_your_bet</c>, a JSON string (contract §10): <c>{sid, bs: [{eid, b}], rs: {rs}, tW}</c> for a settled round — the
    /// player's stake on each gate it bet on, the gate the round showed, what came back to the wallet, stake included and the jackpot share
    /// apart —; <c>{sid, bs}</c> for a refunded one, which never showed a result (DHI:52 then throws inside its <c>try</c>, the summary "-").
    /// Every gate as the client's eid (<see cref="TamHoaWire.EidOf"/>).
    /// </summary>
    internal static string TamHoaYourBet(TamHoaPlayerRound round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var stakes = new JsonArray();
        foreach (var gate in round.Gates.OrderBy(gate => TamHoaWire.EidOf(gate.Gate)))
        {
            stakes.Add(new JsonObject { ["eid"] = TamHoaWire.EidOf(gate.Gate), ["b"] = gate.Stake });
        }

        if (round.Result is not { } result)
        {
            return new JsonObject { ["sid"] = round.Counter, ["bs"] = stakes }.ToJsonString();
        }

        return new JsonObject
        {
            ["sid"] = round.Counter,
            ["bs"] = stakes,
            ["rs"] = new JsonObject { ["rs"] = TamHoaWire.EidOf(result) },
            ["tW"] = round.Returned,
        }.ToJsonString();
    }

    private static void AddTamHoaHistory(IServiceCollection services) =>
        services.AddSingleton(provider => new TamHoaHistoryStore(provider.GetRequiredService<Npgsql.NpgsqlDataSource>()));

    /// <summary>The "Tổng thắng" board of 89: the real players' net winnings of the rounds of 602 settled in [<paramref name="from"/>, <paramref name="until"/>).</summary>
    private static async Task<TamHoaTopReply> TamHoaWinnersAsync(TamHoaHistoryStore store, DateTimeOffset from, DateTimeOffset until, CancellationToken ct) =>
        new(Ok, OkCode, "", [.. (await store.ReadTopWinnersAsync(from, until, RankingMostRows, ct)).Select(winner => new TamHoaTopRow(winner.DisplayName, winner.Net))]);
}

/// <summary>Tam Hoa's ranking reply: <see cref="TopReply"/>'s envelope, its rows <see cref="TamHoaTopRow"/> (DBX:31-32 reads <c>code</c>, <c>data</c>).</summary>
internal sealed record TamHoaTopReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<TamHoaTopRow> Data);

/// <summary>A row of Tam Hoa's ranking as T056/DWBXHItem.ts:20-41 reads it: <c>e.fullname</c>, then <c>e.total</c> (DXI:25, 27).</summary>
/// <param name="Fullname">The display name: never the login name.</param>
/// <param name="Total">The player's net winnings of the period; above 0.</param>
internal sealed record TamHoaTopRow(
    [property: JsonPropertyName("fullname")] string Fullname,
    [property: JsonPropertyName("total")] long Total);
