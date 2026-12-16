using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// The live games' video tickets as the vault keeps them (docs/THIET-KE-LIVE.md §6.3, C3a.2: V-B): each plays only on the operator's own
/// player page, an https page alone; a ticket is handed out only while it still opens a connection, for a game whose switch is open. The
/// vault is a real PostgreSQL.
/// </summary>
public sealed class LiveVideoTests(PostgresFixture fixture)
{
    private const string Operator = "https://web.operator.test";
    private static readonly DateTimeOffset Start = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_ticket_is_playable_only_while_it_still_opens_a_connection_and_only_for_an_open_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var vault = new LiveTokenVault(db.App);
        await vault.WriteVideoTokenAsync(Ticket(323, Start, Start.AddMinutes(5)), Ct);

        // Brought in closed (V356): no video.
        Assert.Null(await vault.ReadPlayableVideoTokenAsync(323, Start, Ct));
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(323, open: true, "the tests", "open for the tests", Ct));
        Assert.Equal("ticket-323", (await vault.ReadPlayableVideoTokenAsync(323, Start.AddMinutes(5).AddTicks(-10), Ct))?.Token);
        // At its expiry it opens no new connection: none.
        Assert.Null(await vault.ReadPlayableVideoTokenAsync(323, Start.AddMinutes(5), Ct));
        // Another game, open or not, has no ticket of its own.
        Assert.Null(await vault.ReadPlayableVideoTokenAsync(321, Start, Ct));
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(323, open: false, "the tests", "closed for the tests", Ct));
        Assert.Null(await vault.ReadPlayableVideoTokenAsync(323, Start, Ct));
    }

    [Theory]
    [InlineData("http://web.operator.test/internal/livestream_page/p.html")]
    [InlineData("https://web.operator.test/internal/livestream_page/p.html?jwtoken=x")]
    [InlineData("https://web.operator.test/internal/livestream_page/p.html#x")]
    [InlineData("https://user:pass@web.operator.test/p.html")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://web.operator.test")]
    public async Task The_table_keeps_a_page_to_an_https_page_alone(string page)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var vault = new LiveTokenVault(db.App);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => vault.WriteVideoTokenAsync(Ticket(323, Start, Start.AddMinutes(30)) with { PlayerPage = page }, Ct));
        Assert.Equal(("23514", "ck_live_video_token_page"), (refused.SqlState, refused.ConstraintName));
        var refusedMuted = await Assert.ThrowsAsync<PostgresException>(() => vault.WriteVideoTokenAsync(Ticket(323, Start, Start.AddMinutes(30)) with { PlayerPageNoSound = page }, Ct));
        Assert.Equal(("23514", "ck_live_video_token_page_nosound"), (refusedMuted.SqlState, refusedMuted.ConstraintName));
        // A renewal past the expiry is no ticket either.
        var late = await Assert.ThrowsAsync<PostgresException>(() => vault.WriteVideoTokenAsync(Ticket(323, Start, Start.AddMinutes(30)) with { RenewAt = Start.AddMinutes(31) }, Ct));
        Assert.Equal("ck_live_video_token_times", late.ConstraintName);
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_video_token"));
    }

    private static LiveVideoToken Ticket(int gameId, DateTimeOffset obtainedAt, DateTimeOffset expiresAt) => new(
        gameId, "Nanocosmos", $"stream-{gameId}", $"ticket-{gameId}", obtainedAt, obtainedAt + ((expiresAt - obtainedAt) * 2 / 3), expiresAt,
        $"{Operator}/internal/livestream_page/page.html", null);
}
