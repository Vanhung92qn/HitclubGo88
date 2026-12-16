using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Roulette;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Roulette;
using Platform.Protocol.Roulette;

namespace Platform.GameHost.Games.Roulette;

/// <summary>
/// Roulette 3D's REST calls under the cc30 prefix (<see cref="Cc30Rest"/>, docs/HOP-DONG-ROULETTE.md §7, docs/THIET-KE-ROULETTE.md §4.9): its statistics
/// — 🔴 asked WITHOUT a token (PopupAnalytic3959.ts:135-155 does not include one), so answered to anybody, with the results of rounds only —, its player
/// history on the path every cc30 bundle shares (<see cref="RouletteHistory"/>, by gameId), its top winners and its table's players. The bodies are
/// <see cref="RouletteRestBodies"/>'; answered as <see cref="Cc30Rest"/> answers (401 / 503 without a body).
/// </summary>
internal static class RouletteRest
{
    public const string StatisticPath = Cc30Rest.Prefix + RouletteWire.StatisticPath;

    public const string TopWinnersPath = Cc30Rest.Prefix + RouletteWire.TopWinnersPath;

    public const string TablePlayersPath = Cc30Rest.Prefix + RouletteWire.TablePlayersPath;

    public const string JackpotHistoryPath = Cc30Rest.Prefix + RouletteWire.JackpotHistoryPath;

    /// <summary>The rounds of the road the statistics list (the client asks latestSize=100, PopupAnalytic3959.ts:135-155).</summary>
    public const int LatestRounds = 100;

    /// <summary>The most rounds or players one answer holds: the most the client asks for (BTPopupTopWinner.ts size 100).</summary>
    public const int PageLimit = 100;

    /// <summary>The page the players list asks: MAX_PLAYER_PER_PAGE 8 + MAX_SEAT 7 (PopupListUser3959.ts:126-135; Config3959.ts:79, 188). What an empty body gets.</summary>
    public const int PlayersPageSize = 15;

    /// <summary>The page of the jackpot's history the client asks (PopupJackpotHistory3959.ts:128-140).</summary>
    public const int JackpotPageSize = 5;

    /// <summary>The most bytes of a page's body read: the client's is about thirty.</summary>
    private const int PageBodyLimit = 256;

    /// <summary>Roulette's history reads, as Baccarat's: the history store comes with the game (<see cref="RouletteHosting.AddRoulette"/>).</summary>
    public static IServiceCollection AddRouletteRest(this IServiceCollection services) =>
        services.AddSingleton<RouletteVirtualTop>().AddSingleton<ICc30History, RouletteHistory>();

    public static WebApplication MapRouletteRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var rest = new Rest(
            app.Services.GetRequiredService<Cc30RestServices>(),
            app.Services.GetRequiredService<IRouletteRoundStore>(),
            app.Services.GetRequiredService<RouletteHistoryStore>(),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>(),
            app.Services.GetRequiredService<RouletteRoom>(),
            app.Services.GetRequiredService<RouletteJackpot>(),
            // The virtual top: with the virtual table on; its own switch — the bot settings' TopOn, or the option — at each answer
            // (RouletteVirtualTop.Shows: the compose line may be gone, the admin's switch rules).
            app.Services.GetRequiredService<RouletteBotOptions>() is { Enabled: true }
                ? app.Services.GetRequiredService<RouletteVirtualTop>()
                : null);

        // The answers are built outside the route handlers: the ASP0016 analyzer reads a Task<object> returned by a lambda
        // nested in a handler as the handler's own (as LobbyEndpoints).
        // The statistics and the jackpot history are on paths Keno's popups call too: mapped once, each game's by the id its popup sends
        // (Cc30SharedRoutes, docs/lich-su/THIET-KE-KENO.md §3.1b). The answers are the same as before.
        var shared = app.Services.GetRequiredService<Cc30SharedRoutes>();
        shared.Statistics(RouletteWire.HistoryGameId, http => StatisticAsync(http, rest));
        app.MapGet(TopWinnersPath, (HttpContext http) => TopWinnersAsync(http, rest));
        app.MapPost(TablePlayersPath, (HttpContext http) => TablePlayersAsync(http, rest));
        shared.JackpotHistory(RouletteWire.HistoryGameId, http => JackpotHistoryAsync(http, rest));
        return app;
    }

    /// <summary>
    /// The statistics popups (PopupAnalytic3959.ts, PopupAnalyticMini3959.ts): three blocks and the road, from any caller: nothing in it is a player's. A round not
    /// yet settled is never among them: its number is secret until phase 4, which begins with its settlement (<see cref="IRouletteRoundStore.ReadResultsAsync"/>).
    /// </summary>
    private static Task StatisticAsync(HttpContext http, Rest rest) => Cc30Rest.RespondAsync(http, rest.Common, async cancellationToken =>
    {
        var road = await rest.Database.BoundedAsync(ct => rest.Rounds.ReadRoadAsync(RoundStatistics.Sizes.Max(), ct), cancellationToken);
        List<int> numbers = [.. road.Select(row => row.Number)];
        return RouletteRestBodies.Statistic(
            numbers.Count == 0 ? [] : [.. RoundStatistics.Sizes.Select(size => RouletteNarration.Block(RoundStatistics.Of(numbers, size)))],
            [.. road.Take(LatestRounds).Select(RouletteNarration.Cell)]);
    });

    /// <summary>
    /// The day's top winners (BTPopupTopWinner.ts; params size 100): the net winnings of today's business day, above 0 only, best first — as Sicbo's: with the virtual top on
    /// (<see cref="RouletteBotOptions.VirtualTopEnabled"/>), ranked by amount among its racers (<see cref="RouletteVirtualTop"/>), each real winner with its own amount.
    /// </summary>
    private static Task TopWinnersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var count = Cc30Rest.Parameter(http.Request, "size", PageLimit, 1, PageLimit);
        var now = rest.Time.GetUtcNow();
        var day = rest.Calendar.BusinessDayOf(now);
        IEnumerable<RouletteDayWinner> winners = await rest.Database.BoundedAsync(
            ct => rest.History.ReadTopWinnersAsync(rest.Calendar.StartOf(day), rest.Calendar.StartOf(day.AddDays(1)), count, ct),
            cancellationToken);
        if (rest.Top is { } top && top.Shows())
        {
            winners = winners.Concat(await top.StandingsAsync(now, cancellationToken))
                .OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId).Take(count);
        }

        return RouletteRestBodies.TopWinners([.. winners.Select(winner => new RouletteWinner(winner.DisplayName, winner.Net, Cc30Rest.AvatarOf(winner.PlayerId)))]);
    });

    /// <summary>The jackpot's history popup (PopupJackpotHistory3959.ts:128-160; params from, size): its pops, newest first, none while the jackpot does not run.</summary>
    private static Task JackpotHistoryAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var size = Cc30Rest.Parameter(http.Request, "size", JackpotPageSize, 1, PageLimit);
        var from = Cc30Rest.Parameter(http.Request, "from", 0, 0, int.MaxValue);
        var (pops, count) = await rest.Jackpot.HistoryAsync(size, from, cancellationToken);
        return RouletteRestBodies.JackpotHistory(count, pops);
    });

    /// <summary>The table's players list, a page of it (BTGameState.ts:1744-1762; PopupListUser3959.ts:126-147): everybody at the table, the richest first.</summary>
    private static Task TablePlayersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var (page, size) = await PageAskedAsync(http.Request, cancellationToken);
        var everybody = rest.Room.Everybody();
        var pages = Math.Max(1, (everybody.Count + size - 1) / size);
        return RouletteRestBodies.TablePlayers(page, pages, everybody.Skip((page - 1) * size).Take(size));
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
    private sealed record Rest(
        Cc30RestServices Common, IRouletteRoundStore Rounds, RouletteHistoryStore History, BusinessCalendar Calendar, TimeProvider Time, RouletteRoom Room, RouletteJackpot Jackpot, RouletteVirtualTop? Top)
    {
        public DatabaseWork Database => Common.Database;
    }
}

/// <summary>Roulette's history popups on the paths every cc30 bundle shares (<see cref="ICc30History"/>, gameId ktrng_3959).</summary>
internal sealed class RouletteHistory(RouletteHistoryStore store, DatabaseWork database) : ICc30History
{
    public string GameId => RouletteWire.HistoryGameId;

    /// <summary>
    /// <c>history/getLastResult</c>: declared by the client and asked by no popup of the bundle (docs/HOP-DONG-ROULETTE.md §7): answered with no result, as an id no
    /// game serves is.
    /// </summary>
    public Task<object> LastResultsAsync(HttpRequest request, Session player, CancellationToken cancellationToken) =>
        Task.FromResult<object>(new JsonObject { ["data"] = new JsonObject { ["resultList"] = new JsonArray() } });

    /// <summary>
    /// PopupHistory3959.ts:175-202: params gameId, size 1, curPage; one settled round a page with the player's live gates and the number. An open round has no result, a
    /// voided one none to show, and a round whose every bet was cancelled no bet to show.
    /// </summary>
    public async Task<object> UserHistoryAsync(HttpRequest request, Session player, CancellationToken cancellationToken)
    {
        var size = Cc30Rest.Parameter(request, "size", 1, 1, RouletteRest.PageLimit);
        var page = Cc30Rest.Parameter(request, "curPage", 1, 1, RouletteHistoryStore.MaxPlayerRounds);
        var history = await database.BoundedAsync(ct => store.ReadPlayerHistoryAsync(player.PlayerId, (page - 1) * size, size, ct), cancellationToken);
        return RouletteRestBodies.UserHistory(
            [.. history.Rounds.Select(round => new RouletteHistoryRound(
                round.Gn,
                round.OpensAt.ToUnixTimeMilliseconds(),
                round.Number,
                [.. round.Gates.Select(gate => new RouletteGateWin(gate.GateId, gate.Stake, gate.Returned))]))],
            page,
            (history.Total + size - 1) / size);
    }
}
