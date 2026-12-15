using System.Globalization;
using System.Text.Json.Serialization;
using Games.BanCa;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// Bắn Cá's jackpot history, at the path and with the request of the version the host serves (<see cref="IBanCaWire.JackpotHistoryPath"/>,
/// <see cref="IBanCaWire.JackpotAsk"/>, step B4.5). Thiềm Thừ (docs/HOP-DONG-BAN-CA.md §13): <c>GET {API_URL}jackpothistory/fish/v2?serviceId=ktf_1993
/// &amp;from&amp;size=5&amp;roomType=3|4&amp;betIDs=…&amp;c=VND</c> (F/r010/PopupJackpotHistory1993.ts:71-111; CC/r051/gfBaseHistory.ts:136-187), asked
/// twice when the popup opens. Hải Thần (docs/cong/go88/HOP-DONG-BAN-CA.md §7): <c>GET jackpothistory/fish?serviceId=ktf_1999&amp;from&amp;size=4
/// &amp;type=GRAND-MAJOR-FORTUNE&amp;betIds=…&amp;c=VND</c>, no room named. No Authorization — the history is the room's, shown to anyone. Plain
/// JSON, the names as the bundles read them: <c>{data:[{time, dn, betAmt, jpAmt}], total}</c>, each row with <c>jpType</c> too where the
/// version types it; <c>time</c> epoch milliseconds, <c>dn</c> a string (the 1999 cell trims it, G/T249/utils.js:728-734). A database that
/// cannot answer: 503 without a body (the client keeps its empty page). While the room's virtual pops are on (docs/THIET-KE-BAN-CA.md §12.3),
/// they are among the real ones, by time.
/// </summary>
internal static class BanCaRest
{
    /// <summary>The longest page answered: the popup asks 5.</summary>
    private const int MostSize = 50;

    /// <summary>The furthest a page may start: pops are few — a compaction keeps them (game.banca_pop_kept, V509) — far fewer than this.</summary>
    private const int MostFrom = 100_000;

    /// <summary>
    /// The room's pops the request asks (<see cref="IBanCaWire.JackpotAsk"/>), newest first, of the bullet levels it names (none named:
    /// every one), its virtual ones among them, from <c>from</c>, <c>size</c> of them. A room without a jackpot, or a page past the end: an
    /// empty page.
    /// </summary>
    public static async Task JackpotsAsync(HttpContext http, BanCaServices services, BanCaVirtualHistory virtualHistory, BanCaVersion version)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(virtualHistory);
        ArgumentNullException.ThrowIfNull(version);
        var query = http.Request.Query;
        if (services.Wire.JackpotAsk(query) is not { } ask)
        {
            await http.Response.WriteAsJsonAsync(new JackpotPage(0, []), http.RequestAborted);
            return;
        }

        var (room, bets, causes) = ((short)ask.Room, ask.Bets, ask.Causes);
        var from = Bounded(query["from"].ToString(), 0, 0, MostFrom);
        var size = Bounded(query["size"].ToString(), 5, 1, MostSize);
        try
        {
            var page = await services.Database.BoundedAsync(
                async ct =>
                {
                    // The virtual pops (§12.3): the room's; asked by cause, each jackpot's that is asked (step P4d).
                    var invented = await InventedAsync(virtualHistory, ask, version.GameId, ct).ConfigureAwait(false);
                    Task<BanCaPopPage> RealAsync(int first, int count) => causes is null
                        ? services.Store.ReadPopPageAsync(version.GameId, room, bets, first, count, ct)
                        : services.Store.ReadPopPageAsync(version.GameId, [.. causes.Keys], bets, first, count, ct);
                    return invented.Count == 0
                        ? await RealAsync(from, size).ConfigureAwait(false)
                        : Merge(await RealAsync(0, checked(from + size)).ConfigureAwait(false), invented, from, size);
                },
                http.RequestAborted);
            await http.Response.WriteAsJsonAsync(
                new JackpotPage(page.Total, [.. page.Lines.Select(line => new JackpotRow(line.At.ToUnixTimeMilliseconds(), line.DisplayName, line.Bet, line.Amount, TypeOf(ask, line)))]),
                http.RequestAborted);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !http.RequestAborted.IsCancellationRequested)
        {
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
    }

    /// <summary>
    /// The virtual pops a request shows, of the bullet levels it names: the room's (<see cref="BanCaJackpotAsk.Room"/>, asked by room); asked
    /// by cause, those of each jackpot asked — the dragon's (its room's one), the golden and the silver god's (the gods' room, by pot).
    /// </summary>
    private static async Task<IReadOnlyList<BanCaPopLine>> InventedAsync(BanCaVirtualHistory history, BanCaJackpotAsk ask, short gameId, CancellationToken ct)
    {
        if (ask.Causes is not { } causes)
        {
            return Filtered(await history.ShownAsync(ask.Room, BanCaPot.Room, ct).ConfigureAwait(false), ask.Bets);
        }

        var rules = BanCaRules.Of(gameId);
        var lines = new List<BanCaPopLine>();
        foreach (var cause in causes.Keys)
        {
            (RoomBoss Boss, BanCaPot Pot)? jackpot = cause switch
            {
                BanCaPopCause.DragonBall => (RoomBoss.Dragon, BanCaPot.Room),
                BanCaPopCause.GoldenGod => (RoomBoss.Gods, BanCaPot.Golden),
                BanCaPopCause.SilverGod => (RoomBoss.Gods, BanCaPot.Silver),
                _ => null,
            };
            if (jackpot is { } asked && rules.RoomOf(asked.Boss) is { } room)
            {
                lines.AddRange(Filtered(await history.ShownAsync(room, asked.Pot, ct).ConfigureAwait(false), ask.Bets));
            }
        }

        return lines;
    }

    /// <summary>The type a row carries: its pop's jackpot's, asked by cause; else the request's (a virtual pop: the room's).</summary>
    private static string? TypeOf(BanCaJackpotAsk ask, BanCaPopLine line) =>
        line.Cause is { } cause && ask.Causes is { } causes && causes.TryGetValue(cause, out var type) ? type : ask.Type;

    /// <summary>
    /// A page of the history from the real pops' first <paramref name="from"/> + <paramref name="size"/> (newest first, with the number of
    /// them all) and the virtual ones (newest first): both by time, the page cut from them, the total both counts.
    /// </summary>
    internal static BanCaPopPage Merge(BanCaPopPage real, IReadOnlyList<BanCaPopLine> invented, int from, int size)
    {
        ArgumentNullException.ThrowIfNull(real);
        ArgumentNullException.ThrowIfNull(invented);
        var lines = real.Lines.Concat(invented).OrderByDescending(line => line.At).Skip(from).Take(size).ToList();
        return new BanCaPopPage(real.Total + invented.Count, lines);
    }

    /// <summary>The bullet levels a request names, dash-separated (the lobby's <c>bc</c>): each a positive whole number, once.</summary>
    internal static long[] Levels(string text) =>
        [.. text.Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Select(level => long.TryParse(level, NumberStyles.None, CultureInfo.InvariantCulture, out var bet) ? bet : -1)
            .Where(bet => bet > 0)
            .Distinct()];

    /// <summary>The virtual pops of the levels <paramref name="bets"/> names (none named: every one), as the real ones are filtered.</summary>
    internal static IReadOnlyList<BanCaPopLine> Filtered(IReadOnlyList<BanCaPopLine> invented, IReadOnlyCollection<long> bets) =>
        bets.Count == 0 ? invented : [.. invented.Where(line => bets.Contains(line.Bet))];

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
        [property: JsonPropertyName("jpAmt")] long JackpotAmount,
        [property: JsonPropertyName("jpType"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? JackpotType);
}

/// <summary>
/// A jackpot history request as the version's bundle wrote it (<see cref="IBanCaWire.JackpotAsk"/>): the room, the bullet levels it names
/// (none: every one), and the type each row carries (<c>jpType</c>), or null: none — Thiềm Thừ's rows have none.
/// </summary>
internal sealed record BanCaJackpotAsk(RoomKind Room, IReadOnlyList<long> Bets, string? Type)
{
    /// <summary>
    /// The jackpots asked by their pops' cause, any room's, each with the type its rows carry (Hải Thần, HĐ-B §7) — the room's virtual pops
    /// only with the dragon's; null: <see cref="Room"/>'s pops, typed <see cref="Type"/>.
    /// </summary>
    public IReadOnlyDictionary<BanCaPopCause, string>? Causes { get; init; }
}
