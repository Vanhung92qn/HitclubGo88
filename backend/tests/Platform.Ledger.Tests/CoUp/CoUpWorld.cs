using Games.CoUp;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.CoUp;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.CoUp;

/// <summary>
/// One database with Cờ Úp's store over it, connected as the RUNTIME role like the hosts. Players are real rows (made the way Tài
/// Xỉu's tests make them); the game's switch, closed by its migration, is opened. Times move as the OWNER with the triggers off
/// (<see cref="ShiftAsync"/>) so a test need not wait; a round's arrangement can be set to the standard one so that a recorded game
/// plays the same through the store (<see cref="RecordedGame"/>).
/// </summary>
internal sealed class CoUpWorld
{
    public const short GameId = 402;

    public const long Stake = 10_000;

    public const long Funds = 1_000_000;

    private CoUpWorld(TestDatabase db)
    {
        Db = db;
        Store = new CoUpStore(db.App, db.Ledger, GameId, new FirstRandom());
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public CoUpStore Store { get; }

    public TaiXiuWorld Players { get; }

    public static CoUpGroup Group { get; } = new(Stake, 5);

    public static async Task<CoUpWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new CoUpWorld(db);
    }

    public async Task<CoUpLease> LeaseAsync(CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync("host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    /// <summary>Two funded players paired at one table of the group, both confirmed: the table is due to open its round.</summary>
    public async Task<(long Table, TestPlayer First, TestPlayer Second)> PairedAsync(long funds = Funds, CancellationToken cancellationToken = default)
    {
        var first = await Players.PlayerAsync(funds, cancellationToken);
        var second = await Players.PlayerAsync(funds, cancellationToken);
        var a = await Store.SitInGroupAsync(first.Id, Group, cancellationToken);
        var b = await Store.SitInGroupAsync(second.Id, Group, cancellationToken);
        Assert.True(a.Done && b.Done, $"{a} {b}");
        Assert.Equal(a.TableId, b.TableId);
        Assert.True((await Store.ConfirmAsync(first.Id, cancellationToken)).Done);
        Assert.True((await Store.ConfirmAsync(second.Id, cancellationToken)).Done);
        return (a.TableId!.Value, first, second);
    }

    /// <summary>
    /// A round opened and playable: ten stakes of each in the escrow, the arrangement set to <paramref name="truth"/> (standard by
    /// default), the preparing phase passed. The first seated is Red (the store's lot draws 0).
    /// </summary>
    public async Task<(long Table, long Round, TestPlayer Red, TestPlayer Black)> PlayingAsync(CoUpLease lease, Arrangement? truth = null, long funds = Funds,
        CancellationToken cancellationToken = default)
    {
        var (table, first, second) = await PairedAsync(funds, cancellationToken);
        Assert.Equal(CoUpStart.Started, await Store.StartRoundAsync(lease, table, cancellationToken));
        var round = await Db.ScalarAsync<long>($"SELECT id FROM game.coup_round WHERE table_id = {table}");
        await AsOwnerAsync($"UPDATE game.coup_round SET arrangement = '{(truth ?? Arrangement.Standard()).Encode()}' WHERE id = {round}", cancellationToken);
        await ShiftAsync(table, CoUpTiming.Prepare + TimeSpan.FromSeconds(1), cancellationToken);
        Assert.True(await Store.AdvanceAsync(lease, table, cancellationToken));
        var red = await Db.ScalarAsync<long>($"SELECT red_player FROM game.coup_round WHERE id = {round}");
        return red == first.Id ? (table, round, first, second) : (table, round, second, first);
    }

    /// <summary>Plays the moves through the store, alternating from Red; every one must be taken.</summary>
    public async Task PlayAsync(TestPlayer red, TestPlayer black, IEnumerable<Move> moves, CancellationToken cancellationToken = default)
    {
        var turn = 0;
        foreach (var move in moves)
        {
            var player = turn++ % 2 == 0 ? red : black;
            var answer = await Store.PlayAsync(player.Id, move, Command(), cancellationToken);
            Assert.True(answer.Done, $"move {turn} {move}: {answer.Refusal}");
        }
    }

    public static string Command() => Guid.NewGuid().ToString();

    public static Move M(string from, string to) => new(Notation.Square(from), Notation.Square(to));

    /// <summary>Moves a table's phase times and its live round's times back, and its seats' last sightings, so that what waits is due.</summary>
    public Task ShiftAsync(long tableId, TimeSpan back, CancellationToken cancellationToken = default) =>
        AsOwnerAsync(
            $"""
            UPDATE game.coup_table SET phase_at = phase_at - interval '{back.TotalMilliseconds} milliseconds',
                                       phase_until = phase_until - interval '{back.TotalMilliseconds} milliseconds' WHERE id = {tableId};
            UPDATE game.coup_round SET started_at = started_at - interval '{back.TotalMilliseconds} milliseconds',
                                       turn_at = turn_at - interval '{back.TotalMilliseconds} milliseconds',
                                       offer_at = offer_at - interval '{back.TotalMilliseconds} milliseconds'
             WHERE table_id = {tableId} AND status IN (1, 2);
            """,
            cancellationToken);

    /// <summary>The seats' last sightings moved back: nobody watched them for that long.</summary>
    public Task ForgetSeatsAsync(long tableId, TimeSpan back, CancellationToken cancellationToken = default) =>
        AsOwnerAsync($"UPDATE game.coup_seat SET last_seen_at = last_seen_at - interval '{back.TotalMilliseconds} milliseconds' WHERE table_id = {tableId} AND left_at IS NULL",
            cancellationToken);

    /// <summary>A statement as the owner with triggers off (session_replication_role = replica): a test's way to move time or set a secret.</summary>
    public async Task AsOwnerAsync(string statement, CancellationToken cancellationToken = default)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = new NpgsqlCommand(statement, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public Task<long> BalanceAsync(TestPlayer player, CancellationToken cancellationToken = default) => Db.Ledger.GetBalanceAsync(player.Main, cancellationToken);

    /// <summary>The round's escrow; null when it never had one.</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.CoUpRoundEscrow, roundId, cancellationToken);

    public async Task<long> HouseRakeAsync() =>
        await Db.ScalarAsync<long?>("SELECT balance FROM ledger.account WHERE kind = 30") ?? 0;

    public Task<short> StatusAsync(long roundId) => Db.ScalarAsync<short>($"SELECT status FROM game.coup_round WHERE id = {roundId}");

    public Task<short> PhaseAsync(long tableId) => Db.ScalarAsync<short>($"SELECT phase FROM game.coup_table WHERE id = {tableId}");

    public async Task<CoUpLeave?> LeftAsync(TestPlayer player)
    {
        var reason = await Db.ScalarAsync<short>($"SELECT coalesce((SELECT left_reason FROM game.coup_seat WHERE player_id = {player.Id} ORDER BY id DESC LIMIT 1), -1)::smallint");
        return reason < 0 ? null : (CoUpLeave)reason;
    }

    /// <summary>The store's random source for tests: always the first choice (Red is the first seated; shuffles are overwritten).</summary>
    private sealed class FirstRandom : IRandomSource
    {
        private int _codes;

        public int NextBelow(int exclusiveMax) => exclusiveMax == 10_000 ? _codes++ % exclusiveMax : 0;
    }
}

/// <summary>
/// A game played by the pure rules with the standard arrangement, from a seed, kept when it ends as wanted: the store must end the
/// same game the same way (its moves replayed through <see cref="CoUpStore.PlayAsync"/>).
/// </summary>
internal sealed record RecordedGame(IReadOnlyList<Move> Moves, RoundEnd End, Round Round)
{
    public static RecordedGame Find(Func<Round, bool> wanted, int maxPlies = 400)
    {
        for (var seed = 0; seed < 5_000; seed++)
        {
            var random = new Random(seed);
            var round = Round.Start();
            var moves = new List<Move>();
            var truth = Arrangement.Standard();
            while (round.End is null && moves.Count < maxPlies)
            {
                var legal = global::Games.CoUp.Moves.Legal(round.Board, round.ToMove);
                var captures = legal.Where(m => round.Board[m.To] is not null).ToList();
                var pool = captures.Count > 0 && random.Next(3) > 0 ? captures : legal;
                var move = pool[random.Next(pool.Count)];
                if (round.Play(round.ToMove, move, truth).Accepted)
                {
                    moves.Add(move);
                }
            }

            if (round.End is not null && wanted(round))
            {
                return new RecordedGame(moves, round.End, round);
            }
        }

        throw new InvalidOperationException("No seed gave the wanted game.");
    }
}
