using Npgsql;
using Platform.Infrastructure.Games.Live;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// The upstream round mirror <c>game.live_round</c> on real PostgreSQL, through the runtime role (docs/THIET-KE-LIVE.md §4.4,
/// V353, V450): the live games and no other, the Dealer's result written ONCE — by the feed's statements AND by the database for
/// any writer —, a differing result kept as a counted conflict and never applied, the database's own instant of the result, and
/// the round's wire key kept as first seen.
/// </summary>
public sealed class LiveRoundStoreTests(PostgresFixture fixture)
{
    /// <summary>
    /// The nine of V353, the four of Đợt Live 2 (V450: Volta 313, Volta S 325, Long Bảo 328, Roulette C5 435) and the gen-B portals' two
    /// (V587: Live Tài Xỉu 2305, Live Xóc Đĩa 2306): every game the mirror admits — 305, 306, 325 and 329 among them until step 4 of
    /// docs/KE-HOACH-DON-SUNWIN.md, the relay writing their Dealer rows for a receiver of the code before V736.
    /// </summary>
    private static readonly int[] LiveGames = [305, 306, 313, 320, 321, 322, 323, 324, 325, 327, 328, 329, 435, 2305, 2306];

    private static readonly DateTimeOffset At = new(2026, 11, 12, 8, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_one_of_the_live_games_opens_and_settles_through_the_runtime_role()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LiveRoundStore(db.App);

        foreach (var gameId in LiveGames)
        {
            await store.OpenWithKeyAsync(gameId, 1_000 + gameId, $"77784-{gameId}", At, At.AddSeconds(30), 30, false, "Dealer", Ct);
            // A table whose results carry a lightning (Roulette C5 435) settles with one — never without (live-core-15).
            var outcome = LiveRoundStore.CarriesLightning.Contains(gameId)
                ? await store.SettleWithLightningAsync(gameId, 1_000 + gameId, "345", "", null, null, false, At.AddSeconds(45), Ct)
                : await store.SettleAsync(gameId, 1_000 + gameId, "345", null, null, null, false, At.AddSeconds(45), Ct);
            Assert.Equal(LiveSettleResult.Settled, outcome.Result);
        }

        Assert.Equal(15L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM game.live_round WHERE phase = 2 AND result_raw IN ('345', '345|') AND result_recorded_at IS NOT NULL AND round_key IS NOT NULL"));
        Assert.Equal("435", await db.ScalarAsync<string>("SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.live_round WHERE result_raw = '345|'"));
    }

    [Fact]
    public async Task A_game_that_is_not_a_live_game_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LiveRoundStore(db.App);

        // 316 (Sunwin's Baccarat Live) is off upstream and not a live game.
        var refused = await Assert.ThrowsAsync<PostgresException>(() => store.OpenAsync(316, 1, At, At.AddSeconds(30), 30, false, null, Ct));

        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        Assert.Equal("ck_live_round_game", refused.ConstraintName);
    }

    [Fact]
    public async Task A_recorded_result_cannot_be_overwritten_even_by_a_direct_update_of_the_runtime_role()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LiveRoundStore(db.App);
        await store.OpenAsync(305, 7, At, At.AddSeconds(30), 30, false, null, Ct);
        await store.SettleAsync(305, 7, "345", null, null, null, false, At.AddSeconds(45), Ct);

        foreach (var write in new[]
                 {
                     "UPDATE game.live_round SET result_raw = '111' WHERE game_id = 305 AND session_id = 7",
                     "UPDATE game.live_round SET phase = 1, result_raw = NULL, result_at = NULL, result_recorded_at = NULL WHERE game_id = 305 AND session_id = 7",
                     "UPDATE game.live_round SET result_recorded_at = result_recorded_at + interval '1 hour' WHERE game_id = 305 AND session_id = 7",
                 })
        {
            await using var command = db.App.CreateCommand(write);
            var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
            Assert.Equal("GAM02", refused.SqlState);
        }

        Assert.Equal("345", await db.ScalarAsync<string>("SELECT result_raw FROM game.live_round WHERE game_id = 305 AND session_id = 7"));
    }

    [Fact]
    public async Task A_differing_result_keeps_the_first_and_is_recorded_as_a_conflict_counted_on_each_repeat()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LiveRoundStore(db.App);
        await store.OpenAsync(323, 845968, At, At.AddSeconds(30), 30, false, null, Ct);
        await store.SettleAsync(323, 845968, "chicken-crab-gourd", null, null, null, false, At.AddSeconds(45), Ct);

        var first = await store.SettleAsync(323, 845968, "deer-deer-shrimp", null, null, null, false, At.AddSeconds(50), Ct);
        var again = await store.SettleAsync(323, 845968, "deer-deer-shrimp", null, null, null, false, At.AddSeconds(55), Ct);
        var same = await store.SettleAsync(323, 845968, "chicken-crab-gourd", null, null, null, false, At.AddSeconds(60), Ct);

        Assert.Equal(new LiveSettleOutcome(LiveSettleResult.AlreadyDifferentResult, "chicken-crab-gourd"), first);
        Assert.Equal(new LiveSettleOutcome(LiveSettleResult.AlreadyDifferentResult, "chicken-crab-gourd"), again);
        Assert.Equal(new LiveSettleOutcome(LiveSettleResult.AlreadySameResult, "chicken-crab-gourd"), same);
        Assert.Equal("chicken-crab-gourd", await db.ScalarAsync<string>("SELECT result_raw FROM game.live_round WHERE game_id = 323 AND session_id = 845968"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_round_conflict"));
        Assert.Equal("chicken-crab-gourd|deer-deer-shrimp|2", await db.ScalarAsync<string>(
            "SELECT stored_raw || '|' || incoming_raw || '|' || seen FROM game.live_round_conflict WHERE game_id = 323 AND session_id = 845968"));
    }

    [Fact]
    public async Task The_result_is_recorded_on_the_database_clock_whether_the_round_was_seen_open_or_not()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LiveRoundStore(db.App);
        var before = await db.ScalarAsync<DateTime>("SELECT clock_timestamp()");

        // 306/1 was seen open (the update path); 306/2 arrives settled only, as the initial state's history backfills it (the insert path).
        await store.OpenAsync(306, 1, At, At.AddSeconds(30), 30, false, null, Ct);
        await store.SettleAsync(306, 1, "3", null, null, null, false, At, Ct);
        await store.SettleAsync(306, 2, "0", null, null, null, false, At, Ct);
        var after = await db.ScalarAsync<DateTime>("SELECT clock_timestamp()");

        foreach (var session in new[] { 1, 2 })
        {
            var recorded = await db.ScalarAsync<DateTime>($"SELECT result_recorded_at FROM game.live_round WHERE game_id = 306 AND session_id = {session}");
            Assert.InRange(recorded, before, after);
        }
    }

    [Fact]
    public async Task A_round_keeps_the_wire_key_it_was_first_seen_with()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new LiveRoundStore(db.App);

        await store.OpenWithKeyAsync(324, 9, "77778-1731398400000", At, At.AddSeconds(30), 30, false, null, Ct);
        await store.OpenWithKeyAsync(324, 9, "77778-1731398409999", At, At.AddSeconds(25), 25, false, null, Ct);
        await store.OpenAsync(324, 9, At, At.AddSeconds(20), 20, false, null, Ct);

        Assert.Equal("77778-1731398400000|20", await db.ScalarAsync<string>(
            "SELECT round_key || '|' || time_bet FROM game.live_round WHERE game_id = 324 AND session_id = 9"));
    }
}
