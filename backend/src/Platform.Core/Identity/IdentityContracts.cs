using System.Net;

namespace Platform.Core.Identity;

/// <summary>
/// Sign-up, sign-in and the credentials of a login. Every outcome a player can cause (a taken name, a wrong password,
/// an ended session) is a value — <see cref="IdentityResult{T}"/> — never an exception.
/// </summary>
public interface IIdentityService
{
    /// <summary>Creates the player, its ledger accounts and the sign-up grant in one transaction, then signs it in.</summary>
    Task<IdentityResult<SignedIn>> SignUpAsync(SignupRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a bot player — <c>kind = 2</c>, the explicit bot label — with its ledger accounts, a sign-up grant and a
    /// login, out of the referral tree and with no password sign-in. Returns the new player's id.
    /// </summary>
    Task<IdentityResult<long>> ProvisionBotAsync(string username, string displayName, CancellationToken cancellationToken);

    Task<IdentityResult<SignedIn>> SignInAsync(string username, string password, ClientInfo client, CancellationToken cancellationToken);

    /// <summary>
    /// A password sign-in with a SECOND factor (the generation-B login's authenticator, docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.11):
    /// <paramref name="otp"/> is asked once, after the password is proved right and BEFORE any login is opened — so a sign-in that still
    /// owes a code leaves no live login and replaces none. Its refusal is returned as the sign-in's own. A test double, and every wire
    /// without a second factor, inherits the plain sign-in.
    /// </summary>
    Task<IdentityResult<SignedIn>> SignInAsync(
        string username, string password, ClientInfo client, LoginOtpGate? otp, CancellationToken cancellationToken) =>
        SignInAsync(username, password, client, cancellationToken);

    /// <summary>
    /// <c>loginToken</c>: a page load or a tab coming back. Exchanges the refresh token for a new one (rotation) and
    /// issues fresh credentials of the SAME login, whose WebSocket handle does not change.
    /// </summary>
    Task<IdentityResult<SignedIn>> ResumeAsync(string refreshToken, CancellationToken cancellationToken);

    /// <summary>
    /// <c>refreshToken</c>: a new access token for a live login. Does NOT rotate the refresh token — the client keeps
    /// the one it has (GameHTTPNetwork.ts:353-361).
    /// </summary>
    Task<IdentityResult<string>> RefreshAccessTokenAsync(string refreshToken, CancellationToken cancellationToken);

    /// <summary>
    /// A gen-B client's session check (<c>verify_token_url?token=</c>, docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7). Its
    /// <c>session_id</c> is the login's refresh token, which the gen-B wire never rotates. While the login lives and the token
    /// was never exchanged, issues ONE new socket signature and records the login in use, in one transaction, and returns the
    /// same token with the login's unchanged handle; no refresh or access token is issued. A token exchanged on the Sunwin
    /// path is no gen-B session: refused, nothing revoked. A locked player is told so. A test double inherits a refusal.
    /// </summary>
    Task<IdentityResult<VerifiedSession>> VerifySessionAsync(string sessionToken, CancellationToken cancellationToken) =>
        Task.FromResult(IdentityResult.Fail<VerifiedSession>(IdentityFailure.SessionEnded, IdentityMessages.SessionEnded));

    /// <summary>
    /// The session of a gen-B <c>X-TOKEN</c> (the same session token), by the checks of <see cref="VerifySessionAsync"/>, or
    /// null. Writes nothing. A test double inherits null.
    /// </summary>
    Task<Session?> AuthenticateSessionAsync(string sessionToken, CancellationToken cancellationToken) => Task.FromResult<Session?>(null);

    /// <summary>Ends the login that either credential belongs to; every token of it stops working at once.</summary>
    Task SignOutAsync(string? refreshToken, string? accessToken, CancellationToken cancellationToken);

    /// <summary>Whether a username could be registered (<c>checkUserByUsernameOnWeb</c>).</summary>
    Task<IdentityResult<bool>> CheckUsernameAsync(string username, CancellationToken cancellationToken);

    /// <summary>The session of an access token, or null if it is unknown, expired, or its login or player ended.</summary>
    Task<Session?> AuthenticateAccessTokenAsync(string accessToken, CancellationToken cancellationToken);

    /// <summary>
    /// Sets <paramref name="playerId"/>'s chosen avatar (1..<see cref="AvatarUrls.Count"/> on Sunwin's wire, 1..<see cref="AvatarNames.Count"/>
    /// on the generation-B one: updateAvatar, and the profile popup's picker). Returns whether the player exists; the next cmd 100 of its
    /// logins carries the new avatar. The constraint rejects an id out of range (the Api checks it first). The real service writes it; a test
    /// double inherits this no-op (no player changed).
    /// </summary>
    Task<bool> SetAvatarAsync(long playerId, short avatarId, CancellationToken cancellationToken) => Task.FromResult(false);

    /// <summary>
    /// Changes a person's own password (the generation-B profile popup, docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.8): the current password
    /// is verified against the row the new hash is written under, in ONE transaction, and every OTHER login of that person is revoked
    /// (<see cref="LoginEnd.PasswordChanged"/>) — <paramref name="keptLoginId"/>, the caller's own, lives on, so the popup stays signed in.
    /// The hosts are told after COMMIT, as a sign-in's replacements are. A test double inherits a refusal.
    /// </summary>
    /// <param name="keptLoginId">The login asking: not revoked. Null revokes every login of the player.</param>
    Task<IdentityResult<PasswordChanged>> ChangePasswordAsync(
        long playerId, long? keptLoginId, string currentPassword, string newPassword, CancellationToken cancellationToken) =>
        Task.FromResult(IdentityResult.Fail<PasswordChanged>(IdentityFailure.Busy, IdentityMessages.Busy));

    /// <summary>
    /// Keeps <paramref name="email"/> (already in <see cref="EmailAddresses.Normalize"/>'s form) as <paramref name="playerId"/>'s address,
    /// replacing one it had (registerEmail; no code — the owner, 2026-11-25). Returns whether a person's account took it: a bot's or a
    /// crowd name's never does. The next cmd 100 of its logins carries the masked address. A test double inherits this no-op.
    /// </summary>
    Task<bool> SetEmailAsync(long playerId, string email, CancellationToken cancellationToken) => Task.FromResult(false);

    /// <summary>The session of the signature a WebSocket presents in its LogIn frame, or null.</summary>
    Task<Session?> AuthenticateSocketAsync(string signature, CancellationToken cancellationToken);

    /// <summary>
    /// Why the login of a socket signature is not live — asked after <see cref="AuthenticateSocketAsync"/> refused it, so
    /// the LogIn answer can say it (docs/THIET-KE-P4.md §4.5.2). <see cref="LoginEnd.None"/> if it lives (again).
    /// </summary>
    Task<LoginEnd> WhyLoginEndedAsync(string signature, CancellationToken cancellationToken);

    /// <summary>
    /// How each of these logins stands now, by id — <see cref="LoginEnd.Unknown"/> for one that no longer exists (deleted
    /// long after it ended) or that ended for a reason this build does not know: the game host's sweep and kicks
    /// (§4.5.3-4.5.4). At most <see cref="LoginPolicy.CheckBatch"/> ids a call.
    /// </summary>
    Task<IReadOnlyDictionary<long, LoginEnd>> CheckLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken);

    /// <summary>
    /// Records that these logins are in use now — a socket logged in is use (docs/THIET-KE-P4.md §4.5.2), so a player at a
    /// table never goes idle — at most once per <see cref="LoginPolicy.UseRecordedEvery"/> each, and only while each lives
    /// (an ended login never comes back). At most <see cref="LoginPolicy.CheckBatch"/> ids. Returns how many were recorded.
    /// </summary>
    Task<int> TouchLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken);

    /// <summary>
    /// A new access token for <paramref name="loginId"/>, issued in the one statement that finds the login live, the login
    /// recorded in use; null, nothing written, once it no longer lives. For a game host's socket, authenticated on that
    /// login, renewing its own token (Sicbo's <c>exTkn</c>, owner 2026-10-13); on no HTTP surface. The token dies with its
    /// login all the same: every access token is checked against it.
    /// </summary>
    Task<string?> IssueAccessTokenAsync(long loginId, CancellationToken cancellationToken);

    /// <summary>
    /// Whether <paramref name="accessToken"/> was issued to <paramref name="loginId"/> — expired or not, while its row is kept
    /// (expired access tokens stay a day, IdentityHousekeeping). For a game host's socket already authenticated on that login: a
    /// client that keeps a token of its own from before the socket (the cc30 slot client reads its token once, as it enters the
    /// game) names nobody else by it. Never an authentication: a token of any other login, or none, answers false. A test double
    /// inherits this false.
    /// </summary>
    Task<bool> IsAccessTokenOfLoginAsync(string accessToken, long loginId, CancellationToken cancellationToken) => Task.FromResult(false);

    /// <summary>
    /// Whether a WebSocket URL's handle (wsToken) names a login, live or ended: admission before the upgrade, not a login
    /// (docs/THIET-KE-P4.md §4.5.6). An ended login's socket opens and its LogIn says why — refused with a 401, the
    /// client learnt nothing and tried again every 10 s for 17 minutes (C10).
    /// </summary>
    Task<bool> IsKnownHandleAsync(string handle, CancellationToken cancellationToken);
}

/// <summary>
/// Why a login is not live (docs/THIET-KE-P4.md §4.5.2), decided in ONE place for every path (§4.5.5). When several hold,
/// the lock tells, then the revocation, then the age. 1 to 3 are the revocation codes stored in identity.login; a new one
/// takes the next number from 8 up — never 0 nor a computed end's — and a build that does not store it reads it as
/// <see cref="Unknown"/> (docs/THIET-KE-P4.md §4.4).
/// </summary>
public enum LoginEnd : short
{
    /// <summary>Live.</summary>
    None = 0,

    /// <summary>Revoked: the player signed out (in this browser or another).</summary>
    SignedOut = 1,

    /// <summary>Revoked: a refresh token exchanged earlier came back after the grace period — a copy is in other hands.</summary>
    RefreshTokenReplayed = 2,

    /// <summary>Revoked: a newer password sign-in of the same player took its place (one live login per player).</summary>
    Replaced = 3,

    /// <summary>The player is locked.</summary>
    Locked = 4,

    /// <summary>Past its lifetime (<see cref="LoginPolicy.LoginLifetime"/>).</summary>
    Expired = 5,

    /// <summary>Unused longer than <see cref="LoginPolicy.IdleLimit"/>.</summary>
    Idle = 6,

    /// <summary>
    /// No such login — an unknown credential, or a login deleted long after it ended — or one that ended for a reason this
    /// build does not know (a revocation code a newer release stores; docs/THIET-KE-P4.md §4.4).
    /// </summary>
    Unknown = 7,

    /// <summary>
    /// Revoked by an admin (V541): a lock, a forced logout, a new password, a new display name (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3).
    /// A lock reads as <see cref="Locked"/> first: the status tells before the revocation.
    /// </summary>
    AdminEnded = 8,

    /// <summary>
    /// Revoked by the worker while a maintenance window of the whole site ran (V561, docs/THIET-KE-VONG-DOI-DU-LIEU.md §23): every login of a
    /// person not on the pass list.
    /// </summary>
    Maintenance = 9,

    /// <summary>
    /// Revoked because the person set a new password itself (V820, the generation-B profile popup): every login of that person, the one
    /// that changed it among them — a session copied from it is the same login, and must stop working too.
    /// </summary>
    PasswordChanged = 10,
}

/// <summary>Lifetimes of a login and its credentials. Contract and reasons: docs/HOP-DONG-DANG-NHAP.md.</summary>
public static class LoginPolicy
{
    /// <summary>An expired access token is answered with <c>status: 500</c>, on which the client refreshes it.</summary>
    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(15);

    /// <summary>A login ends this long after the password sign-in, however active it is.</summary>
    public static readonly TimeSpan LoginLifetime = TimeSpan.FromDays(30);

    /// <summary>A login also ends after this long without a page load, a tab return or a refresh.</summary>
    public static readonly TimeSpan IdleLimit = TimeSpan.FromDays(7);

    /// <summary>
    /// A refresh token exchanged again within this window is a second tab loading at the same moment (they share one
    /// storage); later, it is a stolen token being replayed, and the whole login is revoked.
    /// </summary>
    public static readonly TimeSpan RefreshTokenReuseGrace = TimeSpan.FromSeconds(60);

    /// <summary>Sign-in attempts per account that did not give its password before it is refused for the rest of <see cref="ThrottleWindow"/>.</summary>
    public const int FailedSignInsAllowed = 10;

    public static readonly TimeSpan ThrottleWindow = TimeSpan.FromMinutes(15);

    /// <summary>Logins checked in one query (<see cref="IIdentityService.CheckLoginsAsync"/>): one primary-key lookup each.</summary>
    public const int CheckBatch = 1000;

    /// <summary>A login in use by a socket has its last use recorded this often at most (<see cref="IIdentityService.TouchLoginsAsync"/>).</summary>
    public static readonly TimeSpan UseRecordedEvery = TimeSpan.FromHours(1);
}

/// <summary>What the client tells about itself when it signs in; stored with the login, for support and security.</summary>
public sealed record ClientInfo(string? DeviceId, short? PlatformId, IPAddress? Ip, string? UserAgent);

public sealed record SignupRequest(string Username, string Password, string DisplayName, string? InviteCode, ClientInfo Client);

/// <summary>The four credentials of a login reply, as the client stores them (LoginPopup.ts:436-451).</summary>
public sealed record LoginTokens(string AccessToken, string RefreshToken, string Signature, string WsToken);

public sealed record SignedIn(long PlayerId, string Username, string DisplayName, LoginTokens Tokens)
{
    /// <summary>The avatar the player chose (1..<see cref="AvatarNames.Count"/>), or null for none — the generation-B login reply's <c>avatar</c>.</summary>
    public short? AvatarId { get; init; }
}

/// <summary>
/// A password changed by its own holder (<see cref="IIdentityService.ChangePasswordAsync"/>): the logins it revoked — every OTHER login
/// of the player, never the one that asked. The service publishes the <c>login.ended</c> after COMMIT; the list is what a test reads.
/// </summary>
public sealed record PasswordChanged(IReadOnlyList<long> EndedLogins);

/// <summary>
/// A gen-B session that verified (<see cref="IIdentityService.VerifySessionAsync"/>): the session token as it came, the new socket
/// signature (the client's <c>token</c>) and the login's handle (<c>token2</c>).
/// </summary>
public sealed record VerifiedSession(long PlayerId, string Username, string DisplayName, string SessionToken, string Signature, string WsToken)
{
    /// <summary>The avatar the player chose (1..<see cref="AvatarNames.Count"/>), or null for none — the session check's <c>avatar</c>.</summary>
    public short? AvatarId { get; init; }
}

/// <summary>
/// A player's authenticator as the generation-B security tab has it (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.10): whether an
/// authenticator is registered, and the three switches it carries. The client reads them from <c>data[0]</c> of the login and the
/// session check (GameConfigManager.updateOTPInfo, [H] GCM:515-528) and from every answer of the security tab.
/// </summary>
/// <param name="LoginAsk">When the login asks for a code.</param>
/// <param name="Withdraw">Ask for a code before a cashier withdrawal (<c>allow_withdraw</c>, the popup's type 99).</param>
/// <param name="WithdrawSafe">Ask for a code before taking coins out of the safe (<c>allow_withdraw_safe</c>, type 101).</param>
public sealed record OtpState(OtpLoginAsk LoginAsk, bool Withdraw, bool WithdrawSafe);

/// <summary>
/// When a registered authenticator is asked for at login — the security tab's three radio buttons, stored as the smallint of
/// <c>identity.player_totp.login_action</c> ([H] T627/LayerUserSecurityEAuthen.ts:18-22, [G] T626/…:18-22).
/// </summary>
public enum OtpLoginAsk : short
{
    /// <summary><c>DISABLE_LOGIN_OTP</c>: never at login (the code still guards what the other two switches guard).</summary>
    Never = 0,

    /// <summary><c>ALLOW_LOGIN</c>: every login.</summary>
    Always = 1,

    /// <summary><c>ALLOW_LOGIN_OTHER_DEVICE</c>: a device the player has not signed in from before.</summary>
    OtherDevice = 2,
}

/// <summary>An authenticated caller: the player, and the login its credential belongs to.</summary>
public sealed record Session(long PlayerId, long LoginId, string Username, string DisplayName)
{
    /// <summary>The avatar the player chose (1..<see cref="AvatarUrls.Count"/>), or null for the default derived from its id.</summary>
    public short? AvatarId { get; init; }

    /// <summary>
    /// The player's verified number in the stored form (<see cref="PhoneNumbers"/>), or null — read at each socket LogIn, so a number linked
    /// or unlinked since shows at the next one. Never sent whole: cmd 100 carries <see cref="PhoneNumbers.Wire"/>.
    /// </summary>
    public string? Phone { get; init; }

    /// <summary>
    /// The player's email (V492 identity.player_email, <see cref="EmailAddresses"/>), or null — read at each socket LogIn as the number is.
    /// Never sent whole: cmd 100 carries <see cref="EmailAddresses.Wire"/>.
    /// </summary>
    public string? Email { get; init; }
}

public enum IdentityFailure
{
    InvalidUsername,
    InvalidDisplayName,
    DisplayNameSameAsUsername,
    InvalidPassword,
    UsernameTaken,
    DisplayNameTaken,
    WrongCredentials,
    Locked,
    Throttled,
    SessionEnded,
    Busy,

    /// <summary>A maintenance window of the whole site runs, and the person is not on its pass list (V561).</summary>
    Maintenance,

    /// <summary>
    /// The password is right, and the account's authenticator owes a code: either none came, or the one that came is not this moment's
    /// (<see cref="LoginOtpGate"/>). The generation-B login answers it with code 271, on which the client asks the player for six digits
    /// and sends the whole login again.
    /// </summary>
    OtpRequired,
}

/// <param name="Message">Shown to the player as is.</param>
public sealed record IdentityError(IdentityFailure Failure, string Message);

/// <summary>
/// The second factor of a password sign-in, asked with the player's id once the password is proved right: null to let the login open,
/// or the error the player is shown. Everything it needs about the attempt (the code typed, the image it came with) is the caller's,
/// closed over — the identity service knows only "allowed" or "not".
/// </summary>
public delegate Task<IdentityError?> LoginOtpGate(long playerId, CancellationToken cancellationToken);

/// <summary>A value, or the error a player is shown. Built by <see cref="IdentityResult"/>.</summary>
public sealed record IdentityResult<T>
{
    internal IdentityResult(T? value, IdentityError? error)
    {
        Value = value;
        Error = error;
    }

    public T? Value { get; }

    public IdentityError? Error { get; }

    public bool Succeeded => Error is null;
}

public static class IdentityResult
{
    public static IdentityResult<T> Ok<T>(T value) => new(value, null);

    public static IdentityResult<T> Fail<T>(IdentityFailure failure, string message) => new(default, new IdentityError(failure, message));
}
