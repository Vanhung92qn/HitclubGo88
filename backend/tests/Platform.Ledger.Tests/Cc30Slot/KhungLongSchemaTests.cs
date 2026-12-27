using Games.Slots.KhungLong;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// What V1070 brings in, checked on real PostgreSQL: Khủng Long (633) closed, served by each player's own session, and -
/// the point of this version - with NO POOL AT ALL. The family's own guards are Cc30SlotSchemaTests': this version adds no
/// table, no account kind and no trigger of its own.
/// </summary>
public sealed class KhungLongSchemaTests(PostgresFixture fixture)
{
    private const short Gid = KhungLongGame.Gid;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Khung_long_comes_in_closed_served_by_sessions_and_with_no_jackpot_pool_anywhere()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // Closed, as every new game is: an operator opens it (game-switch 633 open).
        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {Gid}"));

        // No lease drives it - each player's own spin does - so the deploy's probe and the admin read it here
        // (GameStatusCoverageTests, GameAdmin: a game that is neither leased nor a session game is "driven by nobody").
        Assert.True(await db.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = {Gid})"));

        // 🔴 Not one pool row, in either table, and no account standing for one. The rules say the same thing
        // (JackpotLadder.None), and a row here would be a pool nothing ever pays out of: the client has no jackpot to show
        // it on and no spin of 633 ever reads it (docs/cong/go88/THIET-KE-SLOT-KHUNG-LONG.md section 6).
        Assert.Empty(new KhungLongGame().Jackpots.Tiers);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {Gid}"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_pool WHERE game_id = {Gid}"));
        Assert.Equal(
            0L,
            await db.ScalarAsync<long>(
                "SELECT count(*) FROM ledger.account AS a WHERE a.kind = 67 AND NOT EXISTS (SELECT 1 FROM game.cc30_slot_pool AS p WHERE p.id = a.owner_id)"));
    }
}
