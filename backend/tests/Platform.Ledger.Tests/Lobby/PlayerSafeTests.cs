using System.Collections.Concurrent;
using Games.TaiXiu;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The safe's moves (docs/HOP-DONG-TAI-KHOAN-SANH.md §1) against real PostgreSQL, as the runtime role: each is ONE transfer of
/// two entries between the player's own main account and safe, referenced SafeTransfer and keyed by its request; the ledger's
/// non-negative rule decides every race; an attempt the database could not answer is sent again under the SAME key, so the
/// coins move once — and the answer says "unknown" rather than "nothing moved" when it cannot tell.
/// </summary>
public sealed class PlayerSafeTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_deposit_and_a_withdrawal_are_each_one_transfer_of_two_entries_between_the_players_own_accounts()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var other = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var safe = Safe(db);

        var deposited = Assert.IsType<SafeMoveOutcome.Moved>(await safe.MoveAsync(player.Id, SafeMove.Deposit, 3_000, Guid.NewGuid(), Ct));
        var withdrawn = Assert.IsType<SafeMoveOutcome.Moved>(await safe.MoveAsync(player.Id, SafeMove.Withdrawal, 1_000, Guid.NewGuid(), Ct));

        Assert.Equal((7_000L, 3_000L), (deposited.Gold, deposited.Safe));
        Assert.Equal((8_000L, 2_000L), (withdrawn.Gold, withdrawn.Safe));
        Assert.Equal((8_000L, 2_000L), await BalancesAsync(db, player.Id));
        Assert.Equal((10_000L, 0L), await BalancesAsync(db, other.Id));
        Assert.Equal(
            $"kind 1, reference 8/{player.Id}, entries [1:{player.Id}:-3000, 2:{player.Id}:3000]",
            await DescribeAsync(db, deposited.TransactionId));
        Assert.Equal(
            $"kind 1, reference 8/{player.Id}, entries [1:{player.Id}:1000, 2:{player.Id}:-1000]",
            await DescribeAsync(db, withdrawn.TransactionId));
        Assert.Matches($"^safe:{player.Id}:[0-9a-f]{{32}}$", await KeyOfAsync(db, deposited.TransactionId));

        // Each has its outbox message: the worker pushes the new balances to the player's lobbies (cmd 310) as for any posting.
        Assert.Equal(2L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM outbox.message WHERE (payload::jsonb ->> 'transactionId')::bigint IN ({deposited.TransactionId}, {withdrawn.TransactionId})"));
    }

    [Theory]
    [InlineData(SafeMove.Deposit, 10_001)]
    [InlineData(SafeMove.Withdrawal, 1)]
    public async Task A_move_its_account_cannot_cover_is_refused_and_moves_nothing(SafeMove move, long amount)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var transactions = await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction");

        Assert.IsType<SafeMoveOutcome.ShortOfFunds>(await Safe(db).MoveAsync(player.Id, move, amount, Guid.NewGuid(), Ct));

        Assert.Equal(transactions, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));
        Assert.Equal((10_000L, 0L), await BalancesAsync(db, player.Id));
    }

    /// <summary>The key is the request's: sent twice, it moves the coins once and answers twice what its one transfer left.</summary>
    [Fact]
    public async Task The_same_request_moves_the_coins_once_and_answers_what_its_transfer_left()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var safe = Safe(db);
        var request = Guid.NewGuid();

        var first = Assert.IsType<SafeMoveOutcome.Moved>(await safe.MoveAsync(player.Id, SafeMove.Deposit, 4_000, request, Ct));
        var again = Assert.IsType<SafeMoveOutcome.Moved>(await safe.MoveAsync(player.Id, SafeMove.Deposit, 4_000, request, Ct));

        Assert.Equal(first, again);
        Assert.Equal((6_000L, 4_000L), await BalancesAsync(db, player.Id));
        Assert.Equal(1L, await SafeTransfersAsync(db, player.Id));
    }

    /// <summary>
    /// Two devices move the same coins at once (server-2d's condition d): of two moves that together exceed what the account
    /// holds, exactly one goes through and the other is refused cleanly — on many players at once, so the two really race.
    /// </summary>
    [Theory]
    [InlineData(SafeMove.Deposit)]
    [InlineData(SafeMove.Withdrawal)]
    public async Task Of_two_moves_that_together_exceed_the_balance_exactly_one_goes_through(SafeMove move)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var safe = Safe(db);
        var players = new List<TestPlayer>();
        for (var i = 0; i < 12; i++)
        {
            var player = await world.PlayerAsync(10_000, Ct);
            if (move == SafeMove.Withdrawal)
            {
                Assert.IsType<SafeMoveOutcome.Moved>(await safe.MoveAsync(player.Id, SafeMove.Deposit, 10_000, Guid.NewGuid(), Ct));
            }

            players.Add(player);
        }

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var races = players.Select(player => (Player: player, Moves: new[]
        {
            Task.Run(async () => { await start.Task; return await safe.MoveAsync(player.Id, move, 6_000, Guid.NewGuid(), Ct); }, Ct),
            Task.Run(async () => { await start.Task; return await safe.MoveAsync(player.Id, move, 6_000, Guid.NewGuid(), Ct); }, Ct),
        })).ToList();
        start.SetResult();

        foreach (var (player, moves) in races)
        {
            var outcomes = await Task.WhenAll(moves);
            Assert.Single(outcomes, outcome => outcome is SafeMoveOutcome.Moved);
            Assert.Single(outcomes, outcome => outcome is SafeMoveOutcome.ShortOfFunds);
            Assert.Equal(move == SafeMove.Deposit ? (4_000L, 6_000L) : (6_000L, 4_000L), await BalancesAsync(db, player.Id));
        }
    }

    /// <summary>Many moves both ways on one player at once: never below zero, nothing created or lost, every move accounted for.</summary>
    [Fact]
    public async Task Many_moves_racing_on_one_player_never_overdraw_and_add_up()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var safe = Safe(db);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var moves = Enumerable.Range(0, 40)
            .Select(i => (Move: i % 2 == 0 ? SafeMove.Deposit : SafeMove.Withdrawal, Amount: 1_000L + (i * 250 % 3_000)))
            .Select(m => (m.Move, m.Amount, Task: Task.Run(async () => { await start.Task; return await safe.MoveAsync(player.Id, m.Move, m.Amount, Guid.NewGuid(), Ct); }, Ct)))
            .ToList();
        start.SetResult();
        await Task.WhenAll(moves.Select(m => m.Task));

        var moved = moves.Where(m => m.Task.Result is SafeMoveOutcome.Moved).ToList();
        Assert.All(moves, m => Assert.True(m.Task.Result is SafeMoveOutcome.Moved or SafeMoveOutcome.ShortOfFunds, $"{m.Task.Result}"));
        var intoSafe = moved.Sum(m => m.Move == SafeMove.Deposit ? m.Amount : -m.Amount);
        var (gold, inSafe) = await BalancesAsync(db, player.Id);
        Assert.Equal(intoSafe, inSafe);
        Assert.Equal(10_000L, gold + inSafe);
        Assert.True(gold >= 0 && inSafe >= 0);
        Assert.Equal(moved.Count, await SafeTransfersAsync(db, player.Id));
        Assert.NotEmpty(moved);
    }

    /// <summary>
    /// A bet takes the coins a deposit wants, at the same instant (server-2d's condition d): exactly one of the two goes through
    /// and the other is refused cleanly — the bet's batch decides on the main balance it locked, the deposit on the ledger's
    /// non-negative rule — never both, never an overdraft. Ten players race in one round.
    /// </summary>
    [Fact]
    public async Task A_bet_racing_a_deposit_for_the_same_coins_lets_exactly_one_of_them_through()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var safe = Safe(db);
        var players = new List<TestPlayer>();
        for (var i = 0; i < 10; i++)
        {
            players.Add(await world.PlayerAsync(10_000, Ct));
        }

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var races = players.Select(player =>
        {
            var bet = TaiXiuWorld.Bet(player, Side.Tai, 8_000);
            return (
                Player: player,
                Bet: bet,
                Batch: Task.Run(async () => { await start.Task; return await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, bet), Ct); }, Ct),
                Deposit: Task.Run(async () => { await start.Task; return await safe.MoveAsync(player.Id, SafeMove.Deposit, 8_000, Guid.NewGuid(), Ct); }, Ct));
        }).ToList();
        start.SetResult();

        foreach (var race in races)
        {
            var batch = await race.Batch;
            var deposit = await race.Deposit;
            var betTaken = batch.Taken.ContainsKey(race.Bet.RequestId);
            if (betTaken)
            {
                Assert.IsType<SafeMoveOutcome.ShortOfFunds>(deposit);
                Assert.Equal((2_000L, 0L), await BalancesAsync(db, race.Player.Id));
            }
            else
            {
                Assert.Equal(BetRefusal.InsufficientFunds, Assert.Contains(race.Bet.RequestId, batch.Refused));
                Assert.IsType<SafeMoveOutcome.Moved>(deposit);
                Assert.Equal((2_000L, 8_000L), await BalancesAsync(db, race.Player.Id));
            }
        }
    }

    /// <summary>
    /// The session dies before the COMMIT of the first attempt: the ledger cannot tell, and says "unknown". The move is sent
    /// again under the SAME key, goes through once, and is answered as moved.
    /// </summary>
    [Fact]
    public async Task An_attempt_the_database_could_not_answer_is_sent_again_under_the_same_key_and_moves_the_coins_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var fault = new OneShotFault(
            LedgerFaultPoint.BeforeCommit,
            async (connection, ct) => Assert.True(await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct)));
        db.Ledger.FaultInjector = fault.InjectAsync;
        var log = new RecordingLogger<PlayerSafe>();
        var request = Guid.NewGuid();

        var outcome = await Safe(db, log: log).MoveAsync(player.Id, SafeMove.Deposit, 2_500, request, Ct);

        Assert.True(fault.Fired);
        Assert.IsType<SafeMoveOutcome.Moved>(outcome);
        Assert.Equal((7_500L, 2_500L), await BalancesAsync(db, player.Id));
        Assert.Equal(1L, await SafeTransfersAsync(db, player.Id));
        Assert.Equal(PlayerSafe.KeyOf(player.Id, request).Value, await KeyOfAsync(db, ((SafeMoveOutcome.Moved)outcome).TransactionId));
        Assert.Single(log.Records, r => r.Level == LogLevel.Warning && r.Message.Contains("may have committed", StringComparison.Ordinal));
    }

    /// <summary>
    /// The case that makes the key matter: the first attempt COMMITTED and its answer was lost. Sent again under the same key,
    /// the ledger finds it applied — a new key would have moved the coins twice.
    /// </summary>
    [Fact]
    public async Task A_commit_whose_answer_was_lost_is_found_applied_by_the_same_key_and_never_moved_twice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var ledger = new SteeredLedger(db.Ledger) { LoseFirstAnswer = true };

        var outcome = Assert.IsType<SafeMoveOutcome.Moved>(await Safe(db, ledger).MoveAsync(player.Id, SafeMove.Deposit, 3_000, Guid.NewGuid(), Ct));

        Assert.Equal(2, ledger.Keys.Count);
        Assert.Equal(ledger.Keys[0], ledger.Keys[1]);
        Assert.Equal((7_000L, 3_000L), (outcome.Gold, outcome.Safe));
        Assert.Equal((7_000L, 3_000L), await BalancesAsync(db, player.Id));
        Assert.Equal(1L, await SafeTransfersAsync(db, player.Id));
    }

    /// <summary>
    /// The lost answer again, for the WHOLE balance: the attempt sent again finds the key applied — it never reaches the funds
    /// check, which would refuse it now that the coins are in the safe. "Short of funds" here would tell the player that
    /// nothing moved.
    /// </summary>
    [Fact]
    public async Task A_lost_answer_for_the_whole_balance_is_found_applied_never_refused_for_funds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var ledger = new SteeredLedger(db.Ledger) { LoseFirstAnswer = true };

        var outcome = Assert.IsType<SafeMoveOutcome.Moved>(await Safe(db, ledger).MoveAsync(player.Id, SafeMove.Deposit, 10_000, Guid.NewGuid(), Ct));

        Assert.Equal((0L, 10_000L), (outcome.Gold, outcome.Safe));
        Assert.Equal((0L, 10_000L), await BalancesAsync(db, player.Id));
        Assert.Equal(1L, await SafeTransfersAsync(db, player.Id));
    }

    /// <summary>
    /// The first attempt may have committed; the next one ends in a way the ledger's contract does not name (review of step 1,
    /// finding 3). That says only that the call stopped: the move is UNKNOWN — an HTTP 503 "try again" would invite a second.
    /// </summary>
    [Fact]
    public async Task A_failure_the_ledger_does_not_name_after_an_attempt_that_may_have_committed_is_unknown()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var ledger = new SteeredLedger(db.Ledger) { LoseFirstAnswer = true, ThenFailWith = new InvalidOperationException("Injected: an error nobody named.") };
        var log = new RecordingLogger<PlayerSafe>();

        var outcome = await Safe(db, ledger, log).MoveAsync(player.Id, SafeMove.Deposit, 1_000, Guid.NewGuid(), Ct);

        Assert.IsType<SafeMoveOutcome.Unknown>(outcome);
        Assert.Equal((9_000L, 1_000L), await BalancesAsync(db, player.Id));
        Assert.Single(log.Records, r => r.Level == LogLevel.Error && r.Exception is InvalidOperationException);
    }

    /// <summary>
    /// An attempt that may have committed, then a database out of reach for every attempt after it: the move is UNKNOWN —
    /// never "nothing moved", which would invite the player to move the coins a second time under a new request.
    /// </summary>
    [Fact]
    public async Task An_unknown_attempt_followed_by_an_unavailable_database_is_unknown_never_nothing_moved()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var claims = 0;
        db.Ledger.FaultInjector = async (point, connection, ct) =>
        {
            if (point == LedgerFaultPoint.AfterKeyClaimed && Interlocked.Increment(ref claims) > 1)
            {
                throw new NpgsqlException("Injected: the database is out of reach.", new TimeoutException());
            }

            if (point == LedgerFaultPoint.BeforeCommit)
            {
                Assert.True(await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
            }
        };
        var log = new RecordingLogger<PlayerSafe>();

        var outcome = await Safe(db, log: log).MoveAsync(player.Id, SafeMove.Deposit, 1_000, Guid.NewGuid(), Ct);

        Assert.IsType<SafeMoveOutcome.Unknown>(outcome);
        Assert.Equal(PlayerSafe.MaxAttempts, claims);
        Assert.Single(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains("UNKNOWN", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_database_unavailable_on_every_attempt_is_unavailable_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var claims = 0;
        db.Ledger.FaultInjector = (point, _, _) =>
        {
            if (point == LedgerFaultPoint.AfterKeyClaimed)
            {
                Interlocked.Increment(ref claims);
                throw new NpgsqlException("Injected: the database is out of reach.", new TimeoutException());
            }

            return Task.CompletedTask;
        };

        var outcome = await Safe(db).MoveAsync(player.Id, SafeMove.Deposit, 1_000, Guid.NewGuid(), Ct);

        Assert.IsType<SafeMoveOutcome.Unavailable>(outcome);
        Assert.Equal(PlayerSafe.MaxAttempts, claims);
        Assert.Equal((10_000L, 0L), await BalancesAsync(db, player.Id));
        Assert.Equal(0L, await SafeTransfersAsync(db, player.Id));
    }

    /// <summary>
    /// The balances answered are the ones the transfer's own entries wrote (server-2d's condition e): another posting moves
    /// the main account right after the commit, before the answer — a second read would answer its balance instead.
    /// </summary>
    [Fact]
    public async Task The_balances_answered_are_the_transfers_own_never_read_again_after_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var ledger = new SteeredLedger(db.Ledger)
        {
            AfterCommit = ct => db.Ledger.PostAsync(Commands.Issue("issue:after-the-move", issuance, player.Main, 1), ct),
        };

        var outcome = Assert.IsType<SafeMoveOutcome.Moved>(await Safe(db, ledger).MoveAsync(player.Id, SafeMove.Deposit, 4_000, Guid.NewGuid(), Ct));

        Assert.Equal((6_000L, 4_000L), (outcome.Gold, outcome.Safe));
        Assert.Equal((6_001L, 4_000L), await BalancesAsync(db, player.Id));
    }

    [Fact]
    public async Task A_player_without_a_safe_is_an_invariant_violation_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using (var insert = db.Admin.CreateCommand(
            """
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            VALUES (777, 1, 'nosafe0777', 'nosafeshow', repeat('h', 20), 'nsafeabc', '777')
            """))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        await Accounts.PlayerAsync(db, 777, 10_000, Ct);
        var transactions = await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction");

        await Assert.ThrowsAsync<LedgerInvariantViolationException>(() => Safe(db).MoveAsync(777, SafeMove.Deposit, 1, Guid.NewGuid(), Ct));

        Assert.Equal(transactions, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(9_007_199_254_740_992)]
    public async Task An_amount_outside_one_to_the_javascript_safe_limit_is_refused_before_the_database_is_asked(long amount)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Safe(db).MoveAsync(player.Id, SafeMove.Deposit, amount, Guid.NewGuid(), Ct));

        Assert.Equal(0L, await SafeTransfersAsync(db, player.Id));
    }

    private static PlayerSafe Safe(TestDatabase db, ILedger? ledger = null, RecordingLogger<PlayerSafe>? log = null) =>
        new(db.App, ledger ?? db.Ledger, TimeProvider.System, (ILogger<PlayerSafe>?)log ?? new RecordingLogger<PlayerSafe>());

    private static async Task<(long Gold, long Safe)> BalancesAsync(TestDatabase db, long playerId)
    {
        var balances = Assert.Single(await db.Ledger.ReadPlayerBalancesAsync([playerId], Ct));
        return (balances.Gold, balances.Safe);
    }

    private static Task<long> SafeTransfersAsync(TestDatabase db, long playerId) =>
        db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.SafeTransfer} AND reference_id = {playerId}");

    private static Task<string> KeyOfAsync(TestDatabase db, long transactionId) =>
        db.ScalarAsync<string>($"SELECT idempotency_key FROM ledger.transaction WHERE id = {transactionId}");

    /// <summary>The transaction's kind, reference and entries (account kind:owner:amount, by account kind).</summary>
    private static async Task<string> DescribeAsync(TestDatabase db, long transactionId)
    {
        await using var command = db.Admin.CreateCommand(
            """
            SELECT format('kind %s, reference %s/%s, entries [%s]', t.kind, t.reference_kind, t.reference_id,
                          string_agg(format('%s:%s:%s', a.kind, a.owner_id, e.amount), ', ' ORDER BY a.kind))
              FROM ledger.transaction AS t
              JOIN ledger.entry AS e ON e.transaction_id = t.id
              JOIN ledger.account AS a ON a.id = e.account_id
             WHERE t.id = $1
             GROUP BY t.id
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = transactionId });
        return (string)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>
    /// The real ledger, with what a test makes happen around a posting it lets through: the first answer lost AFTER its
    /// commit — the one case a new key per attempt would move the coins twice — or another posting right after the commit.
    /// </summary>
    private sealed class SteeredLedger(ILedger inner) : ILedger
    {
        private readonly ConcurrentQueue<IdempotencyKey> _keys = new();
        private int _posts;

        public bool LoseFirstAnswer { get; init; }

        /// <summary>What every posting after the first throws, before it reaches the ledger.</summary>
        public Exception? ThenFailWith { get; init; }

        public Func<CancellationToken, Task>? AfterCommit { get; init; }

        public IReadOnlyList<IdempotencyKey> Keys => [.. _keys];

        public async Task<PostingResult> PostAsync(LedgerCommand command, CancellationToken cancellationToken)
        {
            _keys.Enqueue(command.Key);
            if (ThenFailWith is not null && _keys.Count > 1)
            {
                throw ThenFailWith;
            }

            var posted = await inner.PostAsync(command, cancellationToken);
            if (AfterCommit is not null)
            {
                await AfterCommit(cancellationToken);
            }

            if (LoseFirstAnswer && Interlocked.Increment(ref _posts) == 1)
            {
                throw new LedgerOutcomeUnknownException(command.Key, new IOException("Injected: the answer to the COMMIT was lost."));
            }

            return posted;
        }

        public Task<PostingResult> PostComputedAsync(
            IdempotencyKey key,
            TransactionKind kind,
            LedgerReference? reference,
            string intent,
            IReadOnlyCollection<AccountId> accountsToLock,
            Func<IReadOnlyDictionary<AccountId, long>, IEnumerable<Posting>> compute,
            CancellationToken cancellationToken) =>
            inner.PostComputedAsync(key, kind, reference, intent, accountsToLock, compute, cancellationToken);
    }
}
