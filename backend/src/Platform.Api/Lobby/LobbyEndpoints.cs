using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Platform.Api.ClientConfig;
using Platform.Core.Identity;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Persistence;

namespace Platform.Api.Lobby;

/// <summary>
/// The REST calls of a logged-in lobby (P3): banners right after login, the news and inbox lists of the mail popup
/// (LobbyEndpoints.Mail.cs), the game history of the profile popup and its privacy setting (LobbyEndpoints.History.cs), the
/// minigames' daily ranking (P5) and the classic Bầu Cua's jackpot history (docs/THIET-KE-HU.md model A — LAB ONLY). The banners,
/// their pictures and the live-chat button's VIP question: LobbyEndpoints.Banners.cs (V530, V531).
/// Every call carries the raw access token in Authorization (GameHTTPNetwork.ts:145); an unknown or
/// expired one is answered with status 500, on which the client refreshes it and resends (GameHTTPNetwork.ts:116-120).
/// Contract: docs/HOP-DONG-DANG-NHAP.md.
/// </summary>
public static partial class LobbyEndpoints
{
    /// <summary>services.sa from get-bid; the client appends "?command=…" (GameConfigManager.ts:644-653, 850-853).</summary>
    public const string SaPath = "/gw/sa/";

    /// <summary>GameConfigManager.ts:900-902: api100 + "/gameapi/public/history/config".</summary>
    public const string HistoryConfigPath = "/api100/gameapi/public/history/config";

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null, WriteIndented = false };

    /// <summary>
    /// The minigames' ranking (P5): its store, and the ranking each api process serves; the game history's reader; the mail
    /// and the news.
    /// </summary>
    public static WebApplicationBuilder AddLobbyEndpoints(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddSingleton<ITaiXiuRanking, TaiXiuRankingStore>();
        builder.Services.AddSingleton<MiniGameRanking>();
        builder.Services.AddSingleton<GameHistory>();
        builder.Services.AddSingleton<LobbyMailbox>();
        builder.Services.AddSingleton<LobbyNews>();
        builder.Services.AddSingleton<SlotVirtualBoards>();
        builder.Services.AddSingleton<SlotHistoryStore>();
        builder.Services.AddSingleton<TrenDuoiHistoryStore>();
        return AddLobbyBanners(builder);
    }

    public static WebApplication MapLobbyEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var identity = app.Services.GetRequiredService<IIdentityService>();
        var ranking = app.Services.GetRequiredService<MiniGameRanking>();
        var history = app.Services.GetRequiredService<GameHistory>();
        var mailbox = app.Services.GetRequiredService<LobbyMailbox>();
        var news = app.Services.GetRequiredService<LobbyNews>();
        var jackpots = app.Services.GetRequiredService<PublicJackpots>();
        var slots = app.Services.GetRequiredService<SlotHistoryStore>();
        var trenDuoi = app.Services.GetRequiredService<TrenDuoiHistoryStore>();
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(LobbyEndpoints));

        // The answers are built outside the route handlers: the ASP0016 analyzer reads a Task<object> returned by a lambda
        // nested in a handler as the handler's own.
        var banners = app.Services.GetRequiredService<LobbyBanners>();
        app.MapGet(SaPath, (HttpContext http) => AuthenticatedAsync(http, identity, logger, SaAnswer(http, ranking, history, mailbox, news, jackpots, slots, trenDuoi, banners)));

        app.MapGet(HistoryConfigPath, (HttpContext http) => AuthenticatedAsync(http, identity, logger, HistoryConfigAnswer(history, http)));
        app.MapPost(HistoryConfigPath, (HttpContext http) => AuthenticatedAsync(http, identity, logger, HistoryConfigSet(history, http)));
        app.MapGet(HistoryCleanupPath, (HttpContext http) => AuthenticatedAsync(http, identity, logger, HistoryCleanup(history, http)));
        MapLobbyBanners(app, identity, logger);

        return app;
    }

    private static Func<Session, Task<object>> SaAnswer(
        HttpContext http, MiniGameRanking ranking, GameHistory history, LobbyMailbox mailbox, LobbyNews news, PublicJackpots jackpots, SlotHistoryStore slots, TrenDuoiHistoryStore trenDuoi,
        LobbyBanners banners) =>
        session => SaAsync(http, session, ranking, history, mailbox, news, jackpots, slots, trenDuoi, banners);

    private static Task<object> SaAsync(
        HttpContext http, Session session, MiniGameRanking ranking, GameHistory history, LobbyMailbox mailbox, LobbyNews news, PublicJackpots jackpots, SlotHistoryStore slots, TrenDuoiHistoryStore trenDuoi,
        LobbyBanners banners) =>
        http.Request.Query["command"].ToString() switch
        {
            // BannerView.ts:303-338: data.items[] of {image, url}, the banners shown now (LobbyEndpoints.Banners.cs); none keeps the default banner.
            "fetchBanner" => BannersAsync(banners, http.RequestAborted),
            // The mail popup (LobbyEndpoints.Mail.cs).
            "getTopNews" => NewsAsync(http, session, news),
            "fetchInbox" => InboxAsync(session, mailbox, http.RequestAborted),
            "readMessage" => ReadMailAsync(http, session, mailbox),
            "deleteMessage" => DeleteMailAsync(http, session, mailbox),
            "fetch-mini-game-ranking" => RankingAsync(ranking, http.Request.Query["gameName"].ToString(), http.RequestAborted),
            "fetch-user-transaction3" => HistoryPageAsync(http, session, history),
            "fetchCardGameJackpot" => JackpotHistoryAsync(jackpots, http.Request.Query, http.RequestAborted),
            // The mini slots' popups (LobbyEndpoints.Slots.cs).
            "fetchSlotMachineHistory" => SlotHistoryAsync(http, session, slots),
            "fetchTopSlotMachine" => SlotTopAsync(http, slots),
            "fetchSlotJackpotHistory" => SlotPopsAsync(http, slots),
            // Trên Dưới's two popups (LobbyEndpoints.TrenDuoi.cs).
            "fetchUpdownBettingHistory" => TrenDuoiHistoryAsync(http, session, trenDuoi),
            "fetchSpinBoard" => TrenDuoiBoardAsync(http, trenDuoi),
            _ => Answer(new Reply<MessageData>(1, new MessageData(IdentityMessages.Unsupported))),
        };

    /// <summary>
    /// TaiXiuBetRankView.ts:36-52: data.topAssets[0].topUsers[] of {displayName, total}, best first — read whatever the
    /// status, so every answer of status 0 carries them, empty if need be.
    /// </summary>
    private static async Task<object> RankingAsync(MiniGameRanking ranking, string gameName, CancellationToken cancellationToken)
    {
        var top = await ranking.TopAsync(gameName, cancellationToken);
        return new Reply<RankingData>(0, new RankingData([new RankedAsset([.. top.Select(player => new RankedUser(player.DisplayName, player.Net))])]));
    }

    /// <summary>
    /// BauCuaJackpotHistoryView.ts:101-142 (<c>?command=fetchCardGameJackpot&amp;gameId=12&amp;limit=6&amp;skip=5·(page − 1)</c>,
    /// docs/HOP-DONG-BAU-CUA.md §10): a page of the game's pops, newest first — data.count, and data.items[] of {timestamp in
    /// milliseconds, results (the dice laid), winners[] of {displayName, jackpotWin}, the largest share first}; every list
    /// present, for the client reads them all and a missing one leaves the popup shut. EVERY share of a pop: the client shows
    /// the pool as the sum of the winners it is sent (BauCuaJackpotHistoryView.ts:121-129), its detail the first 25. A game
    /// whose jackpot does not run: an empty page.
    /// </summary>
    private static async Task<object> JackpotHistoryAsync(PublicJackpots jackpots, IQueryCollection query, CancellationToken cancellationToken)
    {
        if (!short.TryParse(query["gameId"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var game) || !jackpots.HistoryGames.Contains(game))
        {
            return new Reply<JackpotHistoryData>(0, new JackpotHistoryData(0, []));
        }

        var limit = int.TryParse(query["limit"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var asked) ? Math.Clamp(asked, 1, 10) : 6;
        var skip = int.TryParse(query["skip"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var from) ? Math.Clamp(from, 0, 1_000_000) : 0;
        var (items, count) = await jackpots.Store.ReadHistoryAsync(game, limit, skip, int.MaxValue, cancellationToken);
        return new Reply<JackpotHistoryData>(0, new JackpotHistoryData(count, [.. items.Select(item => new JackpotHistoryItem(
            (item.Pop.DecidedAt ?? item.Pop.AskedAt).ToUnixTimeMilliseconds(),
            item.Pop.Results ?? [],
            [.. item.Winners.Select(winner => new JackpotHistoryWinner(winner.DisplayName, winner.Won))]))]));
    }

    private static Task<object> Answer(object reply) => Task.FromResult(reply);

    /// <summary>
    /// Answers a call of a logged-in player: <paramref name="answer"/> runs with the session of the access token — the only
    /// place a call learns whose it is — and its reply is written as HTTP 200. An unknown or expired token is answered
    /// with status 500 before anything runs; an answer that could not be made, with HTTP 503.
    /// </summary>
    internal static async Task AuthenticatedAsync(HttpContext http, IIdentityService identity, ILogger logger, Func<Session, Task<object>> answer)
    {
        var status = StatusCodes.Status200OK;
        object reply;
        try
        {
            // The check of the token is a read of the database like the answer, and fails like it — a pool that gives no
            // connection within its three seconds, a database out of reach: inside the same try. Outside it, such a
            // failure left the handler as a BARE HTTP 500 (review P5.6 round 4, D4-7). Never status 500 in the body for
            // it: that says "refresh your token", of a token that could not be checked and may be good.
            var session = await identity.AuthenticateAccessTokenAsync(http.Request.Headers.Authorization.ToString(), http.RequestAborted);
            reply = session is null
                ? new Reply<MessageData>(500, new MessageData(IdentityMessages.SessionEnded))
                : await answer(session);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !http.RequestAborted.IsCancellationRequested)
        {
            // A token or an answer that could not be read: HTTP 503, so the client takes its overlay down and says "Có lỗi
            // xảy ra khi kết nối" (GameHTTPNetwork.ts:173-180). With HTTP 200 it would read data it does not get, and say
            // nothing.
            if (DatabaseErrors.IsTransient(ex))
            {
                Log.AnswerUnavailable(logger, DatabaseErrors.Describe(ex));
            }
            else
            {
                Log.AnswerFailed(logger, ex);
            }

            status = StatusCodes.Status503ServiceUnavailable;
            reply = new Reply<MessageData>(1, new MessageData(IdentityMessages.Busy));
        }

        var response = http.Response;
        response.StatusCode = status;
        response.ContentType = "application/json; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        await JsonSerializer.SerializeAsync(response.Body, reply, reply.GetType(), Json, http.RequestAborted);
    }

    /// <summary>The client reads status, then data; status 500 means only "refresh the access token".</summary>
    internal sealed record Reply<T>(
        [property: JsonPropertyName("status")] int Status,
        [property: JsonPropertyName("data")] T Data);

    internal sealed record MessageData([property: JsonPropertyName("message")] string Message);

    private sealed record ItemsData([property: JsonPropertyName("items")] IReadOnlyList<object> Items);

    private sealed record HistoryConfigData([property: JsonPropertyName("timeCountDown")] int TimeCountDown);

    private sealed record JackpotHistoryData(
        [property: JsonPropertyName("count")] long Count,
        [property: JsonPropertyName("items")] IReadOnlyList<JackpotHistoryItem> Items);

    private sealed record JackpotHistoryItem(
        [property: JsonPropertyName("timestamp")] long Timestamp,
        [property: JsonPropertyName("results")] IReadOnlyList<int> Results,
        [property: JsonPropertyName("winners")] IReadOnlyList<JackpotHistoryWinner> Winners);

    private sealed record JackpotHistoryWinner(
        [property: JsonPropertyName("displayName")] string DisplayName,
        [property: JsonPropertyName("jackpotWin")] long JackpotWin);

    private sealed record RankingData([property: JsonPropertyName("topAssets")] IReadOnlyList<RankedAsset> TopAssets);

    private sealed record RankedAsset([property: JsonPropertyName("topUsers")] IReadOnlyList<RankedUser> TopUsers);

    private sealed record RankedUser(
        [property: JsonPropertyName("displayName")] string DisplayName,
        [property: JsonPropertyName("total")] long Total);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A lobby call could not be answered: {Reason}")]
        public static partial void AnswerUnavailable(ILogger logger, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "A lobby call could not be answered")]
        public static partial void AnswerFailed(ILogger logger, Exception exception);
    }
}
