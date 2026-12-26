using Platform.Core.Identity;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B profile popup's own account work (chat 03 of the fourth round, docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.8): the avatar a
/// player picks and the password it changes itself. Both go to ONE command, <c>user.update_info_url</c> — the client points
/// <c>changePassURL</c>, <c>changeUserName</c>, <c>activatePhoneURL</c> and <c>updateUserIDURL</c> at it all at once ([H] T606/
/// GameConfigManager.ts:775-779) — and what the body carries says which: <c>avatar</c> (T626/IconAvarta.ts:23-28) or <c>password</c> with
/// <c>old_password</c> (T615/PopupChangePassword.ts:156-162).
/// <list type="bullet">
/// <item>The codes BOTH popups read: 200 their success (each reads <c>data[0]</c> unguarded, so a success always carries it), and
/// <see cref="UpdateRefusedCode"/> — 400 — the ONE code whose <c>message</c> they toast (IconAvarta:30-38, PCP:166, 194-196). A code of
/// neither kind does nothing at all in the change-password popup (:166-193): no refusal is sent with one. 203 is the captcha's own
/// (PCP:167 asks a new image and toasts), so a wrong captcha says so; a session that ended goes out as 400, not as the 401 the other
/// commands use, because 401 would leave the player staring at a popup that answered nothing.</item>
/// <item>The change of password needs the captcha the popup fetched from <c>user.auth_changepw_url2</c> — <see cref="SimmsJsonRest.AuthPath"/>
/// itself: one kind of image serves login, sign-up and this (PCP:115 asks it with the session in <c>"x-token"</c>, a body the command does
/// not read). It is spent before the password is tried, as at login.</item>
/// <item>A changed avatar shows at once: the popup takes the <c>avatar</c> of the reply (IconAvarta:33), and a page that comes back reads
/// the login reply's <c>avatar</c> and cmd 100's <c>a</c> — both <see cref="AvatarNames"/>, the same spelling as the picker's frames.</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    public const string UpdateInfoPath = "/api/user/update-info";

    /// <summary>
    /// [H] IconAvarta:30, PopupChangePassword.ts:166: 400 (and 500) is the one refusal whose message these popups show. Login's
    /// <see cref="CaptchaRequiredCode"/> is the same number on another command — there it also turns the captcha box on.
    /// </summary>
    private const int UpdateRefusedCode = 400;

    /// <summary>
    /// The <c>password_level</c> a changed password reports (PCP:187-191, which falls back to 2 itself): 2, "good enough". 1 is the one
    /// value the popup refuses to close on ("Cần phải đổi mật khẩu có độ bảo mật tốt hơn", PCP:216-220) — and no password this server
    /// accepts is weak by its own rule (<see cref="IdentityRules.CheckPassword"/>: 6..30, letters and digits).
    /// </summary>
    private const int GoodPasswordLevel = 2;

    private const string AvatarUnknown = "Ảnh đại diện không hợp lệ.";

    private static async Task<object> UpdateInfoAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        if (await ReadJsonAsync<AccountUpdateForm>(http, ct) is not { } form)
        {
            return Error(UpdateRefusedCode, IdentityMessages.Unsupported);
        }

        var session = await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct);
        if (session is null)
        {
            return Error(UpdateRefusedCode, IdentityMessages.SessionEnded);
        }

        if (!string.IsNullOrEmpty(form.Avatar))
        {
            return await ChangeAvatarAsync(identity, session, form.Avatar, ct);
        }

        if (!string.IsNullOrEmpty(form.Password))
        {
            return await ChangePasswordAsync(http, identity, session, form, ct);
        }

        // A rename or a number through this command: neither is served yet, and saying so beats a popup that hangs on its loading spinner.
        return Error(UpdateRefusedCode, IdentityMessages.Unsupported);
    }

    /// <summary>
    /// The picker sends the frame's own name ("Avatar0".."Avatar59"); it is stored as the id <see cref="AvatarNames.IdOf"/> gives, and the
    /// reply spells the stored id back — so the picture the popup shows is the one the next login and the next cmd 100 will send.
    /// </summary>
    private static async Task<object> ChangeAvatarAsync(IIdentityService identity, Session session, string avatar, CancellationToken ct)
    {
        if (AvatarNames.IdOf(avatar) is not { } avatarId)
        {
            return Error(UpdateRefusedCode, AvatarUnknown);
        }

        if (!await identity.SetAvatarAsync(session.PlayerId, avatarId, ct))
        {
            // The row is gone, or the write touched nothing: never answered as a success (the popup would show a picture nothing kept).
            return Error(UpdateRefusedCode, IdentityMessages.Busy);
        }

        return new AvatarReply(Ok, OkCode, "", [new AvatarData(AvatarNames.Of(avatarId))]);
    }

    /// <summary>
    /// The captcha first, spent whatever the passwords are (as login spends it before the password), then the change itself. EVERY login of
    /// the player ends with it, this page's among them (one live login per player, V005: a session anyone else copied is the same login) — the
    /// popup toasts its success, saves the new password itself (PCP:182-186) and the page signs in again.
    /// </summary>
    private static async Task<object> ChangePasswordAsync(
        HttpContext http, IIdentityService identity, Session session, AccountUpdateForm form, CancellationToken ct)
    {
        if (await CaptchaRefusalAsync(http, form.Token, form.Captcha, ct) is { } refused)
        {
            return refused;
        }

        var changed = await identity.ChangePasswordAsync(session.PlayerId, form.OldPassword ?? "", form.Password ?? "", ct);
        return changed.Succeeded
            ? new PasswordReply(Ok, OkCode, "", [new PasswordData(GoodPasswordLevel)])
            : Error(UpdateRefusedCode, changed.Error!.Message);
    }
}
