using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// What V860, V861 and V862 declare for Mèo Tài Lộc (605), on real PostgreSQL through the RUNTIME role, as the host writes
/// (docs/cong/go88/HOP-DONG-SLOT-LON.md §6): five pools seeded like every slot of the family, a switch that comes in closed, its virtual
/// jackpot history on, and the one CHECK that counts a spin's symbols widened to a tumble's shape — 30 cells a grid, one grid plus one
/// refill grid a paying tier, and the free spins' multiplier last — and to nothing else. Every length the slots had before still goes in.
/// </summary>
public sealed class MeoTaiLocMigrationTests(PostgresFixture fixture)
{
    private const short Gid = 605;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Its_five_pools_are_seeded_at_five_thousand_stakes_its_switch_comes_in_closed_and_its_virtual_history_is_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal(
            "100:500000:100,500:2500000:100,1000:5000000:100,5000:25000000:100,10000:50000000:100",
            await db.ScalarAsync<string>(
                $"""
                 SELECT string_agg(stake || ':' || seed || ':' || contribution_bp, ',' ORDER BY stake)
                   FROM game.slot_pool WHERE game_id = {Gid}
                 """));

        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {Gid}"));

        // V862: the jackpot history shows virtual pops beside the real ones, as every other slot's does.
        Assert.Equal("t:V862", await db.ScalarAsync<string>(
            $"SELECT (CASE WHEN enabled THEN 't' ELSE 'f' END) || ':' || changed_by FROM game.slot_virtual_board WHERE game_id = {Gid}"));
    }

    /// <summary>
    /// The widened CHECK, and V861's proof that it holds for every row already there: a tumble's 31, 61 … 511 cells go in, the lengths the
    /// slots had before (5, 9, 15) still go in, and a length that is neither — 30, 32, 60, 541 — is refused by name.
    /// </summary>
    [Fact]
    public async Task A_tumbles_grids_go_in_and_a_length_that_is_no_slots_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Gid, open: true, "the tests", "open for the tests", Ct));
        var pool = await db.ScalarAsync<long>($"SELECT id FROM game.slot_pool WHERE game_id = {Gid} AND stake = 100");

        Assert.True(await db.ScalarAsync<bool>(
            "SELECT convalidated FROM pg_constraint WHERE conname = 'ck_slot_spin_symbols'"));

        string Spin(int cells)
        {
            var symbols = "'{" + string.Join(',', Enumerable.Repeat("9", cells)) + "}'";
            return $$"""
                     INSERT INTO game.slot_spin (id, request_id, game_id, player_id, login_id, pool_id, stake, lines, total_bet, symbols,
                                                 paid_lines, contribution, top_up, won, jackpot_won, outcome_from)
                     VALUES (nextval('game.slot_spin_id_seq'), gen_random_uuid(), {{Gid}}, {{player.Id}}, {{player.LoginId}}, {{pool}}, 100,
                             '{0}', 3000, {{symbols}}, '{}', 30, 0, 0, 0, 1)
                     """;
        }

        // One grid and the multiplier, two grids and it, and the deepest a spin may be drawn: MeoTaiLocMachine.MaxTiers = 16 tiers.
        foreach (var cells in (int[])[31, 61, 511])
        {
            await ExecuteAsync(db, Spin(cells));
        }

        // What the mini slots and the big slots lay: three reels, nine cells, five reels (V170 line 70).
        foreach (var cells in (int[])[5, 9, 15])
        {
            await ExecuteAsync(db, Spin(cells));
        }

        // A grid with no multiplier, a grid with two, a tumble's grids with none, and one tier past the ceiling.
        foreach (var cells in (int[])[30, 32, 60, 541])
        {
            Assert.Equal("ck_slot_spin_symbols", (await Refused(db, Spin(cells))).ConstraintName);
        }
    }

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.App.CreateCommand(sql);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private static Task<PostgresException> Refused(TestDatabase db, string sql) => Assert.ThrowsAsync<PostgresException>(async () =>
    {
        await using var command = db.App.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    });
}
