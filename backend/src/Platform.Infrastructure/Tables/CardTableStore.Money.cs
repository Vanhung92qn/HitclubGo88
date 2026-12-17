using System.Buffers;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Tables;

// The money of a round (docs/THIET-KE-P6.md §5.6): the hold, the settlement, the void — one ledger transaction each,
// with the round's rows written in it — and the quarantine, which moves no coin.
public sealed partial class CardTableStore
{
    /// <summary>
    /// Round ids one draw gives at most: the increment of <c>game.card_round_id</c> (V013). <c>nextval</c> reserves a
    /// whole block for its caller alone; ids drawn one by one by several hosts would interleave, and a block would not
    /// be "the first and the count − 1 after it".
    /// </summary>
    public const int MostRoundIdsAtOnce = 64;

    /// <summary>
    /// How many accounts the rake of card rounds is booked on before the worker collects it into the house's one row
    /// (<see cref="AccountKind.HouseRakePending"/>; V013 opens them). Sixteen: at 200 settlements a second one account
    /// takes twelve or thirteen of them (measurement M1, docs/soat/p6/m1-quyet-toan.md).
    /// </summary>
    public const int RakeShards = 16;

    /// <summary>The owner of the pending account a round's settlement books its rake on: fixed by the round's id, for good.</summary>
    public static long RakeShardOf(long roundId) => roundId % RakeShards;

    public Task<StoreAnswer<RoundIdBlock>> DrawRoundIdsAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, MostRoundIdsAtOnce);
        return AskAsync(
            "SELECT nextval('game.card_round_id')",
            Quick,
            _ => { },
            async (reader, token) => await reader.ReadAsync(token).ConfigureAwait(false)
                ? new RoundIdBlock(reader.GetInt64(0), count)
                : throw new InvalidOperationException("The sequence of round ids returned no value."),
            cancellationToken);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The hold
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// TEST-ONLY seam, as <see cref="PostgresLedger.FaultInjector"/>: awaited between the rollback of a hold that was
    /// refused and the record of its refusal — the one window in which another attempt of the same round id can still
    /// commit a hold. Never set in production.
    /// </summary>
    internal Func<long, CancellationToken, Task>? BeforeARefusalIsRemembered { get; set; }

    public async Task<MoneyOutcome<HeldRound, HoldRefusal>> HoldAsync(HoldRequest request, CancellationToken cancellationToken)
    {
        // What the contract says throws: an argument that cannot be.
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Host);
        ArgumentNullException.ThrowIfNull(request.Parameters);
        if (request.Seats.IsDefault || request.Hold <= 0 || request.Hold < request.Stake || request.Seats.Length < 2
            || request.Seats.Any(seat => seat.Seat is < 0 or >= MostSeats)
            || request.Seats.Select(seat => seat.Seat).Distinct().Count() != request.Seats.Length
            || request.Seats.Select(seat => seat.PlayerId).Distinct().Count() != request.Seats.Length
            || !Enum.IsDefined(request.Model))
        {
            throw new ArgumentException("A hold of nothing, of one seat, of a place no table has, of a seat or a player twice, or under no money model.", nameof(request));
        }

        return await WithinBudgetAsync<HeldRound, HoldRefusal>(
                budget => request.Model == CardMoneyModel.TableStack ? HoldStackWithinAsync(request, budget) : HoldWithinAsync(request, budget),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<MoneyOutcome<HeldRound, HoldRefusal>> HoldWithinAsync(HoldRequest request, CancellationToken cancellationToken)
    {
        var accounts = await HoldAccountsAsync([.. request.Seats.Select(seat => seat.PlayerId)], cancellationToken).ConfigureAwait(false);
        var toLock = accounts.Values.SelectMany(pair => new[] { pair.Main, pair.Stack }).ToList();
        var key = HoldKey(request.RoundId);
        var intent = HoldIntent(request);

        // The application's clock, as every path of the live-login predicate (LoginStateSql): read once, the same at every lap.
        var now = time.GetUtcNow();
        for (var lap = 0; ; lap++)
        {
            try
            {
                var (posted, outcome) = await PostAsync<HeldRound, HoldRefusal>(() => ledger.PostWithinLockedAsync(
                        key,
                        TransactionKind.TableHold,
                        ReferenceOf(request.RoundId),
                        intent,
                        toLock,
                        (context, balances, token) => HoldWorkAsync(context, balances, request, accounts, now, token),
                        cancellationToken))
                    .ConfigureAwait(false);
                if (posted is null)
                {
                    return outcome!;
                }

                // Applied by this call, or by an earlier attempt: the same value on both paths — each seat's main balance
                // and table stack as the hold's own entries left them, read from what the transaction wrote.
                return new MoneyOutcome<HeldRound, HoldRefusal>.Applied(
                    new HeldRound(FundsAfter(request.RoundId, request.Seats.Select(seat => (seat.Seat, seat.PlayerId, accounts[seat.PlayerId].Main, accounts[seat.PlayerId].Stack)), posted)),
                    posted.Status == PostingStatus.AlreadyApplied,
                    posted.TransactionId);
            }
            catch (HoldRefusedException refused)
            {
                if (refused.Remembered)
                {
                    return new MoneyOutcome<HeldRound, HoldRefusal>.Refused(refused.Why);
                }

                // A REFUSAL IS REMEMBERED FOR ITS KEY, and answered only once it is: the transaction that examined the
                // hold has rolled back (the ledger takes no transaction without entries), so the refusal is committed
                // here, under the round's id — where the hold's own transaction looks first, and where a hold and a
                // refusal of one id exclude each other on the primary key.
                if (BeforeARefusalIsRemembered is { } injected)
                {
                    await injected(request.RoundId, cancellationToken).ConfigureAwait(false);
                }

                if (await RememberRefusalAsync(request.RoundId, refused.Why, intent: null, cancellationToken).ConfigureAwait(false) is { Refusal: { } answered })
                {
                    return new MoneyOutcome<HeldRound, HoldRefusal>.Refused(answered);
                }

                // The id's hold was APPLIED between this attempt's rollback and its refusal — by another attempt of the
                // key, whose reason to refuse had gone. Nothing is refused then: the key is asked again, and answers
                // what it holds.
                if (lap > 0)
                {
                    return new MoneyOutcome<HeldRound, HoldRefusal>.Unknown(UnknownOutcomeCause.KeyAppliedByAnotherAttempt);
                }
            }
        }
    }

    /// <summary>
    /// The hold's statements, on the ledger's open transaction, AFTER the key was claimed and every seat's main account
    /// and table stack were locked: the round id's answer is claimed, the table is latched, everything is checked in the
    /// contract's order, and only then are the round and its seats written. A refusal throws: everything rolls back.
    /// </summary>
    private static async Task<IEnumerable<Posting>> HoldWorkAsync(
        LedgerTransactionContext context,
        IReadOnlyDictionary<AccountId, long> balances,
        HoldRequest request,
        Dictionary<long, SeatAccounts> accounts,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var claimed = false;
        var answeredBefore = false;
        string? remembered = null;
        var gameOpen = false;
        var tableOpen = false;
        var found = new Dictionary<int, (bool Seated, bool LoginLive, bool MayPlay)>(request.Seats.Length);
        await using (var check = context.CreateCommand(HoldCheckSql))
        {
            check.CommandTimeout = Seconds(MoneyStatement);
            check.Parameters.Add(Bigint(request.RoundId));
            check.Parameters.Add(Smallint(request.GameId));
            check.Parameters.Add(Bigint(request.TableId));
            AddClaim(check.Parameters, request.Host);
            check.Parameters.Add(Smallints(request.Seats.Select(seat => seat.Seat)));
            check.Parameters.Add(Bigints(request.Seats.Select(seat => seat.PlayerId)));
            check.Parameters.Add(Bigints(request.Seats.Select(seat => seat.LoginId)));
            check.Parameters.Add(Timestamp(now));
            check.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
            await using var reader = await check.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                claimed = reader.GetBoolean(0);
                answeredBefore = reader.GetBoolean(1);
                remembered = await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(2);
                gameOpen = reader.GetBoolean(3);
                tableOpen = reader.GetBoolean(4);
                found[reader.GetInt16(5)] = (reader.GetBoolean(6), reader.GetBoolean(7), reader.GetBoolean(8));
            }
        }

        if (found.Count != request.Seats.Length)
        {
            throw new InvalidOperationException($"Round {request.RoundId}: the hold's check answered for {found.Count} seats of {request.Seats.Length}.");
        }

        if (!claimed)
        {
            // The round id has its answer already — and it is not "applied": an applied hold holds the ledger's key, and
            // this transaction has just claimed that key. A refusal, then: whatever this attempt would find, the id is spent.
            if (!answeredBefore)
            {
                // Written by a transaction that committed after this statement began (the claim waited for it).
                remembered = await ReadRememberedAsync(context, request.RoundId, cancellationToken).ConfigureAwait(false);
            }

            throw new HoldRefusedException(
                DecodeRefusal(remembered ?? throw new InvalidOperationException(
                    $"Round id {request.RoundId} is answered 'applied' and the ledger does not hold its key: the two were written apart, or the round was compacted and its key forgotten with it (docs/THIET-KE-P7B.md §3) — either way, nothing is held again.")),
                remembered: true);
        }

        // The contract's order: the game's switch, the table, then every seat — all of them, before any answer.
        if (!gameOpen)
        {
            throw new HoldRefusedException(new HoldRefusal.GameClosed(), remembered: false);
        }

        if (!tableOpen)
        {
            throw new HoldRefusedException(new HoldRefusal.TableNotOpen(), remembered: false);
        }

        var refused = ImmutableArray.CreateBuilder<SeatHoldRefusal>();
        foreach (var seat in request.Seats)
        {
            var (seated, loginLive, mayPlay) = found[seat.Seat];
            var pair = accounts[seat.PlayerId];
            SeatHoldFault? fault = !seated ? SeatHoldFault.NoOpenSeat
                : !loginLive ? SeatHoldFault.LoginNotLive
                : balances[pair.Stack] != 0 ? SeatHoldFault.StrandedStack
                : !mayPlay ? SeatHoldFault.GameBanned
                : balances[pair.Main] < request.Hold ? SeatHoldFault.CannotCover
                : null;
            if (fault is { } why)
            {
                refused.Add(new SeatHoldRefusal(seat.Seat, why));
            }
        }

        if (refused.Count > 0)
        {
            // The main balance of EVERY seat as this transaction's lock found it: what the table shows from now on.
            throw new HoldRefusedException(
                new HoldRefusal.Seats(
                    refused.ToImmutable(),
                    [.. request.Seats.Select(seat => new SeatFunds(seat.Seat, seat.PlayerId, balances[accounts[seat.PlayerId].Main], balances[accounts[seat.PlayerId].Stack]))]),
                remembered: false);
        }

        await using (var insert = context.CreateCommand(HoldInsertSql))
        {
            insert.CommandTimeout = Seconds(MoneyStatement);
            insert.Parameters.Add(Bigint(request.RoundId));
            insert.Parameters.Add(Bigint(request.TableId));
            insert.Parameters.Add(Smallint(request.GameId));
            insert.Parameters.Add(Smallint(request.Host.Slot));
            insert.Parameters.Add(Bigint(request.Host.Epoch));
            insert.Parameters.Add(Bigint(request.Stake));
            insert.Parameters.Add(Bigint(request.Hold));
            insert.Parameters.Add(Smallint(request.Seats.Length));
            insert.Parameters.Add(Integer(request.RakeBasisPoints));
            insert.Parameters.Add(Integer(request.RulesVersion));
            insert.Parameters.Add(Json(request.Parameters));
            insert.Parameters.Add(Smallints(request.Seats.Select(seat => seat.Seat)));
            insert.Parameters.Add(Bigints(request.Seats.Select(seat => seat.PlayerId)));
            insert.Parameters.Add(Bigints(request.Seats.Select(seat => seat.LoginId)));
            var written = await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (written != request.Seats.Length)
            {
                throw new InvalidOperationException($"Round {request.RoundId}: {written} seat rows written for {request.Seats.Length} seats.");
            }
        }

        return request.Seats.SelectMany(seat => new[]
        {
            new Posting(accounts[seat.PlayerId].Main, -request.Hold),
            new Posting(accounts[seat.PlayerId].Stack, request.Hold),
        });
    }

    // $1 round · $2 game · $3 table · $4 slot · $5 epoch · $6 incarnation · $7 seats · $8 players · $9 logins · $10 now · $11 idle since.
    // ONE statement, one row a seat:
    //   * the round id's ANSWER is claimed (game.card_hold_answer): nothing is claimed when the id is answered already;
    //   * the table's row is read FOR SHARE — the structural latch (docs/THIET-KE-P6.md §5.16): whoever closes the table
    //     waits for this hold, and every hold after the close finds the table closed;
    //   * the game's switch is read HERE, in the hold's transaction, by the one condition every game uses;
    //   * and each seat's player's ban from the game (part B2 §4.3): the one condition the hosts' gates read too.
    private static readonly string HoldCheckSql = $"""
        WITH claimed AS (
            INSERT INTO game.card_hold_answer (round_id, applied) VALUES ($1, true)
            ON CONFLICT (round_id) DO NOTHING
            RETURNING round_id
        ), latched AS MATERIALIZED (
            SELECT t.status, t.host_slot, t.host_epoch
              FROM game.card_table AS t
             WHERE t.id = $3
               FOR SHARE
        )
        SELECT EXISTS (SELECT 1 FROM claimed),
               EXISTS (SELECT 1 FROM game.card_hold_answer AS a WHERE a.round_id = $1),
               (SELECT a.refusal::text FROM game.card_hold_answer AS a WHERE a.round_id = $1),
               {GameSwitchStore.IsOpen("$2")},
               EXISTS (SELECT 1 FROM latched AS t WHERE t.status = 1 AND t.host_slot = $4 AND t.host_epoch = $5) AND {Fence("$4", "$5", "$6")},
               v.seat,
               EXISTS (SELECT 1 FROM game.card_seat AS s
                        WHERE s.table_id = $3 AND s.seat = v.seat AND s.player_id = v.player_id AND s.left_at IS NULL),
               live.id IS NOT NULL,
               {PlayerRestrictionSql.MayPlay("v.player_id", "$2")}
          FROM unnest($7::smallint[], $8::bigint[], $9::bigint[]) AS v(seat, player_id, login_id)
          LEFT JOIN LATERAL (SELECT l.id
                               FROM identity.login AS l
                               JOIN identity.player AS p ON p.id = l.player_id
                              WHERE l.id = v.login_id AND l.player_id = v.player_id
                                AND {LoginStateSql.IsLive("$10", "$11")}) AS live ON true
        """;

    // $1 round · $2 table · $3 game · $4 slot · $5 epoch · $6 stake · $7 hold · $8 seats dealt · $9 rate · $10 rules ·
    // $11 parameters · $12 seats · $13 players · $14 logins. The round and its seats in one statement; each seat's address
    // and device are copied from its login now — the login's row is deleted later.
    private const string HoldInsertSql = """
        WITH round AS (
            INSERT INTO game.card_round (id, table_id, game_id, host_slot, host_epoch, stake, hold, dealt, rake_bp, rules_version, parameters)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)
            RETURNING id
        )
        INSERT INTO game.card_round_seat (round_id, seat, player_id, login_id, login_ip, device_id, hold)
        SELECT round.id, v.seat, v.player_id, v.login_id, l.ip, l.device_id, $7
          FROM round
         CROSS JOIN unnest($12::smallint[], $13::bigint[], $14::bigint[]) AS v(seat, player_id, login_id)
          LEFT JOIN identity.login AS l ON l.id = v.login_id
        """;

    private static async Task<string?> ReadRememberedAsync(LedgerTransactionContext context, long roundId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand("SELECT a.refusal::text FROM game.card_hold_answer AS a WHERE a.round_id = $1");
        command.CommandTimeout = Seconds(MoneyStatement);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    /// <summary>
    /// Commits a refusal under its round id — a transaction of its own, one statement — with the SHA-256 of what a
    /// table-stack deal stated (<paramref name="intent"/>; a hold of the other model keeps none). Answers the refusal the id
    /// is answered with (this one, or the one an earlier attempt wrote first: every attempt answers THAT one); none when
    /// the id is answered "applied" (a hold of the key committed meanwhile, and nothing is refused); and, for a deal, a
    /// conflict when the id is answered for another intent — never that answer for this deal (CLAUDE.md rule 3).
    /// </summary>
    private async Task<(HoldRefusal? Refusal, bool Conflicting)> RememberRefusalAsync(long roundId, HoldRefusal why, byte[]? intent, CancellationToken cancellationToken)
    {
        await using (var write = dataSource.CreateCommand(
            """
            INSERT INTO game.card_hold_answer (round_id, applied, refusal, intent) VALUES ($1, false, $2, $3)
            ON CONFLICT (round_id) DO NOTHING
            """,
            Quick))
        {
            write.Parameters.Add(Bigint(roundId));
            write.Parameters.Add(Json(EncodeRefusal(why)));
            write.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bytea, Value = (object?)intent ?? DBNull.Value });
            if (await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1)
            {
                return (why, false);
            }
        }

        // The id was answered first by somebody else, who has committed (ON CONFLICT waited for it): a new statement sees it.
        await using var read = dataSource.CreateCommand("SELECT a.applied, a.refusal::text, a.intent FROM game.card_hold_answer AS a WHERE a.round_id = $1", Quick);
        read.Parameters.Add(Bigint(roundId));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Round id {roundId} conflicted with an answer that is not there.");
        }

        if (reader.GetBoolean(0))
        {
            return (null, false);
        }

        var stored = await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false) ? null : (byte[])reader.GetValue(2);
        return intent is not null && (stored is null || !stored.AsSpan().SequenceEqual(intent))
            ? (null, true)
            : (DecodeRefusal(reader.GetString(1)), false);
    }

    /// <summary>
    /// The main account and the table stack of each player of a hold, in one read. A table stack that is missing is
    /// opened (with 0, idempotent): a seat that was never seated through this store is refused for its seat row, not
    /// for an account. A player without a main account is a broken invariant: sign-up opens it with the player.
    /// </summary>
    private async Task<Dictionary<long, SeatAccounts>> HoldAccountsAsync(long[] players, CancellationToken cancellationToken)
    {
        var mains = new Dictionary<long, AccountId>(players.Length);
        var stacks = new Dictionary<long, AccountId>(players.Length);
        await using (var command = dataSource.CreateCommand(
            $"""
            SELECT a.owner_id, a.kind, a.id
              FROM ledger.account AS a
             WHERE a.kind IN ({(short)AccountKind.PlayerMain}, {(short)AccountKind.PlayerTableStack}) AND a.owner_id = ANY($1) AND a.asset = 1
            """,
            Read))
        {
            command.Parameters.Add(Bigints(players));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                (reader.GetInt16(1) == (short)AccountKind.PlayerMain ? mains : stacks)[reader.GetInt64(0)] = new AccountId(reader.GetInt64(2));
            }
        }

        if (mains.Count != players.Length)
        {
            throw new InvalidOperationException($"Players without a main account: {string.Join(", ", players.Where(player => !mains.ContainsKey(player)))}.");
        }

        foreach (var player in players.Where(player => !stacks.ContainsKey(player)))
        {
            stacks[player] = await ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, player, cancellationToken).ConfigureAwait(false);
        }

        return players.ToDictionary(player => player, player => new SeatAccounts(mains[player], stacks[player]));
    }

    /// <summary>Everything a hold states — all of it its intent: the same round id with one value different is a conflict.</summary>
    private static string HoldIntent(HoldRequest request)
    {
        var text = new StringBuilder("card hold ").Append(CultureInfo.InvariantCulture, $"{request.RoundId}");
        text.Append(CultureInfo.InvariantCulture, $"|host {request.Host.Slot}:{request.Host.Epoch}:{request.Host.Incarnation:N}");
        text.Append(CultureInfo.InvariantCulture, $"|table {request.TableId}|game {request.GameId}|stake {request.Stake}|hold {request.Hold}");
        text.Append(CultureInfo.InvariantCulture, $"|rate {request.RakeBasisPoints}|rules {request.RulesVersion}|seats");
        foreach (var seat in request.Seats)
        {
            text.Append(CultureInfo.InvariantCulture, $" {seat.Seat}:{seat.PlayerId}:{seat.LoginId}");
        }

        // The table stack's deal says so (the hold's text is unchanged: a key of the hold model keeps its intent).
        if (request.Model == CardMoneyModel.TableStack)
        {
            text.Append("|table stack");
        }

        // Last, and whole: nothing in the parameters' text can be taken for another field.
        return text.Append("|parameters ").Append(request.Parameters).ToString();
    }

    private static string EncodeRefusal(HoldRefusal why)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            switch (why)
            {
                case HoldRefusal.GameClosed:
                    json.WriteString("kind", "game_closed");
                    break;
                case HoldRefusal.TableNotOpen:
                    json.WriteString("kind", "table_not_open");
                    break;
                case HoldRefusal.Seats seats:
                    json.WriteString("kind", "seats");
                    json.WriteStartArray("refused");
                    foreach (var refused in seats.Refused)
                    {
                        json.WriteStartObject();
                        json.WriteNumber("seat", refused.Seat);
                        json.WriteNumber("fault", (int)refused.Fault);
                        json.WriteEndObject();
                    }

                    json.WriteEndArray();
                    json.WriteStartArray("funds");
                    foreach (var fund in seats.Funds)
                    {
                        json.WriteStartObject();
                        json.WriteNumber("seat", fund.Seat);
                        json.WriteNumber("player", fund.PlayerId);
                        json.WriteNumber("balance", fund.Balance);
                        json.WriteNumber("chips", fund.Chips);
                        json.WriteEndObject();
                    }

                    json.WriteEndArray();
                    break;
                default:
                    throw new InvalidOperationException($"A hold refused as {why.GetType().Name}: a refusal this store cannot remember.");
            }

            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static HoldRefusal DecodeRefusal(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        switch (root.GetProperty("kind").GetString())
        {
            case "game_closed":
                return new HoldRefusal.GameClosed();
            case "table_not_open":
                return new HoldRefusal.TableNotOpen();
            case "seats":
                return new HoldRefusal.Seats(
                    [.. root.GetProperty("refused").EnumerateArray().Select(refused =>
                        new SeatHoldRefusal(refused.GetProperty("seat").GetInt32(), (SeatHoldFault)refused.GetProperty("fault").GetInt32()))],
                    // A refusal remembered before V050 has no "chips": read as 0 — a number to show, never one decided on.
                    [.. root.GetProperty("funds").EnumerateArray().Select(fund => new SeatFunds(
                        fund.GetProperty("seat").GetInt32(),
                        fund.GetProperty("player").GetInt64(),
                        fund.GetProperty("balance").GetInt64(),
                        fund.TryGetProperty("chips", out var chips) ? chips.GetInt64() : 0))]);
            default:
                throw new InvalidOperationException("A remembered refusal of a kind this store does not know.");
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The settlement
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<MoneyOutcome<SettledRound, SettleRefusal>> SettleAsync(SettleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Host);

        // A seat's counts are statistics the caller makes, not money the brake judges (review rs1, L3): counts that cannot
        // be are its bug — thrown, never "invalid", whose rung down is the void of a round that was fairly played.
        foreach (var seat in request.Seats.IsDefault ? [] : request.Seats)
        {
            if (seat.Turns < 0 || seat.MachineTurns < 0 || seat.MachineTurns > seat.Turns)
            {
                throw new ArgumentException(
                    string.Create(CultureInfo.InvariantCulture, $"Seat {seat.Seat} has {seat.Turns} turns of which the machine played {seat.MachineTurns}."),
                    nameof(request));
            }
        }

        return await WithinBudgetAsync<SettledRound, SettleRefusal>(budget => SettleWithinAsync(request, budget), cancellationToken).ConfigureAwait(false);
    }

    private async Task<MoneyOutcome<SettledRound, SettleRefusal>> SettleWithinAsync(SettleRequest request, CancellationToken cancellationToken)
    {
        // Read before, and outside, the transaction: it says which accounts to lock, and what the round was dealt under —
        // facts no statement can change once the round exists (V013's triggers). The transaction's own statement reads
        // them again, and this is compared with that.
        if (await ReadRoundAsync(request.RoundId, cancellationToken).ConfigureAwait(false) is not { } round)
        {
            return new MoneyOutcome<SettledRound, SettleRefusal>.Refused(SettleRefusal.NoSuchRound);
        }

        if (round.Model == CardMoneyModel.TableStack)
        {
            return await SettleStackAsync(request, round, cancellationToken).ConfigureAwait(false);
        }

        // The rake is booked on the pending account the round's id names — one of sixteen, never the house's one row,
        // which every settlement of every table would queue on (measurement M1). It is locked only by a settlement
        // that posts on it, and last: the pending accounts have ids above every player's.
        var toLock = round.Seats.SelectMany(seat => new[] { seat.Main, seat.Stack }).ToList();
        if (request.Rake > 0)
        {
            toLock.Add(round.RakePending);
        }

        // What the house pays into a round comes from its capital, a singleton every house-banked game posts on: locked only by a
        // settlement that posts on it, and last of all — its id is above every other (docs/cong/go88/HOP-DONG-CAO-RUA.md §18.3). A
        // settlement the house pays nothing into neither reads nor locks it.
        AccountId? house = null;
        if (request.HousePaid > 0)
        {
            house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
            toLock.Add(house.Value);
        }

        var (posted, outcome) = await PostAsync<SettledRound, SettleRefusal>(() => ledger.PostWithinLockedAsync(
                SettleKey(request.RoundId),
                TransactionKind.Settle,
                ReferenceOf(request.RoundId),
                SettleIntent(request),
                toLock,
                (context, balances, token) => SettleWorkAsync(context, balances, round, request, house, token),
                cancellationToken))
            .ConfigureAwait(false);
        if (posted is null)
        {
            return outcome!;
        }

        // Applied — by this call or by an earlier attempt: ONE path for both. The rows the settlement wrote are read
        // back after its COMMIT; a failure of this read is "unavailable", and the next attempt, finding the key applied,
        // only reads.
        var seats = await ReadSettledAsync(request.RoundId, cancellationToken).ConfigureAwait(false);
        return new MoneyOutcome<SettledRound, SettleRefusal>.Applied(new SettledRound(seats), posted.Status == PostingStatus.AlreadyApplied, posted.TransactionId);
    }

    private static async Task<IEnumerable<Posting>> SettleWorkAsync(
        LedgerTransactionContext context,
        IReadOnlyDictionary<AccountId, long> balances,
        RoundFacts round,
        SettleRequest request,
        AccountId? house,
        CancellationToken cancellationToken)
    {
        // The most the house may pay into the round — its stake times its game's house_bonus_stakes (V761) — read in the transaction,
        // and only by a settlement that says the house pays something: one that pays nothing reads and writes exactly what it did
        // before the house could pay a round.
        var houseMost = request.HousePaid == 0 ? 0 : await ReadHouseMostAsync(context, request.RoundId, cancellationToken).ConfigureAwait(false);
        if (SettlementBrake(round, request, balances, houseMost) is { } failed)
        {
            // The contract's order: a round that is not this host's to settle is REFUSED, whatever its numbers; only a
            // round that is, and whose numbers do not add up, is invalid. The round's row is locked for the look, so
            // that a quarantine in flight is waited for and then seen.
            var (status, ours) = await ReadRoundStandingAsync(context, request.RoundId, request.Host, locking: true, cancellationToken).ConfigureAwait(false);
            throw SettleRefusalOf(request.RoundId, status, ours) is { } why ? new RefusedException<SettleRefusal>(why) : (Exception)new BrakedException(failed);
        }

        // ONE statement (one round trip while the rake's pending account is locked): the round moves from "playing" under
        // the host's fence, takes its collected, its rake and its record, and every seat takes its result.
        var bySeat = request.Seats.ToDictionary(seat => seat.Seat);
        var written = new List<(int Seat, long PlayerId, long Hold)>(round.Seats.Length);
        (long Hold, int Dealt, int RakeBasisPoints)? moved = null;
        await using (var settle = context.CreateCommand(request.HousePaid == 0 ? SettleSql : HouseSettleSql))
        {
            settle.CommandTimeout = Seconds(MoneyStatement);
            settle.Parameters.Add(Bigint(request.RoundId));
            AddClaim(settle.Parameters, request.Host);
            settle.Parameters.Add(Bigint(request.Collected));
            settle.Parameters.Add(Bigint(request.Rake));
            settle.Parameters.Add(Smallint(request.RecordFormat));
            settle.Parameters.Add(Bytes(request.Record));
            settle.Parameters.Add(Smallints(round.Seats.Select(seat => seat.Seat)));
            settle.Parameters.Add(Bigints(round.Seats.Select(seat => bySeat[seat.Seat].Net)));
            settle.Parameters.Add(Bigints(round.Seats.Select(seat => bySeat[seat.Seat].Rake)));

            // What cmd 252 tells as a seat's balance: computed here, from the balance the lock found — a seat that lost
            // exactly its hold gets no entry on its main account to read it from.
            settle.Parameters.Add(Bigints(round.Seats.Select(seat => checked(balances[seat.Main] + seat.Hold + bySeat[seat.Seat].Net))));
            settle.Parameters.Add(Integers(round.Seats.Select(seat => bySeat[seat.Seat].Turns)));
            settle.Parameters.Add(Integers(round.Seats.Select(seat => bySeat[seat.Seat].MachineTurns)));
            if (request.HousePaid != 0)
            {
                settle.Parameters.Add(Bigint(request.HousePaid));
            }

            await using var reader = await settle.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                moved = (reader.GetInt64(0), reader.GetInt16(1), reader.GetInt32(2));
                if (!await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false))
                {
                    written.Add((reader.GetInt16(3), reader.GetInt64(4), reader.GetInt64(5)));
                }
            }
        }

        if (moved is not { } facts)
        {
            // Not there to be moved: voided or quarantined meanwhile, or the claim no longer holds the round's slot.
            var (status, ours) = await ReadRoundStandingAsync(context, request.RoundId, request.Host, locking: false, cancellationToken).ConfigureAwait(false);
            throw new RefusedException<SettleRefusal>(
                SettleRefusalOf(request.RoundId, status, ours)
                ?? throw new InvalidOperationException($"Round {request.RoundId} is playing under this host's claim, and its settlement moved no row."));
        }

        // What was paid by is what the transaction itself read: the facts read before it are only compared with that.
        if (facts != (round.Hold, round.Dealt, round.RakeBasisPoints)
            || !written.Order().SequenceEqual(round.Seats.Select(seat => (seat.Seat, seat.PlayerId, seat.Hold)).Order()))
        {
            throw new InvalidOperationException($"Round {request.RoundId} is not what was read before its settlement: a round's facts never change.");
        }

        var postings = new List<Posting>((round.Seats.Length * 2) + 1);
        foreach (var seat in round.Seats)
        {
            postings.Add(new Posting(seat.Stack, -seat.Hold));
            postings.Add(new Posting(seat.Main, checked(seat.Hold + bySeat[seat.Seat].Net)));
        }

        if (request.Rake > 0)
        {
            postings.Add(new Posting(round.RakePending, request.Rake));
        }

        if (request.HousePaid > 0)
        {
            postings.Add(new Posting(house ?? throw new InvalidOperationException("The house pays into a round whose settlement did not lock its capital."), -request.HousePaid));
        }

        return postings;
    }

    // $1 round · $2 slot · $3 epoch · $4 incarnation · $5 collected · $6 rake · $7 record format · $8 record · $9 seats ·
    // $10 nets · $11 rakes · $12 balances after · $13 turns · $14 machine turns.
    private static readonly string SettleSql = SettleStatement(house: false);

    // The same, for a round the house pays into: $15 what it pays, written to the round (V761).
    private static readonly string HouseSettleSql = SettleStatement(house: true);

    private static string SettleStatement(bool house) => $"""
        WITH moved AS (
            UPDATE game.card_round AS r
               SET status = {(short)CardRoundStatus.Settled}, ended_at = clock_timestamp(),
                   collected = $5, rake = $6, record_format = $7, record = $8{(house ? ", house_paid = $15" : "")}
             WHERE r.id = $1 AND r.status = {(short)CardRoundStatus.Playing}
               AND r.host_slot = $2 AND r.host_epoch = $3 AND {Fence("$2", "$3", "$4")}
            RETURNING r.id, r.hold, r.dealt, r.rake_bp
        ), written AS (
            UPDATE game.card_round_seat AS s
               SET net = v.net, rake = v.rake, balance_after = v.balance_after, turns = v.turns, machine_turns = v.machine_turns
              FROM moved,
                   unnest($9::smallint[], $10::bigint[], $11::bigint[], $12::bigint[], $13::integer[], $14::integer[])
                       AS v(seat, net, rake, balance_after, turns, machine_turns)
             WHERE s.round_id = moved.id AND s.seat = v.seat
            RETURNING s.seat, s.player_id, s.hold
        )
        SELECT m.hold, m.dealt, m.rake_bp, w.seat, w.player_id, w.hold
          FROM moved AS m
          LEFT JOIN written AS w ON true
        """;

    /// <summary>
    /// THE BRAKE of a settlement (<see cref="ITableMoney.SettleAsync"/>): null when every line holds, or which line does
    /// not — for the log, never a card. Pure: the round's facts, the request, the balances the lock found.
    /// </summary>
    /// <param name="houseMost">The most the house may pay into the round (<see cref="ReadHouseMostAsync"/>); 0 when the request says it pays nothing.</param>
    private static string? SettlementBrake(RoundFacts round, SettleRequest request, IReadOnlyDictionary<AccountId, long> balances, long houseMost)
    {
        if (request.Seats.IsDefault
            || request.Seats.Length != round.Seats.Length
            || !request.Seats.Select(seat => seat.Seat).Order().SequenceEqual(round.Seats.Select(seat => seat.Seat).Order()))
        {
            return "the request does not name every seat of the hold once";
        }

        Int128 nets = 0;
        Int128 rakes = 0;
        foreach (var seat in round.Seats)
        {
            var result = request.Seats.Single(row => row.Seat == seat.Seat);
            if (balances[seat.Stack] < seat.Hold)
            {
                return string.Create(CultureInfo.InvariantCulture, $"the table stack of seat {seat.Seat} holds {balances[seat.Stack]}, below its hold of {seat.Hold}");
            }

            if (result.Net < -seat.Hold)
            {
                return string.Create(CultureInfo.InvariantCulture, $"seat {seat.Seat} would lose {-(Int128)result.Net}, more than its hold of {seat.Hold}");
            }

            if (result.Rake < 0)
            {
                return string.Create(CultureInfo.InvariantCulture, $"seat {seat.Seat} pays a rake below zero");
            }

            nets += result.Net;
            rakes += result.Rake;
        }

        if (rakes != request.Rake)
        {
            return string.Create(CultureInfo.InvariantCulture, $"the rake {request.Rake} is not the sum of the seats' rake, {rakes}");
        }

        // What the house pays into the round is within what the round's game lets it pay — nothing, at every game but those it pays
        // into — and it is what the nets and the rake sum to (docs/cong/go88/HOP-DONG-CAO-RUA.md §18.1, I1-I2).
        if (request.HousePaid < 0 || request.HousePaid > houseMost)
        {
            return string.Create(CultureInfo.InvariantCulture, $"the house would pay {request.HousePaid}, not within 0 and {houseMost}, the most the round's game lets it pay");
        }

        if (nets + request.Rake != request.HousePaid)
        {
            return request.HousePaid == 0
                ? string.Create(CultureInfo.InvariantCulture, $"the nets and the rake sum to {nets + request.Rake}, not to zero")
                : string.Create(CultureInfo.InvariantCulture, $"the nets and the rake sum to {nets + request.Rake}, not to the {request.HousePaid} the house pays");
        }

        // The rake's base is what the request SAYS — never worked out from the nets, which cannot say it — within what
        // the OTHER seats hold; and the house takes no more of it than the rate the round's own hold recorded.
        if (request.Collected < 0 || request.Collected > (Int128)(round.Dealt - 1) * round.Hold)
        {
            return string.Create(CultureInfo.InvariantCulture, $"the rake's base {request.Collected} is not within what the other seats hold, {(Int128)(round.Dealt - 1) * round.Hold}");
        }

        return request.Rake < 0 || request.Rake > (Int128)request.Collected * round.RakeBasisPoints / 10_000
            ? string.Create(CultureInfo.InvariantCulture, $"the rake {request.Rake} is above {round.RakeBasisPoints} basis points of its base {request.Collected}")
            : null;
    }

    private static SettleRefusal? SettleRefusalOf(long roundId, CardRoundStatus status, bool ours) => status switch
    {
        CardRoundStatus.Playing => ours ? null : SettleRefusal.Fenced,
        CardRoundStatus.Voided => SettleRefusal.RoundVoided,
        CardRoundStatus.Quarantined => SettleRefusal.RoundQuarantined,
        _ => throw new InvalidOperationException($"Round {roundId} is settled and the ledger does not hold its settlement's key: the two were written apart."),
    };

    /// <summary>Everything a settlement states — all of it its intent, the record by its SHA-256.</summary>
    private static string SettleIntent(SettleRequest request)
    {
        var text = new StringBuilder("card settle ").Append(CultureInfo.InvariantCulture, $"{request.RoundId}");
        text.Append(CultureInfo.InvariantCulture, $"|host {request.Host.Slot}:{request.Host.Epoch}:{request.Host.Incarnation:N}|seats");
        if (!request.Seats.IsDefault)
        {
            foreach (var seat in request.Seats)
            {
                text.Append(CultureInfo.InvariantCulture, $" {seat.Seat}:{seat.Net}:{seat.Rake}:{seat.Turns}:{seat.MachineTurns}");
            }
        }

        text.Append(CultureInfo.InvariantCulture, $"|collected {request.Collected}|rake {request.Rake}|format {request.RecordFormat}");
        text.Append("|record ").Append(Convert.ToHexString(SHA256.HashData(request.Record.Span)));

        // Said only when there is something to say: a settlement the house pays nothing into states, byte for byte, what it stated
        // before the house could pay a round — the intent of a key already used never changes.
        return request.HousePaid != 0 ? text.Append(CultureInfo.InvariantCulture, $"|house {request.HousePaid}").ToString() : text.ToString();
    }

    private async Task<ImmutableArray<SettledSeat>> ReadSettledAsync(long roundId, CancellationToken cancellationToken)
    {
        // Chips after it: the table stack's own (V050), 0 for a round of the hold model — its stacks are empty after it.
        await using var command = dataSource.CreateCommand(
            "SELECT s.seat, s.player_id, s.net, s.rake, s.balance_after, coalesce(s.chips_after, 0) FROM game.card_round_seat AS s WHERE s.round_id = $1 ORDER BY s.seat",
            Read);
        command.Parameters.Add(Bigint(roundId));
        var seats = ImmutableArray.CreateBuilder<SettledSeat>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Round {roundId}: its settlement is applied and seat {reader.GetInt16(0)} has no result.");
            }

            seats.Add(new SettledSeat(reader.GetInt16(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5)));
        }

        return seats.Count > 0 ? seats.ToImmutable() : throw new InvalidOperationException($"Round {roundId}: its settlement is applied and it has no seat.");
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The void
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<MoneyOutcome<VoidedRound, VoidRefusal>> VoidAsync(long roundId, VoidReason reason, string notice, CancellationToken cancellationToken)
    {
        RequireNotice(notice);
        if (!Enum.IsDefined(reason))
        {
            throw new ArgumentOutOfRangeException(nameof(reason), reason, "Unknown void reason.");
        }

        return await WithinBudgetAsync<VoidedRound, VoidRefusal>(budget => VoidWithinAsync(roundId, reason, notice, budget), cancellationToken).ConfigureAwait(false);
    }

    /// <param name="byHand">An operator's void (<see cref="OperatorVoidAsync"/>): who and why — and a quarantined round moves to voided too.</param>
    private async Task<MoneyOutcome<VoidedRound, VoidRefusal>> VoidWithinAsync(
        long roundId, VoidReason reason, string notice, CancellationToken cancellationToken, (string By, string Note)? byHand = null)
    {
        if (await ReadRoundAsync(roundId, cancellationToken).ConfigureAwait(false) is not { } round)
        {
            return new MoneyOutcome<VoidedRound, VoidRefusal>.Refused(VoidRefusal.NoSuchRound);
        }

        if (round.Model == CardMoneyModel.TableStack)
        {
            // No coin moved under it: nothing to give back, and its seats read that their chips are kept — whatever words
            // the caller brought for a refund.
            return await VoidStackAsync(round, reason, byHand, cancellationToken).ConfigureAwait(false);
        }

        // The intent is the round id ALONE: two honest voiders with two reasons meet as a replay, not as a conflict.
        var (posted, outcome) = await PostAsync<VoidedRound, VoidRefusal>(() => ledger.PostWithinLockedAsync(
                VoidKey(roundId),
                TransactionKind.VoidRefund,
                ReferenceOf(roundId),
                string.Create(CultureInfo.InvariantCulture, $"card void {roundId}"),
                round.Seats.SelectMany(seat => new[] { seat.Main, seat.Stack }).ToList(),
                (context, balances, token) => VoidWorkAsync(context, balances, round, reason, notice, byHand, token),
                cancellationToken))
            .ConfigureAwait(false);
        return posted is null
            ? outcome!
            : new MoneyOutcome<VoidedRound, VoidRefusal>.Applied(
                new VoidedRound(FundsAfter(roundId, round.Seats.Select(seat => (seat.Seat, seat.PlayerId, seat.Main, seat.Stack)), posted)),
                posted.Status == PostingStatus.AlreadyApplied,
                posted.TransactionId);
    }

    private static async Task<IEnumerable<Posting>> VoidWorkAsync(
        LedgerTransactionContext context,
        IReadOnlyDictionary<AccountId, long> balances,
        RoundFacts round,
        VoidReason reason,
        string notice,
        (string By, string Note)? byHand,
        CancellationToken cancellationToken)
    {
        var quarantinedToo = byHand is not null;
        // The brake: every locked table stack holds its hold at least ("at least", not "exactly": what is over is
        // reconciliation's to report — as a gate it would freeze the money of seats that did nothing).
        if (round.Seats.FirstOrDefault(seat => balances[seat.Stack] < seat.Hold) is { } shortSeat)
        {
            var (status, _) = await ReadRoundStandingAsync(context, round.Id, host: null, locking: true, cancellationToken).ConfigureAwait(false);
            throw VoidRefusalOf(round.Id, status, quarantinedToo) is { } why
                ? new RefusedException<VoidRefusal>(why)
                : (Exception)new BrakedException(string.Create(CultureInfo.InvariantCulture, $"the table stack of seat {shortSeat.Seat} holds {balances[shortSeat.Stack]}, below its hold of {shortSeat.Hold}"));
        }

        // ONE statement: the round moves from "playing" — no host fence: anybody may void a round —, its seats are read
        // INSIDE the transaction, and each of them is left its notice.
        var seats = new List<(int Seat, long PlayerId, long Hold)>(round.Seats.Length);
        await using (var move = context.CreateCommand(VoidSql))
        {
            move.CommandTimeout = Seconds(MoneyStatement);
            move.Parameters.Add(Bigint(round.Id));
            move.Parameters.Add(Smallint((short)reason));
            move.Parameters.Add(Text(notice));
            move.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Boolean, Value = quarantinedToo });
            move.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text, Value = byHand is { } who ? who.By : DBNull.Value });
            move.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text, Value = byHand is { } why ? why.Note : DBNull.Value });
            await using var reader = await move.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                seats.Add((reader.GetInt16(0), reader.GetInt64(1), reader.GetInt64(2)));
            }
        }

        if (seats.Count == 0)
        {
            var (status, _) = await ReadRoundStandingAsync(context, round.Id, host: null, locking: false, cancellationToken).ConfigureAwait(false);
            throw new RefusedException<VoidRefusal>(
                VoidRefusalOf(round.Id, status, quarantinedToo)
                ?? throw new InvalidOperationException($"Round {round.Id} is playing, and its void moved no row."));
        }

        if (!seats.Order().SequenceEqual(round.Seats.Select(seat => (seat.Seat, seat.PlayerId, seat.Hold)).Order()))
        {
            throw new InvalidOperationException($"Round {round.Id} is not what was read before its void: a round's seats never change.");
        }

        return round.Seats.SelectMany(seat => new[] { new Posting(seat.Stack, -seat.Hold), new Posting(seat.Main, seat.Hold) });
    }

    // $1 round · $2 reason · $3 notice · $4 a quarantined round too · $5 by · $6 note (an operator's void; NULL otherwise).
    private static readonly string VoidSql = $"""
        WITH moved AS (
            UPDATE game.card_round AS r
               SET status = {(short)CardRoundStatus.Voided}, void_reason = $2, ended_at = clock_timestamp(), voided_by = $5, void_note = $6
             WHERE r.id = $1 AND (r.status = {(short)CardRoundStatus.Playing} OR ($4 AND r.status = {(short)CardRoundStatus.Quarantined}))
            RETURNING r.id
        ), seats AS MATERIALIZED (
            SELECT s.seat, s.player_id, s.hold
              FROM moved
              JOIN game.card_round_seat AS s ON s.round_id = moved.id
        ), noticed AS (
            INSERT INTO game.player_notice (player_id, body)
            SELECT seats.player_id, $3 FROM seats
        )
        SELECT seats.seat, seats.player_id, seats.hold FROM seats
        """;

    private static VoidRefusal? VoidRefusalOf(long roundId, CardRoundStatus status, bool quarantinedToo = false) => status switch
    {
        CardRoundStatus.Playing => null,
        CardRoundStatus.Quarantined when quarantinedToo => null,
        CardRoundStatus.Settled => VoidRefusal.RoundSettled,
        CardRoundStatus.Quarantined => VoidRefusal.RoundQuarantined,
        _ => throw new InvalidOperationException($"Round {roundId} is voided and the ledger does not hold its void's key: the two were written apart."),
    };

    // ---------------------------------------------------------------------------------------------------------------------
    // The quarantine
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<StoreAnswer<CardRoundStatus>> QuarantineAsync(long roundId, string notice, CancellationToken cancellationToken)
    {
        RequireNotice(notice);

        // ONE statement, so all of it or none: the round leaves "playing", each of its seats is left the notice, its
        // table is closed and EVERY open seat of that table is ended, by row — nobody stays frozen at it.
        var moved = await AskAsync(
            QuarantineSql,
            Read,
            parameters =>
            {
                parameters.Add(Bigint(roundId));
                parameters.Add(Text(notice));
            },
            ReadLongAsync,
            cancellationToken).ConfigureAwait(false);
        if (moved is not StoreAnswer<long>.Done { Value: var rounds })
        {
            return new StoreAnswer<CardRoundStatus>.Unavailable();
        }

        if (rounds == 1)
        {
            return new StoreAnswer<CardRoundStatus>.Done(CardRoundStatus.Quarantined);
        }

        // Not playing any more: the status somebody else gave it — this call changed nothing. (A new statement: the
        // first one's snapshot may be older than the move it waited for.)
        return await AskAsync(
            "SELECT r.status FROM game.card_round AS r WHERE r.id = $1",
            Quick,
            parameters => parameters.Add(Bigint(roundId)),
            async (reader, token) => await reader.ReadAsync(token).ConfigureAwait(false)
                ? (CardRoundStatus)reader.GetInt16(0)
                : throw new InvalidOperationException($"Round {roundId} does not exist: only a round whose hold is known to be applied is quarantined."),
            cancellationToken).ConfigureAwait(false);
    }

    // $1 round · $2 notice.
    private static readonly string QuarantineSql = $"""
        WITH moved AS (
            UPDATE game.card_round AS r
               SET status = {(short)CardRoundStatus.Quarantined}, quarantined_at = clock_timestamp()
             WHERE r.id = $1 AND r.status = {(short)CardRoundStatus.Playing}
            RETURNING r.id, r.table_id
        ), noticed AS (
            INSERT INTO game.player_notice (player_id, body)
            SELECT s.player_id, $2
              FROM moved
              JOIN game.card_round_seat AS s ON s.round_id = moved.id
        ), closed AS (
            UPDATE game.card_table AS t
               SET status = 2, closed_at = clock_timestamp()
              FROM moved
             WHERE t.id = moved.table_id AND t.status = 1
        ), ended AS (
            UPDATE game.card_seat AS s
               SET left_at = clock_timestamp()
              FROM moved
             WHERE s.table_id = moved.table_id AND s.left_at IS NULL
        )
        SELECT count(*) FROM moved
        """;

    // ---------------------------------------------------------------------------------------------------------------------
    // The operator's void
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// AN OPERATOR'S VOID of one round (docs/THIET-KE-P6.md §5.16, <c>tables-void</c>): the round's void transaction —
    /// the same key, the same intent, the same brake as every void, reason <see cref="VoidReason.Operator"/>, each seat
    /// left <paramref name="notice"/> — for a round nobody else will end: QUARANTINED (it moves 4 → 3, the one move V013
    /// allows out of a quarantine), or PLAYING under a table whose row is closed (in doubt), or under a host whose slot
    /// has been taken since (its epoch moved, or nobody holds it), or whose holder has not beaten for
    /// <see cref="OperatorVoidHolderSilentFor"/> (a colour that died with its tables open). Not a round playing at an open
    /// table of the host that holds its slot now and still beats: that host plays it, and would play on in memory a round
    /// its money had left. A void of a round whose holder only SEEMED dead still meets that host's settlement on the
    /// round's row: one of the two is refused, and no coin moves twice.
    /// </summary>
    /// <remarks>
    /// What makes a round eligible never stops being true once it is (a closed table stays closed, an epoch never goes
    /// back), so it is read before the transaction; the void itself moves the round only from "playing" or
    /// "quarantined", on the round's row — a settlement that meets it there waits, and one of the two is refused.
    /// Voided already (by anybody, for any reason): a replay of that void, nothing more is written.
    /// </remarks>
    /// <summary>
    /// How long the process that holds a round's slot must have been silent — no heartbeat — for an operator to void a round
    /// at its OPEN table (review rs2, M1: a colour that died with its tables open). A minute: the design's threshold for
    /// taking a slot's holder for dead (§5.16, the reaper's first look), ten times the readiness bound of a switch — so a
    /// database hiccup or a pool starved for a few seconds never makes a living host look dead to an operator, and a
    /// colour that is gone is a minute away from its holds' release.
    /// </summary>
    public static readonly TimeSpan OperatorVoidHolderSilentFor = TimeSpan.FromSeconds(60);

    /// <param name="by">Who voids it: kept on the round (<c>voided_by</c>), 1 to 100 characters.</param>
    /// <param name="note">Why: kept on the round (<c>void_note</c>), 1 to 500 characters.</param>
    public async Task<MoneyOutcome<VoidedRound, OperatorVoidRefusal>> OperatorVoidAsync(
        long roundId, string notice, string by, string note, CancellationToken cancellationToken)
    {
        RequireNotice(notice);
        var who = RequireText(by, LongestName);
        var why = RequireText(note, LongestNote);
        return await WithinBudgetAsync<VoidedRound, OperatorVoidRefusal>(
                async budget =>
                {
                    await using (var command = dataSource.CreateCommand(
                        """
                        SELECT r.status, t.status = 1,
                               h.incarnation IS NOT NULL AND h.epoch = r.host_epoch
                               AND h.heartbeat_at >= clock_timestamp() - $2 * interval '1 millisecond'
                          FROM game.card_round AS r
                          JOIN game.card_table AS t ON t.id = r.table_id
                          JOIN game.card_host AS h ON h.slot = r.host_slot
                         WHERE r.id = $1
                        """,
                        Read))
                    {
                        command.Parameters.Add(Bigint(roundId));
                        command.Parameters.Add(Bigint(checked((long)OperatorVoidHolderSilentFor.TotalMilliseconds)));
                        await using var reader = await command.ExecuteReaderAsync(budget).ConfigureAwait(false);
                        if (!await reader.ReadAsync(budget).ConfigureAwait(false))
                        {
                            return new MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Refused(OperatorVoidRefusal.NoSuchRound);
                        }

                        var (status, tableOpen, hostHoldsIt) = ((CardRoundStatus)reader.GetInt16(0), reader.GetBoolean(1), reader.GetBoolean(2));
                        if (status == CardRoundStatus.Settled)
                        {
                            return new MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Refused(OperatorVoidRefusal.RoundSettled);
                        }

                        if (status == CardRoundStatus.Playing && tableOpen && hostHoldsIt)
                        {
                            return new MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Refused(OperatorVoidRefusal.PlayingAtALiveTable);
                        }
                    }

                    return await VoidWithinAsync(roundId, VoidReason.Operator, notice, budget, (who, why)).ConfigureAwait(false) switch
                    {
                        MoneyOutcome<VoidedRound, VoidRefusal>.Applied applied => new MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Applied(applied.Value, applied.Replayed, applied.TransactionId),
                        MoneyOutcome<VoidedRound, VoidRefusal>.Refused { Why: VoidRefusal.RoundSettled } => new MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Refused(OperatorVoidRefusal.RoundSettled),
                        MoneyOutcome<VoidedRound, VoidRefusal>.Refused { Why: VoidRefusal.NoSuchRound } => new MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Refused(OperatorVoidRefusal.NoSuchRound),
                        MoneyOutcome<VoidedRound, VoidRefusal>.Invalid invalid => new MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Invalid(invalid.Detail),
                        MoneyOutcome<VoidedRound, VoidRefusal>.Conflict conflict => new MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Conflict(conflict.AppliedTransactionId),
                        MoneyOutcome<VoidedRound, VoidRefusal>.Unknown unknown => new MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Unknown(unknown.Cause),
                        MoneyOutcome<VoidedRound, VoidRefusal>.Unavailable => new MoneyOutcome<VoidedRound, OperatorVoidRefusal>.Unavailable(),
                        var other => throw new InvalidOperationException($"Round {roundId}: an operator's void met {other}, which a void that takes a quarantined round cannot answer."),
                    };
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Shared by the three transactions
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A call of a round's money within its budget (<see cref="MoneyCall"/>): a database that does not answer — before
    /// the ledger's transaction, or after its COMMIT, reading back — and a budget or a caller's token that ran out are
    /// <see cref="MoneyOutcome{TDone, TRefusal}.Unavailable"/>. True of every such failure: this call sent no COMMIT it
    /// did not hear of (the ledger tells a COMMIT without an answer as "unknown", and never cancels one).
    /// </summary>
    private async Task<MoneyOutcome<TDone, TRefusal>> WithinBudgetAsync<TDone, TRefusal>(
        Func<CancellationToken, Task<MoneyOutcome<TDone, TRefusal>>> call, CancellationToken cancellationToken)
    {
        using var deadline = new CancellationTokenSource(MoneyCall, time);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            return await call(budget.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsNoAnswer(ex, budget.Token))
        {
            return new MoneyOutcome<TDone, TRefusal>.Unavailable();
        }
    }

    /// <summary>
    /// One ledger transaction of a round, and what the ledger said of it in the seam's words: the posting when the key
    /// is applied with this intent (by this call or by an earlier attempt), or the outcome that is not "applied".
    /// </summary>
    /// <remarks>
    /// Game #1's taxonomy (<see cref="LedgerOutcomeUnknownException.Cause"/>), unchanged: every "unknown" but "held by
    /// another attempt" may have been applied. Whatever else the transaction's own statements raise — a constraint of
    /// V013, one of its triggers, the ledger's own invariants — was raised BEFORE the COMMIT: nothing was written, and
    /// it is <see cref="MoneyOutcome{TDone, TRefusal}.Invalid"/>. A failure outside the transaction is not judged here.
    /// </remarks>
    private static async Task<(PostingResult? Posted, MoneyOutcome<TDone, TRefusal>? Outcome)> PostAsync<TDone, TRefusal>(Func<Task<PostingResult>> post)
    {
        try
        {
            return (await post().ConfigureAwait(false), null);
        }
        catch (IdempotencyConflictException conflict)
        {
            return (null, new MoneyOutcome<TDone, TRefusal>.Conflict(conflict.AppliedTransactionId));
        }
        catch (LedgerOutcomeUnknownException unknown)
        {
            return (null, new MoneyOutcome<TDone, TRefusal>.Unknown(unknown.Cause));
        }
        catch (LedgerUnavailableException)
        {
            return (null, new MoneyOutcome<TDone, TRefusal>.Unavailable());
        }
        catch (RefusedException<TRefusal> refused)
        {
            return (null, new MoneyOutcome<TDone, TRefusal>.Refused(refused.Why));
        }
        catch (BrakedException braked)
        {
            return (null, new MoneyOutcome<TDone, TRefusal>.Invalid(braked.Message));
        }
        catch (LedgerInvariantViolationException broken)
        {
            return (null, new MoneyOutcome<TDone, TRefusal>.Invalid(broken.Message));
        }
        catch (InsufficientFundsException overdrawn)
        {
            return (null, new MoneyOutcome<TDone, TRefusal>.Invalid(overdrawn.Message));
        }
        catch (PostgresException refused) when (!DatabaseErrors.IsTransient(refused))
        {
            // The server's message and the constraint's name — never its DETAIL, which quotes the failing row.
            return (null, new MoneyOutcome<TDone, TRefusal>.Invalid(
                refused.ConstraintName == "uq_card_round_live"
                    ? "a second live round at the table"
                    : $"{refused.SqlState} {refused.ConstraintName ?? "trigger"}: {refused.MessageText}"));
        }
    }

    /// <summary>
    /// A round's status, and whether <paramref name="host"/>'s claim still holds it — read on the transaction that is
    /// about to refuse. With <paramref name="locking"/> the round's row is locked first: whoever is moving it is waited for.
    /// </summary>
    private static Task<(CardRoundStatus Status, bool Ours)> ReadRoundStandingAsync(
        LedgerTransactionContext context, long roundId, SlotClaim? host, bool locking, CancellationToken cancellationToken) =>
        ReadRoundStandingAsync(context.CreateCommand, roundId, host, locking, cancellationToken);

    /// <inheritdoc cref="ReadRoundStandingAsync(LedgerTransactionContext, long, SlotClaim?, bool, CancellationToken)"/>
    /// <param name="createCommand">A command on the transaction that is about to refuse: the ledger's, or one that posts nothing.</param>
    private static async Task<(CardRoundStatus Status, bool Ours)> ReadRoundStandingAsync(
        Func<string, NpgsqlCommand> createCommand, long roundId, SlotClaim? host, bool locking, CancellationToken cancellationToken)
    {
        await using var command = createCommand(
            $"""
            SELECT r.status, r.host_slot = $2 AND r.host_epoch = $3 AND {Fence("$2", "$3", "$4")}
              FROM game.card_round AS r
             WHERE r.id = $1
            {(locking ? "FOR NO KEY UPDATE OF r" : string.Empty)}
            """);
        command.CommandTimeout = Seconds(MoneyStatement);
        command.Parameters.Add(Bigint(roundId));
        AddClaim(command.Parameters, host ?? new SlotClaim(0, 0, Guid.Empty));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ((CardRoundStatus)reader.GetInt16(0), reader.GetBoolean(1))
            : throw new InvalidOperationException($"Round {roundId} was read before its transaction and is not there in it: a round is never deleted.");
    }

    /// <summary>
    /// The most the house may pay into a round: its stake times its game's <c>house_bonus_stakes</c> (V761) — read inside the
    /// settlement's transaction. The stake is fixed once the round exists (V013's transition trigger); a game's bound changes
    /// only by a migration.
    /// </summary>
    private static async Task<long> ReadHouseMostAsync(LedgerTransactionContext context, long roundId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(
            "SELECT r.stake * g.house_bonus_stakes FROM game.card_round AS r JOIN game.card_game AS g ON g.game_id = r.game_id WHERE r.id = $1");
        command.CommandTimeout = Seconds(MoneyStatement);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long most
            ? most
            : throw new InvalidOperationException($"Round {roundId} was read before its transaction and is not there in it: a round is never deleted.");
    }

    /// <summary>
    /// What a round was dealt under, its seats and the accounts its money moves between — one read; null when no such
    /// round exists. Everything but the status is fixed once the round exists (V013: the transition trigger, the seats'
    /// triggers); the status is read to be told, never to decide.
    /// </summary>
    private async Task<RoundFacts?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.hold, r.dealt, r.rake_bp, s.seat, s.player_id, s.hold, main.id, stack.id,
                   (SELECT pending.id FROM ledger.account AS pending
                     WHERE pending.kind = {(short)AccountKind.HouseRakePending} AND pending.owner_id = mod(r.id, {RakeShards}) AND pending.asset = 1),
                   r.money_model
              FROM game.card_round AS r
              JOIN game.card_round_seat AS s ON s.round_id = r.id
              LEFT JOIN ledger.account AS main ON main.kind = {(short)AccountKind.PlayerMain} AND main.owner_id = s.player_id AND main.asset = 1
              LEFT JOIN ledger.account AS stack ON stack.kind = {(short)AccountKind.PlayerTableStack} AND stack.owner_id = s.player_id AND stack.asset = 1
             WHERE r.id = $1
             ORDER BY s.seat
            """,
            Read);
        command.Parameters.Add(Bigint(roundId));
        var seats = ImmutableArray.CreateBuilder<SeatFacts>();
        long hold = 0;
        var dealt = 0;
        var rate = 0;
        var model = CardMoneyModel.HoldPerRound;
        AccountId? pending = null;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false)
                || await reader.IsDBNullAsync(7, cancellationToken).ConfigureAwait(false)
                || await reader.IsDBNullAsync(8, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Round {roundId}: player {reader.GetInt64(4)} has no main account or no table stack, or the rake's pending account {RakeShardOf(roundId)} is missing.");
            }

            hold = reader.GetInt64(0);
            dealt = reader.GetInt16(1);
            rate = reader.GetInt32(2);
            seats.Add(new SeatFacts(reader.GetInt16(3), reader.GetInt64(4), reader.GetInt64(5), new AccountId(reader.GetInt64(6)), new AccountId(reader.GetInt64(7))));
            pending = new AccountId(reader.GetInt64(8));
            model = (CardMoneyModel)reader.GetInt16(9);
        }

        return pending is { } rakePending ? new RoundFacts(roundId, hold, dealt, rate, seats.ToImmutable(), rakePending, model) : null;
    }

    /// <summary>
    /// Each seat's main balance and table stack as the transaction's entries on them left them — read from what the
    /// transaction WROTE, the same for a first application and for a replay (then they are the balances the first
    /// application left, not today's). A hold and a void of the hold model post on every seat's two accounts: the entries
    /// are always there.
    /// </summary>
    private static ImmutableArray<SeatFunds> FundsAfter(long roundId, IEnumerable<(int Seat, long PlayerId, AccountId Main, AccountId Stack)> seats, PostingResult posted)
    {
        var after = posted.Entries.ToDictionary(entry => entry.Account, entry => entry.BalanceAfter);
        return [.. seats.Select(seat => new SeatFunds(
            seat.Seat,
            seat.PlayerId,
            after.TryGetValue(seat.Main, out var balance)
                ? balance
                : throw new InvalidOperationException($"Round {roundId}: ledger transaction {posted.TransactionId} has no entry on the main account of seat {seat.Seat}."),
            after.TryGetValue(seat.Stack, out var chips)
                ? chips
                : throw new InvalidOperationException($"Round {roundId}: ledger transaction {posted.TransactionId} has no entry on the table stack of seat {seat.Seat}.")))];
    }

    /// <summary>The main account and the table stack of one player.</summary>
    private readonly record struct SeatAccounts(AccountId Main, AccountId Stack);

    /// <summary>A seat of a round, as its hold wrote it, with the two accounts its money moves between.</summary>
    /// <param name="Hold">The round's hold — or, under <see cref="CardMoneyModel.TableStack"/>, the seat's chips at the deal.</param>
    private sealed record SeatFacts(int Seat, long PlayerId, long Hold, AccountId Main, AccountId Stack);

    /// <summary>What a round was dealt under: fixed from its hold on.</summary>
    /// <param name="RakePending">The account a settlement of this round books its rake on (<see cref="RakeShardOf"/>).</param>
    private sealed record RoundFacts(long Id, long Hold, int Dealt, int RakeBasisPoints, ImmutableArray<SeatFacts> Seats, AccountId RakePending, CardMoneyModel Model);

    /// <summary>A hold examined and refused, or found refused before: the ledger's transaction rolls back.</summary>
    /// <param name="remembered">The refusal was read from the round id's answer: it is committed already.</param>
    private sealed class HoldRefusedException(HoldRefusal why, bool remembered) : Exception("The hold was refused.")
    {
        public HoldRefusal Why { get; } = why;

        public bool Remembered { get; } = remembered;
    }

    /// <summary>A settlement or a void refused for a reason the contract names: the ledger's transaction rolls back.</summary>
    private sealed class RefusedException<TRefusal>(TRefusal why) : Exception("The round is not there to be moved.")
    {
        public TRefusal Why { get; } = why;
    }

    /// <summary>The brake said no: the ledger's transaction rolls back, and nothing has moved.</summary>
    private sealed class BrakedException(string detail) : Exception(detail);
}
