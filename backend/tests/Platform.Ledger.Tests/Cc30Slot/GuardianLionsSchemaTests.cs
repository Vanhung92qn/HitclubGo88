using Games.Slots.Cc30;
using Games.Slots.GuardianLions;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// What V1081 brings in, checked on real PostgreSQL: Sư Tử Hộ Vệ (634) closed, served by each player's own session, with a GRAND pool
/// at every one of its THIRTEEN bet levels - the first version of the family to use the twelfth and thirteenth, which V1080 widened the
/// four CHECKs for. The seeds and the contribution are its rules', so the table and the code cannot drift apart. The family's own guards
/// are Cc30SlotSchemaTests': this version adds no table, no account kind and no trigger of its own.
/// </summary>
public sealed class GuardianLionsSchemaTests(PostgresFixture fixture)
{
    private const short Gid = GuardianLionsGame.Gid;

    /// <summary>
    /// Every seed the vendor's own server told the client, in order of bet level (the recorded <c>tJ</c> of
    /// ktek_slotv3_9775/_frompack/TutorialData9775_VND.json, which lists all thirteen keys 9775_1_GRAND … 9775_d_GRAND). Each is a
    /// thousand spins of its level, and 9775_4_GRAND is the one the recording popped - it stood at 5,000,050 there, its seed of
    /// 5,000,000 and fifty collected.
    /// </summary>
    private static readonly long[] RecordedSeeds =
    [
        1_000_000, 2_000_000, 3_000_000, 5_000_000, 10_000_000, 20_000_000, 30_000_000,
        50_000_000, 100_000_000, 200_000_000, 300_000_000, 500_000_000, 1_000_000_000,
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Su_tu_ho_ve_comes_in_closed_served_by_sessions_with_a_grand_at_every_one_of_thirteen_bet_levels()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // Closed, as every new game is: an operator opens it (game-switch 634 open).
        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {Gid}"));

        // No lease drives it - each player's own spin does - so the deploy's probe and the admin read it here
        // (GameStatusCoverageTests, GameAdmin: a game that is neither leased nor a session game is "driven by nobody").
        Assert.True(await db.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = {Gid})"));

        // The pools are the rules' (GuardianLionsGame.Pools and .Ladder), level by level: one GRAND (tier 4) at each of the thirteen,
        // seeded 40,000 coins of ITS OWN level - a thousand spins of forty - and fed 120 parts of ten thousand.
        var expected = string.Join(
            ',',
            Enumerable.Range(1, GuardianLionsGame.Ladder.Coins.Count).SelectMany(level =>
                GuardianLionsGame.Pools.Tiers.Select(tier =>
                {
                    var bet = GuardianLionsGame.Ladder.At(level, GuardianLionsGame.Ladder.FirstExtraKey)
                        ?? throw new InvalidOperationException($"No bet at level {level}.");
                    return $"{level}:{(short)tier}:{GuardianLionsGame.Pools.Seed(tier, bet)}:{GuardianLionsGame.Pools.ContributionBp(tier)}";
                })));
        Assert.Equal(
            expected,
            await db.ScalarAsync<string>(
                $"""
                SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier)
                  FROM game.cc30_slot_pool WHERE game_id = {Gid}
                """));
        Assert.Equal(13L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {Gid}"));

        // 🔴 And those thirteen seeds are the vendor's own, to the dong: a ladder read wrongly would still agree with itself above, so
        // the table is held to the numbers that server sent rather than to the code that wrote it.
        Assert.Equal(
            string.Join(',', RecordedSeeds),
            await db.ScalarAsync<string>(
                $"SELECT string_agg(seed::text, ',' ORDER BY bet_level) FROM game.cc30_slot_pool WHERE game_id = {Gid} AND tier = 4"));

        // The twelfth and thirteenth levels exist at all only because V1080 widened game.cc30_slot_pool's CHECK from eleven.
        Assert.Equal((short)13, await db.ScalarAsync<short>($"SELECT max(bet_level) FROM game.cc30_slot_pool WHERE game_id = {Gid}"));

        // Not a spin game: its pools are the family's, never game.slot_pool, and no account stands for a pool it does not have.
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_pool WHERE game_id = {Gid}"));
        Assert.Equal(
            0L,
            await db.ScalarAsync<long>(
                "SELECT count(*) FROM ledger.account AS a WHERE a.kind = 67 AND NOT EXISTS (SELECT 1 FROM game.cc30_slot_pool AS p WHERE p.id = a.owner_id)"));
    }
}
