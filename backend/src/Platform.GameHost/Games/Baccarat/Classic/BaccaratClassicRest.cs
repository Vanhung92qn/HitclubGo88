using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Baccarat;
using Platform.Infrastructure.Games.Crowd;
using Platform.Protocol.Baccarat;
using Platform.Protocol.Baccarat.Classic;
using Npgsql;

namespace Platform.GameHost.Games.Baccarat.Classic;

/// <summary>
/// Baccarat Classic's REST calls under the cc30 prefix (<see cref="Cc30Rest"/>, docs/cong/go88/HOP-DONG-BACCARAT-3997.md
/// §10) — the portal's door rewrites the bundle's own paths there (deploy/portal/Caddyfile, <c>@genbKtekRest</c>). Three
/// paths in all, found by grepping the bundle for <c>url:</c> and following its config's API_URL (ConfigBacarat.js:39-41
/// overrides STATISTIC alone; BTBaseConfig.js:156-163 holds the rest, and injectConfig merges them):
/// <list type="bullet">
/// <item><c>history/getStatisticBaccarat</c> — the family's one path, which Kim Tài maps and dispatches by <c>gameId</c>
///   (<see cref="IBaccaratStatistics"/>): this version only registers its own answer. Public: the bundle asks it with no
///   token (BTGameState.js:1949-1960 calls <c>get</c>, not <c>getWithHeader</c>).</item>
/// <item><c>history/getUserHistory</c> — the path every cc30 bundle shares, this version's by its <c>gameId</c>
///   (<see cref="BaccaratClassicHistory"/>, ktrng_3997).</item>
/// <item><c>action/3997/getTopWinnersInfo</c> — its own, so no path of Kim Tài's is touched.</item>
/// <item><c>action/3997/getTablePlayers</c> — its own, and PAGED, where Kim Tài's answers from the top every time: this
///   bundle's list is the shared BTPopupListUser.js, which asks page 1 as it opens and the next page at every scroll to
///   the bottom. Found by the play-test of 2026-12-28, which had the popup open and empty on a 404.</item>
/// </list>
/// 🔴 Its <c>jackpothistory/rng</c> is NOT served: the bundle registers a handler and fires nothing (no jackpot prefab in
/// <c>subgames/ktek_rng_3997/_frompack</c>), and <c>history/getLastResult</c> is answered with no result, as an id no game
/// serves is (<see cref="BaccaratClassicHistory.LastResultsAsync"/>).
/// </summary>
internal static class BaccaratClassicRest
{
    /// <summary>BTPopupTopWiner.js:76-82, 138-141: "action/" + GAME_ID + "/getTopWinnersInfo".</summary>
    public const string TopWinnersPath = Cc30Rest.Prefix + "action/" + BaccaratClassicWire.ServiceId + "/getTopWinnersInfo";

    /// <summary>BTPopupListUser.js:119, 132: posted by the table's player list, which pages it by scrolling.</summary>
    public const string TablePlayersPath = Cc30Rest.Prefix + "action/" + BaccaratClassicWire.ServiceId + "/getTablePlayers";

    /// <summary>What the history popups send as gameId (PopupHistoryBacarat.js:174, BTAnalytics_v2.js:74).</summary>
    public const string HistoryGameId = BaccaratClassicWire.HistoryGameKey;

    /// <summary>The page the player list asks for when it sends no size (BTBaseConfig.js:164-168 DEFAULT_NUMBER_PLAYER_ON_LIST).</summary>
    public const int PlayersPageSize = 15;

    /// <summary>The highest page number taken: far above any table's, and a number whose rows' offset stays small.</summary>
    private const int MaxPage = 10_000;

    /// <summary>The most bytes of a page's body read: the client's is about sixty.</summary>
    private const int PageBodyLimit = 256;

    /// <summary>The most winners one answer holds: the most the client asks for (BTPopupTopWiner.js:81 size 100).</summary>
    public const int PageLimit = 100;

    /// <summary>
    /// Classic's history reads and its virtual top, under 2420 — its own store, so the family's tables are read by
    /// <c>game_id</c> and a round of 2420 is never shown as one of 420. Requires what the host has from
    /// <c>AddPlatformDefaults</c>, <c>AddPlatformIdentity</c> and the realtime services.
    /// </summary>
    public static IServiceCollection AddBaccaratClassicRest(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services
            .AddKeyedSingleton(BaccaratClassicHosting.GameId, (provider, _) => new BaccaratHistoryStore(
                provider.GetRequiredService<NpgsqlDataSource>(), BaccaratClassicHosting.GameId))
            .AddKeyedSingleton(BaccaratClassicHosting.GameId, (provider, _) => new BaccaratVirtualTop(
                provider.GetRequiredKeyedService<BaccaratHistoryStore>(BaccaratClassicHosting.GameId),
                provider.GetRequiredService<DatabaseWork>(),
                provider.GetRequiredKeyedService<BaccaratOptions>(BaccaratClassicHosting.GameId),
                provider.GetRequiredService<BusinessCalendar>(),
                provider.GetRequiredService<CrowdTimeline>(),
                provider.GetService<IBotKnobs>(),
                provider.GetRequiredKeyedService<BaccaratBotOptions>(BaccaratClassicHosting.GameId)))
            .AddSingleton<ICc30History>(provider => new BaccaratClassicHistory(
                provider.GetRequiredKeyedService<BaccaratHistoryStore>(BaccaratClassicHosting.GameId),
                provider.GetRequiredService<DatabaseWork>()))
            .AddSingleton<IBaccaratStatistics>(provider => new BaccaratClassicStatistics(
                provider.GetRequiredKeyedService<BaccaratHistoryStore>(BaccaratClassicHosting.GameId),
                provider.GetRequiredService<DatabaseWork>()));
    }

    public static WebApplication MapBaccaratClassicRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = new Rest(
            app.Services.GetRequiredService<Cc30RestServices>(),
            app.Services.GetRequiredKeyedService<BaccaratHistoryStore>(BaccaratClassicHosting.GameId),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>(),
            app.Services.GetRequiredKeyedService<BaccaratRoom>(BaccaratClassicHosting.GameId),
            // The virtual top: with this version's virtual table on; its own switch is asked at each answer (BaccaratVirtualTop.Shows).
            app.Services.GetRequiredKeyedService<BaccaratBotOptions>(BaccaratClassicHosting.GameId) is { Enabled: true }
                ? app.Services.GetRequiredKeyedService<BaccaratVirtualTop>(BaccaratClassicHosting.GameId)
                : null);

        // The answers are built outside the route handlers: the ASP0016 analyzer reads a Task<object> returned by a lambda
        // nested in a handler as the handler's own (as LobbyEndpoints).
        app.MapGet(TopWinnersPath, (HttpContext http) => TopWinnersAsync(http, rest));
        app.MapPost(TablePlayersPath, (HttpContext http) => TablePlayersAsync(http, rest));
        return app;
    }

    /// <summary>
    /// The day's top winners (BTPopupTopWiner.js:76-82, 102-141; params size 100): the net winnings of today's business day,
    /// above 0 only, best first — as Kim Tài's, with this version's virtual racers among them while its virtual top is on.
    /// The body is the family's: this bundle's popup reads the same four fields.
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

        return BaccaratRestBodies.TopWinners(
            [.. winners.Select(winner => new BaccaratWinner(winner.DisplayName, winner.Net, Cc30Rest.AvatarOf(winner.PlayerId, winner.AvatarId)))]);
    });

    /// <summary>
    /// The table's player list (BTPopupListUser.js:115-151, GameWriterBacarat.js:926-953): everybody at the table, the
    /// richest first, ONE PAGE of them with how many pages there are. The client asks page 1 as the list opens and page
    /// n+1 at each scroll to the bottom, and leaves out its own row and the people it already seats; the money is the
    /// table's own, in hundredths, as the frames write it.
    /// </summary>
    private static Task TablePlayersAsync(HttpContext http, Rest rest) => Cc30Rest.AuthenticatedAsync(http, rest.Common, async (_, cancellationToken) =>
    {
        var (page, size) = await PageAskedAsync(http.Request, cancellationToken);
        var everybody = rest.Room.Everybody();
        var pages = Math.Max(1, (everybody.Count + size - 1) / size);
        var shown = page > pages ? [] : everybody.Skip((page - 1) * size).Take(size);
        return BaccaratClassicRestBodies.TablePlayers(page, pages, shown);
    });

    /// <summary>
    /// The page a player list asks for: the JSON body {playerId, currPage, pageSize} (BTGameState.js:2030-2050 posts JSON).
    /// A few bytes: a body longer than <see cref="PageBodyLimit"/> is not the client's and is not read through; anything
    /// missing or not a whole number is the first page of <see cref="PlayersPageSize"/>.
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

        return (WholeOf(body?["currPage"], 1, 1, MaxPage), WholeOf(body?["pageSize"], PlayersPageSize, 1, PageLimit));
    }

    /// <summary>A JSON whole number within [<paramref name="min"/>, <paramref name="max"/>]; <paramref name="fallback"/> for anything else.</summary>
    private static int WholeOf(JsonNode? node, int fallback, int min, int max) =>
        node is JsonValue value && value.TryGetValue<long>(out var whole) ? (int)Math.Clamp(whole, min, max) : fallback;

    /// <summary>What the calls are answered from.</summary>
    private sealed record Rest(
        Cc30RestServices Common, BaccaratHistoryStore Store, BusinessCalendar Calendar, TimeProvider Time, BaccaratRoom Room,
        BaccaratVirtualTop? Top)
    {
        public DatabaseWork Database => Common.Database;
    }
}

/// <summary>
/// Baccarat Classic's statistics on the family's shared path, under gameId ktrng_3997
/// (<see cref="BaccaratClassicRestBodies.Statistic"/>: the same five keys as Kim Tài's, every gate number this bundle's).
/// </summary>
internal sealed class BaccaratClassicStatistics(BaccaratHistoryStore store, DatabaseWork database) : IBaccaratStatistics
{
    public string GameId => BaccaratClassicRest.HistoryGameId;

    public async Task<object> StatisticAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var results = await database.BoundedAsync(ct => store.ReadResultsAsync(BaccaratRest.StatisticRounds, ct), cancellationToken);
        return BaccaratClassicRestBodies.Statistic([.. results.Select(result => BaccaratNarration.Road(result.Coup))]);
    }
}

/// <summary>Baccarat Classic's history popup on the path every cc30 bundle shares (<see cref="ICc30History"/>, gameId ktrng_3997).</summary>
internal sealed class BaccaratClassicHistory(BaccaratHistoryStore store, DatabaseWork database) : ICc30History
{
    public string GameId => BaccaratClassicRest.HistoryGameId;

    /// <summary>
    /// <c>history/getLastResult</c>: this bundle never asks it — Director3997.js:39 binds a handler and nothing fires the
    /// event; its statistics come from getStatisticBaccarat — so it is answered with no result, as an id no game serves is.
    /// </summary>
    public Task<object> LastResultsAsync(HttpRequest request, Session? player, CancellationToken cancellationToken) =>
        Task.FromResult<object>(new JsonObject { ["data"] = new JsonObject { ["resultList"] = new JsonArray() } });

    /// <summary>
    /// PopupHistoryBacarat.js:167-183, 112-149: params gameId, size 1, curPage; one settled round a page with its cards and
    /// the player's gates BY NAME (<see cref="BaccaratClassicRestBodies.UserHistory"/>). An open round has no result, a
    /// voided one none to show.
    /// </summary>
    public async Task<object> UserHistoryAsync(HttpRequest request, Session player, CancellationToken cancellationToken)
    {
        var size = Cc30Rest.Parameter(request, "size", 1, 1, BaccaratClassicRest.PageLimit);
        var page = Cc30Rest.Parameter(request, "curPage", 1, 1, BaccaratHistoryStore.MaxPlayerRounds);
        var history = await database.BoundedAsync(ct => store.ReadPlayerHistoryAsync(player.PlayerId, (page - 1) * size, size, ct), cancellationToken);
        return BaccaratClassicRestBodies.UserHistory(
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
