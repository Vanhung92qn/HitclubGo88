using System.Text.Json.Nodes;
using Games.LongTu;
using Platform.Infrastructure.Games.LongTu;
using Platform.Protocol.LongTu;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// Long Tu's bet history (docs/cong/go88/HOP-DONG-LONG-TU.md §10): the game is "vgmn_203" to its client and runs as 612. Its menu's
/// "Lịch sử" opens the shared popup — <c>GET {bet_history_url}/?from=&amp;size=&amp;game_id=vgmn_203</c> (SLC:57-76) —, one row a ROUND the
/// player bet in, settled or refunded, newest first.
/// <para>
/// 🔴 TWO readers parse the same <c>game_your_bet</c>, and it has to feed both: the game's own detail panel
/// (<c>subgames/longtu/scripts/T594/LongTuLSCDetailView.ts:34-89</c>, LTDV) and the account popup's all-games tab
/// (<c>scripts/T625/LSCAllItem.ts:283-345</c>, LSCA — hitclub: T626, the same lines). LTDV wants <c>oC</c>, <c>rs.bSS</c>, <c>rs.rSS</c> and
/// a <c>wm</c> on every cell; LSCA wants a <c>turn</c> on every quote, <c>rs.wS</c>, <c>tB</c> and <c>tW</c>. The payload carries the union.
/// </para>
/// The client has no ranking popup of its own (§10), so there is no ranking route here.
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>Long Tu: its menu shows the history of "vgmn_203" (LTF:67-78), which is the client's own <c>GAMEID.LONG_TU</c>.</summary>
    private const string LongTuHistory = "vgmn_203";

    private static async Task<BetHistoryReply> LongTuBetsAsync(LongTuHistoryStore store, long playerId, int skip, int take, CancellationToken ct)
    {
        var page = await store.ReadPlayerHistoryAsync(playerId, skip, take, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. page.Rounds.Select(round => new BetHistoryRow(
            new BetHistorySource(
                round.Counter, round.FirstBetAt.ToUnixTimeMilliseconds(), round.Stake, round.Net, LongTuYourBet(round), round.Refunded ? Refund : TicketOf(round.Net)),
            null))], page.Total);
    }

    /// <summary>
    /// A round's <c>game_your_bet</c>, a JSON string (contract §10): <c>{bDs, oC, bs, rs, tB, tW}</c>.
    /// <list type="bullet">
    /// <item><c>bDs</c>: all three turns' quotes IN TURN ORDER (LTDV:45-50 reads them by index), each the wire's own object
    ///   (<see cref="LongTuFrames.Quote"/>) with its <c>turn</c> beside it — 🔴 counted from ONE here, since LSCA walks <c>d = 1..3</c>
    ///   and looks the turn up by that number (LSCA:300-309), where the wire counts turns from zero.</item>
    /// <item><c>oC</c>: the four cards of each side, as the wire's <c>oC</c> (LTDV:51-56). BOTH EMPTY for a refunded round, which showed
    ///   none (§7): LTDV then draws no card and LSCA never reads it.</item>
    /// <item><c>bs</c>: only the cells the player bet on, by the client's <c>eid</c>, which both readers look up from <c>bDs</c>
    ///   (LTDV:71-88; LSCA:286-289, 310-316); <c>b</c> its stake and <c>wm</c> what came back off it, stake included (LTDV:77, 85). A
    ///   closed cell's <c>eid</c> is −1 in <c>bDs</c>, as on the wire, and never holds a bet.</item>
    /// <item><c>rs</c>: <c>bSS</c> and <c>rSS</c> the sides' scores (LTDV:57-58), and <c>wS</c> who won (LSCA:317). A refunded round showed
    ///   no result, so it carries the scores as 0 and NO <c>wS</c> — LSCA then prints "hoà" and "Nhận 0" (LSCA:317-322), and the row's
    ///   own <c>game_ticket_status</c> says "Refund".</item>
    /// <item><c>tB</c>, <c>tW</c>: what was staked and what came back, stake included; LSCA prints their difference.</item>
    /// </list>
    /// </summary>
    internal static string LongTuYourBet(LongTuPlayerRound round)
    {
        ArgumentNullException.ThrowIfNull(round);
        var quotes = new JsonArray();
        for (var turn = 0; turn < RoundRules.Turns; turn++)
        {
            var quote = round.Quotes[turn];
            var entry = LongTuFrames.Quote(new LongTuQuote(turn, quote.BlueHundredths, quote.RedHundredths));
            entry["turn"] = turn + 1;
            quotes.Add(entry);
        }

        var stakes = new JsonArray();
        foreach (var cell in round.Cells)
        {
            stakes.Add(new JsonObject
            {
                ["eid"] = Cells.EidOf(cell.Turn, cell.Side),
                ["b"] = cell.Stake,
                ["wm"] = cell.Returned,
            });
        }

        var result = new JsonObject { ["bSS"] = round.Shown.BlueScore, ["rSS"] = round.Shown.RedScore };
        if (round.Result is { } outcome)
        {
            result["wS"] = (int)outcome;
        }

        return new JsonObject
        {
            ["bDs"] = quotes,
            ["oC"] = new JsonObject { ["bSC"] = Codes(round.Shown.Blue), ["rSC"] = Codes(round.Shown.Red) },
            ["bs"] = stakes,
            ["rs"] = result,
            ["tB"] = round.Stake,
            ["tW"] = round.Returned,
        }.ToJsonString();
    }

    private static JsonArray Codes(IReadOnlyList<int> cards)
    {
        var list = new JsonArray();
        foreach (var card in cards)
        {
            list.Add(card);
        }

        return list;
    }

    private static void AddLongTuHistory(IServiceCollection services) =>
        services.AddSingleton(provider => new LongTuHistoryStore(provider.GetRequiredService<Npgsql.NpgsqlDataSource>()));
}
