using System.Globalization;
using System.Text.Json.Serialization;
using Games.Slots;
using Platform.Core.Identity;
using Platform.Infrastructure.Games.Slots;

namespace Platform.Api.Lobby;

/// <summary>
/// The mini slots' popups (docs/HOP-DONG-MINI-SLOT.md §3): <c>?command=fetchSlotMachineHistory&amp;assetId=1&amp;limit=6&amp;skip=&amp;gameId=</c>
/// and <c>?command=fetchTopSlotMachine&amp;gameId=&amp;limit=6&amp;skip=</c> (Define.ts:1225,1229). The client reads data.count and
/// data.items, and Dragon Ball reads items.length unchecked (DragonBallBetHistoryView.ts:104-107): an array, always. The big slots
/// read the first too, and their pops with <c>?command=fetchSlotJackpotHistory&amp;gameId=&amp;limit=6&amp;skip=</c> (Define.ts:1227,
/// docs/HOP-DONG-SLOT-LON.md §9).
/// </summary>
public static partial class LobbyEndpoints
{
    private static async Task<object> SlotHistoryAsync(HttpContext http, Session session, SlotHistoryStore slots)
    {
        if (MachineOf(http.Request.Query) is not { } machine)
        {
            return new Reply<SlotHistoryData>(0, new SlotHistoryData(0, []));
        }

        var (limit, skip) = SlotPage(http.Request.Query);
        var (items, count) = await slots.ReadHistoryAsync(session.PlayerId, machine.GameId, limit, skip, http.RequestAborted);
        return new Reply<SlotHistoryData>(0, new SlotHistoryData(count, [.. items.Select(spin => new SlotHistoryItem(
            spin.SpinId,
            spin.Stake,
            spin.Paid,
            spin.At.ToUnixTimeMilliseconds(),
            machine.HistorySymbols(spin.Symbols),
            spin.TotalBet,
            spin.NumLines,
            [.. spin.PaidLines.Select(line => new SlotPayoutLine(line))]))]));
    }

    private static async Task<object> SlotTopAsync(HttpContext http, SlotHistoryStore slots)
    {
        if (MachineOf(http.Request.Query) is not { } machine)
        {
            return new Reply<SlotTopData>(0, new SlotTopData(0, []));
        }

        var (limit, skip) = SlotPage(http.Request.Query);
        var (items, count) = await slots.ReadTopAsync(machine.GameId, limit, skip, http.RequestAborted);
        return new Reply<SlotTopData>(0, new SlotTopData(count, [.. items.Select(spin => new SlotTopItem(
            spin.Stake, spin.DisplayName, spin.Paid, spin.Description, spin.At.ToUnixTimeMilliseconds()))]));
    }

    /// <summary>
    /// A big slot's pops (TT/ASJackpotHistoryView.ts:70-98): the ranking's rows, newest first; the description text, for the client
    /// calls toString() on it (TT/ASJackpotHistoryItemView.ts:41).
    /// </summary>
    private static async Task<object> SlotPopsAsync(HttpContext http, SlotHistoryStore slots)
    {
        if (MachineOf(http.Request.Query) is not { } machine)
        {
            return new Reply<SlotTopData>(0, new SlotTopData(0, []));
        }

        var (limit, skip) = SlotPage(http.Request.Query);
        var (items, count) = await slots.ReadPopsAsync(machine.GameId, limit, skip, http.RequestAborted);
        return new Reply<SlotTopData>(0, new SlotTopData(count, [.. items.Select(spin => new SlotTopItem(
            spin.Stake, spin.DisplayName, spin.Paid, spin.Description, spin.At.ToUnixTimeMilliseconds()))]));
    }

    private static ISlotMachine? MachineOf(IQueryCollection query) =>
        short.TryParse(query["gameId"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var game) ? SlotMachines.Of(game) : null;

    /// <summary>The client's page is 6 and its skip a multiple of 6 (MiniPokerBetHistoryView.ts:82); anything else is held to what the page can bear.</summary>
    private static (int Limit, int Skip) SlotPage(IQueryCollection query) => (
        int.TryParse(query["limit"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var limit) ? Math.Clamp(limit, 1, 10) : 6,
        int.TryParse(query["skip"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var skip) ? Math.Clamp(skip, 0, 1_000_000) : 0);

    private sealed record SlotHistoryData(
        [property: JsonPropertyName("count")] long Count,
        [property: JsonPropertyName("items")] IReadOnlyList<SlotHistoryItem> Items);

    private sealed record SlotHistoryItem(
        [property: JsonPropertyName("sessionId")] long SessionId,
        [property: JsonPropertyName("betting")] long Betting,
        [property: JsonPropertyName("money")] long Money,
        [property: JsonPropertyName("createdTime")] long CreatedTime,
        [property: JsonPropertyName("symbols")] IReadOnlyList<short> Symbols,
        [property: JsonPropertyName("totalBet")] long TotalBet,
        [property: JsonPropertyName("numLines")] int NumLines,
        [property: JsonPropertyName("payoutLines")] IReadOnlyList<SlotPayoutLine> PayoutLines);

    private sealed record SlotPayoutLine([property: JsonPropertyName("id")] short Id);

    private sealed record SlotTopData(
        [property: JsonPropertyName("count")] long Count,
        [property: JsonPropertyName("items")] IReadOnlyList<SlotTopItem> Items);

    private sealed record SlotTopItem(
        [property: JsonPropertyName("betting")] long Betting,
        [property: JsonPropertyName("displayName")] string DisplayName,
        [property: JsonPropertyName("money")] long Money,
        [property: JsonPropertyName("description")] string Description,
        [property: JsonPropertyName("createdTime")] long CreatedTime);
}
