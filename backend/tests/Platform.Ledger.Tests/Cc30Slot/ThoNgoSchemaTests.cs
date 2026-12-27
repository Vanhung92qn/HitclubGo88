using Games.Slots.Cc30;
using Games.Slots.ThoNgo;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// What V1065 brings in, checked on real PostgreSQL: Thỏ Ngố (632) closed, served by each player's own session, with a GRAND pool at
/// every one of its ten bet levels - the seeds and the contribution of its rules, so the table and the code cannot drift apart. The
/// family's own guards are Cc30SlotSchemaTests': this version adds no table, no account kind and no trigger of its own.
/// </summary>
public sealed class ThoNgoSchemaTests(PostgresFixture fixture)
{
    private const short Gid = ThoNgoGame.Gid;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tho_ngo_comes_in_closed_served_by_sessions_with_a_grand_at_every_bet_level()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // Closed, as every new game is: an operator opens it (game-switch 632 open).
        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {Gid}"));

        // No lease drives it - each player's own spin does - so the deploy's probe and the admin read it here
        // (GameStatusCoverageTests, GameAdmin: a game that is neither leased nor a session game is "driven by nobody").
        Assert.True(await db.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = {Gid})"));

        // The pools are the rules' (ThoNgoGame.Pools and .Ladder), level by level: one GRAND (tier 4) at each of the ten, seeded
        // 12,500 coins of ITS OWN level - five hundred total bets, a spin being twenty-five coins - and fed 100 parts of ten thousand.
        var expected = string.Join(
            ',',
            Enumerable.Range(1, ThoNgoGame.Ladder.Coins.Count).SelectMany(level =>
                ThoNgoGame.Pools.Tiers.Select(tier =>
                {
                    var bet = ThoNgoGame.Ladder.At(level, ThoNgoGame.Ladder.FirstExtraKey)
                        ?? throw new InvalidOperationException($"No bet at level {level}.");
                    return $"{level}:{(short)tier}:{ThoNgoGame.Pools.Seed(tier, bet)}:{ThoNgoGame.Pools.ContributionBp(tier)}";
                })));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                $"""
                SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier)
                  FROM game.cc30_slot_pool WHERE game_id = {Gid}
                """));
        Assert.Equal(10L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {Gid}"));

        // The two the client's own trial figures name to the coin (GameConfig9697.ts DEFAULT_TRIAL_JACKPOT.VND): 9697_7_GRAND is
        // 50,000,000 - what the recorded session shows beneath its one 1 % contribution - and 9697_a_GRAND, the tenth, 500,000,000.
        Assert.Equal(50_000_000L, await db.ScalarAsync<long>($"SELECT seed FROM game.cc30_slot_pool WHERE game_id = {Gid} AND bet_level = 7 AND tier = 4"));
        Assert.Equal(500_000_000L, await db.ScalarAsync<long>($"SELECT seed FROM game.cc30_slot_pool WHERE game_id = {Gid} AND bet_level = 10 AND tier = 4"));

        // Not a spin game: its pools are the family's, never game.slot_pool, and no account stands for a pool it does not have.
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_pool WHERE game_id = {Gid}"));
        Assert.Equal(
            0L,
            await db.ScalarAsync<long>(
                "SELECT count(*) FROM ledger.account AS a WHERE a.kind = 67 AND NOT EXISTS (SELECT 1 FROM game.cc30_slot_pool AS p WHERE p.id = a.owner_id)"));
    }
}
