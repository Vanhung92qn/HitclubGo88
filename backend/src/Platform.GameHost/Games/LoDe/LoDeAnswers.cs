using System.Text.Json;
using System.Text.Json.Serialization;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.LoDe;

/// <summary>What one REST call answers: its HTTP status and its JSON body.</summary>
internal readonly record struct LoDeAnswer(int Status, object Body)
{
    public static LoDeAnswer Ok(object body) => new(StatusCodes.Status200OK, body);

    /// <summary>A refusal the client shows as it is: <c>{msg}</c> (docs/HOP-DONG-LO-DE.md §1.4).</summary>
    public static LoDeAnswer Refused(int status, string message) => new(status, new LoDeMessage(message));
}

/// <summary>The body of every refusal: the client reads <c>.msg</c> of the parsed body (LDSTGameHTTPManager.ts:18-26, 194; GameHTTPManager.ts:157).</summary>
internal sealed record LoDeMessage([property: JsonPropertyName("msg")] string Msg);

/// <summary>
/// How both Lô Đề clients' REST calls are answered (docs/HOP-DONG-LO-DE.md §1.3–1.4) — the family's, for every version:
/// <list type="bullet">
/// <item>Success is HTTP 200 with a JSON body: the clients parse it unguarded (LDSTGameHTTPManager.ts:18, 53).</item>
/// <item>Every refusal is HTTP 4xx/5xx WITH a JSON body that has <c>msg</c>: the client shows it, and its POST path parses the
///   body unguarded (LDSTGameHTTPManager.ts:194) — an empty or non-JSON body there leaves its loading popup up for good. Never
///   the bodiless 401/503 of the cc30 REST.</item>
/// <item>The player is the <c>?token=</c> of the URL, the card socket's access token (docs/cong/go88/HOP-DONG-LO-DE.md §2.3):
///   neither client sends a header (GHM:49-54, 233-238). One that names no live login is answered 401 with
///   <see cref="TokenRefused"/> — the very words the 302 client looks for to renew it (LoDeController.ts:221). The query is
///   never logged: the token rides on the URL (CLAUDE.md §1).</item>
/// <item>Every database query goes through the host's database door (<see cref="DatabaseWork"/>), as the sockets' do.</item>
/// </list>
/// </summary>
internal static partial class LoDeAnswers
{
    /// <summary>LoDeController.ts:221 compares the message of a refused call with these words, to renew its token.</summary>
    public const string TokenRefused = "Token Không được xác thực";

    /// <summary>The database could not answer in time: a refusal, said as one.</summary>
    public const string Unavailable = "Hệ thống đang bận, vui lòng thử lại sau!";

    /// <summary>The 302 client's own words for a failed order (LoDeController.ts:518).</summary>
    public const string Failed = "Đã có lỗi xảy ra, vui lòng thử lại sau!";

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null, WriteIndented = false };

    /// <summary>The session of the URL's <c>?token=</c>, read as the card socket's access token; null when it names no live login.</summary>
    public static Task<Session?> AuthenticateAsync(HttpContext http, IIdentityService identity, DatabaseWork database, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(database);
        var token = http.Request.Query["token"].ToString();
        return token.Length == 0
            ? Task.FromResult<Session?>(null)
            : database.BoundedAsync(ct => identity.AuthenticateSocketAsync(token, ct), cancellationToken);
    }

    /// <summary>
    /// Answers what <paramref name="reply"/> builds; a database that could not answer is 503 with <see cref="Unavailable"/>, any
    /// other failure 500 with <see cref="Failed"/> — always a body the client can read.
    /// </summary>
    public static async Task RespondAsync(HttpContext http, ILogger logger, Func<CancellationToken, Task<LoDeAnswer>> reply)
    {
        LoDeAnswer answer;
        try
        {
            answer = await reply(http.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !http.RequestAborted.IsCancellationRequested)
        {
            if (DatabaseWork.IsTransient(ex))
            {
                Log.AnswerUnavailable(logger, http.Request.Path.ToString(), DatabaseWork.Describe(ex));
                answer = LoDeAnswer.Refused(StatusCodes.Status503ServiceUnavailable, Unavailable);
            }
            else
            {
                Log.AnswerFailed(logger, ex, http.Request.Path.ToString());
                answer = LoDeAnswer.Refused(StatusCodes.Status500InternalServerError, Failed);
            }
        }

        await WriteAsync(http, answer.Status, answer.Body);
    }

    /// <summary>Writes <paramref name="body"/> as JSON, its names as declared (no naming policy: a missing attribute shows).</summary>
    public static async Task WriteAsync(HttpContext http, int status, object body)
    {
        var response = http.Response;
        response.StatusCode = status;
        response.Headers.CacheControl = "no-store";
        response.ContentType = "application/json; charset=utf-8";
        await JsonSerializer.SerializeAsync(response.Body, body, body.GetType(), Json, http.RequestAborted);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A Lô Đề call ({Path}) could not be answered: {Reason}")]
        public static partial void AnswerUnavailable(ILogger logger, string path, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "A Lô Đề call ({Path}) could not be answered")]
        public static partial void AnswerFailed(ILogger logger, Exception exception, string path);
    }
}
