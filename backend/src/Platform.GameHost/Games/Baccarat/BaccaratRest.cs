using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Protocol.Baccarat;

namespace Platform.GameHost.Games.Baccarat;

/// <summary>
/// One version's statistics on the family's shared path <c>history/getStatisticBaccarat</c>, found by the <c>gameId</c> its
/// popup sends ("ktrng_" + its service id). The path is one string for every version of Baccarat, so it is mapped ONCE —
/// by <see cref="BaccaratRest.MapBaccaratRest"/>, which every host maps — and the versions take their own turns here: two
/// routes of one path are an ambiguous match at the first request, not an error at startup.
/// </summary>
internal interface IBaccaratStatistics
{
    /// <summary>The <c>gameId</c> this version's statistics popup sends.</summary>
    string GameId { get; }

    /// <summary>Its answer: the rounds its own table has shown.</summary>
    Task<object> StatisticAsync(HttpRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Baccarat Kim Tài's REST calls under the cc30 prefix (<see cref="Cc30Rest"/>, docs/HOP-DONG-BACCARAT.md §8,
/// docs/THIET-KE-BACCARAT.md §4.7): its statistics — 🔴 asked WITHOUT a token (PopupAnalytic3971.ts:159-191 does not
/// include one), so answered to anybody, with the results of rounds only —, its player history on the path every cc30 bundle
/// shares (<see cref="BaccaratHistory"/>, by gameId), its top winners and its table's players. The bodies are
/// <see cref="BaccaratRestBodies"/>'; answered as <see cref="Cc30Rest"/> answers (401 / 503 without a body).
/// </summary>
internal static class BaccaratRest
{
    public const string StatisticPath = Cc30Rest.Prefix + BaccaratWire.StatisticPath;

    public const string TopWinnersPath = Cc30Rest.Prefix + BaccaratWire.TopWinnersPath;

    public const string TablePlayersPath = Cc30Rest.Prefix + BaccaratWire.TablePlayersPath;

    /// <summary>
    /// The rounds the statistics are drawn from, newest first: the big road shows its 29 last columns, the bead plate 90 rounds
    /// (Config3971.ts:262-289) — 200 fill both (docs/HOP-DONG-BACCARAT.md §8.1).
    /// </summary>
    public const int StatisticRounds = 200;

    /// <summary>The most rounds or players one answer holds: the most the client asks for (BTPopupTopWinner.ts:89 size 100).</summary>
    public const int PageLimit = 100;

    /// <summary>The page the players list asks first (PopupListUser3971.ts:78-81): 23 rows, then 16 more at each scroll.</summary>
    public const int PlayersPageSize = 23;

    /// <summary>The most bytes of a page's body read: the client's is about thirty.</summary>
    private const int PageBodyLimit = 256;

    /// <summary>
    /// Baccarat's history reads and its virtual top, as Sicbo's (<c>AddSicboRest</c>): the database, the clock and the business
    /// calendar; the history store and the crowd names' split come with the game (<see cref="BaccaratHosting.AddBaccarat"/>).
    /// </summary>
    public static IServiceCollection AddBaccaratRest(this IServiceCollection services) =>
        services
            .AddSingleton<BaccaratVirtualTop>()
            .AddSingleton<ICc30History, BaccaratHistory>()
            .AddSingleton<IBaccaratStatistics>(provider => new BaccaratStatistics(
                BaccaratWire.HistoryGameId,
                provider.GetRequiredService<BaccaratHistoryStore>(),
                provider.GetRequiredService<Cc30RestServices>().Database));

    public static WebApplication MapBaccaratRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var rest = new Rest(
            app.Services.GetRequiredService<Cc30RestServices>(),
            app.Services.GetRequiredService<BaccaratHistoryStore>(),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>(),
            app.Services.GetRequiredService<BaccaratRoom>(),
            // The virtual top: with the virtual table on; its own switch — the bot settings' TopOn, or the option — at each answer
            // (BaccaratVirtualTop.Shows: the compose line may be gone, the admin's switch rules).
            app.Services.GetRequiredService<BaccaratBotOptions>() is { Enabled: true }
                ? app.Services.GetRequiredService<BaccaratVirtualTop>()
                : null);

        // Every version of Baccarat shares this path: mapped once here, dispatched by the gameId the popup sends
        // (IBaccaratStatistics). A second MapGet of it would match ambiguously at the first request.
        var statistics = app.Services.GetServices<IBaccaratStatistics>().ToDictionary(one => one.GameId, StringComparer.Ordinal);

        // The answers are built outside the route handlers: the ASP0016 analyzer reads a Task<object> returned by a lambda
        // nested in a handler as the handler's own (as LobbyEndpoints).
        app.MapGet(StatisticPath, (HttpContext http) => StatisticAsync(http, rest, statistics));
        app.MapGet(TopWinnersPath, (HttpContext http) => TopWinnersAsync(http, rest));
        app.MapPost(TablePlayersPath, (HttpContext http) => TablePlayersAsync(http, rest));
        return app;
    }

    /// <summary>
    /// The statistics popup and its roads (PopupAnalytic3971.ts:246-331): the newest <see cref="StatisticRounds"/> rounds whose
    /// coup has been shown, from any caller — nothing in it is a player's. A round before its result phase is never among them
    /// (<see cref="BaccaratHistoryStore.ReadResultsAsync"/>).
    /// </summary>
    private static Task StatisticAsync(HttpContext http, Rest rest, Dictionary<string, IBaccaratStatistics> byGame) =>
        Cc30Rest.RespondAsync(http, rest.Common, async cancellationToken =>
            byGame.TryGetValue(http.Request.Query["gameId"].ToString(), out var version)
                ? await version.StatisticAsync(http.Request, cancellationToken)
                : BaccaratRestBodies.Statistic([]));

    /// <summary>
    /// The day's top winners (BTPopupTopWinner.ts:87-99, 136-157; params size 100, c): the net winnings of today's business
    /// day, above 0 only, best first — as Sicbo's: with the virtual top on (<see cref="BaccaratBotOptions.VirtualTopEnabled"/>),
    /// ranked by amount among its racers (<see cref="BaccaratVirtualTop"/>), each real winner with its own amount.
    /// </summary>
    private static Task TopWinnersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var count = Cc30Rest.Parameter(http.Request, "size", PageLimit, 1, PageLimit);
        var now = rest.Time.GetUtcNow();
        var day = rest.Calendar.BusinessDayOf(now);
        IEnumerable<BaccaratDayWinner> winners = await rest.Database.BoundedAsync(
            ct => rest.Store.ReadTopWinnersAsync(rest.Calendar.StartOf(day), rest.Calendar.StartOf(day.AddDays(1)), count, ct),
            cancellationToken);
        if (rest.Top is { } top && top.Shows())
        {
            winners = winners.Concat(await top.StandingsAsync(now, cancellationToken))
                .OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId).Take(count);
        }

        return BaccaratRestBodies.TopWinners([.. winners.Select(winner => new BaccaratWinner(winner.DisplayName, winner.Net, Cc30Rest.AvatarOf(winner.PlayerId, winner.AvatarId)))]);
    });

    /// <summary>
    /// The table's players list (PlayerWriter3971.ts:56-90): everybody at the table, the richest first, the first
    /// <c>pageSize</c> of them — the client asks 23, then 39, 55… as it scrolls, always from the top, and drops itself and the
    /// seated — with how many there are (<c>totalHits</c>).
    /// </summary>
    private static Task TablePlayersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var size = await PageSizeAskedAsync(http.Request, cancellationToken);
        var everybody = rest.Room.Everybody();
        return BaccaratRestBodies.TablePlayers(everybody.Count, everybody.Take(size));
    });

    /// <summary>
    /// The page size a players list asks for: the JSON body {from, pageSize} (SR:150-180 posts JSON). A few bytes: a body longer
    /// than <see cref="PageBodyLimit"/> is not the client's and is not read through; anything missing or not a whole number is
    /// <see cref="PlayersPageSize"/>.
    /// </summary>
    private static async Task<int> PageSizeAskedAsync(HttpRequest request, CancellationToken cancellationToken)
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

        return body?["pageSize"] is JsonValue value && value.TryGetValue<long>(out var whole) ? (int)Math.Clamp(whole, 1, PageLimit) : PlayersPageSize;
    }

    /// <summary>What the calls are answered from.</summary>
    private sealed record Rest(
        Cc30RestServices Common, BaccaratHistoryStore Store, BusinessCalendar Calendar, TimeProvider Time, BaccaratRoom Room, BaccaratVirtualTop? Top)
    {
        public DatabaseWork Database => Common.Database;
    }
}

/// <summary>
/// One version's statistics, read from its own history store: the newest <see cref="BaccaratRest.StatisticRounds"/> rounds
/// whose coup has been shown, from any caller — nothing in it is a player's, and the popups send no token. A round before
/// its result phase is never among them (<see cref="BaccaratHistoryStore.ReadResultsAsync"/>).
/// </summary>
internal sealed class BaccaratStatistics(string gameId, BaccaratHistoryStore store, DatabaseWork database) : IBaccaratStatistics
{
    public string GameId { get; } = gameId;

    public async Task<object> StatisticAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var results = await database.BoundedAsync(ct => store.ReadResultsAsync(BaccaratRest.StatisticRounds, ct), cancellationToken);
        return BaccaratRestBodies.Statistic([.. results.Select(result => BaccaratNarration.Road(result.Coup))]);
    }
}

/// <summary>Baccarat's history popups on the paths every cc30 bundle shares (<see cref="ICc30History"/>, gameId ktrng_3971).</summary>
internal sealed class BaccaratHistory(BaccaratHistoryStore store, DatabaseWork database) : ICc30History
{
    public string GameId => BaccaratWire.HistoryGameId;

    /// <summary>
    /// <c>history/getLastResult</c>: Kim Tài never asks it (its statistics popup asks getStatisticBaccarat, docs/HOP-DONG-BACCARAT.md
    /// §8) — answered with no result, as an id no game serves is.
    /// </summary>
    public Task<object> LastResultsAsync(HttpRequest request, Session? player, CancellationToken cancellationToken) =>
        Task.FromResult<object>(new JsonObject { ["data"] = new JsonObject { ["resultList"] = new JsonArray() } });

    /// <summary>
    /// PopupHistory3971.ts:362-430: params gameId, size 1, curPage; one settled round a page with its cards, key and the
    /// player's gates (<see cref="BaccaratRestBodies.UserHistory"/>). An open round has no result, a voided one none to show.
    /// </summary>
    public async Task<object> UserHistoryAsync(HttpRequest request, Session player, CancellationToken cancellationToken)
    {
        var size = Cc30Rest.Parameter(request, "size", 1, 1, BaccaratRest.PageLimit);
        var page = Cc30Rest.Parameter(request, "curPage", 1, 1, BaccaratHistoryStore.MaxPlayerRounds);
        var history = await database.BoundedAsync(ct => store.ReadPlayerHistoryAsync(player.PlayerId, (page - 1) * size, size, ct), cancellationToken);
        return BaccaratRestBodies.UserHistory(
            [.. history.Rounds.Select(round => new BaccaratHistoryRound(
                round.Round.Gn,
                round.Round.OpensAt.ToUnixTimeMilliseconds(),
                BaccaratNarration.Reveal(round.Round.Coup, round.Round.Key, round.Round.KeyIndex),
                round.Round.Md5,
                [.. round.Gates.Select(gate => new BaccaratGateWin(gate.GateId, gate.Stake, gate.Returned))]))],
            page,
            (history.Total + size - 1) / size);
    }
}
