using Platform.Core.Identity;
using Platform.Infrastructure.Identity;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B security tab's authenticator (chat 03 of the fourth round, package 1b; docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.10):
/// the QR an app scans, the code that registers it, the code that takes it away, and the three switches the tab shows. The client reaches
/// them through two groups of profile keys it reads at startup — <c>eAuthenticator.{info, register, unbind}</c> and <c>otp.setting</c>
/// ([H] T606/GameConfigManager.ts:764, [G] :772).
/// <list type="bullet">
/// <item>Both popups ALWAYS toast <c>message</c> ([H] T627/LayerUserSecurityEAuthen.ts:117, :77; T628/UserSecurityOTPActive.ts:98), so
/// every answer here carries words a player can read — a success among them.</item>
/// <item>A success always carries <c>data</c>: the QR's reader takes <c>data[0]</c> on code 200 unguarded (LayerUserSecurityEAuthen:143),
/// and the other two read it guarded but would throw on a missing key.</item>
/// <item><c>otp.info</c> is NOT served and NOT in the profile: <c>requestGetOTPInfo</c> ([H] T606/GamePlayManager.ts:519) has no caller in
/// either client — the switches travel with the login and the session check instead, which is what the tab reads after a reload.</item>
/// <item>The code is spent by the very statement that does the work (<see cref="PlayerTotpStore"/>), so a code seen over a shoulder is
/// dead once used, and two requests carrying one code never both pass.</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>GET, <c>X-TOKEN</c>: the QR of a pending authenticator (<c>eAuthenticator.info</c>).</summary>
    public const string TotpQrPath = "/api/user/totp";

    /// <summary>POST (<c>eAuthenticator.register</c>): a code from the app that scanned the QR.</summary>
    public const string TotpRegisterPath = "/api/user/totp/register";

    /// <summary>POST (<c>eAuthenticator.unbind</c>): a code from the authenticator being taken away.</summary>
    public const string TotpUnbindPath = "/api/user/totp/unbind";

    /// <summary>POST (<c>otp.setting</c>): the three switches, with a code.</summary>
    public const string OtpSettingPath = "/api/user/otp/setting";

    /// <summary>The one kind of authenticator served: <c>OTP.E_AUTHENTICATOR</c> ([H] T642/GetOTPButton.ts:13, [G] T641/…:14).</summary>
    public const string TotpType = "TOTP";

    /// <summary>
    /// Where the tab's download button sends a player ([H] T627/LayerUserSecurityEAuthen.ts:171-191 picks one by the device): Google
    /// Authenticator, the app whose defaults this server's TOTP speaks — SHA-1, six digits, thirty seconds. Any other TOTP app reads the
    /// same QR; these three are only what the button offers.
    /// </summary>
    public const string AuthenticatorAndroidUrl = "https://play.google.com/store/apps/details?id=com.google.android.apps.authenticator2";

    /// <inheritdoc cref="AuthenticatorAndroidUrl"/>
    public const string AuthenticatorIosUrl = "https://apps.apple.com/app/google-authenticator/id388497605";

    /// <inheritdoc cref="AuthenticatorAndroidUrl"/>
    public const string AuthenticatorWebUrl = "https://support.google.com/accounts/answer/1066447";

    /// <summary>The cashier withdrawal's switch ([H] T628/UserSecurityOTPActive.ts:146-150).</summary>
    private const int WithdrawAction = 99;

    /// <summary>The safe withdrawal's switch (:151-155).</summary>
    private const int WithdrawSafeAction = 101;

    private const string TotpClosed = "Tính năng Authenticator chưa được mở.";
    private const string TotpNotRegistered = "Bạn chưa kích hoạt Authenticator OTP.";
    private const string TotpAlreadyRegistered = "Bạn đã kích hoạt Authenticator OTP.";
    private const string TotpWrongCode = "Mã OTP không đúng.";
    private const string TotpRegistered = "Kích hoạt Authenticator OTP thành công.";
    private const string TotpUnbound = "Đã hủy Authenticator OTP.";
    private const string TotpSettingSaved = "Đã lưu thiết lập bảo mật.";

    /// <summary>
    /// The QR. A fresh secret each time the tab opens an unregistered authenticator; a registered one is never drawn over (an unbind comes
    /// first), and a portal with no sealing key says so instead of showing a picture no code could confirm.
    /// </summary>
    private static async Task<object> TotpQrAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        // A GET, but one that stores a pending secret: the portal's own page only, as the commands that write are.
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        var session = await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct);
        if (session is null)
        {
            return Error(UpdateRefusedCode, IdentityMessages.SessionEnded);
        }

        var store = http.RequestServices.GetRequiredService<PlayerTotpStore>();
        return await store.QrAsync(session.PlayerId, session.Username, site.Origin.Host, ct) is { } qr
            ? new TotpQrReply(Ok, OkCode, "", [qr])
            : Error(UpdateRefusedCode, store.IsOpen ? TotpAlreadyRegistered : TotpClosed);
    }

    /// <summary>Registers the pending authenticator. Every switch starts off; the tab then turns on what the player wants.</summary>
    private static async Task<object> TotpRegisterAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        if (await ReadJsonAsync<TotpRegisterForm>(http, ct) is not { } form)
        {
            return Error(UpdateRefusedCode, IdentityMessages.Unsupported);
        }

        if (!string.Equals(form.Type, TotpType, StringComparison.Ordinal))
        {
            // "TELEGRAM" and "SMS" are kinds of this command the server does not serve.
            return Error(UpdateRefusedCode, IdentityMessages.Unsupported);
        }

        if (await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct) is not { } session)
        {
            return Error(UpdateRefusedCode, IdentityMessages.SessionEnded);
        }

        var store = http.RequestServices.GetRequiredService<PlayerTotpStore>();
        var change = await store.RegisterAsync(session.PlayerId, form.OtpCode, ct);
        return change.Fate is TotpChangeFate.Done
            ? new OtpStateReply(Ok, OkCode, TotpRegistered, [SwitchesOf(change.State!)])
            : Error(UpdateRefusedCode, WordsOf(change.Fate));
    }

    /// <summary>Takes the authenticator away. The reply carries no switches: none stand once it is gone.</summary>
    private static async Task<object> TotpUnbindAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        if (await ReadJsonAsync<TotpCodeForm>(http, ct) is not { } form)
        {
            return Error(UpdateRefusedCode, IdentityMessages.Unsupported);
        }

        if (await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct) is not { } session)
        {
            return Error(UpdateRefusedCode, IdentityMessages.SessionEnded);
        }

        var store = http.RequestServices.GetRequiredService<PlayerTotpStore>();
        var change = await store.UnbindAsync(session.PlayerId, form.OtpCode, ct);
        return change.Fate is TotpChangeFate.Done
            ? new OtpStateReply(Ok, OkCode, TotpUnbound, [])
            : Error(UpdateRefusedCode, WordsOf(change.Fate));
    }

    /// <summary>
    /// Stores the three switches. <c>ALLOW_LOGIN_OTHER_DEVICE</c> is kept as the player's choice, and the login (package 1b-2) will read
    /// it as "every login": this wire stores no fingerprint of a device (§2.7), so "a device seen before" is a thing the server cannot
    /// know, and a security switch that cannot be honoured is honoured the strict way.
    /// </summary>
    private static async Task<object> OtpSettingAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        if (await ReadJsonAsync<OtpSettingForm>(http, ct) is not { } form || LoginAskOf(form.LoginAction) is not { } loginAsk)
        {
            return Error(UpdateRefusedCode, IdentityMessages.Unsupported);
        }

        if (await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct) is not { } session)
        {
            return Error(UpdateRefusedCode, IdentityMessages.SessionEnded);
        }

        var store = http.RequestServices.GetRequiredService<PlayerTotpStore>();
        var change = await store.SetSettingsAsync(
            session.PlayerId, form.OtpCode, loginAsk, AskedFor(form, WithdrawAction), AskedFor(form, WithdrawSafeAction), ct);
        return change.Fate is TotpChangeFate.Done
            ? new OtpStateReply(Ok, OkCode, TotpSettingSaved, [SwitchesOf(change.State!)])
            : Error(UpdateRefusedCode, WordsOf(change.Fate));
    }

    /// <summary>Whether the tab asks for a code before action <paramref name="action"/>; a switch it did not send is off.</summary>
    private static bool AskedFor(OtpSettingForm form, int action) =>
        form.WithdrawActions?.FirstOrDefault(a => a.Type == action)?.IsEnable ?? false;

    /// <summary>The radio button the tab sent, or null for a word this server does not know (the request is then refused).</summary>
    private static OtpLoginAsk? LoginAskOf(string? loginAction) => loginAction switch
    {
        "ALLOW_LOGIN" => OtpLoginAsk.Always,
        "ALLOW_LOGIN_OTHER_DEVICE" => OtpLoginAsk.OtherDevice,
        "DISABLE_LOGIN_OTP" => OtpLoginAsk.Never,
        _ => null,
    };

    /// <summary>The switches on the wire. <c>allow_login</c> and <c>allow_login_other_device</c> are the one radio button, spelled as two.</summary>
    private static OtpSwitches SwitchesOf(OtpState state) => new(
        state.LoginAsk is OtpLoginAsk.Always,
        state.LoginAsk is OtpLoginAsk.OtherDevice,
        state.Withdraw,
        state.WithdrawSafe);

    /// <summary>
    /// The player's authenticator in a login or session-check reply: <c>otps</c> and the four switches, or nothing at all for a player with
    /// none — the client clears its own flags before reading, so silence reads as none.
    /// </summary>
    private static (IReadOnlyList<OtpTypeState>? Otps, OtpSwitches? Switches) OtpOf(OtpState? state)
    {
        if (state is null)
        {
            return (null, null);
        }

        return ([new OtpTypeState(TotpType, true)], SwitchesOf(state));
    }

    private static string WordsOf(TotpChangeFate fate) => fate switch
    {
        TotpChangeFate.Closed => TotpClosed,
        TotpChangeFate.NotRegistered => TotpNotRegistered,
        TotpChangeFate.AlreadyRegistered => TotpAlreadyRegistered,
        _ => TotpWrongCode,
    };
}
