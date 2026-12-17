using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Games.BatMon;
using Platform.Infrastructure.Games.BatMon;
using Platform.Protocol.BatMon;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// Bát Môn's bet history and ranking (docs/cong/go88/HOP-DONG-BAT-MON.md §10): the game is 99 to its client and runs as 601.
/// <list type="bullet">
/// <item>History (C7a): its popup asks <c>GET {bet_history_url}/?from=&amp;size=10&amp;game_id=vgmn_99</c> (EGC:1167-1184, SLC:57-76) — one
/// row a round the player bet in, settled or refunded, newest first. Its cell parses <c>game_your_bet</c> when it is valid JSON
/// (T058/ItemBetHistory8Gate.ts:50-73): the four balls, the stakes of the eight gates, the X2 balls.</item>
/// <item>Ranking (C7c): <c>top/vgmn_99/daily/win</c> (PR8:24-31), the real players' net winnings of the rounds settled in the period, each
/// row <c>{fullname, total}</c> as its popup reads them (PR8:56-62) — not the other games' <see cref="TopRow"/>.</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>Bát Môn: its controller shows the history of "vgmn_99" (EGC:1167-1184) and its ranking popup asks for "vgmn_99" (PR8:24-31).</summary>
    private const string BatMonHistory = "vgmn_99";

    private static async Task<BetHistoryReply> BatMonBetsAsync(BatMonHistoryStore store, long playerId, int skip, int take, CancellationToken ct)
    {
        var page = await store.ReadPlayerHistoryAsync(playerId, skip, take, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. page.Rounds.Select(round => new BetHistoryRow(
            new BetHistorySource(
                round.Counter, round.FirstBetAt.ToUnixTimeMilliseconds(), round.Stake, round.Net, BatMonYourBet(round), round.Refunded ? Refund : TicketOf(round.Net)),
            null))], page.Total);
    }

    /// <summary>
    /// A round's <c>game_your_bet</c>, a JSON string (contract §10): <c>{sid, rs: {d}, bs: [{eid, b}], bse}</c> for a settled round — its four
    /// cells 0..31 (the client draws each ball's gate, T058/ItemBetHistory8Gate.ts:110-121), the player's stake on each gate it bet on, and the
    /// positions 0..3 of the balls that stopped on their wheel's X2 cell (ItemBetHistory8Gate.ts:101-108) —; <c>{sid, pBS: [{eid, b}]}</c> for a
    /// refunded one, which was never revealed. Every gate as the client's eid (<see cref="BatMonWire.EidOf"/>).
    /// </summary>
    internal static string BatMonYourBet(BatMonPlayerRound round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var stakes = new JsonArray();
        foreach (var gate in round.Gates.OrderBy(gate => BatMonWire.EidOf(gate.Gate)))
        {
            stakes.Add(new JsonObject { ["eid"] = BatMonWire.EidOf(gate.Gate), ["b"] = gate.Stake });
        }

        if (round.Outcome is not { } outcome || round.Bonus is not { } bonus)
        {
            return new JsonObject { ["sid"] = round.Counter, ["pBS"] = stakes }.ToJsonString();
        }

        return new JsonObject
        {
            ["sid"] = round.Counter,
            ["rs"] = new JsonObject { ["d"] = new JsonArray([.. outcome.Cells.Select(cell => JsonValue.Create(cell))]) },
            ["bs"] = stakes,
            ["bse"] = new JsonArray([.. bonus.PositionsHit(outcome).Select(position => JsonValue.Create(position))]),
        }.ToJsonString();
    }

    private static void AddBatMonHistory(IServiceCollection services) =>
        services.AddSingleton(provider => new BatMonHistoryStore(provider.GetRequiredService<Npgsql.NpgsqlDataSource>()));

    /// <summary>The "Tổng thắng" board of 99: the real players' net winnings of the rounds of 601 settled in [<paramref name="from"/>, <paramref name="until"/>).</summary>
    private static async Task<BatMonTopReply> BatMonWinnersAsync(BatMonHistoryStore store, DateTimeOffset from, DateTimeOffset until, CancellationToken ct) =>
        new(Ok, OkCode, "", [.. (await store.ReadTopWinnersAsync(from, until, RankingMostRows, ct)).Select(winner => new BatMonTopRow(winner.DisplayName, winner.Net))]);
}

/// <summary>Bát Môn's ranking reply: <see cref="TopReply"/>'s envelope, its rows <see cref="BatMonTopRow"/> (PR8:32-36 reads <c>data</c>).</summary>
internal sealed record BatMonTopReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<BatMonTopRow> Data);

/// <summary>
/// A row of Bát Môn's ranking as T058/PopupRank8Gate.ts:56-62 reads it: <c>SetData(n, t[n].fullname, t[n].total, t[n].total)</c> — the name,
/// then the total in both money columns. ItemRank8Gate.SetData leaves a label as its prefab drew it when the value is missing (no
/// <c>undefined</c>, no error): a row without <c>total</c> shows the template's number, never the player's.
/// </summary>
/// <param name="Fullname">The display name: never the login name.</param>
/// <param name="Total">The player's net winnings of the period; above 0.</param>
internal sealed record BatMonTopRow(
    [property: JsonPropertyName("fullname")] string Fullname,
    [property: JsonPropertyName("total")] long Total);
