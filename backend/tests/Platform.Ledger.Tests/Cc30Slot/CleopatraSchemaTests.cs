using Games.Slots.Cc30;
using Games.Slots.Cleopatra;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// What V1056 brings in, checked on real PostgreSQL: Bí Mật Cleopatra (630) closed, served by each player's own session, with a GRAND
/// pool at every one of its five bet levels - the seeds and the contribution of its rules, so the table and the code cannot drift
/// apart. The family's own guards are Cc30SlotSchemaTests': this version adds no table, no account kind and no trigger of its own
/// (its gamble is V1055's, which Cc30SlotGambleStepTests holds).
/// </summary>
public sealed class CleopatraSchemaTests(PostgresFixture fixture)
{
    private const short Gid = CleopatraGame.Gid;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Bi_mat_cleopatra_comes_in_closed_served_by_sessions_with_a_grand_at_every_bet_level()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // Closed, as every new game is: an operator opens it (game-switch 630 open).
        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {Gid}"));

        // No lease drives it - each player's own spin does - so the deploy's probe and the admin read it here
        // (GameStatusCoverageTests, GameAdmin: a game that is neither leased nor a session game is "driven by nobody").
        Assert.True(await db.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = {Gid})"));

        // The pools are the rules' (CleopatraGame.Pools and .Ladder), level by level: one GRAND (tier 4) at each of the five, seeded
        // 10,000 coins of ITS OWN level and fed 100 parts of ten thousand.
        var expected = string.Join(
            ',',
            Enumerable.Range(1, CleopatraGame.Ladder.Coins.Count).SelectMany(level =>
                CleopatraGame.Pools.Tiers.Select(tier =>
                {
                    var bet = CleopatraGame.Ladder.At(level, CleopatraGame.Ladder.FirstExtraKey)
                        ?? throw new InvalidOperationException($"No bet at level {level}.");
                    return $"{level}:{(short)tier}:{CleopatraGame.Pools.Seed(tier, bet)}:{CleopatraGame.Pools.ContributionBp(tier)}";
                })));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                $"""
                SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier)
                  FROM game.cc30_slot_pool WHERE game_id = {Gid}
                """));
        Assert.Equal(5L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {Gid}"));

        // The two the client's own trial figures name to the coin (T511/Config9988.js:127-133 DEFAULT_TRIAL_JACKPOT): AICAP_JP_1_GRAND
        // is 250,000 and AICAP_JP_5_GRAND 50,000,000 - the last of them what the recorded pop put the pool back to.
        Assert.Equal(250_000L, await db.ScalarAsync<long>($"SELECT seed FROM game.cc30_slot_pool WHERE game_id = {Gid} AND bet_level = 1 AND tier = 4"));
        Assert.Equal(50_000_000L, await db.ScalarAsync<long>($"SELECT seed FROM game.cc30_slot_pool WHERE game_id = {Gid} AND bet_level = 5 AND tier = 4"));

        // Not a spin game: its pools are the family's, never game.slot_pool, and no account stands for a pool it does not have.
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_pool WHERE game_id = {Gid}"));
        Assert.Equal(
            0L,
            await db.ScalarAsync<long>(
                "SELECT count(*) FROM ledger.account AS a WHERE a.kind = 67 AND NOT EXISTS (SELECT 1 FROM game.cc30_slot_pool AS p WHERE p.id = a.owner_id)"));
    }
}
