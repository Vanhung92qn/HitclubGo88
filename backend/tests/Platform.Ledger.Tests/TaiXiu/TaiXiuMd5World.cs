using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.HouseFund;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Md5;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// One database with Tài Xỉu MD5's store over it (2100), as the runtime role: the family's world for its players and its clock moves
/// (<see cref="TaiXiuWorld"/>), the game's switch opened. The house pays the game out of its capital (the owner, 2026-12-17): nothing to
/// fill. The game's fund and its moves stay until step 4 drops them, and so do their helpers here.
/// </summary>
internal sealed class TaiXiuMd5World
{
    public const short GameId = 2100;

    public static readonly RoundParameters Parameters = new(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 0, 1_000);

    public static readonly Md5Limits Caps = new(500_000_000, 1_000_000_000);

    // The levers run only while sign-up is closed (the lab gate).
    private static readonly IConfiguration LabClosed = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    private static long _nextMove;

    public TaiXiuMd5World(TestDatabase db, IRandomSource? draws = null, Md5Limits? caps = null)
    {
        Db = db;
        Family = new TaiXiuWorld(db);
        Store = new TaiXiuMd5RoundStore(db.App, db.Ledger, TimeProvider.System, GameId, caps ?? Caps, LabClosed, draws);
        Funds = new HouseFundStore(db.App, db.Ledger, NullLogger<HouseFundStore>.Instance);
    }

    public TestDatabase Db { get; }

    /// <summary>The family's world: its players, logins and clock moves serve every version.</summary>
    public TaiXiuWorld Family { get; }

    public TaiXiuMd5RoundStore Store { get; }

    public HouseFundStore Funds { get; }

    /// <summary>The game's switch opened, as the operator opens it, and the lease taken.</summary>
    public async Task<TaiXiuLease> StartAsync(CancellationToken cancellationToken = default)
    {
        await AdminAsync($"UPDATE game.game_switch SET open = true WHERE game_id = {GameId}", cancellationToken);
        return await Store.TryAcquireLeaseAsync("host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
            ?? throw new InvalidOperationException("The lease is held elsewhere.");
    }

    /// <summary>A move written as the admin writes one, carried out by the worker's store.</summary>
    public async Task<HouseFundMoveOutcome> MoveAsync(long amount, CancellationToken cancellationToken = default)
    {
        var id = await WriteMoveAsync(amount, cancellationToken);
        return await Funds.MoveAsync(new HouseFundMove(id, GameId, amount), cancellationToken);
    }

    /// <summary>A move written as the admin writes one, left waiting.</summary>
    public async Task<long> WriteMoveAsync(long amount, CancellationToken cancellationToken = default)
    {
        await using var insert = Db.Admin.CreateCommand(
            "INSERT INTO game.house_fund_move (game_id, amount, requested_by, note, request_id) VALUES ($1, $2, 'admin:tester', $3, gen_random_uuid()) RETURNING id");
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = amount });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = $"test move {Interlocked.Increment(ref _nextMove)}" });
        return (long)(await insert.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>The next round, opened now (the last one's paying time taken as over).</summary>
    public async Task<RoundRecord> OpenAsync(TaiXiuLease lease, CancellationToken cancellationToken = default)
    {
        await Family.MakePaidAsync(cancellationToken);
        return await Store.OpenAsync(lease, Parameters, cancellationToken) ?? throw new InvalidOperationException("The round did not open.");
    }

    /// <summary>Closes the round now (moved due first) — with whatever dice: the store plays its own.</summary>
    public async Task CloseAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        await Family.MakeDueAsync(roundId, cancellationToken);
        Assert.True(await Store.CloseAsync(lease, roundId, new Dice(1, 1, 1), cancellationToken));
    }

    public Task<AccountId> FundAccountAsync(CancellationToken cancellationToken = default) =>
        HouseFundStore.FundOfAsync(Db.App, GameId, cancellationToken);

    public async Task<long> FundAsync(CancellationToken cancellationToken = default) =>
        await Db.Ledger.GetBalanceAsync(await FundAccountAsync(cancellationToken), cancellationToken);

    /// <summary>The house's capital: one account, a singleton (V002), which may go below zero.</summary>
    public Task<AccountId> CapitalAccountAsync(CancellationToken cancellationToken = default) =>
        Db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken);

    public async Task<long> CapitalAsync(CancellationToken cancellationToken = default) =>
        await Db.Ledger.GetBalanceAsync(await CapitalAccountAsync(cancellationToken), cancellationToken);

    /// <summary>What the round's own transactions (reference: the round) moved the house's capital by, all told.</summary>
    public Task<long> CapitalMovedByAsync(long roundId) =>
        Db.ScalarAsync<long>(
            $"""
            SELECT coalesce(sum(e.amount), 0)::bigint
              FROM ledger.transaction AS t
              JOIN ledger.entry AS e ON e.transaction_id = t.id
              JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = {(short)AccountKind.HouseCapital}
             WHERE t.reference_kind = {(short)LedgerReferenceKind.GameRound} AND t.reference_id = {roundId}
            """);

    /// <summary>The entries the game's fund ever had: none since the house pays out of its capital, but for a move's.</summary>
    public Task<long> FundEntriesAsync() =>
        Db.ScalarAsync<long>("SELECT count(*) FROM ledger.entry AS e JOIN game.house_fund AS f ON f.account_id = e.account_id");

    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) => Family.EscrowAsync(roundId, cancellationToken);

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) => Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The commitment's book as the database holds it.</summary>
    public async Task<(long ReturnTai, long ReturnXiu, long Reserve)> BookAsync(long roundId, CancellationToken cancellationToken = default)
    {
        await using var read = Db.Admin.CreateCommand("SELECT return_tai, return_xiu, reserve FROM game.taixiu_md5_round WHERE round_id = $1");
        read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
        await using var reader = await read.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
    }

    /// <summary>The dice and key the commitment holds, read as the owner.</summary>
    public async Task<(Dice Dice, string Key, string Md5)> CommitmentAsync(long roundId, CancellationToken cancellationToken = default)
    {
        await using var read = Db.Admin.CreateCommand("SELECT die1, die2, die3, key, md5 FROM game.taixiu_md5_round WHERE round_id = $1");
        read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
        await using var reader = await read.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return (new Dice(reader.GetInt16(0), reader.GetInt16(1), reader.GetInt16(2)), reader.GetString(3), reader.GetString(4));
    }

    public async Task AdminAsync(string sql, CancellationToken cancellationToken = default)
    {
        await using var command = Db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>A change no role but the owner may make, past the triggers: what a bug upstream would leave.</summary>
    public async Task CorruptAsync(string sql, CancellationToken cancellationToken = default)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.True(await command.ExecuteNonQueryAsync(cancellationToken) >= 1, $"Nothing changed: {sql}");
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>The reconciler of the hosts, run once.</summary>
    public async Task<ReconciliationReport> ReconcileAsync(CancellationToken cancellationToken = default) =>
        await new LedgerReconciler(
                Db.App,
                new OutboxMonitor(Db.App),
                Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                new RecordingLogger<LedgerReconciler>())
            .RunAsync(cancellationToken);

    public static BetRequest Bet(TestPlayer player, Side side, long amount) => TaiXiuWorld.Bet(player, side, amount);

    public static BetRequest AllIn(TestPlayer player, Side side, long claimed) =>
        new(Guid.NewGuid(), player.LoginId, player.Id, side, claimed, AllIn: true);

    public static BetBatch Batch(long roundId, params BetRequest[] bets) => TaiXiuWorld.Batch(roundId, bets);
}

/// <summary>
/// The draws of the rounds opened, in order: each round's dice as given, then a key — so a test knows what a round will show. Each draw
/// is three faces and <see cref="Md5Commitment.KeyLength"/> key characters (<see cref="Md5RoundDraw.Draw"/>); a round past the dice given
/// draws nothing.
/// </summary>
internal sealed class StackedDraws(params Dice[] dice) : IRandomSource
{
    private const int PerDraw = 3 + Md5Commitment.KeyLength;
    private int _calls;

    public int NextBelow(int exclusiveMax)
    {
        var call = Interlocked.Increment(ref _calls) - 1;
        var (draw, at) = (call / PerDraw, call % PerDraw);
        if (draw >= dice.Length)
        {
            throw new InvalidOperationException($"No dice given for draw {draw}.");
        }

        return at switch
        {
            0 => dice[draw].First - 1,
            1 => dice[draw].Second - 1,
            2 => dice[draw].Third - 1,
            _ => (call * 7 + draw) % exclusiveMax,
        };
    }
}
