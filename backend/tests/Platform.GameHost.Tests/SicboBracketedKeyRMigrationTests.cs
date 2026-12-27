using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V1007 on the family's rounds: a round may commit to the dice in brackets — seven characters, as Sicbo Dragon writes them — and to the
/// five and twelve V554 allows, and to no other length. The check still bites: six characters are refused by name.
/// </summary>
public sealed class SicboBracketedKeyRMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261228211000_SicboDragonBotSettings";
    private const string V1007 = "20261228212000_SicboBracketedKeyR";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_commits_to_the_dice_in_brackets_and_to_no_other_length()
    {
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                // Before it, the bracketed half is refused — which is what the game host met on its first round.
                var refused = await Assert.ThrowsAsync<PostgresException>(() => OpenAsync(owner, 2407, 1, "[2-3-3]"));
                Assert.Equal("ck_sicbo_round_key_r", refused.ConstraintName);
            },
            async owner =>
            {
                // Dragon's: the dice in brackets, seven characters. Tài Phú's five, and a V554-era round's twelve, as before.
                await OpenAsync(owner, 2407, 1, "[2-3-3]");
                await OpenAsync(owner, 407, 2, "2-3-3");
                await OpenAsync(owner, 322, 3, new string('a', 12));

                // Nothing else: six characters, the same alphabet, are refused by the check's own name.
                var refused = await Assert.ThrowsAsync<PostgresException>(() => OpenAsync(owner, 3407, 4, "[2-3-3"));
                Assert.Equal("ck_sicbo_round_key_r", refused.ConstraintName);
                Assert.Equal("23514", refused.SqlState);

                // And the commitment still binds to what is stored: md5 of the two halves, the separator between them.
                Assert.Equal(
                    1L,
                    await ScalarAsync(owner, """
                        SELECT count(*) FROM game.sicbo_round WHERE key_r = '[2-3-3]' AND md5 = md5(key_r || '|' || result_key)
                        """));
            },
            end: V1007);
    }

    /// <summary>A round as the store opens one, with the commitment of <paramref name="keyR"/>: one live round a game (uq_sicbo_round_live).</summary>
    private static async Task OpenAsync(NpgsqlDataSource owner, short gameId, long gn, string keyR)
    {
        await using var command = owner.CreateCommand(
            """
            INSERT INTO game.sicbo_round (game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                          die1, die2, die3, result_key, md5, key_r)
            VALUES ($1, $2, 1, 1000, now(), now() + interval '1 s', now() + interval '2 s', now() + interval '3 s',
                    now() + interval '4 s', now() + interval '5 s', 2, 3, 3, repeat('a', 37), md5($3 || '|' || repeat('a', 37)), $3)
            """);
        command.Parameters.AddWithValue(gameId);
        command.Parameters.AddWithValue(gn);
        command.Parameters.AddWithValue(keyR);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<long> ScalarAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }
}
