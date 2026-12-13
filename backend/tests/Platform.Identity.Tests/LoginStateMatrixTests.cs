using Npgsql;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// V16 (docs/THIET-KE-P4.md §4.5.5): one verdict on a login, whichever path asks — a socket's LogIn and its reason,
/// loginToken, refreshToken, a REST call's access token, the game host's sweep — over every state a login can be in; and
/// admission by handle, which takes every login that exists (§4.5.6). A path that kept its own copy of the predicate, and so
/// a state it gets wrong, turns a row red. (The sweep's touch reads the same predicate, LoginStateSql.IsLive, and is not run
/// here.)
/// </summary>
public sealed class LoginStateMatrixTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> States => [.. Builders.Keys];

    /// <summary>Each state on a database of its own: two of them move the clock, which ages every login.</summary>
    private static readonly Dictionary<string, Func<IdentityHarness, Task<Subject>>> Builders = new()
    {
        ["live"] = async h => await SubjectAsync(h, LoginEnd.None),
        ["signed out"] = async h =>
        {
            var subject = await SubjectAsync(h, LoginEnd.SignedOut);
            await h.Service.SignOutAsync(subject.Tokens.RefreshToken, subject.Tokens.AccessToken, Ct);
            return subject;
        },
        ["refresh token replayed"] = async h =>
        {
            var subject = await SubjectAsync(h, LoginEnd.RefreshTokenReplayed);
            Assert.True((await h.Service.ResumeAsync(subject.Tokens.RefreshToken, Ct)).Succeeded);
            h.Clock.Advance(LoginPolicy.RefreshTokenReuseGrace + TimeSpan.FromSeconds(1));
            Assert.False((await h.Service.ResumeAsync(subject.Tokens.RefreshToken, Ct)).Succeeded);
            return subject;
        },
        ["replaced"] = async h =>
        {
            var subject = await SubjectAsync(h, LoginEnd.Replaced);
            Assert.True((await h.Service.SignInAsync("matrix0001", "secret123", IdentityHarness.Client, Ct)).Succeeded);
            return subject;
        },
        ["locked"] = async h =>
        {
            var subject = await SubjectAsync(h, LoginEnd.Locked);
            await LockAsync(h, subject);
            return subject;
        },
        // Two ends at once: the lock tells (a new sign-in would not help either).
        ["signed out, then locked"] = async h =>
        {
            var subject = await SubjectAsync(h, LoginEnd.Locked);
            await h.Service.SignOutAsync(subject.Tokens.RefreshToken, subject.Tokens.AccessToken, Ct);
            await LockAsync(h, subject);
            return subject;
        },
        ["expired"] = async h =>
        {
            var subject = await SubjectAsync(h, LoginEnd.Expired);
            h.Clock.Advance(LoginPolicy.LoginLifetime + TimeSpan.FromSeconds(1));
            // In use until the end: only its lifetime ended it, not idleness.
            await AdminAsync(h, $"UPDATE identity.login SET last_used_at = $1 WHERE id = {subject.LoginId}", h.Clock.GetUtcNow());
            return subject;
        },
        ["idle"] = async h =>
        {
            var subject = await SubjectAsync(h, LoginEnd.Idle);
            h.Clock.Advance(LoginPolicy.IdleLimit + TimeSpan.FromSeconds(1));
            return subject;
        },
        ["unknown"] = _ => Task.FromResult(new Subject(
            new LoginTokens(
                Credentials.NewSecret(Credentials.AccessPrefix),
                Credentials.NewSecret(Credentials.RefreshPrefix),
                Credentials.NewSecret(Credentials.SignaturePrefix),
                Credentials.NewHandle()),
            LoginId: long.MaxValue,
            LoginEnd.Unknown,
            Exists: false)),
        // Review P4.6 round 6 (B6-1): revocation codes this build does not store — a newer release's, one that is a computed
        // end's number, and 0 — all end the login for an unknown reason. The CHECK of today's schema refuses them: dropped
        // here, as a later migration would widen it.
        ["revoked with a newer release's code"] = async h => await StoredCodeAsync(h, 10),
        // V541: 8 is stored — an admin ended the login (a forced logout, a new password, a new name).
        ["revoked by an admin"] = async h =>
        {
            var subject = await SubjectAsync(h, LoginEnd.AdminEnded);
            await AdminAsync(h, $"UPDATE identity.login SET revoked_at = $1, revoke_reason = 8 WHERE id = {subject.LoginId}", h.Clock.GetUtcNow());
            return subject;
        },
        // V561: 9 is stored — the worker ended the login while a maintenance of the whole site ran.
        ["revoked for a maintenance"] = async h =>
        {
            var subject = await SubjectAsync(h, LoginEnd.Maintenance);
            await AdminAsync(h, $"UPDATE identity.login SET revoked_at = $1, revoke_reason = 9 WHERE id = {subject.LoginId}", h.Clock.GetUtcNow());
            return subject;
        },
        ["revoked with a computed end's number"] = async h => await StoredCodeAsync(h, (short)LoginEnd.Locked),
        ["revoked with code 0"] = async h => await StoredCodeAsync(h, 0),
        // Review P4.6 round 8 (B8-2): a status this build does not know is a lock in every path — one that kept its own rule
        // ("2 is locked", the sign-in's before round 7) turns this row red. The CHECK of today's schema refuses it: dropped
        // here, as a later migration would widen it.
        ["locked by a status this build does not know"] = async h =>
        {
            var subject = await SubjectAsync(h, LoginEnd.Locked);
            await using (var widen = h.Db.Admin.CreateCommand("ALTER TABLE identity.player DROP CONSTRAINT ck_player_status"))
            {
                await widen.ExecuteNonQueryAsync(Ct);
            }

            await AdminAsync(h, $"UPDATE identity.player SET status = 4 WHERE id = (SELECT player_id FROM identity.login WHERE id = {subject.LoginId})");
            return subject;
        },
        // V541: 3, closed for good, is a lock in every path too — the CHECK takes it.
        ["closed for good"] = async h =>
        {
            var subject = await SubjectAsync(h, LoginEnd.Locked);
            await AdminAsync(h, $"UPDATE identity.player SET status = 3 WHERE id = (SELECT player_id FROM identity.login WHERE id = {subject.LoginId})");
            return subject;
        },
    };

    [Theory]
    [MemberData(nameof(States))]
    public async Task Every_path_gives_the_same_verdict_on_a_login(string state)
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var subject = await Builders[state](h);
        var live = subject.Expected == LoginEnd.None;
        var t = subject.Tokens;

        // The paths without a side effect first; loginToken last (on a live login it rotates the refresh token).
        Assert.Equal(live, await h.Service.AuthenticateSocketAsync(t.Signature, Ct) is not null);
        Assert.Equal(subject.Expected, await h.Service.WhyLoginEndedAsync(t.Signature, Ct));
        // Admission takes every login that exists, whatever its state: its LogIn says why (§4.5.6).
        Assert.Equal(subject.Exists, await h.Service.IsKnownHandleAsync(t.WsToken, Ct));
        Assert.Equal(subject.Expected, (await h.Service.CheckLoginsAsync([subject.LoginId], Ct))[subject.LoginId]);
        Assert.Equal(live, (await h.Service.RefreshAccessTokenAsync(t.RefreshToken, Ct)).Succeeded);
        // A game host's socket renewing its own token (Sicbo's exTkn): a token while the login lives, one that authenticates
        // as it; none once it does not — and nothing written then.
        var issuedBefore = await h.CountAsync($"SELECT count(*) FROM identity.access_token WHERE login_id = {subject.LoginId}");
        var renewed = await h.Service.IssueAccessTokenAsync(subject.LoginId, Ct);
        Assert.Equal(live, renewed is not null);
        Assert.Equal(issuedBefore + (live ? 1 : 0), await h.CountAsync($"SELECT count(*) FROM identity.access_token WHERE login_id = {subject.LoginId}"));
        if (renewed is not null)
        {
            Assert.Equal(subject.LoginId, (await h.Service.AuthenticateAccessTokenAsync(renewed, Ct))?.LoginId);
        }
        if (state is not ("expired" or "idle"))
        {
            // An access token lives 15 minutes: past the clock moves above it has ended on its own, whatever its login.
            Assert.Equal(live, await h.Service.AuthenticateAccessTokenAsync(t.AccessToken, Ct) is not null);
        }

        // A gen-B session (its session_id is the refresh token, docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7): X-TOKEN, and the verify,
        // which writes a signature only while the login lives and tells a locked player so.
        Assert.Equal(live, await h.Service.AuthenticateSessionAsync(t.RefreshToken, Ct) is not null);
        var signaturesBefore = await h.CountAsync($"SELECT count(*) FROM identity.socket_signature WHERE login_id = {subject.LoginId}");
        var verified = await h.Service.VerifySessionAsync(t.RefreshToken, Ct);
        Assert.Equal(live, verified.Succeeded);
        Assert.Equal(
            signaturesBefore + (live ? 1 : 0),
            await h.CountAsync($"SELECT count(*) FROM identity.socket_signature WHERE login_id = {subject.LoginId}"));
        if (!live)
        {
            Assert.Equal(subject.Expected == LoginEnd.Locked ? IdentityFailure.Locked : IdentityFailure.SessionEnded, verified.Error?.Failure);
        }

        var resumed = await h.Service.ResumeAsync(t.RefreshToken, Ct);
        Assert.Equal(live, resumed.Succeeded);
        if (!live)
        {
            // A locked player is told so (a modal, the tokens kept); every other end forgets the tokens (401).
            Assert.Equal(subject.Expected == LoginEnd.Locked ? IdentityFailure.Locked : IdentityFailure.SessionEnded, resumed.Error?.Failure);
        }
    }

    [Fact]
    public async Task A_sweep_reads_many_logins_in_one_call_and_names_a_deleted_one_unknown()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var live = await SubjectAsync(h, LoginEnd.None);
        var signedOut = await SubjectAsync(h, LoginEnd.SignedOut, "matrixout1", "matrixoutshow");
        await h.Service.SignOutAsync(signedOut.Tokens.RefreshToken, null, Ct);

        var states = await h.Service.CheckLoginsAsync([live.LoginId, signedOut.LoginId, live.LoginId, 0], Ct);

        Assert.Equal(3, states.Count);
        Assert.Equal(LoginEnd.None, states[live.LoginId]);
        Assert.Equal(LoginEnd.SignedOut, states[signedOut.LoginId]);
        Assert.Equal(LoginEnd.Unknown, states[0]);
        Assert.Empty(await h.Service.CheckLoginsAsync([], Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => h.Service.CheckLoginsAsync([.. Enumerable.Range(1, LoginPolicy.CheckBatch + 1).Select(i => (long)i)], Ct));
    }

    [Fact]
    public async Task A_token_renewed_for_a_socket_dies_with_its_login()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var subject = await SubjectAsync(h, LoginEnd.SignedOut);
        var renewed = await h.Service.IssueAccessTokenAsync(subject.LoginId, Ct);
        Assert.NotNull(renewed);
        Assert.NotNull(await h.Service.AuthenticateAccessTokenAsync(renewed, Ct));

        await h.Service.SignOutAsync(subject.Tokens.RefreshToken, null, Ct);

        Assert.Null(await h.Service.AuthenticateAccessTokenAsync(renewed, Ct));
        Assert.Null(await h.Service.IssueAccessTokenAsync(subject.LoginId, Ct));
    }

    [Fact]
    public void The_revocation_codes_stored_are_the_ends_they_name()
    {
        // identity.login.revoke_reason stores these numbers (V003, V005); the shared predicate passes these through and reads
        // any other stored code as Unknown (§4.4).
        Assert.Equal(1, (short)LoginEnd.SignedOut);
        Assert.Equal(2, (short)LoginEnd.RefreshTokenReplayed);
        Assert.Equal(3, (short)LoginEnd.Replaced);
    }

    private static async Task<Subject> SubjectAsync(IdentityHarness h, LoginEnd expected, string username = "matrix0001", string displayName = "matrixshow1")
    {
        var signedIn = await h.SignUpAsync(username, displayName);
        var loginId = await h.CountAsync($"SELECT id FROM identity.login WHERE handle = '{signedIn.Tokens.WsToken}'");
        return new Subject(signedIn.Tokens, loginId, expected);
    }

    private static async Task<Subject> StoredCodeAsync(IdentityHarness h, short code)
    {
        var subject = await SubjectAsync(h, LoginEnd.Unknown);
        await using (var widen = h.Db.Admin.CreateCommand("ALTER TABLE identity.login DROP CONSTRAINT ck_login_revoke_reason"))
        {
            await widen.ExecuteNonQueryAsync(Ct);
        }

        await AdminAsync(h, $"UPDATE identity.login SET revoked_at = $1, revoke_reason = {code} WHERE id = {subject.LoginId}", h.Clock.GetUtcNow());
        return subject;
    }

    private static Task LockAsync(IdentityHarness h, Subject subject) =>
        AdminAsync(h, $"UPDATE identity.player SET status = 2 WHERE id = (SELECT player_id FROM identity.login WHERE id = {subject.LoginId})");

    private static async Task AdminAsync(IdentityHarness h, string sql, DateTimeOffset? time = null)
    {
        await using var command = h.Db.Admin.CreateCommand(sql);
        if (time is { } t)
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.TimestampTz, Value = t });
        }

        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    /// <param name="Exists">Whether the login's row is there: admission takes every login that exists, whatever its state.</param>
    private sealed record Subject(LoginTokens Tokens, long LoginId, LoginEnd Expected, bool Exists = true);
}
