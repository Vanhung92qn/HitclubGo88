using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Xeng;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Xeng;
using Platform.Protocol.Xeng;

namespace Platform.GameHost.Games.Xeng;

/// <summary>
/// Xèng's REST calls under the cc30 prefix (<see cref="Cc30Rest"/>, docs/HOP-DONG-XENG.md §8, docs/THIET-KE-XENG.md §4.8): its player history on the path
/// every cc30 bundle shares (<see cref="XengHistory"/>, by gameId), its top winners and its table's players. The client has no statistics popup and no
/// jackpot history. The bodies are <see cref="XengRestBodies"/>'; answered as <see cref="Cc30Rest"/> answers (401 / 503 without a body).
/// </summary>
internal static class XengRest
{
    public const string TopWinnersPath = Cc30Rest.Prefix + XengWire.TopWinnersPath;

    public const string TablePlayersPath = Cc30Rest.Prefix + XengWire.TablePlayersPath;

    /// <summary>The most rounds or players one answer holds: the most the client asks for (PopupTopWiner3985.ts size 100).</summary>
    public const int PageLimit = 100;

    /// <summary>The page the players list asks: 8 a page and the 7 seats (BTPopupListUser.ts:151-168). What an empty body gets.</summary>
    public const int PlayersPageSize = 15;

    /// <summary>The most bytes of a page's body read: the client's is about thirty.</summary>
    private const int PageBodyLimit = 256;

    /// <summary>Xèng's history reads: the history store comes with the game (<see cref="XengHosting.AddXeng"/>).</summary>
    public static IServiceCollection AddXengRest(this IServiceCollection services) =>
        services.AddSingleton<XengVirtualTop>().AddSingleton<ICc30History, XengHistory>();

    public static WebApplication MapXengRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var rest = new Rest(
            app.Services.GetRequiredService<Cc30RestServices>(),
            app.Services.GetRequiredService<XengHistoryStore>(),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>(),
            app.Services.GetRequiredService<XengRoom>(),
            // The virtual top: with the virtual table on; its own switch — the bot settings' TopOn, or the option — at each answer
            // (XengVirtualTop.Shows: the compose line may be gone, the admin's switch rules).
            app.Services.GetRequiredService<XengBotOptions>() is { Enabled: true }
                ? app.Services.GetRequiredService<XengVirtualTop>()
                : null);

        // The answers are built outside the route handlers: the ASP0016 analyzer reads a Task<object> returned by a lambda nested in a handler as the
        // handler's own (as LobbyEndpoints).
        app.MapGet(TopWinnersPath, (HttpContext http) => TopWinnersAsync(http, rest));
        app.MapPost(TablePlayersPath, (HttpContext http) => TablePlayersAsync(http, rest));
        return app;
    }

    /// <summary>
    /// The day's top winners (PopupTopWiner3985.ts:44-126; params size 100): the net winnings of today's business day, above 0 only, best first — as Roulette's:
    /// with the virtual top on (<see cref="XengBotOptions.VirtualTopEnabled"/>), ranked by amount among its racers (<see cref="XengVirtualTop"/>), each real winner
    /// with its own amount.
    /// </summary>
    private static Task TopWinnersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var count = Cc30Rest.Parameter(http.Request, "size", PageLimit, 1, PageLimit);
        var now = rest.Time.GetUtcNow();
        var day = rest.Calendar.BusinessDayOf(now);
        IEnumerable<XengDayWinner> winners = await rest.Database.BoundedAsync(
            ct => rest.History.ReadTopWinnersAsync(rest.Calendar.StartOf(day), rest.Calendar.StartOf(day.AddDays(1)), count, ct),
            cancellationToken);
        if (rest.Top is { } top && top.Shows())
        {
            winners = winners.Concat(await top.StandingsAsync(now, cancellationToken))
                .OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId).Take(count);
        }

        return XengRestBodies.TopWinners([.. winners.Select(winner => new XengWinner(winner.DisplayName, winner.Net, Cc30Rest.AvatarOf(winner.PlayerId)))]);
    });

    /// <summary>The table's players list, a page of it (BTPopupListUser.ts:151-168): everybody at the table, the richest first.</summary>
    private static Task TablePlayersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var (page, size) = await PageAskedAsync(http.Request, cancellationToken);
        var everybody = rest.Room.Everybody();
        var pages = Math.Max(1, (everybody.Count + size - 1) / size);
        return XengRestBodies.TablePlayers(page, pages, everybody.Skip((page - 1) * size).Take(size));
    });

    /// <summary>
    /// The page a players list asks for: the JSON body {currPage, pageSize}. A few bytes: a body longer than <see cref="PageBodyLimit"/> is not the client's and is
    /// not read through; anything missing or not a whole number is the first page, of <see cref="PlayersPageSize"/>.
    /// </summary>
    private static async Task<(int Page, int Size)> PageAskedAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var buffer = new byte[PageBodyLimit];
        var read = 0;
        while (read < buffer.Length && await request.Body.ReadAsync(buffer.AsMemory(read), cancellationToken) is var count and > 0)
        {
            read += count;
        }

        JsonNode? body = null;
        if (read < buffer.Length)
        {
            try
            {
                body = JsonNode.Parse(buffer.AsSpan(0, read));
            }
            catch (JsonException)
            {
                // Not JSON: the first page.
            }
        }

        return (
            body?["currPage"] is JsonValue page && page.TryGetValue<long>(out var wholePage) ? (int)Math.Clamp(wholePage, 1, 1_000_000) : 1,
            body?["pageSize"] is JsonValue size && size.TryGetValue<long>(out var wholeSize) ? (int)Math.Clamp(wholeSize, 1, PageLimit) : PlayersPageSize);
    }

    /// <summary>What the calls are answered from.</summary>
    private sealed record Rest(Cc30RestServices Common, XengHistoryStore History, BusinessCalendar Calendar, TimeProvider Time, XengRoom Room, XengVirtualTop? Top)
    {
        public DatabaseWork Database => Common.Database;
    }
}

/// <summary>Xèng's history popup on the paths every cc30 bundle shares (<see cref="ICc30History"/>, gameId ktrng_3985).</summary>
internal sealed class XengHistory(XengHistoryStore store, DatabaseWork database) : ICc30History
{
    public string GameId => XengWire.HistoryGameId;

    /// <summary>
    /// <c>history/getLastResult</c>: declared by the client and asked by nothing in the bundle (docs/HOP-DONG-XENG.md §8): answered with no result, as an id no
    /// game serves is.
    /// </summary>
    public Task<object> LastResultsAsync(HttpRequest request, Session player, CancellationToken cancellationToken) =>
        Task.FromResult<object>(new JsonObject { ["data"] = new JsonObject { ["resultList"] = new JsonArray() } });

    /// <summary>
    /// PopupHistory3985.ts:82-244: params gameId, size 1, curPage; one settled round a page with the player's gates, the lit cells' kinds and the score. An open
    /// round has no result, a voided one none to show.
    /// </summary>
    public async Task<object> UserHistoryAsync(HttpRequest request, Session player, CancellationToken cancellationToken)
    {
        var size = Cc30Rest.Parameter(request, "size", 1, 1, XengRest.PageLimit);
        var page = Cc30Rest.Parameter(request, "curPage", 1, 1, XengHistoryStore.MaxPlayerRounds);
        var history = await database.BoundedAsync(ct => store.ReadPlayerHistoryAsync(player.PlayerId, (page - 1) * size, size, ct), cancellationToken);
        return XengRestBodies.UserHistory(
            [.. history.Rounds.Select(round => new XengHistoryRound(
                round.Gn,
                round.OpensAt.ToUnixTimeMilliseconds(),
                round.Result.Score,
                [.. round.Result.Kinds.Select(kind => (int)kind)],
                [.. round.Gates.Select(gate => new XengGateWin(gate.GateId, gate.Stake, gate.Returned))]))],
            page,
            (history.Total + size - 1) / size);
    }
}
