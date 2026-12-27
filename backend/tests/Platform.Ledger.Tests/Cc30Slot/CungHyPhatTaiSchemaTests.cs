using Games.Slots.Cc30;
using Games.Slots.CungHyPhatTai;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// What V1050 brings in, checked on real PostgreSQL: Cung Hỷ Phát Tài (629) closed, served by each player's own session, with
/// all FOUR tiers at every one of its six bet levels - twenty-four pools, the seeds and the shares of its rules, so the table
/// and the code cannot drift apart. The family's own guards are Cc30SlotSchemaTests': this version adds no table, no account
/// kind and no trigger of its own.
/// </summary>
public sealed class CungHyPhatTaiSchemaTests(PostgresFixture fixture)
{
    private const short Gid = CungHyPhatTaiGame.Gid;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Cung_hy_phat_tai_comes_in_closed_served_by_sessions_with_four_tiers_at_every_bet_level()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // Closed, as every new game is: an operator opens it (game-switch 629 open).
        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {Gid}"));

        // No lease drives it - each player's own spin does - so the deploy's probe and the admin read it here
        // (GameStatusCoverageTests, GameAdmin: a game that is neither leased nor a session game is "driven by nobody").
        Assert.True(await db.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = {Gid})"));

        // The pools are the rules' (CungHyPhatTaiGame.Pools and .Ladder), level by level and tier by tier: four at each of the
        // six, each seeded its own coins of ITS OWN level and fed its own share.
        var expected = string.Join(
            ',',
            Enumerable.Range(1, CungHyPhatTaiGame.Ladder.Coins.Count).SelectMany(level =>
                CungHyPhatTaiGame.Pools.Tiers.Select(tier =>
                {
                    var bet = CungHyPhatTaiGame.Ladder.At(level, CungHyPhatTaiGame.Ladder.FirstExtraKey)
                        ?? throw new InvalidOperationException($"No bet at level {level}.");
                    return $"{level}:{(short)tier}:{CungHyPhatTaiGame.Pools.Seed(tier, bet)}:{CungHyPhatTaiGame.Pools.ContributionBp(tier)}";
                })));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                $"""
                SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier)
                  FROM game.cc30_slot_pool WHERE game_id = {Gid}
                """));
        Assert.Equal(24L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {Gid}"));

        // The four the client's own trial figures name at bet level 1, whose coin is 20 (Config9968.js:94-119
        // DEFAULT_TRIAL_JACKPOT): 20,000 / 80,000 / 400,000 / 2,000,000.
        Assert.Equal(
            "20000,80000,400000,2000000",
            await db.ScalarAsync<string>(
                $"SELECT string_agg(seed::text, ',' ORDER BY tier) FROM game.cc30_slot_pool WHERE game_id = {Gid} AND bet_level = 1"));

        // And the one the recorded pop fixes to the coin: FTGONG_JP_5_GRAND paid 1,000,002,500 = this seed plus 2,500 fed.
        Assert.Equal(
            1_000_000_000L,
            await db.ScalarAsync<long>($"SELECT seed FROM game.cc30_slot_pool WHERE game_id = {Gid} AND bet_level = 5 AND tier = 4"));

        // Not a spin game: its pools are the family's, never game.slot_pool, and no account stands for a pool it does not have.
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_pool WHERE game_id = {Gid}"));
        Assert.Equal(
            0L,
            await db.ScalarAsync<long>(
                "SELECT count(*) FROM ledger.account AS a WHERE a.kind = 67 AND NOT EXISTS (SELECT 1 FROM game.cc30_slot_pool AS p WHERE p.id = a.owner_id)"));
    }
}
