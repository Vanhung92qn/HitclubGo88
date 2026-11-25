using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Primitives;
using Platform.Api.Lobby;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;

namespace Platform.Api.Paygate;

/// <summary>
/// The phone verification's three paygate commands (docs/THIET-KE-XAC-MINH-SDT.md §2, §3; docs/HOP-DONG-TAI-KHOAN-SANH.md §4):
/// <list type="bullet">
///   <item><c>getOTPCode&amp;type=1&amp;phone=…</c> (KichHoatSDTPopup.ts:42-47): "this account wants that number" — the code comes from the
///   bot, to the number's owner;</item>
///   <item><c>getOTPCode&amp;type=2</c> (ProfilesPopup.ts:379-389): an unlink code, sent by THIS process to the account's linked chat; status 0
///   only once Telegram said it took it (rule 19);</item>
///   <item><c>activePhone&amp;otp=…</c> and <c>deactivePhone&amp;otp=…</c> (OTPPopup.ts:90-92): the code typed.</item>
/// </list>
/// Closed (status 1 "đang tạm đóng") unless <see cref="TelegramBotGate"/> says the bot is open. Every refusal is status 1 with
/// data.message (KichHoatSDTPopup.ts:65-68, 82-85; ProfilesPopup.ts:403-406, 419-422); 500 stays "refresh the token" alone. Nothing is
/// logged here: no number, no code, no token. No database connection or transaction is held while Telegram is called.
/// </summary>
internal sealed class PhoneCommands(TelegramBotGate gate, PhoneStore phones, TelegramBotApi telegram) : IDisposable
{
    /// <summary>getOTPCode a player may send in <see cref="CodeWindow"/>: a person needs one or two; the codes' own limits are the database's.</summary>
    public const int CodesPerWindow = 5;

    public static readonly TimeSpan CodeWindow = TimeSpan.FromMinutes(10);

    private readonly PartitionedRateLimiter<long> _codes = PartitionedRateLimiter.Create<long, long>(player =>
        RateLimitPartition.GetFixedWindowLimiter(player, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = CodesPerWindow,
            Window = CodeWindow,
            QueueLimit = 0,
        }));

    public async Task<object> GetOtpCodeAsync(HttpContext http, Session session)
    {
        var type = http.Request.Query["type"];
        if (type.Count != 1 || type[0] is not ("1" or "2"))
        {
            // CHANGE_PW, CHUYEN_TIEN, FORGOT_PW…: not served (docs/THIET-KE-XAC-MINH-SDT.md §15).
            return Refusal(IdentityMessages.Unsupported);
        }

        if (await gate.OpenAsync(http.RequestAborted) is not { } bot)
        {
            return Refusal(PhoneMessages.Closed);
        }

        using var lease = _codes.AttemptAcquire(session.PlayerId);
        if (!lease.IsAcquired)
        {
            return Refusal(IdentityMessages.TooManyRequests);
        }

        return type[0] == "1"
            ? await RequestLinkAsync(http, session, bot)
            : await SendUnlinkCodeAsync(http, session, bot);
    }

    public async Task<object> ActivateAsync(HttpContext http, Session session)
    {
        if (await gate.OpenAsync(http.RequestAborted) is null)
        {
            return Refusal(PhoneMessages.Closed);
        }

        var result = await phones.LinkAsync(session.PlayerId, Single(http.Request.Query["otp"]), http.RequestAborted);
        return result.Fate switch
        {
            // KichHoatSDTPopup.ts:64: phoneNumber = data.phone — masked, exactly what the profile shows of it (§8).
            LinkFate.Linked => new LobbyEndpoints.Reply<LinkedData>(0, new LinkedData(PhoneMessages.Linked, PhoneNumbers.Masked(result.Phone!))),
            LinkFate.WrongCode => Refusal(PhoneMessages.WrongCode),
            LinkFate.NoRequest => Refusal(PhoneMessages.NoRequest),
            LinkFate.Locked => Refusal(PhoneMessages.Locked),
            LinkFate.NumberTaken => Refusal(PhoneMessages.NumberTaken),
            LinkFate.AlreadyLinked => Refusal(PhoneMessages.AlreadyLinked),
            LinkFate.NotAPerson => Refusal(IdentityMessages.Unsupported),
            _ => throw new InvalidOperationException($"activePhone came to {result.Fate}, which no answer is written for."),
        };
    }

    public async Task<object> DeactivateAsync(HttpContext http, Session session)
    {
        if (await gate.OpenAsync(http.RequestAborted) is null)
        {
            return Refusal(PhoneMessages.Closed);
        }

        return await phones.UnlinkAsync(session.PlayerId, Single(http.Request.Query["otp"]), http.RequestAborted) switch
        {
            UnlinkFate.Unlinked => Refusal(PhoneMessages.Unlinked, status: 0),
            UnlinkFate.WrongCode => Refusal(PhoneMessages.UnlinkWrongCode),
            UnlinkFate.NotLinked => Refusal(PhoneMessages.NotLinked),
            UnlinkFate.Locked => Refusal(PhoneMessages.Locked),
            var fate => throw new InvalidOperationException($"deactivePhone came to {fate}, which no answer is written for."),
        };
    }

    public void Dispose() => _codes.Dispose();

    private async Task<object> RequestLinkAsync(HttpContext http, Session session, OpenTelegramBot bot)
    {
        if (PhoneNumbers.Normalize(Single(http.Request.Query["phone"])) is not { } phone)
        {
            return Refusal(PhoneMessages.InvalidPhone);
        }

        // The same answer whatever the number is to the database — free, another account's, this player's other account's: the game
        // never tells which numbers are registered (owner's Q4 = A). Only the bot tells the number's owner.
        var request = await phones.RequestLinkAsync(session.PlayerId, phone, http.RequestAborted);
        return request.Fate switch
        {
            // Client patch #64 opens https://t.me/<bot>?start=<telegramStart> with the OTP popup's MỞ TELEGRAM; a client without it reads
            // only data.message. The code goes to this answer and nowhere else.
            PhoneRequestFate.Requested => new LobbyEndpoints.Reply<RequestedData>(
                0, new RequestedData(PhoneMessages.Requested(bot.Username), request.Start!)),
            PhoneRequestFate.AlreadyLinked => Refusal(PhoneMessages.AlreadyLinked),
            PhoneRequestFate.Locked => Refusal(PhoneMessages.Locked),
            PhoneRequestFate.NotAPerson => Refusal(IdentityMessages.Unsupported),
            var fate => throw new InvalidOperationException($"getOTPCode type 1 came to {fate}, which no answer is written for."),
        };
    }

    private async Task<object> SendUnlinkCodeAsync(HttpContext http, Session session, OpenTelegramBot bot)
    {
        var issue = await phones.IssueUnlinkCodeAsync(session.PlayerId, http.RequestAborted);
        switch (issue.Fate)
        {
            case UnlinkCodeFate.Issued:
                break;
            case UnlinkCodeFate.NotLinked:
                return Refusal(PhoneMessages.NotLinked);
            case UnlinkCodeFate.TooMany:
                return Refusal(PhoneMessages.TooManyCodes);
            case UnlinkCodeFate.Locked:
                return Refusal(PhoneMessages.Locked);
            default:
                throw new InvalidOperationException($"getOTPCode type 2 came to {issue.Fate}, which no answer is written for.");
        }

        // The code committed; its transaction and connection are gone before Telegram is called.
        try
        {
            await telegram.SendMessageAsync(bot.Token, issue.TelegramChatId, PhoneBotWords.UnlinkCode(issue.Code!), null, http.RequestAborted);
        }
        catch (TelegramCallException ex)
        {
            // Never "sent" unless Telegram said so; a code the player may never see is not left live.
            await phones.DropUndeliveredAsync(issue.CodeId, CancellationToken.None);
            return Refusal(ex.Failure switch
            {
                TelegramFailure.Forbidden or TelegramFailure.ChatNotFound => PhoneMessages.UnlinkBlocked(bot.Username),
                _ when ex.MayHaveActed => PhoneMessages.UnlinkUnknown,
                _ => PhoneMessages.UnlinkNotSent,
            });
        }

        return Refusal(PhoneMessages.UnlinkSent, status: 0);
    }

    /// <summary>One value of a query parameter, or null (absent, or sent twice).</summary>
    private static string? Single(StringValues values) => values.Count == 1 ? values[0] : null;

    /// <summary>{status, data:{message}} — status 1 a refusal (a toast), status 0 an answer that is only words.</summary>
    private static LobbyEndpoints.Reply<LobbyEndpoints.MessageData> Refusal(string message, int status = 1) =>
        new(status, new LobbyEndpoints.MessageData(message));

    /// <summary>
    /// KichHoatSDTPopup.activateCallback: data.message above the OTP box; data.telegramStart the request's start code (V492), which
    /// client patch #64 keeps for the popup's MỞ TELEGRAM.
    /// </summary>
    private sealed record RequestedData(
        [property: JsonPropertyName("message")] string Message,
        [property: JsonPropertyName("telegramStart")] string TelegramStart);

    /// <summary>KichHoatSDTPopup.ts:56-64: data.message (a toast) and data.phone (the profile's number).</summary>
    private sealed record LinkedData(
        [property: JsonPropertyName("message")] string Message,
        [property: JsonPropertyName("phone")] string Phone);
}
