using System.Text.Json;
using System.Text.Json.Serialization;
using Platform.Api.Lobby;
using Platform.Core.Identity;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Infrastructure.Persistence;

namespace Platform.Api.Live;

/// <summary>
/// The live games' video tickets (docs/THIET-KE-LIVE.md §6.3, C3a.2: V-B). The worker's broker keeps one ticket a game in
/// <c>game.live_video_token</c>, with the OPERATOR's own player page it plays on; these hand it to the client:
/// <list type="bullet">
/// <item>Tài Xỉu Live and Xóc Đĩa Live ask <c>auth-stream</c> with the lobby's access token (GameHTTPNetwork.ts:261) and read
/// <c>status</c> and <c>data.streamName/token/provider</c> (TaiXiuLiveStreamController.ts:983-1013, XocDiaLiveStreamController.ts:802-830).
/// The pages come in <c>data.url</c> and <c>data.urlNoSound</c>: the patched client (#38) plays the ticket there, an unpatched one
/// ignores them. Anything but status 0 and the client shows no video, quietly; 500 is an ended session (it asks once more).</item>
/// <item>The C5 tables ask <c>stream-token</c> with <c>{groupId, streamId, site}</c> and read <c>success</c> and <c>data.token</c>
/// (C5BCLCallAPI.ts:79-93); the page comes in <c>data.url</c>. Their <c>site</c> is our own host, which the upstream mint refuses:
/// it is not read — the ticket was minted for the operator's domain its page is on. No access token: the page sends its REFRESH
/// token there (C5BCLHttpNetworkHandler.ts:101), and the upstream's own mint asks for nothing either (C5VideoClient).</item>
/// </list>
/// A ticket is handed out only while it still opens a connection (<see cref="OpeningTime"/> before its JWT expiry) and only for a
/// game whose switch is open (the owner, 13/11). Never logged: a ticket is a credential, and it rides in the page's query string.
/// </summary>
public static partial class LiveEndpoints
{
    /// <summary>The path the Sunwin clients post to (GameConfigManager.ts:623-625), on our origin through <c>__EP</c>.</summary>
    public const string AuthStreamPath = "/api100/gameapi/public/livestream/auth-stream";

    /// <summary>
    /// How long a ticket must still open a connection when handed out: the client builds the page, the page loads and connects. A
    /// ticket closer to its expiry than this is not handed out; the broker renews it well before (LiveTokenBroker.RenewAtOf).
    /// </summary>
    public static readonly TimeSpan OpeningTime = TimeSpan.FromSeconds(30);

    /// <summary>What the client is told when there is no ticket to give (it logs it at most: the video stays off).</summary>
    internal const string NoVideo = "Video trực tiếp tạm thời chưa có.";

    /// <summary>The two Sunwin games that ask auth-stream (Define.ts:364, 367).</summary>
    private static readonly int[] SunwinVideoGames = [305, 306];

    /// <summary>A video request's body is a few dozen bytes; anything past this is not read.</summary>
    private const int MostVideoBody = 2048;

    private static readonly byte[] NoC5Ticket = JsonSerializer.SerializeToUtf8Bytes(new C5TicketReply(0, null));

    private static void MapLiveVideo(WebApplication app, IIdentityService identity, ILogger logger)
    {
        var vault = app.Services.GetRequiredService<LiveTokenVault>();
        var time = app.Services.GetRequiredService<TimeProvider>();
        app.MapPost(AuthStreamPath, (HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return LobbyEndpoints.AuthenticatedAsync(http, identity, logger, AuthStreamAnswer(http, vault, time));
        });
        app.MapPost(StreamTokenPath, (HttpContext http) => StreamTokenAsync(http, vault, time, logger));
    }

    private static Func<Session, Task<object>> AuthStreamAnswer(HttpContext http, LiveTokenVault vault, TimeProvider time) => async _ =>
    {
        using var body = await ReadVideoBodyAsync(http).ConfigureAwait(false);
        var gameId = body is not null
            && body.RootElement.TryGetProperty("gameId", out var id)
            && id.ValueKind == JsonValueKind.Number
            && id.TryGetInt32(out var number)
            && SunwinVideoGames.Contains(number)
                ? number
                : (int?)null;
        if (gameId is null)
        {
            return new LobbyEndpoints.Reply<LobbyEndpoints.MessageData>(1, new LobbyEndpoints.MessageData(IdentityMessages.Unsupported));
        }

        return await vault.ReadPlayableVideoTokenAsync(gameId.Value, time.GetUtcNow() + OpeningTime, http.RequestAborted).ConfigureAwait(false)
            is { } ticket
                ? new LobbyEndpoints.Reply<SunwinTicketData>(
                    0, new SunwinTicketData(ticket.StreamName, ticket.Token, ticket.Provider, ticket.PlayerPage, ticket.PlayerPageNoSound))
                : new LobbyEndpoints.Reply<LobbyEndpoints.MessageData>(1, new LobbyEndpoints.MessageData(NoVideo));
    };

    private static async Task StreamTokenAsync(HttpContext http, LiveTokenVault vault, TimeProvider time, ILogger logger)
    {
        var response = http.Response;
        response.Headers.CacheControl = "no-store";
        try
        {
            using var body = await ReadVideoBodyAsync(http).ConfigureAwait(false);
            var game = body is not null
                && body.RootElement.TryGetProperty("groupId", out var group) && group.ValueKind == JsonValueKind.String
                && body.RootElement.TryGetProperty("streamId", out var stream) && stream.ValueKind == JsonValueKind.String
                    ? C5GameOptions.All.FirstOrDefault(g =>
                        string.Equals(g.GroupId, group.GetString(), StringComparison.Ordinal)
                        && string.Equals(g.StreamName, stream.GetString(), StringComparison.Ordinal))
                    : null;
            var ticket = game is null
                ? null
                : await vault.ReadPlayableVideoTokenAsync(game.GameId, time.GetUtcNow() + OpeningTime, http.RequestAborted).ConfigureAwait(false);

            response.ContentType = "application/json; charset=utf-8";
            if (ticket is not { } held)
            {
                await response.Body.WriteAsync(NoC5Ticket, http.RequestAborted).ConfigureAwait(false);
                return;
            }

            await response.Body.WriteAsync(
                JsonSerializer.SerializeToUtf8Bytes(new C5TicketReply(1, new C5TicketData(held.Token, held.PlayerPage))),
                http.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !http.RequestAborted.IsCancellationRequested)
        {
            // A ticket that could not be read: HTTP 503 and nothing in the body — the page leaves an answer it cannot read alone and
            // asks again at its next video load. Never the exception's text: nothing about a ticket is ever written to the log.
            Log.VideoUnavailable(logger, DatabaseErrors.IsTransient(ex) ? DatabaseErrors.Describe(ex) : ex.GetType().Name);
            if (!response.HasStarted)
            {
                response.Clear();
                response.Headers.CacheControl = "no-store";
                response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            }
        }
    }

    /// <summary>The request's JSON body when it is a JSON object of at most <see cref="MostVideoBody"/> bytes; null otherwise.</summary>
    private static async Task<JsonDocument?> ReadVideoBodyAsync(HttpContext http)
    {
        if (http.Request.ContentLength is > MostVideoBody)
        {
            return null;
        }

        using var body = new MemoryStream();
        var buffer = new byte[256];
        int read;
        while ((read = await http.Request.Body.ReadAsync(buffer, http.RequestAborted).ConfigureAwait(false)) > 0)
        {
            if (body.Length + read > MostVideoBody)
            {
                return null;
            }

            body.Write(buffer, 0, read);
        }

        try
        {
            var json = JsonDocument.Parse(body.ToArray());
            if (json.RootElement.ValueKind == JsonValueKind.Object)
            {
                return json;
            }

            json.Dispose();
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>auth-stream's <c>data</c>: the three names the client reads, and the operator's pages the patched client plays on.</summary>
    private sealed record SunwinTicketData(
        [property: JsonPropertyName("streamName")] string StreamName,
        [property: JsonPropertyName("token")] string Token,
        [property: JsonPropertyName("provider")] string Provider,
        [property: JsonPropertyName("url")] string Url,
        [property: JsonPropertyName("urlNoSound")] string? UrlNoSound);

    /// <summary>stream-token's answer: <c>success</c> 1 with the ticket and its page, or 0 and no data (C5BCLCallAPI.ts:86-91).</summary>
    private sealed record C5TicketReply(
        [property: JsonPropertyName("success")] int Success,
        [property: JsonPropertyName("data"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] C5TicketData? Data);

    private sealed record C5TicketData(
        [property: JsonPropertyName("token")] string Token,
        [property: JsonPropertyName("url")] string Url);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Live video: a C5 ticket could not be read ({Reason}); answered HTTP 503")]
        public static partial void VideoUnavailable(ILogger logger, string reason);
    }
}
