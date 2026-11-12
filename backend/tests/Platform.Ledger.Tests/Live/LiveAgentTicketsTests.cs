using Platform.Infrastructure.Games.Live;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// The C5 live pages' agent tickets (LiveAgentTickets, V359, docs/THIET-KE-LIVE.md §6.2): a ticket stands for its login while both live,
/// only its SHA-256 is kept, each one is new, and a ticket of a login that ended — or past its own time — stands for nobody.
/// </summary>
public sealed class LiveAgentTicketsTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_ticket_stands_for_its_login_and_only_its_hash_is_kept()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(1_000, Ct);
        var tickets = new LiveAgentTickets(db.App, TimeProvider.System);

        var ticket = await tickets.IssueAsync(alice.LoginId, Ct);

        // 256 bits, base64url without padding.
        Assert.Equal(43, ticket.Length);
        var session = await tickets.ResolveAsync(ticket, Ct);
        Assert.Equal((alice.Id, alice.LoginId), (session!.PlayerId, session.LoginId));
        // The table holds its SHA-256 and nothing that is the ticket.
        Assert.True(await db.ScalarAsync<bool>($"SELECT bool_and(ticket_hash = sha256(convert_to('{ticket}', 'UTF8'))) FROM game.live_agent_ticket"));
        Assert.NotEqual(ticket, await tickets.IssueAsync(alice.LoginId, Ct));
        Assert.Null(await tickets.ResolveAsync("not-a-ticket", Ct));
        Assert.Null(await tickets.ResolveAsync(null, Ct));
        Assert.Null(await tickets.ResolveAsync(new string('a', 65), Ct));
    }

    [Fact]
    public async Task A_ticket_of_a_login_that_ended_or_past_its_time_stands_for_nobody_and_an_ended_login_gets_none()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(1_000, Ct);
        var bob = await world.Players.PlayerAsync(1_000, Ct);
        var tickets = new LiveAgentTickets(db.App, TimeProvider.System);
        var aliceTicket = await tickets.IssueAsync(alice.LoginId, Ct);
        var bobTicket = await tickets.IssueAsync(bob.LoginId, Ct);

        // Alice signs out: her ticket goes with her login, and she is given no new one under it.
        await world.Players.RevokeAsync(alice.LoginId, Ct);
        Assert.Null(await tickets.ResolveAsync(aliceTicket, Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tickets.IssueAsync(alice.LoginId, Ct));

        // Bob's ticket past its own time, his login still live: nobody either, and swept.
        await using (var age = db.Admin.CreateCommand(
            $"UPDATE game.live_agent_ticket SET created_at = now() - interval '13 hours', expires_at = now() - interval '1 hour' WHERE login_id = {bob.LoginId}"))
        {
            Assert.Equal(1, await age.ExecuteNonQueryAsync(Ct));
        }

        Assert.Null(await tickets.ResolveAsync(bobTicket, Ct));
        Assert.Equal(1, await tickets.SweepExpiredAsync(Ct));
        Assert.NotNull(await tickets.ResolveAsync(await tickets.IssueAsync(bob.LoginId, Ct), Ct));
    }
}
