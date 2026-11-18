using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Keno;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Keno;
using Platform.Protocol.Keno;

namespace Platform.GameHost.Games.Keno;

/// <summary>
/// Keno's REST calls under the cc30 prefix (<see cref="Cc30Rest"/>, docs/HOP-DONG-KENO.md §7, docs/THIET-KE-KENO.md §4.9): its statistics and its
/// jackpot history on the two paths Roulette's popups call too (<see cref="Cc30SharedRoutes"/>, by its id), its player history on the path every cc30
/// bundle shares (<see cref="KenoHistory"/>, by gameId), its top winners, its table's players and the player's saved sets of numbers. The bodies are
/// <see cref="KenoRestBodies"/>'; answered as <see cref="Cc30Rest"/> answers (401 / 503 without a body).
/// </summary>
internal static class KenoRest
{
    public const string TopWinnersPath = Cc30Rest.Prefix + KenoWire.TopWinnersPath;

    public const string TablePlayersPath = Cc30Rest.Prefix + KenoWire.TablePlayersPath;

    public const string SavedNumbersPath = Cc30Rest.Prefix + KenoWire.SavedNumbersPath;

    /// <summary>The rounds of the statistics' road (the client asks latestSize=100, PopupAnalytic3995.ts:342).</summary>
    public const int LatestRounds = 100;

    /// <summary>The most rounds or players one answer holds: the most the client asks for (size 100).</summary>
    public const int PageLimit = 100;

    /// <summary>The page the players list asks: MAX_PLAYER_PER_PAGE 8 + MAX_SEAT 7 (docs/HOP-DONG-KENO.md §7.6). What an empty body gets.</summary>
    public const int PlayersPageSize = 15;

    /// <summary>The saved sets the client has room for (PopupSaveTicket3995.ts: twenty buttons).</summary>
    public const int SavedSets = 20;

    /// <summary>The most bytes of a page's body read: the client's is about thirty.</summary>
    private const int PageBodyLimit = 256;

    /// <summary>Keno's history reads and its virtual top: the history store comes with the game (<see cref="KenoHosting.AddKeno"/>).</summary>
    public static IServiceCollection AddKenoRest(this IServiceCollection services) =>
        services.AddSingleton<KenoVirtualTop>().AddSingleton<ICc30History, KenoHistory>();

    public static WebApplication MapKenoRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = new Rest(
            app.Services.GetRequiredService<Cc30RestServices>(),
            app.Services.GetRequiredService<IKenoRoundStore>(),
            app.Services.GetRequiredService<KenoHistoryStore>(),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>(),
            app.Services.GetRequiredService<KenoRoom>(),
            app.Services.GetRequiredService<KenoJackpot>(),
            // The virtual top: with the virtual table on; its own switch — the bot settings' TopOn, or the option — at each answer
            // (KenoVirtualTop.Shows: the compose line may be gone, the admin's switch rules).
            app.Services.GetRequiredService<KenoBotOptions>() is { Enabled: true }
                ? app.Services.GetRequiredService<KenoVirtualTop>()
                : null);

        var shared = app.Services.GetRequiredService<Cc30SharedRoutes>();
        shared.Statistics(KenoWire.HistoryGameId, http => StatisticAsync(http, rest));
        shared.JackpotHistory(KenoWire.HistoryGameId, http => JackpotHistoryAsync(http, rest));
        // The answers are built outside the route handlers: the ASP0016 analyzer reads a Task<object> returned by a lambda nested in a handler as
        // the handler's own (as LobbyEndpoints).
        app.MapGet(TopWinnersPath, (HttpContext http) => TopWinnersAsync(http, rest));
        app.MapPost(TablePlayersPath, (HttpContext http) => TablePlayersAsync(http, rest));
        app.MapPost(SavedNumbersPath, (HttpContext http) => SavedNumbersAsync(http, rest));
        return app;
    }

    /// <summary>
    /// The statistics popup (PopupAnalytic3995.ts:332-600): three blocks, the road and the newest round, from the settled rounds alone — nothing in it
    /// is a player's, so a token it comes with is not read (docs/THIET-KE-KENO.md §4.9). A round not yet settled is never among them.
    /// </summary>
    private static Task StatisticAsync(HttpContext http, Rest rest) => Cc30Rest.RespondAsync(http, rest.Common, async cancellationToken =>
    {
        var rounds = await rest.Database.BoundedAsync(ct => rest.History.ReadSettledRoundsAsync(RoundStatistics.Sizes.Max(), ct), cancellationToken);
        if (rounds.Count == 0)
        {
            return KenoRestBodies.NoStatistic();
        }

        List<Draw> draws = [.. rounds.Select(round => round.Balls)];
        var blocks = RoundStatistics.Sizes.Select(size => RoundStatistics.Of(draws, size)).Select(block => new KenoStatisticBlock(
            rounds[0].Gn,
            block.Latest is { } latest ? [.. latest.Rising] : [],
            block.Hot,
            block.Cold,
            block.Ranks,
            block.Gates.ToDictionary(gate => (int)gate.Key, gate => new KenoGateShare((int)gate.Key, gate.Value.Percent, gate.Value.Count))));
        return KenoRestBodies.Statistic(
            rounds[0].Gn,
            [.. draws.Take(LatestRounds).Select(draw => new KenoRoadCell(Gates.TaiXiuCode(draw), draw.Total % 2 == 0 ? (int)GateKind.Even : (int)GateKind.Odd))],
            [.. blocks]);
    });

    /// <summary>
    /// The jackpot history popup (PopupHistoryJP3995.ts:164-282; params serviceId, from, size 4, type GRAND-MAJOR): the game's pops, both tiers, newest
    /// first, from <c>from</c>, four a page — the caller's own share marked (<c>isCU</c>). None while the jackpots do not run (docs/THIET-KE-KENO.md §4.15).
    /// </summary>
    private static Task JackpotHistoryAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (session, cancellationToken) =>
    {
        var from = Cc30Rest.Parameter(http.Request, "from", 0, 0, int.MaxValue - KenoWire.JackpotHistoryPage);
        var size = Cc30Rest.Parameter(http.Request, "size", KenoWire.JackpotHistoryPage, 1, KenoWire.JackpotHistoryPage);
        var (rows, count) = await rest.Jackpot.HistoryAsync(from, size, cancellationToken);
        return (object)(rows.Count == 0 && count == 0 ? KenoRestBodies.NoJackpotHistory() : KenoRestBodies.JackpotHistory(count, rows, session.PlayerId));
    });

    /// <summary>
    /// The day's top winners (params size 100): the net winnings of today's business day, above 0 only, best first — as Roulette's: with the virtual
    /// top on (<see cref="KenoBotOptions.VirtualTopEnabled"/>), ranked by amount among its racers (<see cref="KenoVirtualTop"/>), each real winner
    /// with its own amount.
    /// </summary>
    private static Task TopWinnersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var count = Cc30Rest.Parameter(http.Request, "size", PageLimit, 1, PageLimit);
        var now = rest.Time.GetUtcNow();
        var day = rest.Calendar.BusinessDayOf(now);
        IEnumerable<KenoDayWinner> winners = await rest.Database.BoundedAsync(
            ct => rest.History.ReadTopWinnersAsync(rest.Calendar.StartOf(day), rest.Calendar.StartOf(day.AddDays(1)), count, ct),
            cancellationToken);
        if (rest.Top is { } top && top.Shows())
        {
            winners = winners.Concat(await top.StandingsAsync(now, cancellationToken))
                .OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId).Take(count);
        }

        return KenoRestBodies.TopWinners([.. winners.Select(winner => new KenoWinner(winner.DisplayName, winner.Net, Cc30Rest.AvatarOf(winner.PlayerId)))]);
    });

    /// <summary>The table's players list, a page of it ({currPage, pageSize:15}, no tableId): everybody at the table, the richest first.</summary>
    private static Task TablePlayersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var (page, size) = await PageAskedAsync(http.Request, cancellationToken);
        var everybody = rest.Room.Everybody();
        var pages = Math.Max(1, (everybody.Count + size - 1) / size);
        return KenoRestBodies.TablePlayers(page, pages, everybody.Skip((page - 1) * size).Take(size));
    });

    /// <summary>
    /// The player's saved sets (GameState3995.ts:264-286; body {}, token): the newest twenty, OLDEST first — the client reverses them —, each with
    /// its numbers that are in the last settled result (<c>matchNum</c>, docs/THIET-KE-KENO.md §4.9).
    /// </summary>
    private static Task SavedNumbersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (session, cancellationToken) =>
    {
        var sets = await rest.Database.BoundedAsync(ct => rest.Rounds.ReadSavedSetsAsync(session.PlayerId, SavedSets, ct), cancellationToken);
        var last = await rest.Database.BoundedAsync(ct => rest.Rounds.ReadResultsAsync(1, ct), cancellationToken);
        var drawn = last.Count > 0 ? last[0] : null;
        return KenoRestBodies.SavedNumbers([.. sets.Reverse().Select(numbers => new KenoSavedSet(numbers, drawn is null ? [] : [.. numbers.Where(drawn.Contains)]))]);
    });

    /// <summary>
    /// The page a players list asks for: the JSON body {currPage, pageSize}. A few bytes: a body longer than <see cref="PageBodyLimit"/> is not the
    /// client's and is not read through; anything missing or not a whole number is the first page, of <see cref="PlayersPageSize"/>.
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
        Cc30RestServices Common, IKenoRoundStore Rounds, KenoHistoryStore History, BusinessCalendar Calendar, TimeProvider Time, KenoRoom Room, KenoJackpot Jackpot, KenoVirtualTop? Top)
    {
        public DatabaseWork Database => Common.Database;
    }
}

/// <summary>Keno's history popup on the path every cc30 bundle shares (<see cref="ICc30History"/>, gameId ktrng_3995).</summary>
internal sealed class KenoHistory(KenoHistoryStore store, DatabaseWork database) : ICc30History
{
    public string GameId => KenoWire.HistoryGameId;

    /// <summary><c>history/getLastResult</c>: Keno asks it from no popup (docs/HOP-DONG-KENO.md §7.8): answered with no result.</summary>
    public Task<object> LastResultsAsync(HttpRequest request, Session player, CancellationToken cancellationToken) =>
        Task.FromResult<object>(new JsonObject { ["data"] = new JsonObject { ["resultList"] = new JsonArray() } });

    /// <summary>
    /// PopupHistory3995.ts:290-530: params gameId, size 1, curPage; one settled round a page with the player's side gates, tickets and the balls.
    /// An open round has no result, a voided one none to show.
    /// </summary>
    public async Task<object> UserHistoryAsync(HttpRequest request, Session player, CancellationToken cancellationToken)
    {
        var size = Cc30Rest.Parameter(request, "size", 1, 1, KenoRest.PageLimit);
        var page = Cc30Rest.Parameter(request, "curPage", 1, 1, KenoHistoryStore.MaxPlayerRounds);
        var history = await database.BoundedAsync(ct => store.ReadPlayerHistoryAsync(player.PlayerId, (page - 1) * size, size, ct), cancellationToken);
        return KenoRestBodies.UserHistory(
            [.. history.Rounds.Select(round => new KenoHistoryRound(
                round.Gn,
                round.OpensAt.ToUnixTimeMilliseconds(),
                round.Balls.Rising,
                round.Balls.Total,
                Gates.ResultTypes(round.Balls),
                [.. round.Bets.GroupBy(bet => bet.GateId).OrderBy(gate => gate.Key)
                    .Select(gate => new KenoHistoryGate(Gates.ResultName(Gates.Of(gate.Key)), gate.Sum(bet => bet.Amount), gate.Sum(bet => bet.Returned)))],
                [.. round.Tickets.Select(ticket => new KenoHistoryTicket(ticket.Ticket.Numbers, ticket.Ticket.Amount, ticket.Returned))]))],
            page,
            (history.Total + size - 1) / size);
    }
}
