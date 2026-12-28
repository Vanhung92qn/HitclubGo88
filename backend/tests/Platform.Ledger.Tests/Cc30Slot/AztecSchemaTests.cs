using Games.Slots.Aztec;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// What V1105 brings in, checked on real PostgreSQL: Kho Báu Aztec (635) closed, served by each player's own session, in the
/// family's list of versions — and with NO pool of any kind, because the tile <c>gp-slot-aztec</c> of both captured lobbies
/// names no jackpot. 🔴 It is the first version of the family whose client is not a cc30 client at all: its money is the
/// family's (account kind 67, reference kind 25) and its wire is its own (C6), so this migration creates no table and the
/// family's own guards (Cc30SlotSchemaTests) cover everything it writes.
/// </summary>
public sealed class AztecSchemaTests(PostgresFixture fixture)
{
    private const short Gid = AztecGame.Gid;

    [Fact]
    public async Task Kho_bau_aztec_comes_in_closed_served_by_sessions_with_no_pool_at_all()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // Closed, as every new game is — and here for a second reason: until a client build carries patch AZ1 the client
        // still asks the vendor's own address, which the page's CSP refuses (game-switch 635 open).
        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {Gid}"));

        // No lease drives it — each player's own spin does — so the deploy's probe and the admin read it here
        // (GameStatusCoverageTests, GameAdmin: a game that is neither leased nor a session game is "driven by nobody").
        Assert.True(await db.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM game.session_game WHERE game_id = {Gid})"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {Gid}"));

        // In the family's list, which is how the admin panel's Slot section finds a version that keeps no pool (V1071).
        Assert.True(await db.ScalarAsync<bool>($"SELECT EXISTS (SELECT 1 FROM game.cc30_slot_version WHERE game_id = {Gid})"));

        // 🔴 No pool, in EITHER table: not the family's, and not the spin slots'. A row in the first would be a pool the
        // game pays nothing out of and the lobby shows nothing from; a row in the second would not be read at all.
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {Gid}"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_pool WHERE game_id = {Gid}"));

        // And the migration wrote nothing else of 635 anywhere a session would: no session, no step, no carry.
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_session WHERE game_id = {Gid}"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_carry WHERE game_id = {Gid}"));
    }
}
