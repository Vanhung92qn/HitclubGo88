using System.Globalization;
using System.Text.Json;
using Games.Slots.Cc30;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// The family's list of its versions in the database (V1071), checked on real PostgreSQL. It exists because a version need
/// not keep a jackpot pool: Khủng Long 633 keeps none, and the admin panel's Slot section used to find the family's games by
/// their pools alone, so it dropped out of every page of that section. Both ways round, so neither a version added to
/// <see cref="Cc30Slots.All"/> without its row here nor a row for something that is not a version can pass.
/// </summary>
public sealed class Cc30SlotVersionTests(PostgresFixture fixture)
{
    [Fact]
    public async Task The_table_names_the_familys_versions_and_nothing_else()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var rows = await Ids(db, "SELECT coalesce(string_agg(v.game_id::text, ',' ORDER BY v.game_id), '') FROM game.cc30_slot_version AS v");

        // The table holds every version this code runs AND the family's retired gids, whose pools stay until the clean-up's
        // step 4 (docs/README.md section 3.3) and whose tiles the Slot section still shows. No more, no fewer:
        //   * a version added to Cc30Slots.All without a row here fails, pool or no pool
        //   * a row for a gid that is neither fails too
        var retired = await Ids(db, "SELECT coalesce(string_agg(DISTINCT p.game_id::text, ','), '') FROM game.cc30_slot_pool AS p");
        var ours = Cc30Slots.All.Select(slot => slot.GameId).Union(retired).Order().ToList();
        Assert.Equal(ours, rows);

        // The set is not empty and holds the version this table was made for, so a query that looked at the wrong place
        // could not read "clean".
        Assert.Contains((short)633, rows);
        Assert.True(rows.Count >= 21, $"Only {rows.Count} versions were seen; the check looked at the wrong place.");

        // A row names a game served by each player's own session (the foreign key), and names it once (the primary key).
        Assert.Equal(
            0L,
            await db.ScalarAsync<long>(
                "SELECT count(*) FROM game.cc30_slot_version AS v WHERE NOT EXISTS (SELECT 1 FROM game.session_game AS s WHERE s.game_id = v.game_id)"));
    }

    /// <summary>
    /// The point of the table, as the Slot section sees it: the three functions that list the family's games read it, so a
    /// version with no pool has its tile and its switch line like any other. Read through the functions themselves, not
    /// through their text.
    /// </summary>
    [Fact]
    public async Task A_version_with_no_pool_still_has_a_tile_and_a_switch_line()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var tiles = await GamesAsync(db, "SELECT game.slot_admin_overview(now(), now(), now(), now(), now())", "$[*] ? (@.family == \"cc30\").gameId");
        var switches = await GamesAsync(db, "SELECT game.slot_admin_operations(now(), now()) -> 'switches'", "$[*].gameId");

        foreach (var slot in Cc30Slots.All)
        {
            Assert.Contains(slot.GameId, tiles);
            Assert.Contains(slot.GameId, switches);
        }

        // 633 keeps no pool at all, and that is what this is here for; 635 keeps none either, and is not even a cc30 game
        // (it is played over the C6 wire) — the family's list is what carries both into the section.
        foreach (var without in new short[] { 633, 635 })
        {
            Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = {without}"));
            Assert.Contains(without, tiles);
            Assert.Contains(without, switches);
        }
    }

    private static async Task<List<short>> Ids(TestDatabase db, string sql)
    {
        var text = await db.ScalarAsync<string>(sql);
        return text.Length == 0 ? [] : [.. text.Split(',').Select(id => short.Parse(id, CultureInfo.InvariantCulture)).Order()];
    }

    private static async Task<IReadOnlyList<short>> GamesAsync(TestDatabase db, string call, string path)
    {
        var json = await db.ScalarAsync<string>($"SELECT jsonb_path_query_array(({call}), '{path}')::text");
        using var document = JsonDocument.Parse(json);
        return [.. document.RootElement.EnumerateArray().Select(element => element.GetInt16())];
    }
}
