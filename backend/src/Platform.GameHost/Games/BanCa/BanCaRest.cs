using System.Globalization;
using System.Text.Json.Serialization;
using Games.BanCa;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// Bắn Cá's jackpot history (docs/HOP-DONG-BAN-CA.md §13): <c>GET {API_URL}jackpothistory/fish/v2?serviceId=ktf_1993&amp;from&amp;size=5
/// &amp;roomType=3|4&amp;betIDs=…&amp;c=VND</c> (F/r010/PopupJackpotHistory1993.ts:71-111; CC/r051/gfBaseHistory.ts:136-187). The client sends no
/// Authorization — the history is the room's, shown to anyone — and asks twice when the popup opens. Plain JSON, the names as it reads
/// them: <c>{data:[{time, dn, betAmt, jpAmt}], total}</c>, <c>time</c> epoch milliseconds. A database that cannot answer: 503 without a
/// body (the client keeps its empty page).
/// </summary>
internal static class BanCaRest
{
    public const string JackpotHistoryPath = Cc30Rest.Prefix + "jackpothistory/fish/v2";

    /// <summary>The longest page answered: the popup asks 5.</summary>
    private const int MostSize = 50;

    /// <summary>The furthest a page may start: past what a compaction keeps (30 days) there is nothing anyway.</summary>
    private const int MostFrom = 100_000;

    /// <summary>
    /// <c>?roomType&amp;betIDs&amp;from&amp;size</c>: the room's pops, newest first, of the bullet levels <c>betIDs</c> names (dash-separated,
    /// the lobby's <c>bc</c>; none named: every one). A room without a jackpot, or a page past the end: an empty page.
    /// </summary>
    public static async Task JackpotsAsync(HttpContext http, BanCaServices services)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(services);
        var query = http.Request.Query;
        if (!int.TryParse(query["roomType"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var room) || room is not ((int)RoomKind.Dragon or (int)RoomKind.Frog))
        {
            await http.Response.WriteAsJsonAsync(new JackpotPage(0, []), http.RequestAborted);
            return;
        }

        var from = Bounded(query["from"].ToString(), 0, 0, MostFrom);
        var size = Bounded(query["size"].ToString(), 5, 1, MostSize);
        var bets = query["betIDs"].ToString()
            .Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Select(text => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var bet) ? bet : -1)
            .Where(bet => bet > 0)
            .Distinct()
            .ToArray();
        try
        {
            var page = await services.Database.BoundedAsync(ct => services.Store.ReadPopPageAsync((short)room, bets, from, size, ct), http.RequestAborted);
            await http.Response.WriteAsJsonAsync(
                new JackpotPage(page.Total, [.. page.Lines.Select(line => new JackpotRow(line.At.ToUnixTimeMilliseconds(), line.DisplayName, line.Bet, line.Amount))]),
                http.RequestAborted);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !http.RequestAborted.IsCancellationRequested)
        {
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
    }

    private static int Bounded(string text, int fallback, int least, int most) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? Math.Clamp(value, least, most) : fallback;

    // The answer's shapes: every name as the client reads it, written out (CLAUDE.md §2).
    private sealed record JackpotPage(
        [property: JsonPropertyName("total")] long Total,
        [property: JsonPropertyName("data")] IReadOnlyList<JackpotRow> Data);

    private sealed record JackpotRow(
        [property: JsonPropertyName("time")] long Time,
        [property: JsonPropertyName("dn")] string DisplayName,
        [property: JsonPropertyName("betAmt")] long BetAmount,
        [property: JsonPropertyName("jpAmt")] long JackpotAmount);
}
