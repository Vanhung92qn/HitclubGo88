using Npgsql;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// V824 over a database that already HOLDS numbers, not over an empty template (CLAUDE.md §4: a backfill tried on the template alone
/// proves nothing — the template a fixture clones has no rows, so an UPDATE or an INSERT … SELECT touches none of them). Seeded with a
/// row of the sandbox's table in every state it can be in, and with a link the Telegram dialect would have written, this proves: every
/// number already activated moves to the one home with no Telegram user; the links written by the bot are untouched; the two columns the
/// API of the version before still reads stay (the lead, 2026-12-27); half a link is impossible; and the admin's unlink works on either
/// kind of link, with a notice only where there is a chat to send it to.
/// </summary>
public sealed class PhoneOneHomeMigrationTests(PostgresFixture fixture)
{
    /// <summary>The newest migration before V824 (the stamps are in order; EmbeddedSql is read by the migration itself).</summary>
    private const string JustBefore = "20261228200000_Cc30SlotElevenLevels";

    private const long Activated = 9_100_001;
    private const long WaitingForACode = 9_100_002;
    private const long Nothing = 9_100_003;
    private const long OnTelegram = 9_100_004;

    private const string ActivatedNumber = "84911111111";
    private const string AskedNumber = "84922222222";
    private const string TelegramNumber = "84933333333";

    /// <summary>When the seeded number was activated: a fixed instant, so what the backfill wrote can be compared to it exactly.</summary>
    private const string ActivatedAt = "2026-12-20 10:11:12+07";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_number_already_activated_moves_to_the_one_home_and_the_admins_unlink_works_on_either_kind()
    {
        await fixture.MigrateThroughAsync(
            JustBefore,
            async owner =>
            {
                await ExecuteAsync(owner, Seed);

                // The seed is really there (a check that cannot be shown to have seen data proves nothing).
                Assert.Equal(3L, await ScalarAsync<long>(owner, "SELECT count(*) FROM identity.player_phone"));
                Assert.Equal(1L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM identity.player_phone WHERE phone = '{ActivatedNumber}'"));
                Assert.Equal(1L, await ScalarAsync<long>(owner, $"SELECT count(*) FROM identity.phone_link WHERE phone = '{TelegramNumber}'"));

                // Before V824 a link without a Telegram user cannot even be written: that is what this migration changes.
                await using var command = owner.CreateCommand(
                    $"INSERT INTO identity.phone_link (player_id, kind, phone, telegram_user_id, telegram_chat_id, linked_at) "
                    + $"VALUES ({Nothing}, 1, '84944444444', NULL, NULL, now())");
                var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
                Assert.Equal(PostgresErrorCodes.NotNullViolation, refused.SqlState);
            },
            async owner =>
            {
                // The activated number is in the one home, with no Telegram user and no chat, at the hour it was activated.
                Assert.Equal(1L, await ScalarAsync<long>(
                    owner,
                    $"""
                     SELECT count(*) FROM identity.phone_link
                      WHERE player_id = {Activated} AND kind = 1 AND phone = '{ActivatedNumber}'
                        AND telegram_user_id IS NULL AND telegram_chat_id IS NULL AND linked_at = timestamptz '{ActivatedAt}'
                     """));

                // Its event is in the admin's log, at the same hour and with no Telegram user.
                Assert.Equal(1L, await ScalarAsync<long>(
                    owner,
                    $"""
                     SELECT count(*) FROM identity.phone_event
                      WHERE player_id = {Activated} AND kind = 1 AND phone = '{ActivatedNumber}'
                        AND telegram_user_id IS NULL AND at = timestamptz '{ActivatedAt}'
                     """));

                // Nothing else moved: a row with only an open code, and a bare row, have no number to move.
                Assert.Equal(2L, await ScalarAsync<long>(owner, "SELECT count(*) FROM identity.phone_link"));
                Assert.Equal(0L, await ScalarAsync<long>(
                    owner, $"SELECT count(*) FROM identity.phone_link WHERE player_id IN ({WaitingForACode}, {Nothing})"));
                Assert.Equal(1L, await ScalarAsync<long>(
                    owner, $"SELECT count(*) FROM identity.player_phone WHERE player_id = {WaitingForACode} AND code = '123456'"));

                // The link the bot wrote is untouched, Telegram user and chat included.
                Assert.Equal(1L, await ScalarAsync<long>(
                    owner,
                    $"""
                     SELECT count(*) FROM identity.phone_link
                      WHERE player_id = {OnTelegram} AND phone = '{TelegramNumber}'
                        AND telegram_user_id = 7000004 AND telegram_chat_id = 7000004
                     """));

                // The two columns the API of the version before reads at every login stay, and so does their index (ticket 26 drops them).
                Assert.Equal(1L, await ScalarAsync<long>(
                    owner,
                    $"""
                     SELECT count(*) FROM identity.player_phone
                      WHERE player_id = {Activated} AND phone = '{ActivatedNumber}' AND activated_at = timestamptz '{ActivatedAt}'
                     """));
                Assert.Equal(1L, await ScalarAsync<long>(
                    owner, "SELECT count(*) FROM pg_catalog.pg_indexes WHERE schemaname = 'identity' AND indexname = 'ux_player_phone_number'"));

                // Half a link is still impossible — the other way round now, and by the CHECK.
                await using (var half = owner.CreateCommand(
                    $"INSERT INTO identity.phone_link (player_id, kind, phone, telegram_user_id, telegram_chat_id, linked_at) "
                    + $"VALUES ({WaitingForACode}, 1, '84944444444', 7000009, NULL, now())"))
                {
                    var refused = await Assert.ThrowsAsync<PostgresException>(() => half.ExecuteNonQueryAsync(Ct));
                    Assert.Equal(("23514", "ck_phone_link_telegram"), (refused.SqlState, refused.ConstraintName));
                }

                // And one number is still one account's, whoever asks.
                await using (var twice = owner.CreateCommand(
                    $"INSERT INTO identity.phone_link (player_id, kind, phone, telegram_user_id, telegram_chat_id, linked_at) "
                    + $"VALUES ({WaitingForACode}, 1, '{ActivatedNumber}', NULL, NULL, now())"))
                {
                    var refused = await Assert.ThrowsAsync<PostgresException>(() => twice.ExecuteNonQueryAsync(Ct));
                    Assert.Equal(("23505", "uq_phone_link_phone"), (refused.SqlState, refused.ConstraintName));
                }

                // The admin unlinks the number that has no chat: it is removed, and its event is written already told (notice 2), because
                // there is nobody for the bot to tell.
                Assert.Equal(ActivatedNumber, await ScalarAsync<string>(
                    owner, $"SELECT phone FROM identity.admin_unlink_phone(1, {Activated}, 'Chủ mất số', timestamptz '{ActivatedAt}')"));
                Assert.Equal(1L, await ScalarAsync<long>(
                    owner,
                    $"""
                     SELECT count(*) FROM identity.phone_event
                      WHERE player_id = {Activated} AND kind = 3 AND telegram_chat_id IS NULL AND notice = 2 AND notice_at IS NOT NULL
                     """));

                // The one with a chat is still a notice to send.
                Assert.Equal(TelegramNumber, await ScalarAsync<string>(
                    owner, $"SELECT phone FROM identity.admin_unlink_phone(1, {OnTelegram}, 'Chủ mất Telegram', timestamptz '{ActivatedAt}')"));
                Assert.Equal(1L, await ScalarAsync<long>(
                    owner,
                    $"""
                     SELECT count(*) FROM identity.phone_event
                      WHERE player_id = {OnTelegram} AND kind = 3 AND telegram_chat_id = 7000004 AND notice = 0 AND notice_at IS NULL
                     """));
                Assert.Equal(0L, await ScalarAsync<long>(owner, "SELECT count(*) FROM identity.phone_link"));
            });
    }

    /// <summary>
    /// Four accounts: one whose number was activated through the inbox (V823), one still waiting for a code, one with a bare row, and one
    /// the bot linked as the Telegram dialect writes it.
    /// </summary>
    private static string Seed =>
        $"""
         INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
         VALUES ({Activated}, 1, 'phonemig01', 'phonemigname1', repeat('h', 20), 'pmgabcde', text2ltree('{Activated}')),
                ({WaitingForACode}, 1, 'phonemig02', 'phonemigname2', repeat('h', 20), 'pmgabcdf', text2ltree('{WaitingForACode}')),
                ({Nothing}, 1, 'phonemig03', 'phonemigname3', repeat('h', 20), 'pmgabcdg', text2ltree('{Nothing}')),
                ({OnTelegram}, 1, 'phonemig04', 'phonemigname4', repeat('h', 20), 'pmgabcdh', text2ltree('{OnTelegram}'));

         INSERT INTO identity.player_phone (player_id, kind, phone, activated_at)
         VALUES ({Activated}, 1, '{ActivatedNumber}', timestamptz '{ActivatedAt}');

         INSERT INTO identity.player_phone (player_id, kind, code, code_phone, code_at, code_until, window_from, window_codes)
         VALUES ({WaitingForACode}, 1, '123456', '{AskedNumber}', timestamptz '{ActivatedAt}',
                 timestamptz '{ActivatedAt}' + interval '5 minutes', timestamptz '{ActivatedAt}', 1);

         INSERT INTO identity.player_phone (player_id, kind) VALUES ({Nothing}, 1);

         INSERT INTO identity.phone_link (player_id, kind, phone, telegram_user_id, telegram_chat_id, linked_at)
         VALUES ({OnTelegram}, 1, '{TelegramNumber}', 7000004, 7000004, timestamptz '{ActivatedAt}');
         """;

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct) ?? throw new InvalidOperationException($"No value: {sql}"));
    }

    private static async Task ExecuteAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
