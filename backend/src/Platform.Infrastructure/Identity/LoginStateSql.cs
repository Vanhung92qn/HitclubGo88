using System.Globalization;
using Platform.Core.Identity;

namespace Platform.Infrastructure.Identity;

/// <summary>
/// The ONE definition of a live login (docs/THIET-KE-P4.md §4.5.5): every path that asks whether a login still lives, or
/// why it ended, reads it here — a socket's LogIn and its reason, loginToken, refreshToken, the access token of a REST
/// call, the game host's sweep and its touch. A login lives while it is not revoked, not past its lifetime, not idle, and its
/// player is not locked. When several hold, the lock tells, then the revocation, then the age (<see cref="LoginEnd"/>).
/// The password sign-in asks of the player alone, by the same rule (<see cref="IsActive"/>).
/// </summary>
internal static class LoginStateSql
{
    private const short ActiveStatus = 1;

    /// <summary>
    /// Whether a player's status lets it in: active only. Any other — today's locked (2), or a blocking status a newer
    /// release adds (docs/THIET-KE-P4.md §4.4) — is locked, as <see cref="EndOf"/> reads it. The sign-in had its own rule,
    /// "2 is locked": a status it did not know opened a login every predicate then read as locked (review P4.6 round 7).
    /// </summary>
    public static bool IsActive(short status) => status == ActiveStatus;

    /// <summary>
    /// The revocation codes this build stores in identity.login.revoke_reason (V003, V005, V541, V561, V820). Any other stored code — a newer
    /// release's (the CHECK of a later migration), or one that collides with a computed end (Locked … Unknown) or with
    /// None — reads as <see cref="LoginEnd.Unknown"/>: ended, the reason unknown here. Passed through as it was, 0 read as
    /// live in every predicate and 4 as Locked (review P4.6 round 6).
    /// </summary>
    private static readonly string StoredRevocations = string.Join(
        ", ", new[] { LoginEnd.SignedOut, LoginEnd.RefreshTokenReplayed, LoginEnd.Replaced, LoginEnd.AdminEnded, LoginEnd.Maintenance, LoginEnd.PasswordChanged }.Select(end => ((short)end).ToString(CultureInfo.InvariantCulture)));

    /// <summary>
    /// The <see cref="LoginEnd"/> of <c>identity.login AS l</c> joined to <c>identity.player AS p</c>, as a smallint (0
    /// while live). <paramref name="now"/> and <paramref name="idleSince"/> name the query's parameters holding the current
    /// time and the current time minus <see cref="LoginPolicy.IdleLimit"/> — the application's clock, never the database's.
    /// </summary>
    public static string EndOf(string now, string idleSince) => string.Create(
        CultureInfo.InvariantCulture,
        $"""
        (CASE
             WHEN p.status <> {ActiveStatus} THEN {(short)LoginEnd.Locked}
             WHEN l.revoked_at IS NOT NULL THEN
                 CASE WHEN l.revoke_reason IN ({StoredRevocations}) THEN l.revoke_reason ELSE {(short)LoginEnd.Unknown} END
             WHEN l.expires_at <= {now} THEN {(short)LoginEnd.Expired}
             WHEN l.last_used_at <= {idleSince} THEN {(short)LoginEnd.Idle}
             ELSE {(short)LoginEnd.None}
         END)::smallint
        """);

    /// <summary>The same verdict as a condition: true while the login lives.</summary>
    public static string IsLive(string now, string idleSince) =>
        string.Create(CultureInfo.InvariantCulture, $"{EndOf(now, idleSince)} = {(short)LoginEnd.None}");

    /// <summary>
    /// A stored revocation code or a computed end, read back. A code this build does not know — a revocation reason a newer
    /// release stores — is a login that ended for a reason unknown here: it failed the predicate, so it does not live. It
    /// threw, and one such login in a batch stopped every sweep of the host and closed its LogIn with 1011 again and again
    /// (review P4.6 round 5).
    /// </summary>
    public static LoginEnd Read(short code) => Enum.IsDefined((LoginEnd)code) ? (LoginEnd)code : LoginEnd.Unknown;
}
