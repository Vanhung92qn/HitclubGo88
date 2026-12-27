using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// V1008: the admin board's span of days counts the Sicbo version it is asked about. V301 wrote 407 into its two joins, so Dragon's
/// card would have shown Tài Phú's rounds and Tài Phú's would have shown its own whatever the page asked for; now each version's
/// numbers are its own, and the signature that took no game id is gone.
/// </summary>
public sealed class SicboAdminPeriodPerVersionMigrationTests(PostgresFixture fixture)
{
    private const string JustBefore = "20261228212000_SicboBracketedKeyR";
    private const string V1008 = "20261228213000_SicboAdminPeriodPerVersion";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_span_of_days_counts_the_version_it_is_asked_about_and_the_old_signature_is_gone()
    {
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                // Two settled rounds of the day, one of each version, each with one player's money on it.
                await SettledAsync(owner, 407, 1, player: 1, stake: 10_000, returned: 0);
                await SettledAsync(owner, 2407, 2, player: 2, stake: 70_000, returned: 0);

                // Before it, the only signature there is answers 407's rounds — it is asked about no version at all.
                Assert.Equal(1, await RoundsAsync(owner, "SELECT (game.sicbo_admin_period($1, $2, $3) -> 'totals' ->> 'rounds')::int"));
            },
            async owner =>
            {
                // After it, each version's card counts its own rounds, and only its own.
                Assert.Equal(1, await RoundsAsync(owner, "SELECT (game.sicbo_admin_period(407::smallint, $1, $2, $3) -> 'totals' ->> 'rounds')::int"));
                Assert.Equal(1, await RoundsAsync(owner, "SELECT (game.sicbo_admin_period(2407::smallint, $1, $2, $3) -> 'totals' ->> 'rounds')::int"));

                // Dragon's card holds Dragon's money (70,000 staked), never Tài Phú's 10,000.
                Assert.Equal(70_000, await RoundsAsync(owner, "SELECT (game.sicbo_admin_period(2407::smallint, $1, $2, $3) -> 'totals' ->> 'staked')::int"));
                Assert.Equal(10_000, await RoundsAsync(owner, "SELECT (game.sicbo_admin_period(407::smallint, $1, $2, $3) -> 'totals' ->> 'staked')::int"));

                // A version with no rounds reads empty, not 407's.
                Assert.Equal(0, await RoundsAsync(owner, "SELECT (game.sicbo_admin_period(322::smallint, $1, $2, $3) -> 'totals' ->> 'rounds')::int"));

                // 🔴 The signature that answered 407 whatever it was asked is dropped: nothing can still call it.
                var gone = await Assert.ThrowsAsync<PostgresException>(
                    () => RoundsAsync(owner, "SELECT (game.sicbo_admin_period($1, $2, $3) -> 'totals' ->> 'rounds')::int"));
                Assert.Equal("42883", gone.SqlState);
            },
            end: V1008);
    }

    /// <summary>The function over today alone, as SicboResultAdmin.PeriodAsync calls it: one day, its start and the next day's.</summary>
    private static async Task<int> RoundsAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        command.Parameters.AddWithValue(new[] { DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)) });
        command.Parameters.AddWithValue(new[] { DateTimeOffset.UtcNow.AddDays(-1) });
        command.Parameters.AddWithValue(new[] { DateTimeOffset.UtcNow.AddDays(1) });
        return (int)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>A settled round of <paramref name="gameId"/> with one person's position on it, written as the owner.</summary>
    private static async Task SettledAsync(NpgsqlDataSource owner, short gameId, long gn, long player, long stake, long returned)
    {
        await using (var person = owner.CreateCommand(
            """
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path, created_at)
            VALUES ($1, 1, 'tester' || $1::text, 'player' || $1::text, repeat('x', 30), 'aaaaaaa' || chr(98 + ($1 % 7)::int), text2ltree($1::text), now())
            ON CONFLICT (id) DO NOTHING
            """))
        {
            person.Parameters.AddWithValue(player);
            await person.ExecuteNonQueryAsync(Ct);
        }

        // Open, bet on, closed, settled — the order the store goes in, which the transition trigger is the only one that allows
        // (V300: 1 -> 2 -> 3), and the only order in which game.sicbo_round_player takes a row (GAM03).
        long roundId;
        await using (var round = owner.CreateCommand(
            """
            INSERT INTO game.sicbo_round (game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                          die1, die2, die3, result_key, md5, key_r)
            VALUES ($1, $2, 1, 1000, now() - interval '60 s', now() - interval '54 s', now() - interval '30 s', now() - interval '20 s',
                    now() - interval '10 s', now(), 2, 3, 3, repeat('a', 37), md5('2-3-3' || '|' || repeat('a', 37)), '2-3-3')
            RETURNING id
            """))
        {
            round.Parameters.AddWithValue(gameId);
            round.Parameters.AddWithValue(gn);
            roundId = (long)(await round.ExecuteScalarAsync(Ct))!;
        }

        await using (var position = owner.CreateCommand(
            "INSERT INTO game.sicbo_round_player (round_id, player_id, stake, returned) VALUES ($1, $2, $3, $4)"))
        {
            position.Parameters.AddWithValue(roundId);
            position.Parameters.AddWithValue(player);
            position.Parameters.AddWithValue(stake);
            position.Parameters.AddWithValue(returned);
            await position.ExecuteNonQueryAsync(Ct);
        }

        foreach (var step in new[]
                 {
                     "UPDATE game.sicbo_round SET status = 2, closed_at = now() - interval '30 s' WHERE id = $1",
                     "UPDATE game.sicbo_round SET status = 3, settled_at = now() - interval '10 s' WHERE id = $1",
                 })
        {
            await using var settle = owner.CreateCommand(step);
            settle.Parameters.AddWithValue(roundId);
            await settle.ExecuteNonQueryAsync(Ct);
        }
    }
}
