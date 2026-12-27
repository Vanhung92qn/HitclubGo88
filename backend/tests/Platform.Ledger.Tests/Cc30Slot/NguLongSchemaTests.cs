using Games.Slots.Cc30;
using Games.Slots.NguLong;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// What V1035 lays down for Ngũ Long (627) must be what its rules say (docs/cong/go88/THIET-KE-SLOT-NGU-LONG.md §4): the game brought in
/// closed and served by its players' own sessions, and a pool of each of its TWO jackpots at each of the five EXTRA bet levels - the level
/// a session plays for (<see cref="NguLongGame.PoolBet"/>, V961's pool_level). The family's own invariants are held by
/// <see cref="Cc30SlotSchemaTests"/>; this holds the seeding alone, so the table and the code cannot drift apart.
/// </summary>
public sealed class NguLongSchemaTests(PostgresFixture fixture)
{
    private const short Gid = NguLongGame.Gid;

    [Fact]
    public async Task Ngu_long_comes_in_closed_served_by_sessions_with_a_pool_of_each_tier_at_every_extra_level()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {Gid}"));
        Assert.True(await db.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = {Gid})"));

        var game = new NguLongGame();
        var expected = string.Join(
            ',',
            game.Bets.All
                .Select(game.PoolBet)
                .DistinctBy(pool => pool.BetLevel)
                .OrderBy(pool => pool.BetLevel)
                .SelectMany(pool => NguLongGame.Pools.Tiers.Select(tier =>
                    $"{pool.BetLevel}:{(short)tier}:{NguLongGame.Pools.Seed(tier, pool)}:{NguLongGame.Pools.ContributionBp(tier)}")));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                $"SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = {Gid}"));
        Assert.Equal(10L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {Gid}"));

        // The two the lobby's tile and its jackpot table read at the top level (Config9987.js DEFAULT_TRIAL_JACKPOT GRAND 1e8 at extra
        // step 10; MAJOR is the lane's own, §5 of the design): 500 coins of the level, seeded 200,000 and 2,000 of them.
        Assert.Equal(100_000_000L, await db.ScalarAsync<long>($"SELECT seed FROM game.cc30_slot_pool WHERE game_id = {Gid} AND bet_level = 5 AND tier = 4"));
        Assert.Equal(1_000_000L, await db.ScalarAsync<long>($"SELECT seed FROM game.cc30_slot_pool WHERE game_id = {Gid} AND bet_level = 5 AND tier = 3"));
    }
}
