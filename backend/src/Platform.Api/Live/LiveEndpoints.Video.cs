using System.Text.Json;
using System.Text.Json.Serialization;
using Platform.Api.Lobby;
using Platform.Core.Identity;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Infrastructure.Persistence;

namespace Platform.Api.Live;

/// <summary>
/// The live games' video tickets (docs/THIET-KE-LIVE.md §6.3, C3a.2: V-B). The relay keeps one ticket a game in
/// <c>game.live_video_token</c>, with the OPERATOR's own player page it plays on; this hands it to the client: the C5 tables ask
/// <c>stream-token</c> with <c>{groupId, streamId, site}</c> and read <c>success</c> and <c>data.token</c> (C5BCLCallAPI.ts:79-93); the page
/// comes in <c>data.url</c>. Their <c>site</c> is our own host, which the upstream mint refuses: it is not read — the ticket was minted for
/// the operator's domain its page is on. No access token: the page sends its REFRESH token there (C5BCLHttpNetworkHandler.ts:101), and the
/// upstream's own mint asks for nothing either.
/// A ticket is handed out only while it still opens a connection (<see cref="OpeningTime"/> before its JWT expiry) and only for a
/// game whose switch is open (the owner, 13/11). Never logged: a ticket is a credential, and it rides in the page's query string.
/// </summary>
public static partial class LiveEndpoints
{
    /// <summary>
    /// How long a ticket must still open a connection when handed out: the client builds the page, the page loads and connects. A
    /// ticket closer to its expiry than this is not handed out; the relay's source renews it well before.
    /// </summary>
    public static readonly TimeSpan OpeningTime = TimeSpan.FromSeconds(30);

    /// <summary>A video request's body is a few dozen bytes; anything past this is not read.</summary>
    private const int MostVideoBody = 2048;

    private static readonly byte[] NoC5Ticket = JsonSerializer.SerializeToUtf8Bytes(new C5TicketReply(0, null));

    /// <summary>
    /// Maps <see cref="StreamTokenPath"/> alone: with the rest of the pages' REST on Sunwin's wire, by itself on the generation-B one, whose
    /// video page asks it (SimmsJsonRest.C5Player.cs). Requires <c>AddLiveTokenVault</c>.
    /// </summary>
    internal static void MapLiveVideo(WebApplication app, ILogger logger)
    {
        var vault = app.Services.GetRequiredService<LiveTokenVault>();
        var time = app.Services.GetRequiredService<TimeProvider>();
        app.MapPost(StreamTokenPath, (HttpContext http) => StreamTokenAsync(http, vault, time, logger));
    }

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
