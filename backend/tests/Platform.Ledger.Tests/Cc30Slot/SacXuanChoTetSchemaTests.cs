using Games.Slots.Cc30;
using Games.Slots.SacXuanChoTet;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// What V1015 brings in, checked on real PostgreSQL: Sắc Xuân Chợ Tết (622) closed, served by each player's own session, with a GRAND
/// pool at every one of its seven bet levels - the seeds and the contribution of its rules, so the table and the code cannot drift
/// apart. The family's own guards are Cc30SlotSchemaTests': this version adds no table, no account kind and no trigger of its own.
/// </summary>
public sealed class SacXuanChoTetSchemaTests(PostgresFixture fixture)
{
    private const short Gid = SacXuanChoTetGame.Gid;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sac_xuan_cho_tet_comes_in_closed_served_by_sessions_with_a_grand_at_every_bet_level()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // Closed, as every new game is: an operator opens it (game-switch 622 open).
        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {Gid}"));

        // No lease drives it - each player's own spin does - so the deploy's probe and the admin read it here
        // (GameStatusCoverageTests, GameAdmin: a game that is neither leased nor a session game is "driven by nobody").
        Assert.True(await db.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = {Gid})"));

        // The pools are the rules' (SacXuanChoTetGame.Pools and .Ladder), level by level: one GRAND (tier 4) at each of the seven, seeded
        // 20,000 coins of ITS OWN level and fed 100 parts of ten thousand. Between them the client's two readers name all seven keys.
        var expected = string.Join(
            ',',
            Enumerable.Range(1, SacXuanChoTetGame.Ladder.Coins.Count).SelectMany(level =>
                SacXuanChoTetGame.Pools.Tiers.Select(tier =>
                {
                    var bet = SacXuanChoTetGame.Ladder.At(level, SacXuanChoTetGame.Ladder.FirstExtraKey)
                        ?? throw new InvalidOperationException($"No bet at level {level}.");
                    return $"{level}:{(short)tier}:{SacXuanChoTetGame.Pools.Seed(tier, bet)}:{SacXuanChoTetGame.Pools.ContributionBp(tier)}";
                })));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                $"""
                SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier)
                  FROM game.cc30_slot_pool WHERE game_id = {Gid}
                """));
        Assert.Equal(7L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {Gid}"));

        // The two ends the recorded session names to the coin (_frompack/TutorialData9906.json trialJpl): 9906_1_GRAND is 800,000, and
        // 9906_7_GRAND is 800,010,000 after the spin it had just taken - 800,000,000 seeded plus one per cent of a 1,000,000 stake.
        Assert.Equal(800_000L, await db.ScalarAsync<long>($"SELECT seed FROM game.cc30_slot_pool WHERE game_id = {Gid} AND bet_level = 1 AND tier = 4"));
        Assert.Equal(800_000_000L, await db.ScalarAsync<long>($"SELECT seed FROM game.cc30_slot_pool WHERE game_id = {Gid} AND bet_level = 7 AND tier = 4"));

        // Not a spin game: its pools are the family's, never game.slot_pool, and no account stands for a pool it does not have.
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_pool WHERE game_id = {Gid}"));
        Assert.Equal(
            0L,
            await db.ScalarAsync<long>(
                "SELECT count(*) FROM ledger.account AS a WHERE a.kind = 67 AND NOT EXISTS (SELECT 1 FROM game.cc30_slot_pool AS p WHERE p.id = a.owner_id)"));
    }
}
