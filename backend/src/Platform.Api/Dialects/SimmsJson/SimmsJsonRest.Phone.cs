using Platform.Core.Identity;
using Platform.Infrastructure.Identity;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B "Kích hoạt SĐT" popup (chat 03 of the fourth round, package 3b; docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.12),
/// opened from the account popup's button ([H] T627/PopupUserInfo.ts:333-337, which shows it only while the account has no number).
/// <list type="bullet">
/// <item>🔴 SANDBOX, as the owner asked (18/12): no SMS is sent. The six digits are written into the player's own inbox by the same
/// transaction that draws them (<see cref="PlayerPhoneStore"/>), and the admin's player page shows the open code beside the number.</item>
/// <item>Two calls, both POST with <c>X-TOKEN</c> and a JSON body, named in the profile under <c>pay.urls</c>:
/// <c>postSendOtp</c> takes <c>{phone, app_id, fg_id}</c> ([H] T613/PopupActivePhone.ts:208-234) and <c>postVerifyOtp</c> takes
/// <c>{phone, code, app_id, fg_id}</c> (:235-263). <c>app_id</c> and <c>fg_id</c> are the client's own and are not read.</item>
/// <item>Their reply is NOT this dialect's <c>{status, code, message}</c>: the popup reads <c>{success, msg}</c> and toasts
/// <c>msg</c> whenever <c>success</c> is false — so every answer here, a failure of the host among them, carries both keys and words
/// a player can read.</item>
/// <item>The popup opens on tab 1 (type the number) because the profile's <c>activePhoneNumberData</c> says
/// <c>needShowPopupActiveWithSwitchboard: false</c> (:111-129). Tab 3, the switchboard that asks the player to text a short number,
/// is what a real operator would use and has nothing to serve it here.</item>
/// <item>The number this server sends back on a login or a session check is the local form (<c>0987654321</c>), the form the popup
/// itself stores after an activation (:248); the account popup stars all but its first five characters (T627/PopupUserInfo.ts:122-129).</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>POST (<c>pay.urls.postSendOtp</c>): a number, and a code drawn for it.</summary>
    public const string PhoneSendOtpPath = "/api/pay/phone/send-otp";

    /// <summary>POST (<c>pay.urls.postVerifyOtp</c>): the code the player read in the inbox.</summary>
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

        var drawn = await http.RequestServices.GetRequiredService<PlayerPhoneStore>().SendCodeAsync(session.PlayerId, form.Phone, ct);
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

        var activation = await http.RequestServices.GetRequiredService<PlayerPhoneStore>()
            .ActivateAsync(session.PlayerId, form.Phone, form.Code, ct);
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

    /// <summary>The number a login or a session check carries in <c>data[0].phone</c>, or null for an account with none (the key is
    /// then left out, which every reader takes as "say nothing about it": [H] T592/LoadingScene.ts:461, T606/GamePlayManager.ts:488,
    /// T643/WSCardGameHandle.ts:161 all guard it).</summary>
    private static async Task<string?> PhoneOfAsync(HttpContext http, long playerId, CancellationToken ct) =>
        await http.RequestServices.GetRequiredService<PlayerPhoneStore>().ReadAsync(playerId, ct) is { } stored
            ? PhoneNumbers.Local(stored)
            : null;
}
