using Microsoft.Extensions.Logging.Abstractions;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Relay;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Live.Relay;

/// <summary>
/// The relay hands a receiver only the live games its database admits (Live đời B, step L2d: docs/cong/THIET-KE-LIVE-DOI-B.md §5.2). A
/// receiver applies every row it is handed, and a row its CHECKs refuse makes it read the same changes again, forever — all its live
/// games stop. A receiver of before this step (a server running a copy of its own among them) names no games and must never be handed one
/// added after V450; a receiver of this step names its own.
/// </summary>
public sealed class LiveRelayGamesTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset At = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The list a receiver that names none is handed is V450's thirteen, frozen: a live game added later (2305, 2306) is not in it, though
    /// it is in this server's own list — the control that the frozen list does not just follow <see cref="LiveFakeFeed.Games"/>.
    /// </summary>
    [Fact]
    public void A_receiver_that_names_no_games_is_handed_the_thirteen_of_V450_and_never_a_later_one()
    {
        Assert.Equal([305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435], LiveRelayGames.Undeclared.Order());
        Assert.Subset(LiveFakeFeed.Games.ToHashSet(), LiveRelayGames.Undeclared.ToHashSet());
        Assert.Contains(2305, LiveFakeFeed.Games);
        Assert.DoesNotContain(2305, LiveRelayGames.Undeclared);
        Assert.DoesNotContain(2306, LiveRelayGames.Undeclared);
    }

    [Theory]
    [InlineData("305,2305,9999", "305,2305")]
    [InlineData("2306", "2306")]
    [InlineData("2306,2306,305", "305,2306")]
    [InlineData("9999", "")]
    [InlineData("316", "")]
    public void A_list_reads_to_the_games_of_it_this_source_has(string value, string games)
    {
        Assert.True(LiveRelayGames.TryRead(value, out var read));
        Assert.Equal(games, string.Join(',', read.Order()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(",")]
    [InlineData("305,")]
    [InlineData(",305")]
    [InlineData("305,,306")]
    [InlineData("+305")]
    [InlineData("-305")]
    [InlineData(" 305")]
    [InlineData("305 ")]
    [InlineData("305;306")]
    [InlineData("40000")]
    [InlineData("000305")]
    [InlineData("3.05")]
    public void A_list_that_is_no_list_is_refused(string? value) => Assert.False(LiveRelayGames.TryRead(value, out _));

    [Fact]
    public void A_list_longer_than_any_list_of_live_games_is_refused()
    {
        Assert.True(LiveRelayGames.TryRead(string.Join(',', Enumerable.Repeat("305", LiveRelayGames.MostNamed)), out _));
        Assert.False(LiveRelayGames.TryRead(string.Join(',', Enumerable.Repeat("305", LiveRelayGames.MostNamed + 1)), out _));
    }

    /// <summary>A receiver names its own live games on every read, the first one too, and its cursor after them.</summary>
    [Fact]
    public void A_receiver_names_its_own_games_on_every_read()
    {
        Assert.Equal(string.Join(',', LiveFakeFeed.Games.Order()), LiveRelayGames.Declared);
        Assert.True(LiveRelayGames.TryRead(LiveRelayGames.Declared, out var declared));
        Assert.Equal(LiveFakeFeed.Games.Order(), declared.Order());

        var games = $"games={Uri.EscapeDataString(LiveRelayGames.Declared)}";
        Assert.Equal($"https://source.example/gw/live-relay/v1/changes?{games}", LiveRelayClient.Address("https://source.example/", null).OriginalString);
        Assert.Equal(
            $"https://source.example/gw/live-relay/v1/changes?{games}&after=a%2Fb",
            LiveRelayClient.Address("https://source.example", "a/b").OriginalString);
    }

    /// <summary>
    /// THE proof for a receiver of before this step (the lead's ask, 14/12): on a source holding rounds and tickets of 2305 / 2306 beside
    /// the thirteen, a read naming no games — full, then of changes — hands no row of a game outside the thirteen in any table, and every
    /// row of the thirteen (with Sunwin's 316 ticket) all the same. A read naming the new games hands them.
    /// </summary>
    [Fact]
    public async Task A_source_hands_a_receiver_that_names_no_games_no_row_of_a_game_outside_the_thirteen()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var source = new LiveRelaySource(db.App, NullLogger<LiveRelaySource>.Instance);
        var rounds = new LiveRoundStore(db.App);
        var vault = new LiveTokenVault(db.App);
        foreach (var game in new[] { 305, 306, 2305, 2306 })
        {
            await rounds.OpenAsync(game, 1, At, At.AddSeconds(40), 40, false, "Dealer", Ct);
        }

        foreach (var game in new[] { 305, 316, 2305 })
        {
            await vault.WriteVideoTokenAsync(Ticket(game), Ct);
        }

        // It sees what it should: the source holds every row, as a read naming all of them shows.
        Assert.True(LiveRelayGames.TryRead("305,306,2305,2306", out var all));
        var everything = await source.ReadAsync(null, all, Ct);
        Assert.Equal("305 306 2305 2306", Games(everything));
        Assert.Equal("305 316 2305", Tickets(everything));

        var full = await source.ReadAsync(null, Ct);
        Assert.True(full.Full);
        Assert.Equal("305 306", Games(full));
        Assert.Equal("305 316", Tickets(full));

        // Of changes: a new round of an old game and of each new one, and a ticket of each — only the old game's come.
        await rounds.OpenAsync(305, 2, At, At.AddSeconds(40), 40, false, "Dealer", Ct);
        await rounds.OpenAsync(2305, 2, At, At.AddSeconds(40), 40, false, "Dealer", Ct);
        await rounds.SettleAsync(2306, 1, "2", null, null, null, false, At.AddSeconds(50), Ct);
        await vault.WriteVideoTokenAsync(Ticket(2305, "renewed"), Ct);
        await vault.WriteVideoTokenAsync(Ticket(316, "renewed"), Ct);
        var changes = await source.ReadAsync(Cursor(full), Ct);
        Assert.False(changes.Full);
        Assert.Equal("305", Games(changes));
        Assert.Equal("316", Tickets(changes));

        // A receiver naming its games (this step's) is handed the new games' rows from the same cursor.
        var declared = await source.ReadAsync(Cursor(full), DeclaredGames(), Ct);
        Assert.Equal("305 2305 2306", Games(declared));
        Assert.Equal("316 2305", Tickets(declared));
    }

    private static IReadOnlySet<int> DeclaredGames() =>
        LiveRelayGames.TryRead(LiveRelayGames.Declared, out var games) ? games : throw new InvalidOperationException("no declared games");

    private static string Games(LiveRelayChanges changes) =>
        string.Join(" ", changes.Rounds.Select(round => round.GameId).Distinct().Order());

    private static string Tickets(LiveRelayChanges changes) =>
        string.Join(" ", changes.VideoTokens.Select(ticket => ticket.GameId).Order());

    private static LiveRelayCursor Cursor(LiveRelayChanges changes) =>
        LiveRelayCursor.TryRead(changes.Next) ?? throw new InvalidOperationException($"not a cursor: {changes.Next}");

    private static LiveVideoToken Ticket(int game, string token = "t") =>
        new(game, "Nanocosmos", $"stream-{game}", token, At, At.AddMinutes(20), At.AddMinutes(30), "https://player.example/stream", null);
}
