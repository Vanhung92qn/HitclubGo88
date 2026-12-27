using Platform.Core.Identity;
using Platform.Infrastructure.Identity;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B "Kích hoạt SĐT" popup (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.12), opened from the account popup's button
/// ([H] T627/PopupUserInfo.ts:333-337, which shows it only while the account has no number).
/// <list type="bullet">
/// <item>🔴 TWO WAYS to a number, and the players' Telegram bot is the first of them (ticket 03, package 4; the owner, 2026-12-27:
/// "tôi muốn kích hoạt số điện thoại qua telegram"). While <see cref="TelegramBotGate"/> says the bot is open, this asks
/// <see cref="PhoneStore"/> for a request and answers with the bot's own link, which the popup's MỞ TELEGRAM opens; the player shares
/// their number with the bot, the bot sends the six digits, and they go into the popup's code box. While the bot is closed (no key,
/// the admin's switch off, a token the key cannot open), the sandbox's own way stands in: a code into the player's inbox
/// (<see cref="PlayerPhoneStore"/>, V823), no SMS, never any.</item>
/// <item>Either way the number ends in ONE place, <c>identity.phone_link</c> (V824): the login, the session check, the admin's page
/// and the admin's unlink read that row, and <c>uq_phone_link_phone</c> — not a read — is what keeps one number to one account.</item>
/// <item>Two calls, both POST with <c>X-TOKEN</c> and a JSON body, named in the profile under <c>pay.urls</c>:
/// <c>postSendOtp</c> takes <c>{phone, app_id, fg_id}</c> ([H] T613/PopupActivePhone.ts:208-236) and <c>postVerifyOtp</c> takes
/// <c>{phone, code, app_id, fg_id}</c> (:237-265). <c>app_id</c> and <c>fg_id</c> are the client's own and are not read. On the bot's
/// way the typed number is the REQUEST's, read back from it: the code is the number's, so the second call needs no number.</item>
/// <item>Their reply is NOT this dialect's <c>{status, code, message}</c>: the popup reads <c>{success, msg}</c> and toasts
/// <c>msg</c> whenever <c>success</c> is false — so every answer here, a failure of the host among them, carries both keys and words
/// a player can read. <c>url</c> comes with them only on the bot's way; a client without the MỞ TELEGRAM button ignores it and the
/// player opens the bot by the name in <c>msg</c>.</item>
/// <item>The popup opens on tab 1 (type the number) because the profile's <c>activePhoneNumberData</c> says
/// <c>needShowPopupActiveWithSwitchboard: false</c> (:111-129). Tab 3, the switchboard that asks the player to text a short number,
/// is what a real operator would use and has nothing to serve it here.</item>
/// <item>The number this server sends back on a login or a session check is the local form (<c>0987654321</c>), the form the popup
/// itself stores after an activation (:250); the account popup stars all but its first five characters (T627/PopupUserInfo.ts:122-129).</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>POST (<c>pay.urls.postSendOtp</c>): a number, and the way a code comes for it.</summary>
    public const string PhoneSendOtpPath = "/api/pay/phone/send-otp";

    /// <summary>POST (<c>pay.urls.postVerifyOtp</c>): the code the player read, in the bot or in the inbox.</summary>
    public const string PhoneVerifyOtpPath = "/api/pay/phone/verify-otp";

    /// <summary>What these two answer when the host itself failed: the popup's shape, with words (never a bare "false").</summary>
    private static readonly PhoneOtpReply PhoneBusy = new(false, IdentityMessages.Busy);

    private static async Task<object> PhoneSendOtpAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return new PhoneOtpReply(false, IdentityMessages.Unsupported);
        }

        if (await ReadJsonAsync<PhoneOtpForm>(http, ct) is not { } form)
        {
            return new PhoneOtpReply(false, PhoneActivationMessages.InvalidPhone);
        }

        if (await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct) is not { } session)
        {
            return new PhoneOtpReply(false, IdentityMessages.SessionEnded);
        }

        if (PhoneNumbers.Normalize(form.Phone) is not { } number)
        {
            return new PhoneOtpReply(false, PhoneActivationMessages.InvalidPhone);
        }

        // The bot first, the inbox while it is closed. A gate that cannot be read at all throws, and the popup is told the host is
        // busy (PhoneBusy): a number is not quietly sent down the other way when it is unknown which way is open.
        if (await PhoneBotAsync(http, ct) is { } bot)
        {
            return await PhoneAskBotAsync(http, session.PlayerId, number, bot, ct).ConfigureAwait(false);
        }

        var drawn = await Phones(http).SendCodeAsync(session.PlayerId, number, ct);
        return drawn.Fate switch
        {
            PhoneCodeFate.Sent => new PhoneOtpReply(true, PhoneActivationMessages.CodeSent),
            PhoneCodeFate.BadNumber => new PhoneOtpReply(false, PhoneActivationMessages.InvalidPhone),
            PhoneCodeFate.AlreadyActive => new PhoneOtpReply(false, PhoneActivationMessages.AlreadyActive),
            PhoneCodeFate.NumberTaken => new PhoneOtpReply(false, PhoneActivationMessages.NumberTaken),
            PhoneCodeFate.TooSoon => new PhoneOtpReply(false, PhoneActivationMessages.TooSoon),
            PhoneCodeFate.TooManyCodes => new PhoneOtpReply(false, PhoneActivationMessages.TooManyCodes),
            _ => throw new InvalidOperationException($"A phone code came to {drawn.Fate}, which no answer is written for."),
        };
    }

    private static async Task<object> PhoneVerifyOtpAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return new PhoneOtpReply(false, IdentityMessages.Unsupported);
        }

        if (await ReadJsonAsync<PhoneOtpForm>(http, ct) is not { } form)
        {
            return new PhoneOtpReply(false, PhoneActivationMessages.WrongCode);
        }

        if (await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct) is not { } session)
        {
            return new PhoneOtpReply(false, IdentityMessages.SessionEnded);
        }

        if (await PhoneBotAsync(http, ct) is not null)
        {
            var linked = await http.RequestServices.GetRequiredService<PhoneStore>().LinkAsync(session.PlayerId, form.Code, ct);
            if (linked.Fate is not LinkFate.NoRequest)
            {
                return linked.Fate switch
                {
                    LinkFate.Linked => new PhoneOtpReply(true, PhoneActivationMessages.Activated),
                    // No live code of the request's number matched: none sent, it died of age, or another number was shared.
                    LinkFate.WrongCode => new PhoneOtpReply(false, PhoneActivationMessages.WrongCode),
                    LinkFate.Locked => new PhoneOtpReply(false, PhoneActivationMessages.TooManyWrong),
                    LinkFate.NumberTaken => new PhoneOtpReply(false, PhoneActivationMessages.NumberTaken),
                    LinkFate.AlreadyLinked => new PhoneOtpReply(false, PhoneActivationMessages.AlreadyActive),
                    LinkFate.NotAPerson => new PhoneOtpReply(false, IdentityMessages.Unsupported),
                    var fate => throw new InvalidOperationException($"A phone link came to {fate}, which no answer is written for."),
                };
            }

            // Nothing is pending with the bot. A code drawn into the inbox before the bot opened is still the player's to type, so
            // the other way answers — and NoRequest counts no wrong try, so neither way counts one twice.
        }

        var activation = await Phones(http).ActivateAsync(session.PlayerId, form.Phone, form.Code, ct);
        return activation.Fate switch
        {
            PhoneActivationFate.Activated => new PhoneOtpReply(true, PhoneActivationMessages.Activated),
            PhoneActivationFate.BadNumber => new PhoneOtpReply(false, PhoneActivationMessages.InvalidPhone),
            // Six digits that are not the open code and a box that is not six digits read the same to a player.
            PhoneActivationFate.BadCode or PhoneActivationFate.WrongCode => new PhoneOtpReply(false, PhoneActivationMessages.WrongCode),
            PhoneActivationFate.NoCode => new PhoneOtpReply(false, PhoneActivationMessages.NoCode),
            PhoneActivationFate.Locked => new PhoneOtpReply(false, PhoneActivationMessages.Locked),
            PhoneActivationFate.AlreadyActive => new PhoneOtpReply(false, PhoneActivationMessages.AlreadyActive),
            PhoneActivationFate.NumberTaken => new PhoneOtpReply(false, PhoneActivationMessages.NumberTaken),
            _ => throw new InvalidOperationException($"A phone activation came to {activation.Fate}, which no answer is written for."),
        };
    }

    /// <summary>
    /// "This account wants that number", and the bot's own link for it: a fresh start code every time, so the link in the newest
    /// answer is the one the bot greets this account by (docs/THIET-KE-XAC-MINH-SDT.md §2.8). The code goes to this answer and
    /// nowhere else — never to a log.
    /// </summary>
    private static async Task<PhoneOtpReply> PhoneAskBotAsync(
        HttpContext http, long playerId, string number, OpenTelegramBot bot, CancellationToken ct)
    {
        var request = await http.RequestServices.GetRequiredService<PhoneStore>().RequestLinkAsync(playerId, number, ct);
        return request.Fate switch
        {
            PhoneRequestFate.Requested => new PhoneOtpReply(
                true, PhoneActivationMessages.BotCodeSent(bot.Username), PhoneStarts.LinkTo(bot.Username, request.Start!)),
            PhoneRequestFate.AlreadyLinked => new PhoneOtpReply(false, PhoneActivationMessages.AlreadyActive),
            PhoneRequestFate.Locked => new PhoneOtpReply(false, PhoneActivationMessages.TooManyWrong),
            PhoneRequestFate.NotAPerson => new PhoneOtpReply(false, IdentityMessages.Unsupported),
            var fate => throw new InvalidOperationException($"A phone request came to {fate}, which no answer is written for."),
        };
    }

    /// <summary>The players' bot while phone verification is open on this host, else null (the sandbox's inbox stands in).</summary>
    private static Task<OpenTelegramBot?> PhoneBotAsync(HttpContext http, CancellationToken ct) =>
        http.RequestServices.GetRequiredService<TelegramBotGate>().OpenAsync(ct);

    private static PlayerPhoneStore Phones(HttpContext http) => http.RequestServices.GetRequiredService<PlayerPhoneStore>();

    /// <summary>The number a login or a session check carries in <c>data[0].phone</c>, or null for an account with none (the key is
    /// then left out, which every reader takes as "say nothing about it": [H] T592/LoadingScene.ts:461, T606/GamePlayManager.ts:488,
    /// T643/WSCardGameHandle.ts:161 all guard it). Read where every activated number lives, by either way (V824).</summary>
    private static async Task<string?> PhoneOfAsync(HttpContext http, long playerId, CancellationToken ct) =>
        await http.RequestServices.GetRequiredService<PhoneStore>().ReadPhoneAsync(playerId, ct) is { } stored
            ? PhoneNumbers.Local(stored)
            : null;
}
