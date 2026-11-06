using System.Text.Json.Nodes;
using Games.Poker;
using Games.Poker.Aof;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Games.Poker;
using Platform.Protocol.Poker.Aof;

namespace Platform.GameHost.Games.Poker.Aof;

/// <summary>
/// Poker AOF's REST call under the cc30 prefix (docs/HOP-DONG-POKER-AOF.md §10): <c>history/getPokerHandSummary</c>, the table's history
/// button (gameId, tableId, size 1, curPage) and the lobby's own history (gameId, size 1, curPage — 0 at first). One settled hand a page,
/// newest first: its blinds, size, game number, end, board, and each seat — its name, avatar, mark, last move, net, and its two cards only
/// when it is the asker's own or was turned at the showdown (§8).
/// </summary>
internal static class PokerAofRest
{
    public const string HandSummaryPath = Cc30Rest.Prefix + "history/getPokerHandSummary";

    public static WebApplication MapPokerAofRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var common = app.Services.GetRequiredService<Cc30RestServices>();
        var store = app.Services.GetRequiredService<PokerTableStore>();
        app.MapGet(HandSummaryPath, (HttpContext http) => HandSummaryAsync(http, common, store));
        return app;
    }

    private static Task HandSummaryAsync(HttpContext http, Cc30RestServices common, PokerTableStore store) => Cc30Rest.AuthenticatedAsync(http, common, async (player, cancellationToken) =>
    {
        var size = Cc30Rest.Parameter(http.Request, "size", 1, 1, 10);
        var page = Math.Max(1, Cc30Rest.Parameter(http.Request, "curPage", 1, 0, PokerTableStore.MaxHistoryHands));
        long? table = PokerAofWire.TryParseTableId(http.Request.Query["tableId"].ToString(), out var id) ? id : null;
        var (total, hands, names) = await common.Database.BoundedAsync(
            token => store.ReadPlayerHandsAsync(player.PlayerId, table, (page - 1) * size, size, token), cancellationToken);
        return new JsonObject
        {
            ["data"] = new JsonObject
            {
                ["curPage"] = page,
                ["totalPage"] = (total + size - 1) / size,
                ["count"] = total,
                ["resultList"] = new JsonArray([.. hands.Select(hand => (JsonNode)HandOf(hand, player.PlayerId, names))]),
            },
        };
    });

    /// <summary>A settled hand as the history popup reads it (PopupGameHistory7985.ts:312-361; GameHistoryItem7985.ts:99-181).</summary>
    internal static JsonObject HandOf(PokerHandRow hand, long asker, IReadOnlyDictionary<long, string> names)
    {
        var outcome = PokerTableStore.OutcomeOf(hand);
        var shown = outcome.Outcome.Shown.ToDictionary(s => s.Seat);
        return new JsonObject
        {
            ["blind"] = $"{hand.SmallBlind}/{hand.BigBlind}",
            ["capacity"] = hand.Seats.Length,
            ["gameNum"] = PokerAofView.GameNumber(hand.Gn),
            ["endTime"] = (hand.SettledAt ?? hand.ClosedAt)!.Value.ToUnixTimeMilliseconds(),
            ["communityCards"] = Cards(hand.Board),
            ["detailLogs"] = new JsonArray([.. hand.Seats.Select(seat =>
            {
                var turned = shown.TryGetValue(seat.SeatNo, out var hold);
                var mine = seat.PlayerId == asker;
                return (JsonNode)new JsonObject
                {
                    ["name"] = PokerAofView.Clean(names.TryGetValue(seat.PlayerId, out var name) ? name : PokerAofView.Eid(seat.PlayerId)),
                    ["avatar"] = PokerAofView.Avatar(seat.PlayerId),
                    ["slotType"] = seat.SeatNo == hand.SmallBlindSeat ? "SB" : seat.SeatNo == hand.BigBlindSeat ? "BB" : seat.SeatNo == hand.Button ? "D" : (JsonNode)0,
                    ["lastAction"] = seat.Action switch { AofAction.AllIn => "ALLIN", AofAction.Fold or AofAction.TimedOut => "FOLD", _ => "NONE" },
                    ["totalWinloss"] = seat.Net ?? 0,
                    ["handCards"] = mine || turned ? Cards(seat.Hole.Cards) : new JsonArray(),
                    ["highlightCards"] = turned ? Cards(hold.BestFive) : new JsonArray(),
                    ["strength"] = turned ? PokerAofWire.Strength((int)hold.Value.Category) : 0,
                    ["joinShowdown"] = turned,
                    ["isCu"] = mine ? 1 : 0,
                };
            })]),
        };
    }

    private static JsonArray Cards(IEnumerable<Card> cards) => new([.. cards.Select(card => (JsonNode)PokerAofWire.WireCard(card.Code))]);
}
