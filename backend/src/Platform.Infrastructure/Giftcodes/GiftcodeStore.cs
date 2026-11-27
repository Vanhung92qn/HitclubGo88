using System.Globalization;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Giftcodes;

/// <summary>What a player's typing of a giftcode came to.</summary>
public abstract record GiftcodeOutcome
{
    private GiftcodeOutcome()
    {
    }

    /// <summary>The code is taken: <see cref="Amount"/> is in the main account, which holds <see cref="BalanceAfter"/> after it.</summary>
    public sealed record Taken(long Amount, long BalanceAfter) : GiftcodeOutcome;

    /// <summary>The player took this code before (or the use was sent again): what was taken, and when.</summary>
    public sealed record AlreadyTaken(long Amount, DateTimeOffset At) : GiftcodeOutcome;

    /// <summary>Not taken, nothing written but a miss; <see cref="Rules"/> are the campaign's when the words say its numbers.</summary>
    public sealed record Refused(GiftcodeRefusal Why, GiftcodeCampaignRules? Rules) : GiftcodeOutcome;

    /// <summary>
    /// The use may or may not be done (an answer of the database that never came, an error the ledger's contract does not name). Typing
    /// the code again tells: the key is the code's and the player's, so the same use is the same ledger intent — never a second one.
    /// </summary>
    public sealed record Unknown : GiftcodeOutcome;

    /// <summary>The database could not be reached: nothing was written; typing again is safe.</summary>
    public sealed record Unavailable : GiftcodeOutcome;
}

/// <summary>
/// A player takes a giftcode (docs/THIET-KE-GIFTCODE.md §4, §7): the API's side, as the runtime role.
/// <list type="number">
/// <item>The misses of the last <see cref="GiftcodeWords.MissMinutes"/> minutes: <see cref="MostMissesPerPlayer"/> of the player or
///   <see cref="MostMissesPerAddress"/> of the address refuse before any code is looked up.</item>
/// <item>The text is normalized and looked up; a code that is not one, revoked, or another's personal code is a miss (written in a small
///   transaction of its own, which also deletes up to 100 misses older than a day) and "not found" — the same words for all.</item>
/// <item>A use already written is told as it was (its amount, its time) without asking the ledger.</item>
/// <item>Else ONE ledger transaction: <see cref="TransactionKind.CoinIssue"/> from coin_issuance into the player's main account, keyed
///   <c>giftcode:&lt;code id&gt;:&lt;player id&gt;</c>, referenced (<see cref="LedgerReferenceKind.Giftcode"/>, code id), the amount
///   drawn by <see cref="GiftcodeAmount.Of"/> — the same for the same code and player, so the intent is the same for every attempt of
///   every request. Under the ledger's account locks (by id), the campaign then the code are locked FOR UPDATE; the player's facts,
///   counts and the database's clock read; <see cref="GiftcodeRules.Admit"/> decides; a refusal throws and nothing is written. A use
///   writes its row, moves the counters (V520's CHECKs hold the caps) and — when the campaign mails — its mail, all in that
///   transaction. The bell is woken after the commit (no NOTIFY in a money transaction), its errors swallowed.</item>
/// </list>
/// Errors (CLAUDE.md §3.3, three kinds): <see cref="LedgerOutcomeUnknownException"/> and <see cref="LedgerUnavailableException"/> are
/// sent again under the SAME key, up to <see cref="MaxAttempts"/> in all; a refusal is "nothing written"; anything else — an error of
/// no name, a cancellation that is not the caller's — is <see cref="GiftcodeOutcome.Unknown"/>, never "nothing written". There is no
/// second key to compensate with: the key is the code's and the player's.
/// </summary>
public sealed partial class GiftcodeStore(
    NpgsqlDataSource dataSource, PostgresLedger ledger, BusinessCalendar calendar, TimeProvider time, ILogger<GiftcodeStore> logger)
{
    /// <summary>Attempts of one use within one request: the first and the ones sent again under its key.</summary>
    public const int MaxAttempts = 3;

    /// <summary>The misses of one player, in the window, that refuse any more lookups.</summary>
    public const int MostMissesPerPlayer = 10;

    /// <summary>The misses of one address (an IPv4 address or an IPv6 /64), in the window, that refuse any more lookups.</summary>
    public const int MostMissesPerAddress = 30;

    /// <summary>The misses older than this are deleted as new ones are written, up to <see cref="MissesSweptPerMiss"/> each time.</summary>
    public static readonly TimeSpan MissesKept = TimeSpan.FromDays(1);

    public const int MissesSweptPerMiss = 100;

    /// <summary>A person: <c>identity.player_kind</c> 1 (V003) — never a bot (2) or a crowd name (3).</summary>
    public const short PersonKind = 1;

    private static readonly TimeSpan[] Pauses = [TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1)];

    /// <summary>The ledger key of a player's use of a code.</summary>
    public static IdempotencyKey KeyOf(long codeId, long playerId) =>
        IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"giftcode:{codeId}:{playerId}"));

    /// <summary>The ledger intent of a player's use of a code: every value the use writes that is known before it.</summary>
    public static string IntentOf(long codeId, long playerId, long amount) =>
        string.Create(CultureInfo.InvariantCulture, $"giftcode|{codeId}|{playerId}|{amount}");

    /// <summary>The player of the access token types <paramref name="text"/> from <paramref name="address"/>: see the class.</summary>
    /// <param name="address">The partition of the request's address (<c>ClientAddress.PartitionOf</c>).</param>
    /// <exception cref="OperationCanceledException">
    /// The caller's cancellation: nobody is left to answer. It says nothing of the key — whatever was done is told when the code is typed
    /// again (the same key); nothing is ever compensated for it.
    /// </exception>
    public async Task<GiftcodeOutcome> TakeAsync(long playerId, string? text, string address, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(address);
        if (await TooManyMissesAsync(playerId, address, cancellationToken).ConfigureAwait(false))
        {
            return new GiftcodeOutcome.Refused(GiftcodeRefusal.TooManyMisses, null);
        }

        if (GiftcodeCodes.Normalize(text) is not { } code || await LookUpAsync(code, cancellationToken).ConfigureAwait(false) is not { } found)
        {
            return await MissAsync(playerId, address, cancellationToken).ConfigureAwait(false);
        }

        // A use already written: told as it was, whatever the code is now (revoked, the campaign ended).
        if (await ReadUseAsync(found.CodeId, playerId, cancellationToken).ConfigureAwait(false) is { } taken)
        {
            return taken;
        }

        if (found.Revoked || (found.BoundPlayer is { } owner && owner != playerId))
        {
            return await MissAsync(playerId, address, cancellationToken).ConfigureAwait(false);
        }

        if (await MainAccountOfAsync(playerId, cancellationToken).ConfigureAwait(false) is not { } main)
        {
            return new GiftcodeOutcome.Refused(GiftcodeRefusal.NotAPerson, null);
        }

        // Immutable (V520's trigger): the amount drawn here is the amount of every attempt of this use, of every request.
        var amount = GiftcodeAmount.Of(found.AmountLeast, found.AmountMost, found.Secret, found.CodeId, playerId);
        var issuance = await ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, cancellationToken).ConfigureAwait(false);
        var use = new Use(found, code, playerId, amount, main, issuance);

        // The same decision first without a lock and outside any transaction (review 1, finding 3): a refusal — a code used up, a paused
        // campaign, an account it is not for — is answered without claiming the key or locking coin_issuance, which every coin issue of the
        // platform queues on. Advisory only: a use is decided again under the locks, and nothing is ever paid on this read.
        // Its reads on one snapshot (review 2, finding 3): a read-only transaction at repeatable read, never a mix of two moments.
        Decided advised;
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false))
        await using (var snapshot = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false))
        {
            await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, snapshot))
            {
                await readOnly.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            advised = await DecideAsync(sql => new NpgsqlCommand(sql, connection, snapshot), use, locked: false, cancellationToken).ConfigureAwait(false);
            await snapshot.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (advised.Why is { } why)
        {
            return await RefusedAsync(why, advised.Rules, use, address, cancellationToken).ConfigureAwait(false);
        }

        return await PostAsync(use, address, cancellationToken).ConfigureAwait(false);
    }

    // A refusal as the player is told it: not found is a miss, a use the player took is told as it was.
    private async Task<GiftcodeOutcome> RefusedAsync(GiftcodeRefusal why, GiftcodeCampaignRules? rules, Use use, string address, CancellationToken cancellationToken) =>
        why switch
        {
            GiftcodeRefusal.NotFound => await MissAsync(use.PlayerId, address, cancellationToken).ConfigureAwait(false),
            GiftcodeRefusal.AlreadyTaken => await ToldAsync(use, cancellationToken).ConfigureAwait(false),
            _ => new GiftcodeOutcome.Refused(why, rules),
        };

    private async Task<GiftcodeOutcome> PostAsync(Use use, string address, CancellationToken cancellationToken)
    {
        var key = KeyOf(use.Found.CodeId, use.PlayerId);
        // This call's own attempt may have committed (a COMMIT without an answer): a replay then is the player's use, just taken.
        var ownMayHaveCommitted = false;
        // Any attempt's outcome unknown (this one's, or another attempt holding the key): when none comes through, not "busy" but unknown.
        var unknownSeen = false;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var mailed = false;
                var posted = await ledger.PostWithinLockedAsync(
                        key,
                        TransactionKind.CoinIssue,
                        new LedgerReference(LedgerReferenceKind.Giftcode, use.Found.CodeId),
                        IntentOf(use.Found.CodeId, use.PlayerId, use.Amount),
                        [use.Issuance, use.Main],
                        async (context, balances, inner) =>
                        {
                            mailed = await WriteUseAsync(context, use, balances[use.Main], inner).ConfigureAwait(false);
                            return (IEnumerable<Posting>)[new Posting(use.Issuance, -use.Amount), new Posting(use.Main, use.Amount)];
                        },
                        cancellationToken)
                    .ConfigureAwait(false);

                var balanceAfter = posted.Entries.Single(entry => entry.Account == use.Main).BalanceAfter;
                if (posted.Status == PostingStatus.Applied)
                {
                    Log.Taken(logger, use.Found.CodeId, use.PlayerId, use.Amount, posted.TransactionId);
                    if (mailed)
                    {
                        await WakeInboxAsync(use.PlayerId, cancellationToken).ConfigureAwait(false);
                    }

                    return new GiftcodeOutcome.Taken(use.Amount, balanceAfter);
                }

                // Applied before. By an attempt of this request whose answer never came: the player just took it — say so, and wake the
                // bell that attempt never reached. By another request (two at once, review 1 finding 2): told as it was.
                if (ownMayHaveCommitted)
                {
                    await WakeInboxAsync(use.PlayerId, cancellationToken).ConfigureAwait(false);
                    return new GiftcodeOutcome.Taken(use.Amount, balanceAfter);
                }

                return await ToldAsync(use, cancellationToken).ConfigureAwait(false);
            }
            catch (RefusedException refused)
            {
                // A refusal is final whatever an earlier attempt did: the key's claim waits for any attempt holding it, so a refusal
                // here means no attempt applied it. Revoked or another's under the lock: a miss, as before the lock.
                return await RefusedAsync(refused.Why, refused.Rules, use, address, cancellationToken).ConfigureAwait(false);
            }
            catch (IdempotencyConflictException conflict)
            {
                // The key applied by another intent: an amount that changed (V520 forbids it). Never compensated.
                Log.Conflict(logger, key.Value, conflict.AppliedTransactionId);
                return new GiftcodeOutcome.Unknown();
            }
            catch (LedgerOutcomeUnknownException unknown)
            {
                unknownSeen = true;
                ownMayHaveCommitted |= unknown.Cause == UnknownOutcomeCause.CommitUnanswered;
                Log.AttemptUnknown(logger, key.Value, attempt, unknown.Cause);
            }
            catch (LedgerUnavailableException unavailable)
            {
                Log.AttemptUnavailable(logger, key.Value, attempt, DatabaseErrors.Describe(unavailable.InnerException ?? unavailable));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The caller is gone: nobody to answer. Whatever was done is told when the code is typed again.
                throw;
            }
            catch (Exception failure)
            {
                // No name in the ledger's contract: this call stopped — nothing is said of the key (CLAUDE.md §3.3).
                Log.Failed(logger, failure, key.Value);
                return new GiftcodeOutcome.Unknown();
            }

            if (attempt == MaxAttempts)
            {
                return unknownSeen ? new GiftcodeOutcome.Unknown() : new GiftcodeOutcome.Unavailable();
            }

            await Task.Delay(Pauses[attempt - 1], time, cancellationToken).ConfigureAwait(false);
        }
    }

    // The use's rows, in its ledger transaction, after the ledger locked the two accounts: the campaign, then the code, locked; the rest
    // read; the rules decide (a refusal throws: nothing is written). Returns whether a mail was written.
    private async Task<bool> WriteUseAsync(LedgerTransactionContext context, Use use, long mainBefore, CancellationToken cancellationToken)
    {
        var decided = await DecideAsync(context.CreateCommand, use, locked: true, cancellationToken).ConfigureAwait(false);
        if (decided.Why is { } why)
        {
            throw new RefusedException(why, decided.Rules);
        }

        await using (var write = context.CreateCommand(
            """
            WITH used_code AS (UPDATE game.giftcode_code SET used = used + 1 WHERE id = $2),
                 used_campaign AS (UPDATE game.giftcode_campaign SET used = used + 1, paid = paid + $4 WHERE id = $1)
            INSERT INTO game.giftcode_redemption (campaign_id, code_id, player_id, amount) VALUES ($1, $2, $3, $4)
            """))
        {
            write.Parameters.Add(Bigint(use.Found.CampaignId));
            write.Parameters.Add(Bigint(use.Found.CodeId));
            write.Parameters.Add(Bigint(use.PlayerId));
            write.Parameters.Add(Bigint(use.Amount));
            await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (!decided.Mails)
        {
            return false;
        }

        // In THIS money transaction (outbox with the entries, CLAUDE.md rule 6): written exactly once with the coins — a replay runs no
        // work. No NOTIFY here (a cluster-wide lock at COMMIT, lesson P1): the bell is woken after the commit.
        var (title, content) = GiftcodeWords.Mail(use.Code, decided.Name, use.Amount, checked(mainBefore + use.Amount));
        await using var mail = context.CreateCommand("INSERT INTO lobby.mail (player_id, sender, title, content, sent_by) VALUES ($1, $2, $3, $4, $2)");
        mail.Parameters.Add(Bigint(use.PlayerId));
        mail.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = LobbyMailbox.SystemSender });
        mail.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = title });
        mail.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = content });
        await mail.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    // What the rules say of the use, from what it reads now: the campaign, then the code — FOR UPDATE when <paramref name="locked"/>, in the
    // ledger transaction after its account locks —, the player's facts and share, and the database's clock, read after the locks (the clock
    // that writes the use's time; its business day counts the campaign's uses of today).
    private async Task<Decided> DecideAsync(Func<string, NpgsqlCommand> command, Use use, bool locked, CancellationToken cancellationToken)
    {
        var forUpdate = locked ? " FOR UPDATE" : string.Empty;
        string name;
        bool mails;
        GiftcodeCampaignStatus status;
        GiftcodeCampaignRules rules;
        int used;
        long paid;
        await using (var campaign = command(
            $"""
            SELECT c.status, c.amount_least, c.amount_most, c.starts_at, c.ends_at, c.daily_from, c.daily_to, c.most_uses, c.budget,
                   c.per_player, c.daily_most, c.new_within_days, c.needs_phone, c.least_deposit, c.labels, c.mail, c.used, c.paid, c.name
              FROM game.giftcode_campaign AS c
             WHERE c.id = $1{forUpdate}
            """))
        {
            campaign.Parameters.Add(Bigint(use.Found.CampaignId));
            await using var reader = await campaign.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"The campaign {use.Found.CampaignId} of the code {use.Found.CodeId} is gone.");
            }

            status = (GiftcodeCampaignStatus)reader.GetInt16(0);
            rules = new GiftcodeCampaignRules(
                reader.GetInt64(1),
                reader.GetInt64(2),
                reader.GetFieldValue<DateTimeOffset>(3),
                reader.GetFieldValue<DateTimeOffset>(4),
                await NullableAsync<short>(reader, 5, cancellationToken).ConfigureAwait(false),
                await NullableAsync<short>(reader, 6, cancellationToken).ConfigureAwait(false),
                await NullableAsync<int>(reader, 7, cancellationToken).ConfigureAwait(false),
                await NullableAsync<long>(reader, 8, cancellationToken).ConfigureAwait(false),
                reader.GetInt16(9),
                await NullableAsync<int>(reader, 10, cancellationToken).ConfigureAwait(false),
                await NullableAsync<short>(reader, 11, cancellationToken).ConfigureAwait(false),
                reader.GetBoolean(12),
                await NullableAsync<long>(reader, 13, cancellationToken).ConfigureAwait(false),
                await reader.IsDBNullAsync(14, cancellationToken).ConfigureAwait(false) ? null : reader.GetFieldValue<short[]>(14));
            mails = reader.GetBoolean(15);
            used = reader.GetInt32(16);
            paid = reader.GetInt64(17);
            name = reader.GetString(18);
        }

        GiftcodeCodeState code;
        await using (var readCode = command(
            $"SELECT x.player_id, x.most_uses, x.used, x.revoked_at IS NOT NULL FROM game.giftcode_code AS x WHERE x.id = $1{forUpdate}"))
        {
            readCode.Parameters.Add(Bigint(use.Found.CodeId));
            await using var reader = await readCode.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"The code {use.Found.CodeId} is gone.");
            }

            code = new GiftcodeCodeState(
                await NullableAsync<long>(reader, 0, cancellationToken).ConfigureAwait(false), reader.GetInt32(1), reader.GetInt32(2), reader.GetBoolean(3));
        }

        GiftcodePlayerState player;
        DateTimeOffset now;
        await using (var facts = command(
            """
            SELECT p.kind, p.created_at, coalesce(p.label, p.kind),
                   EXISTS (SELECT FROM identity.phone_link AS l WHERE l.player_id = p.id),
                   (SELECT coalesce(sum(a.amount), 0)::bigint FROM game.admin_money_adjust AS a
                     WHERE a.player_id = p.id AND a.source = 2 AND a.status = 2 AND a.amount > 0),
                   EXISTS (SELECT FROM game.giftcode_redemption AS r WHERE r.code_id = $2 AND r.player_id = p.id),
                   (SELECT count(*)::integer FROM game.giftcode_redemption AS r WHERE r.campaign_id = $3 AND r.player_id = p.id),
                   clock_timestamp()
              FROM identity.player AS p
             WHERE p.id = $1
            """))
        {
            facts.Parameters.Add(Bigint(use.PlayerId));
            facts.Parameters.Add(Bigint(use.Found.CodeId));
            facts.Parameters.Add(Bigint(use.Found.CampaignId));
            await using var reader = await facts.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return new Decided(GiftcodeRefusal.NotAPerson, rules, name, mails);
            }

            player = new GiftcodePlayerState(
                use.PlayerId,
                reader.GetInt16(0) == PersonKind,
                reader.GetFieldValue<DateTimeOffset>(1),
                reader.GetInt16(2),
                reader.GetBoolean(3),
                reader.GetInt64(4),
                reader.GetBoolean(5),
                reader.GetInt32(6));
            now = reader.GetFieldValue<DateTimeOffset>(7);
        }

        int usedToday;
        await using (var today = command(
            "SELECT count(*)::integer FROM game.giftcode_redemption AS r WHERE r.campaign_id = $1 AND r.redeemed_at >= $2"))
        {
            today.Parameters.Add(Bigint(use.Found.CampaignId));
            today.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = calendar.StartOf(calendar.BusinessDayOf(now)) });
            usedToday = (int)(await today.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var local = TimeZoneInfo.ConvertTime(now, calendar.TimeZone);
        var minuteOfDay = (local.Hour * 60) + local.Minute;
        var why = GiftcodeRules.Admit(new GiftcodeCampaignState(status, rules, used, paid, usedToday), code, player, now, minuteOfDay, use.Amount);
        return new Decided(why, rules, name, mails);
    }

    private async Task<bool> TooManyMissesAsync(long playerId, string address, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT (SELECT count(*) FROM game.giftcode_miss AS m WHERE m.player_id = $1 AND m.missed_at > clock_timestamp() - make_interval(mins => $3)),
                   (SELECT count(*) FROM game.giftcode_miss AS m WHERE m.address = $2 AND m.missed_at > clock_timestamp() - make_interval(mins => $3))
            """);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = address });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = GiftcodeWords.MissMinutes });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return reader.GetInt64(0) >= MostMissesPerPlayer || reader.GetInt64(1) >= MostMissesPerAddress;
    }

    // A miss: written, with up to 100 misses older than a day deleted — the table stays small without a job. One sweeper at a time (a try
    // of a transaction's advisory lock; the others only write theirs): two sweeps of the same old rows could deadlock (review 1, finding 5).
    // Its errors are not swallowed: the guard does not open when it cannot count (CLAUDE.md rule 16; the request is answered "busy").
    private async Task<GiftcodeOutcome> MissAsync(long playerId, string address, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            WITH sweeper AS (SELECT pg_try_advisory_xact_lock(hashtextextended('giftcode-miss-sweep', 0)) AS mine),
                 swept AS (
                DELETE FROM game.giftcode_miss
                 WHERE (SELECT s.mine FROM sweeper AS s)
                   AND id IN (SELECT m.id FROM game.giftcode_miss AS m
                               WHERE m.missed_at < clock_timestamp() - make_interval(secs => $3)
                               ORDER BY m.missed_at
                               LIMIT $4))
            INSERT INTO game.giftcode_miss (player_id, address) VALUES ($1, $2)
            """);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = address });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Double, Value = MissesKept.TotalSeconds });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = MissesSweptPerMiss });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return new GiftcodeOutcome.Refused(GiftcodeRefusal.NotFound, null);
    }

    private async Task<Found?> LookUpAsync(string code, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT x.id, x.campaign_id, x.player_id, x.revoked_at IS NOT NULL, c.amount_least, c.amount_most, c.secret
              FROM game.giftcode_code AS x
              JOIN game.giftcode_campaign AS c ON c.id = x.campaign_id
             WHERE x.code = $1
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = code });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new Found(
            reader.GetInt64(0),
            reader.GetInt64(1),
            await NullableAsync<long>(reader, 2, cancellationToken).ConfigureAwait(false),
            reader.GetBoolean(3),
            reader.GetInt64(4),
            reader.GetInt64(5),
            reader.GetFieldValue<byte[]>(6));
    }

    private async Task<GiftcodeOutcome.AlreadyTaken?> ReadUseAsync(long codeId, long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT r.amount, r.redeemed_at FROM game.giftcode_redemption AS r WHERE r.code_id = $1 AND r.player_id = $2");
        command.Parameters.Add(Bigint(codeId));
        command.Parameters.Add(Bigint(playerId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new GiftcodeOutcome.AlreadyTaken(reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1))
            : null;
    }

    // A use the ledger says is applied, as its row tells it (the row is in the same transaction: there is one).
    private async Task<GiftcodeOutcome> ToldAsync(Use use, CancellationToken cancellationToken) =>
        await ReadUseAsync(use.Found.CodeId, use.PlayerId, cancellationToken).ConfigureAwait(false) is { } told ? told : new GiftcodeOutcome.Unknown();

    private async Task<AccountId?> MainAccountOfAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT a.id FROM ledger.account AS a WHERE a.kind = {(short)AccountKind.PlayerMain} AND a.owner_id = $1 AND a.asset = 1");
        command.Parameters.Add(Bigint(playerId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long id ? new AccountId(id) : null;
    }

    // Wake the player's lobbies after the mail's commit: a tiny transaction of its own (NOT the money one), its errors swallowed — the
    // mail is written, and a lobby reads its badge at the next LogIn or bus reconnect.
    private async Task WakeInboxAsync(long playerId, CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await LobbyBadges.TellAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.InboxNotWoken(logger, ex, playerId);
        }
    }

    private static async Task<T?> NullableAsync<T>(NpgsqlDataReader reader, int ordinal, CancellationToken cancellationToken)
        where T : struct =>
        await reader.IsDBNullAsync(ordinal, cancellationToken).ConfigureAwait(false) ? null : reader.GetFieldValue<T>(ordinal);

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    /// <summary>A code as the lookup found it, outside any transaction: what the use's key, intent and amount are made of.</summary>
    private sealed record Found(long CodeId, long CampaignId, long? BoundPlayer, bool Revoked, long AmountLeast, long AmountMost, byte[] Secret);

    private sealed record Use(Found Found, string Code, long PlayerId, long Amount, AccountId Main, AccountId Issuance);

    /// <summary>What the rules say of a use (null: taken), with the campaign's rules, name and whether it mails.</summary>
    private sealed record Decided(GiftcodeRefusal? Why, GiftcodeCampaignRules Rules, string Name, bool Mails);

    private sealed class RefusedException(GiftcodeRefusal why, GiftcodeCampaignRules? rules) : Exception($"Refused: {why}.")
    {
        public GiftcodeRefusal Why { get; } = why;

        public GiftcodeCampaignRules? Rules { get; } = rules;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Giftcode {CodeId} taken by player {PlayerId}: {Amount} (ledger transaction {TransactionId})")]
        public static partial void Taken(ILogger logger, long codeId, long playerId, long amount, long transactionId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Giftcode use {Key}: the key is applied by another intent (ledger transaction {TransactionId}); never compensated")]
        public static partial void Conflict(ILogger logger, string key, long transactionId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Giftcode use {Key}, attempt {Attempt}: the outcome is unknown ({Cause}); sent again under the same key")]
        public static partial void AttemptUnknown(ILogger logger, string key, int attempt, UnknownOutcomeCause cause);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Giftcode use {Key}, attempt {Attempt}: the database is unavailable ({Cause})")]
        public static partial void AttemptUnavailable(ILogger logger, string key, int attempt, string cause);

        [LoggerMessage(Level = LogLevel.Error, Message = "Giftcode use {Key} stopped on an error the ledger's contract does not name: its outcome is unknown")]
        public static partial void Failed(ILogger logger, Exception exception, string key);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The inbox of player {PlayerId} was not woken after a giftcode's mail")]
        public static partial void InboxNotWoken(ILogger logger, Exception exception, long playerId);
    }
}
