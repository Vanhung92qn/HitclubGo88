using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// Nine of the tables P7b deletes from every night — the lead's list — are vacuumed once 2 % of them is dead (V511,
/// docs/THIET-KE-VONG-DOI-DU-LIEU.md §6.6, §12 step 13): exactly these nine carry an autovacuum setting of their own —
/// autovacuum_vacuum_scale_factor 0.02, nothing else — and every other table keeps the server's default.
/// </summary>
public sealed class AutovacuumSettingsTests(PostgresFixture fixture)
{
    private static readonly string[] DailyDeletes =
    [
        "game.bet", "game.card_round", "game.card_round_seat", "game.card_seat", "game.crowd_chunk", "game.round_player",
        "game.xocdia_round", "ledger.entry", "ledger.transaction",
    ];

    [Fact]
    public async Task Exactly_the_nine_chosen_tables_are_vacuumed_at_two_per_cent_dead()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        var settings = await db.ScalarAsync<string>("""
            SELECT coalesce(string_agg(n.nspname || '.' || c.relname || ' ' || o.option_name || '=' || o.option_value, ','
                                       ORDER BY n.nspname, c.relname, o.option_name), '')
              FROM pg_class AS c
              JOIN pg_namespace AS n ON n.oid = c.relnamespace
             CROSS JOIN LATERAL pg_options_to_table(c.reloptions) AS o
             WHERE o.option_name LIKE '%autovacuum%'
            """);

        Assert.Equal(string.Join(',', DailyDeletes.Select(table => $"{table} autovacuum_vacuum_scale_factor=0.02")), settings);
    }
}
