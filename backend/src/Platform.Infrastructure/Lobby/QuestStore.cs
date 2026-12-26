using System.Globalization;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Lobby;

/// <summary>Where a quest stands for a player: what the popup's button does (T587/ItemData.ts:80-122).</summary>
public enum QuestStatus
{
    /// <summary>Not done yet: "START" — a "Đi tới" button where the quest names a tile.</summary>
    Started,

    /// <summary>Done, its reward not claimed: "FINISHED" — the "Nhận" button.</summary>
    Finished,

    /// <summary>Its reward paid for the period: "RECEIVED" — the button greyed.</summary>
    Received,
}

/// <summary>One quest of the catalog as a player sees it now (lobby.quest, V775), with the player's progress on it for its period.</summary>
/// <param name="Code">What the client sends back to claim it.</param>
/// <param name="Daily">The day's (counted again from 00:00 Vietnam time), or a standing one (once an account).</param>
/// <param name="LobbyGameId">The tile its "Đi tới" button opens; null: no button.</param>
/// <param name="Progress">What the player has done of it in its period, at most its target; its target once its reward is paid.</param>
public sealed record QuestView(
    string Code, bool Daily, string Title, string Content, long Target, long Reward, string? LobbyGameId, long Progress, QuestStatus Status);

/// <summary>Why a claim paid nothing (and wrote nothing).</summary>
public enum QuestRefusal
{
    /// <summary>No quest of that code and group is in the catalog (or it is off).</summary>
    NoSuchQuest,

    /// <summary>The quest is not done in its period.</summary>
    NotFinished,

    /// <summary>The promotion budget holds less than the reward: the quest stays done, to claim once the budget is filled.</summary>
    BudgetEmpty,
}

/// <summary>What a player's claim of a quest's reward came to.</summary>
public abstract record QuestClaimOutcome
{
    private QuestClaimOutcome()
    {
    }

    /// <summary>Paid now: <see cref="Amount"/> is in the main account, which holds <see cref="BalanceAfter"/> after it.</summary>
    public sealed record Paid(long Amount, long BalanceAfter) : QuestClaimOutcome;

    /// <summary>Paid before, for this period (a claim sent again): nothing paid twice.</summary>
    public sealed record AlreadyPaid(long Amount) : QuestClaimOutcome;

    /// <summary>Not paid, nothing written.</summary>
    public sealed record Refused(QuestRefusal Why) : QuestClaimOutcome;

    /// <summary>
    /// The claim may or may not be paid (an answer of the database that never came, an error the ledger's contract does not name, its key
    /// applied by another intent). Claiming again tells: the key is the player's, the quest's and the period's — never a second payment.
    /// </summary>
    public sealed record Unknown : QuestClaimOutcome;

    /// <summary>Nothing was written (the database out of reach); claiming again is safe.</summary>
    public sealed record Unavailable : QuestClaimOutcome;
}

/// <summary>
/// The generation-B quests of a player (ticket C, C3b; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.8): what it has done of each, and the reward
/// of one it finished — the API's side, as the runtime role.
/// <list type="number">
/// <item>Counting (<see cref="CountAsync"/>, before every list, count and claim): the rounds the player ended since its last read, less an
///   hour (<see cref="LookBack"/>: a round in play then is met again once it has ended), are read from the ledger by the lobby's history
///   reader (<see cref="GameHistory.ReadEndedRoundsAsync"/>) and written to lobby.quest_round, once each (its primary key). A player never read
///   is read from the first business day of the catalog: a standing quest counts from the day the quests came, never before. No money here.</item>
/// <item>Progress: rounds, their stake (what was played of it: a round whose stake came back inside it, Tài Xỉu's balancing, is a round played
///   that staked nothing — the lead, 2026-12-27) or the rounds won (a positive net), of the quest's games, on the business day (Asia/Ho_Chi_Minh, through
///   <see cref="BusinessCalendar"/>) of each round's END for a daily quest, all of them for a standing one.</item>
/// <item>A claim: ONE ledger transaction — a <see cref="TransactionKind.Transfer"/> of the reward from <see cref="AccountKind.PromoBudget"/>
///   into the player's main account, keyed <c>quest:&lt;player&gt;:&lt;code&gt;:&lt;period&gt;</c> (the business day "yyyy-MM-dd" of a daily
///   quest, "once" of a standing one), referenced (<see cref="LedgerReferenceKind.QuestReward"/>, the quest's id). Under the ledger's account
///   locks (by id) the progress is read again, the claim's row written (its primary key is the transition "not paid → paid", CLAUDE.md rule
///   18), the budget's locked balance compared with the reward; a refusal throws and nothing is written. The claim is told paid only after the
///   commit (rule 19); the balance reaches the client by the ledger's outbox (cmd 317), nothing of this store's.</item>
/// </list>
/// Errors (CLAUDE.md §3.3, three kinds): <see cref="LedgerOutcomeUnknownException"/> and <see cref="LedgerUnavailableException"/> are sent again
/// under the SAME key, up to <see cref="MaxAttempts"/> in all; a refusal is "nothing written"; anything else is <see cref="QuestClaimOutcome.Unknown"/>.
/// There is no second key to compensate with.
/// </summary>
public sealed partial class QuestStore(
    NpgsqlDataSource dataSource, PostgresLedger ledger, GameHistory history, BusinessCalendar calendar, TimeProvider time, ILogger<QuestStore> logger)
{
    /// <summary>Attempts of one claim within one request: the first and the ones sent again under its key.</summary>
    public const int MaxAttempts = 3;

    /// <summary>The period of a standing quest's claim: it is paid once an account.</summary>
    public const string Once = "once";

    /// <summary>How far before its last read a player's rounds are read again: a round in play at that read has ended since.</summary>
    public static readonly TimeSpan LookBack = TimeSpan.FromHours(1);

    private static readonly TimeSpan[] Pauses = [TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1)];

    // A quest's progress for the player ($1) in its period: a daily quest's rounds that ended in [$2, $3), a standing one's every round. Rounds
    // (1), their stake (2: what was PLAYED of it — a refund inside the round off, GameHistory's EndedRound.Stake) or the rounds won (3), of its
    // games (NULL: every game), a card table's (reference kinds 3, 9) only when it says so.
    // From ix_quest_round_ended alone. Joined LATERAL to lobby.quest AS q.
    private static readonly string ProgressSql = $"""
        SELECT CASE q.measure
                   WHEN 2 THEN least(coalesce(sum(r.stake), 0), 9007199254740991)::bigint
                   WHEN 3 THEN count(*) FILTER (WHERE r.net > 0)
                   ELSE count(*) END AS progress
          FROM lobby.quest_round AS r
         WHERE r.player_id = $1
           AND (NOT q.daily OR (r.ended_at >= $2 AND r.ended_at < $3))
           AND (q.games IS NULL OR r.game_id = ANY (q.games))
           AND (q.card_tables OR r.reference_kind NOT IN ({LedgerReferenceKind.TableRound}, {LedgerReferenceKind.TableStackRound}))
        """;

    /// <summary>The ledger key of a player's claim of a quest for a period.</summary>
    public static IdempotencyKey KeyOf(long playerId, string code, string period) =>
        IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"quest:{playerId}:{code}:{period}"));

    /// <summary>The ledger intent of a claim: every value it writes that is known before it.</summary>
    public static string IntentOf(long playerId, string code, string period, long reward) =>
        string.Create(CultureInfo.InvariantCulture, $"quest|{playerId}|{code}|{period}|{reward}");

    /// <summary>The period of a claim made at a business day: the day of a daily quest, <see cref="Once"/> of a standing one.</summary>
    public static string PeriodOf(bool daily, DateOnly businessDay) =>
        daily ? businessDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : Once;

    /// <summary>The quests in the catalog's order — the day's first —, each with the player's progress now, its rounds counted first.</summary>
    public async Task<IReadOnlyList<QuestView>> BoardAsync(long playerId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await CountAsync(playerId, now, cancellationToken).ConfigureAwait(false);

        var day = calendar.BusinessDayOf(now);
        var quests = new List<QuestView>();
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT q.code, q.daily, q.title, q.content, q.target, q.reward, q.lobby_game_id, c.amount IS NOT NULL, coalesce(p.progress, 0)
              FROM lobby.quest AS q
              LEFT JOIN lobby.quest_claim AS c
                ON c.player_id = $1 AND c.quest_id = q.id AND c.period = CASE WHEN q.daily THEN $4 ELSE '{Once}' END
              -- A quest paid for its period is no longer counted.
              LEFT JOIN LATERAL ({ProgressSql}
                   AND c.player_id IS NULL) AS p ON true
             WHERE q.enabled
             ORDER BY q.daily DESC, q.position, q.id
            """);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Instant(calendar.StartOf(day)));
        command.Parameters.Add(Instant(calendar.StartOf(day.AddDays(1))));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = PeriodOf(daily: true, day) });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var target = reader.GetInt64(4);
            var claimed = reader.GetBoolean(7);
            var progress = claimed ? target : Math.Min(reader.GetInt64(8), target);
            quests.Add(new QuestView(
                reader.GetString(0),
                reader.GetBoolean(1),
                reader.GetString(2),
                reader.GetString(3),
                target,
                reader.GetInt64(5),
                await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(6),
                progress,
                claimed ? QuestStatus.Received : progress >= target ? QuestStatus.Finished : QuestStatus.Started));
        }

        return quests;
    }

    /// <summary>
    /// The player claims the reward of the quest <paramref name="code"/> of the group <paramref name="type"/> ("daily" or "normal", as the list
    /// sent them): see the class.
    /// </summary>
    /// <exception cref="OperationCanceledException">
    /// The caller's cancellation: nobody is left to answer. It says nothing of the key — whatever was done is told when the quest is claimed
    /// again (the same key); nothing is ever compensated for it.
    /// </exception>
    public async Task<QuestClaimOutcome> ClaimAsync(long playerId, string? code, string? type, CancellationToken cancellationToken)
    {
        if (await QuestOfAsync(code, type, cancellationToken).ConfigureAwait(false) is not { } quest)
        {
            return new QuestClaimOutcome.Refused(QuestRefusal.NoSuchQuest);
        }

        var now = time.GetUtcNow();
        var day = calendar.BusinessDayOf(now);
        var claim = new Claim(quest, playerId, PeriodOf(quest.Daily, day), calendar.StartOf(day), calendar.StartOf(day.AddDays(1)));
        await CountAsync(playerId, now, cancellationToken).ConfigureAwait(false);

        // The same decision first, outside any transaction: a quest not done is told so without claiming its key or locking the budget,
        // which every claim queues on. Advisory only: it is decided again under the locks, and nothing is ever paid on this read.
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await ProgressAsync(sql => new NpgsqlCommand(sql, connection), claim, cancellationToken).ConfigureAwait(false) < quest.Target)
            {
                return new QuestClaimOutcome.Refused(QuestRefusal.NotFinished);
            }
        }

        var main = await MainAccountOfAsync(playerId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Player {playerId} has no main account.");
        var budget = await ledger.EnsureAccountAsync(AccountKind.PromoBudget, null, cancellationToken).ConfigureAwait(false);
        return await PostAsync(claim, main, budget, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The player's rounds counted up to <paramref name="now"/>: those it ended since its last read (less <see cref="LookBack"/>) that are not
    /// counted yet, written once each, and its read's mark moved on.
    /// </summary>
    public async Task CountAsync(long playerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var rounds = await ReadNewRoundsAsync(playerId, cancellationToken).ConfigureAwait(false);
        await RecordAsync(playerId, rounds, now, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The rounds the player ended since its last read, less <see cref="LookBack"/>, that are not counted yet; nothing written.</summary>
    internal async Task<IReadOnlyList<EndedRound>> ReadNewRoundsAsync(long playerId, CancellationToken cancellationToken)
    {
        DateTimeOffset since;
        await using (var mark = dataSource.CreateCommand(
            "SELECT (SELECT s.scanned_to FROM lobby.quest_scan AS s WHERE s.player_id = $1), (SELECT min(q.created_at) FROM lobby.quest AS q)"))
        {
            mark.Parameters.Add(Bigint(playerId));
            await using var reader = await mark.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The quests' read mark answered no row.");
            }

            if (!await reader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false))
            {
                since = reader.GetFieldValue<DateTimeOffset>(0) - LookBack;
            }
            else
            {
                // Never read: from the first business day of the catalog — a standing quest counts from the day the quests came (the lead,
                // C3b Q4), never before. No catalog: nothing counts anything, and today is as good a start as any.
                var came = await reader.IsDBNullAsync(1, cancellationToken).ConfigureAwait(false) ? time.GetUtcNow() : reader.GetFieldValue<DateTimeOffset>(1);
                since = calendar.StartOf(calendar.BusinessDayOf(came));
            }
        }

        // The rounds counted already that the read could meet: a round met ended at or after its last movement, which is at or after since.
        var known = new HashSet<(short Kind, long Id)>();
        await using (var counted = dataSource.CreateCommand(
            "SELECT r.reference_kind, r.round_id FROM lobby.quest_round AS r WHERE r.player_id = $1 AND r.ended_at >= $2"))
        {
            counted.Parameters.Add(Bigint(playerId));
            counted.Parameters.Add(Instant(since));
            await using var reader = await counted.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                known.Add((reader.GetInt16(0), reader.GetInt64(1)));
            }
        }

        return await history.ReadEndedRoundsAsync(playerId, since, known, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <paramref name="rounds"/> counted — each once, whoever else counted it meanwhile (the primary key) — and the player's read mark moved
    /// to <paramref name="scannedTo"/>, never back: one transaction, at read committed (two reads of one player at once both write).
    /// </summary>
    internal async Task RecordAsync(long playerId, IReadOnlyList<EndedRound> rounds, DateTimeOffset scannedTo, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            WITH counted AS (
                INSERT INTO lobby.quest_round (player_id, reference_kind, round_id, game_id, ended_at, stake, net)
                SELECT $1, r.kind, r.id, r.game, r.ended_at, r.stake, r.net
                  FROM unnest($2::smallint[], $3::bigint[], $4::smallint[], $5::timestamptz[], $6::bigint[], $7::bigint[])
                       AS r(kind, id, game, ended_at, stake, net)
                ON CONFLICT DO NOTHING)
            INSERT INTO lobby.quest_scan AS s (player_id, scanned_to) VALUES ($1, $8)
            ON CONFLICT (player_id) DO UPDATE SET scanned_to = greatest(s.scanned_to, excluded.scanned_to)
            """);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = rounds.Select(r => r.Kind).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds.Select(r => r.Id).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = rounds.Select(r => r.Game).ToArray() });
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz,
            Value = rounds.Select(r => r.EndedAt.ToUniversalTime()).ToArray(),
        });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds.Select(r => r.Stake).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds.Select(r => r.Net).ToArray() });
        command.Parameters.Add(Instant(scannedTo));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<QuestClaimOutcome> PostAsync(Claim claim, AccountId main, AccountId budget, CancellationToken cancellationToken)
    {
        var quest = claim.Quest;
        var key = KeyOf(claim.PlayerId, quest.Code, claim.Period);
        // This call's own attempt may have committed (a COMMIT without an answer): a replay then is this claim, just paid.
        var ownMayHaveCommitted = false;
        // Any attempt's outcome unknown (this one's, or another attempt holding the key): when none comes through, not "busy" but unknown.
        var unknownSeen = false;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var posted = await ledger.PostWithinLockedAsync(
                        key,
                        TransactionKind.Transfer,
                        new LedgerReference(LedgerReferenceKind.QuestReward, quest.Id),
                        IntentOf(claim.PlayerId, quest.Code, claim.Period, quest.Reward),
                        [budget, main],
                        async (context, balances, inner) =>
                        {
                            await WriteClaimAsync(context, claim, inner).ConfigureAwait(false);
                            if (balances[budget] < quest.Reward)
                            {
                                throw new RefusedException(QuestRefusal.BudgetEmpty);
                            }

                            return (IEnumerable<Posting>)[new Posting(budget, -quest.Reward), new Posting(main, quest.Reward)];
                        },
                        cancellationToken)
                    .ConfigureAwait(false);

                if (posted.Status == PostingStatus.Applied || ownMayHaveCommitted)
                {
                    Log.Paid(logger, quest.Code, claim.PlayerId, claim.Period, quest.Reward, posted.TransactionId, posted.Status == PostingStatus.AlreadyApplied);
                    return new QuestClaimOutcome.Paid(quest.Reward, posted.Entries.Single(entry => entry.Account == main).BalanceAfter);
                }

                return new QuestClaimOutcome.AlreadyPaid(quest.Reward);
            }
            catch (RefusedException refused)
            {
                // Final whatever an earlier attempt did: the key's claim waits for any attempt holding it, so a refusal here means no attempt
                // applied it.
                return new QuestClaimOutcome.Refused(refused.Why);
            }
            catch (IdempotencyConflictException conflict)
            {
                // The key applied by another intent: the quest's reward changed since it was paid. Never compensated.
                Log.Conflict(logger, key.Value, conflict.AppliedTransactionId);
                return new QuestClaimOutcome.Unknown();
            }
            catch (InsufficientFundsException overdrawn)
            {
                // Nothing applied: the budget's own floor (V002) refused what the check under the lock let through. Never so while that check
                // reads the locked balance — said loudly, never told as the budget's words.
                Log.Overdrawn(logger, overdrawn, key.Value);
                return new QuestClaimOutcome.Unavailable();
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
                // The caller is gone: nobody to answer. Whatever was done is told when the quest is claimed again.
                throw;
            }
            catch (Exception failure)
            {
                // No name in the ledger's contract: this call stopped — nothing is said of the key (CLAUDE.md §3.3).
                Log.Failed(logger, failure, key.Value);
                return new QuestClaimOutcome.Unknown();
            }

            if (attempt == MaxAttempts)
            {
                return unknownSeen ? new QuestClaimOutcome.Unknown() : new QuestClaimOutcome.Unavailable();
            }

            await Task.Delay(Pauses[attempt - 1], time, cancellationToken).ConfigureAwait(false);
        }
    }

    // The claim's row, in its ledger transaction, after the ledger locked the budget and the main account: the progress read again (not done:
    // a refusal, nothing written), then the row whose primary key is the transition to paid.
    private static async Task WriteClaimAsync(LedgerTransactionContext context, Claim claim, CancellationToken cancellationToken)
    {
        if (await ProgressAsync(context.CreateCommand, claim, cancellationToken).ConfigureAwait(false) < claim.Quest.Target)
        {
            throw new RefusedException(QuestRefusal.NotFinished);
        }

        await using var write = context.CreateCommand(
            "INSERT INTO lobby.quest_claim (player_id, quest_id, daily, period, amount) VALUES ($1, $2, $3, $4, $5)");
        write.Parameters.Add(Bigint(claim.PlayerId));
        write.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = claim.Quest.Id });
        write.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = claim.Quest.Daily });
        write.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = claim.Period });
        write.Parameters.Add(Bigint(claim.Quest.Reward));
        await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    // The player's progress on the claim's quest for its period.
    private static async Task<long> ProgressAsync(Func<string, NpgsqlCommand> command, Claim claim, CancellationToken cancellationToken)
    {
        await using var read = command($"SELECT p.progress FROM lobby.quest AS q CROSS JOIN LATERAL ({ProgressSql}) AS p WHERE q.id = $4");
        read.Parameters.Add(Bigint(claim.PlayerId));
        read.Parameters.Add(Instant(claim.DayStarts));
        read.Parameters.Add(Instant(claim.DayEnds));
        read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = claim.Quest.Id });
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long progress
            ? progress
            : throw new InvalidOperationException($"Quest {claim.Quest.Code} is gone from the catalog.");
    }

    // A quest of the catalog that is on, by its code and its group as the list sent them ("daily", "normal").
    private async Task<Quest?> QuestOfAsync(string? code, string? type, CancellationToken cancellationToken)
    {
        bool? daily = type switch
        {
            "daily" => true,
            "normal" => false,
            _ => null,
        };
        if (string.IsNullOrEmpty(code) || daily is null)
        {
            return null;
        }

        await using var command = dataSource.CreateCommand(
            "SELECT q.id, q.code, q.reward, q.target FROM lobby.quest AS q WHERE q.code = $1 AND q.daily = $2 AND q.enabled");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = code });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = daily.Value });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new Quest(reader.GetInt16(0), reader.GetString(1), daily.Value, reader.GetInt64(2), reader.GetInt64(3))
            : null;
    }

    private async Task<AccountId?> MainAccountOfAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT a.id FROM ledger.account AS a WHERE a.kind = {(short)AccountKind.PlayerMain} AND a.owner_id = $1 AND a.asset = 1");
        command.Parameters.Add(Bigint(playerId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long id ? new AccountId(id) : null;
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Instant(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value.ToUniversalTime() };

    private sealed record Quest(short Id, string Code, bool Daily, long Reward, long Target);

    /// <summary>A claim of a quest by a player for a period: the business day's bounds count a daily quest's rounds.</summary>
    private sealed record Claim(Quest Quest, long PlayerId, string Period, DateTimeOffset DayStarts, DateTimeOffset DayEnds);

    /// <summary>Thrown by the work to refuse under the lock: rolls the transaction back, the key unused.</summary>
    private sealed class RefusedException(QuestRefusal why) : Exception($"Refused: {why}.")
    {
        public QuestRefusal Why { get; } = why;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Quest {Code} of {Period} paid to player {PlayerId}: {Amount} (ledger transaction {TransactionId}, replayed {Replayed})")]
        public static partial void Paid(ILogger logger, string code, long playerId, string period, long amount, long transactionId, bool replayed);

        [LoggerMessage(Level = LogLevel.Error, Message = "Quest claim {Key}: the key is applied by another intent (ledger transaction {TransactionId}); never compensated")]
        public static partial void Conflict(ILogger logger, string key, long transactionId);

        [LoggerMessage(Level = LogLevel.Error, Message = "Quest claim {Key}: the promotion budget's floor refused what the check under the lock let through; nothing was applied")]
        public static partial void Overdrawn(ILogger logger, Exception exception, string key);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Quest claim {Key}, attempt {Attempt}: the outcome is unknown ({Cause}); sent again under the same key")]
        public static partial void AttemptUnknown(ILogger logger, string key, int attempt, UnknownOutcomeCause cause);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Quest claim {Key}, attempt {Attempt}: the database is unavailable ({Cause})")]
        public static partial void AttemptUnavailable(ILogger logger, string key, int attempt, string cause);

        [LoggerMessage(Level = LogLevel.Error, Message = "Quest claim {Key} stopped on an error the ledger's contract does not name: its outcome is unknown")]
        public static partial void Failed(ILogger logger, Exception exception, string key);
    }
}
