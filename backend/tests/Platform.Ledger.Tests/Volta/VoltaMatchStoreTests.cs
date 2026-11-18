using Npgsql;
using Platform.Infrastructure.Games.Volta;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Volta;

/// <summary>
/// What the Volta pages show of the provider's matches (V457; docs/THIET-KE-VOLTA.md §B.5.5), on the real database as the runtime role
/// writes it: a match recorded and read back; a later sighting that leaves a value out keeps what is known; a sighting that changes nothing
/// writes nothing; the feed row (player page, last frame, Volta S's jackpot); the week's sweep; and the table's own checks.
/// </summary>
public sealed class VoltaMatchStoreTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Start = new(2026, 11, 18, 2, 49, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static VoltaMatchSighting Sighting(long eventId, string? video = null, DateTimeOffset? finish = null, string? h2h = null) =>
        VoltaMatchSighting.Of(313, eventId, "Napoli", "Tottenham", Start, finish, "https://logo/home.png", null, video, "6ad3c6ba", "_{1,0}_", h2h)!;

    [Fact]
    public async Task A_match_is_kept_as_seen_and_a_later_sighting_keeps_what_it_leaves_out()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new VoltaMatchStore(db.App);

        await store.RecordMatchAsync(Sighting(406203), Ct);
        await store.RecordMatchAsync(Sighting(406203, video: "https://cdn/1-abc/x.m3u8", h2h: """{"5":["W","L"]}"""), Ct);
        await store.RecordMatchAsync(Sighting(406203, finish: Start.AddSeconds(60)), Ct);
        await store.RecordMatchAsync(Sighting(406204), Ct);

        var rows = await store.ReadNewestAsync(313, 10, Ct);
        Assert.Equal([406204L, 406203L], rows.Select(row => row.EventId));
        var match = rows.Single(row => row.EventId == 406203);
        Assert.Equal(("Napoli", "Tottenham"), (match.Home, match.Away));
        Assert.Equal(Start, match.StartsAt);
        Assert.Equal(Start.AddSeconds(60), match.FinishesAt);
        Assert.Equal("https://logo/home.png", match.HomeLogo);
        Assert.Null(match.AwayLogo);
        Assert.Equal("https://cdn/1-abc/x.m3u8", match.VideoLink);
        Assert.Equal(("6ad3c6ba", "_{1,0}_"), (match.Hash, match.ResultCode));
        Assert.Equal("""{"5": ["W", "L"]}""", match.HeadToHeadJson);
        Assert.Empty(await store.ReadNewestAsync(325, 10, Ct));
    }

    [Fact]
    public async Task A_sighting_that_changes_nothing_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new VoltaMatchStore(db.App);
        await store.RecordMatchAsync(Sighting(406203, video: "https://cdn/1-abc/x.m3u8"), Ct);
        var written = await db.ScalarAsync<DateTime>("SELECT updated_at FROM game.volta_match WHERE event_id = 406203");

        await store.RecordMatchAsync(Sighting(406203), Ct);
        await store.RecordMatchAsync(Sighting(406203, video: "https://cdn/1-abc/x.m3u8"), Ct);

        Assert.Equal(written, await db.ScalarAsync<DateTime>("SELECT updated_at FROM game.volta_match WHERE event_id = 406203"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.volta_match"));
    }

    [Fact]
    public async Task The_feed_row_keeps_the_player_page_the_last_frame_and_the_jackpot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new VoltaMatchStore(db.App);
        Assert.Null(await store.ReadFeedAsync(325, Ct));

        await store.RecordFrameAsync(325, "https://player.example", Ct);
        await store.RecordFrameAsync(325, null, Ct);
        await store.RecordJackpotAsync(325, 123_456_789, "1,2,3,4,5", true, Ct);

        var feed = await store.ReadFeedAsync(325, Ct);
        Assert.NotNull(feed);
        Assert.Equal("https://player.example", feed.VideoBase);
        Assert.Equal((123_456_789L, "1,2,3,4,5", true), (feed.JackpotAmount, feed.JackpotSlots, feed.JackpotWon));
        Assert.NotNull(feed.JackpotSeenAt);
    }

    [Fact]
    public async Task The_sweep_removes_only_the_matches_first_seen_over_a_week_ago()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new VoltaMatchStore(db.App);
        await store.RecordMatchAsync(Sighting(1), Ct);
        await store.RecordMatchAsync(Sighting(2), Ct);
        await db.ScalarAsync<int>("UPDATE game.volta_match SET first_seen_at = now() - interval '8 days' WHERE event_id = 1 RETURNING 1");

        Assert.Equal(1, await store.SweepAsync(TimeSpan.FromDays(7), Ct));
        Assert.Equal([2L], (await store.ReadNewestAsync(313, 10, Ct)).Select(row => row.EventId));
    }

    [Fact]
    public async Task A_match_without_a_number_a_name_or_a_start_is_not_kept_and_a_value_that_does_not_fit_is_left_out()
    {
        Assert.Null(VoltaMatchSighting.Of(313, 0, "A", "B", Start, null, null, null, null, null, null, null));
        Assert.Null(VoltaMatchSighting.Of(313, 1, " ", "B", Start, null, null, null, null, null, null, null));
        Assert.Null(VoltaMatchSighting.Of(313, 1, "A", null, Start, null, null, null, null, null, null, null));
        Assert.Null(VoltaMatchSighting.Of(313, 1, "A", "B", null, null, null, null, null, null, null, null));
        Assert.Null(VoltaMatchSighting.Of(313, 1, new string('A', 129), "B", Start, null, null, null, null, null, null, null));

        var long_ = VoltaMatchSighting.Of(313, 1, "A", "B", Start, null, new string('l', 513), "", new string('v', 1025), new string('h', 129), new string('r', 513), null)!;
        Assert.Equal((null, null, null, null, null), (long_.HomeLogo, long_.AwayLogo, long_.VideoLink, long_.Hash, long_.ResultCode));

        // What fits is kept, and the table takes it.
        await using var db = await fixture.CreateDatabaseAsync();
        await new VoltaMatchStore(db.App).RecordMatchAsync(
            VoltaMatchSighting.Of(313, 1, new string('A', 128), "B", Start, null, new string('l', 512), null, new string('v', 1024), new string('h', 128), new string('r', 512), null)!, Ct);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.volta_match"));
    }

    [Fact]
    public async Task The_table_refuses_another_game_and_reels_that_are_not_five_of_one_to_five()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new VoltaMatchStore(db.App);

        var game = await Assert.ThrowsAsync<PostgresException>(() =>
            store.RecordMatchAsync(VoltaMatchSighting.Of(320, 1, "A", "B", Start, null, null, null, null, null, null, null)!, Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, game.SqlState);
        var reels = await Assert.ThrowsAsync<PostgresException>(() => store.RecordJackpotAsync(325, 1, "1,2,3,4,6", false, Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, reels.SqlState);
        var four = await Assert.ThrowsAsync<PostgresException>(() => store.RecordJackpotAsync(325, 1, "1,2,3,4", false, Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, four.SqlState);
    }
}
