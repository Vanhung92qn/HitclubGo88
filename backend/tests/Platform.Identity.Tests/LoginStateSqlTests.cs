using Platform.Core.Identity;
using Platform.Infrastructure.Identity;

namespace Platform.Identity.Tests;

/// <summary>
/// A login's end as the database computes it, read back (docs/THIET-KE-P4.md §4.5): a code this build does not know — a
/// revocation reason a newer release stores — is a login that ended for an unknown reason, never an error (review P4.6
/// round 5: it threw, and one such login stopped every sweep of the host and closed its LogIn with 1011 again and again).
/// </summary>
public sealed class LoginStateSqlTests
{
    [Theory]
    [InlineData((short)0, LoginEnd.None)]
    [InlineData((short)3, LoginEnd.Replaced)]
    [InlineData((short)4, LoginEnd.Locked)]
    [InlineData((short)7, LoginEnd.Unknown)]
    [InlineData((short)8, LoginEnd.AdminEnded)]
    [InlineData((short)9, LoginEnd.Maintenance)]
    [InlineData((short)10, LoginEnd.PasswordChanged)]
    public void A_known_code_reads_as_itself(short code, LoginEnd expected) => Assert.Equal(expected, LoginStateSql.Read(code));

    [Fact]
    public void A_player_is_active_with_the_active_status_only_and_every_path_reads_any_other_as_locked()
    {
        // Review P4.6 round 8 (B8-2): the rule's C# half (the sign-in) and its SQL half (every predicate), pinned together.
        Assert.True(LoginStateSql.IsActive(1));
        Assert.All(new short[] { 0, 2, 3, -1 }, status => Assert.False(LoginStateSql.IsActive(status)));
        Assert.Contains("WHEN p.status <> 1 THEN 4", LoginStateSql.EndOf("$2", "$3"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_stored_revocation_code_is_read_only_when_this_build_stores_it()
    {
        // The SQL side of the same rule (review P4.6 round 6): any other stored code ends the login for an unknown reason in
        // every predicate — passed through, 0 read as live and 4 as Locked. LoginStateMatrixTests runs it on PostgreSQL. 8, an admin's
        // ending (V541, part B1 of the player detail page), 9, a maintenance of the whole site (V561), and 10, a password the person
        // changed itself (V820), are stored from this build on.
        Assert.Contains("WHEN l.revoke_reason IN (1, 2, 3, 8, 9, 10) THEN l.revoke_reason ELSE 7 END", LoginStateSql.EndOf("$2", "$3"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData((short)11)]
    [InlineData((short)99)]
    [InlineData((short)-1)]
    public void A_code_this_build_does_not_know_reads_as_ended_for_an_unknown_reason(short code) =>
        Assert.Equal(LoginEnd.Unknown, LoginStateSql.Read(code));
}
