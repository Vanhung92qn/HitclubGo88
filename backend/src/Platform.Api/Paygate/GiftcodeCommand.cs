using System.Text.Json;
using Platform.Api.Lobby;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Giftcodes;
using Platform.Infrastructure.Hosting;

namespace Platform.Api.Paygate;

/// <summary>
/// The giftcode tab of the client's top-up popup (docs/THIET-KE-GIFTCODE.md §3; Client/assets/lobby/_restored_scripts/r006/GiftCodeView.ts,
/// "GCV" below): <c>POST services.paygate</c> with the JSON body <c>{"command":"preUseGiftCodeWeb"|"preUseGiftCode","code":…,"hash":…}</c>
/// (GCV:114-133; native sends the second name, GCV:123-127). <c>hash</c> is MD5(code + a key the client itself holds) and proves nothing:
/// it is not read. Whose coins: the access token's player, nothing the body says.
/// Status 0 and data.message: a popup, then the client asks its balance again (GCV:141-152); any other status but 500: data.message as a
/// toast (GCV:153-155). Never 500: it means "refresh the access token" and the client sends the request again (GameHTTPNetwork.ts:229-232).
/// </summary>
internal static class GiftcodeCommand
{
    /// <summary>The two command names of the body (GCV:123-127).</summary>
    public const string Web = "preUseGiftCodeWeb";

    public const string Native = "preUseGiftCode";

    /// <summary>A body far larger than a code of 24 symbols and its hash is not read.</summary>
    public const int MaxBodyBytes = 2 * 1024;

    /// <summary>A POST of services.paygate: the giftcode, or "not supported" for any other command.</summary>
    public static Func<Session, Task<object>> Answer(
        HttpContext http, GiftcodeStore giftcodes, BusinessCalendar calendar, PaygateEndpoints.MoveLimiter limiter) =>
        session => AnswerAsync(http, session, giftcodes, calendar, limiter);

    private static async Task<object> AnswerAsync(
        HttpContext http, Session session, GiftcodeStore giftcodes, BusinessCalendar calendar, PaygateEndpoints.MoveLimiter limiter)
    {
        // A JSON body only: a page of another site can POST text/plain without a preflight (IdentityEndpoints.PostAsync); the client
        // sends application/json (GameHTTPNetwork.ts:260-262).
        if (!http.Request.HasJsonContentType() || await ReadAsync(http) is not { } body || body.Command is not (Web or Native))
        {
            return Refusal(IdentityMessages.Unsupported);
        }

        if (!limiter.TryAcquire(session.PlayerId))
        {
            return Refusal(IdentityMessages.TooManyRequests);
        }

        var outcome = await giftcodes.TakeAsync(session.PlayerId, body.Code, ClientAddress.PartitionOf(http), http.RequestAborted);
        return outcome switch
        {
            GiftcodeOutcome.Taken taken => new LobbyEndpoints.Reply<LobbyEndpoints.MessageData>(
                0, new LobbyEndpoints.MessageData(GiftcodeWords.Taken(taken.Amount))),
            GiftcodeOutcome.AlreadyTaken already => Refusal(GiftcodeWords.AlreadyTaken(already.Amount, already.At, calendar.TimeZone)),
            GiftcodeOutcome.Refused refused => Refusal(GiftcodeWords.Refused(refused.Why, refused.Rules, calendar.TimeZone)),
            GiftcodeOutcome.Unknown => Refusal(GiftcodeWords.Unknown),
            GiftcodeOutcome.Unavailable => Refusal(IdentityMessages.Busy),
            _ => throw new InvalidOperationException($"A giftcode came to {outcome}, which no answer is written for."),
        };
    }

    private static LobbyEndpoints.Reply<LobbyEndpoints.MessageData> Refusal(string message) => new(1, new LobbyEndpoints.MessageData(message));

    // The command and the code; anything else of the body is not read. Null for a body that is not one JSON object within the bound.
    private static async Task<Body?> ReadAsync(HttpContext http)
    {
        if (http.Request.ContentLength is > MaxBodyBytes)
        {
            return null;
        }

        try
        {
            using var body = new MemoryStream();
            var buffer = new byte[512];
            int read;
            while ((read = await http.Request.Body.ReadAsync(buffer, http.RequestAborted)) > 0)
            {
                if (body.Length + read > MaxBodyBytes)
                {
                    return null;
                }

                body.Write(buffer, 0, read);
            }

            using var json = JsonDocument.Parse(body.ToArray());
            var root = json.RootElement;
            return root.ValueKind == JsonValueKind.Object
                   && root.TryGetProperty("command", out var command) && command.ValueKind == JsonValueKind.String
                ? new Body(command.GetString()!, root.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String ? code.GetString() : null)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record Body(string Command, string? Code);
}
