using Games.Slots.Cc30;
using Games.Slots.SonTinhThuyTinh;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// What V1030 brings in for Sơn Tinh Thuỷ Tinh (625), checked on real PostgreSQL: a GRAND pool at each of its six bet levels,
/// seeded and fed as its rules say, a switch that starts CLOSED, and the game served by each player's own session. The family's
/// tables carry it as they are — V1030 writes rows of three reference tables and no DDL at all — so what the family declares
/// (Cc30SlotSchemaTests) holds for it too.
/// </summary>
public sealed class SonTinhThuyTinhMigrationTests(PostgresFixture fixture)
{
    private const short Gid = SonTinhThuyTinhGame.Gid;

    [Fact]
    public async Task It_comes_in_closed_served_by_sessions_with_a_pool_at_every_bet_level_of_its_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {Gid}"));
        Assert.True(await db.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = {Gid})"));

        // The pools are the rules' (SonTinhThuyTinhGame.Pools and its ladder): the table and the code cannot drift apart. One row a
        // bet level, because the client reads a key a level, the level's coin in it (SonTinhThuyTinhFrames.PoolKeyOf).
        var expected = string.Join(
            ',',
            SonTinhThuyTinhGame.Ladder.All.SelectMany(bet =>
                SonTinhThuyTinhGame.Pools.Tiers.Select(tier =>
                    $"{bet.BetLevel}:{(short)tier}:{SonTinhThuyTinhGame.Pools.Seed(tier, bet)}:{SonTinhThuyTinhGame.Pools.ContributionBp(tier)}")));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                $"SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = {Gid}"));
        Assert.Equal(6L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {Gid}"));

        // 10,000 coins of the level, which is what the client's own trial pools start from (Config9999b.js DEFAULT_TRIAL_JACKPOT) and
        // what the recorded frames carry: 250,000 at level 1, 250,000,000 at level 6.
        Assert.Equal(
            "250000,500000,2500000,5000000,25000000,250000000",
            await db.ScalarAsync<string>($"SELECT string_agg(seed::text, ',' ORDER BY bet_level) FROM game.cc30_slot_pool WHERE game_id = {Gid} AND tier = 4"));
        Assert.Equal(
            6L,
            await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {Gid} AND contribution_bp = 100"));

        // No pool account is made by the migration: the first paid spin that plays for a pool makes it (Cc30SlotSessionStore).
        Assert.Equal(
            0L,
            await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account AS a JOIN game.cc30_slot_pool AS p ON p.id = a.owner_id WHERE a.kind = 67 AND p.game_id = {Gid}"));
    }
}
