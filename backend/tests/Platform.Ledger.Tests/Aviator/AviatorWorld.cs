using Games.Aviator;
using Games.Aviator.Classic;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Aviator;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Aviator;

/// <summary>
/// One database with Aviator's store over it, connected as the RUNTIME role like the hosts: Classic's (2506) unless a test names another
/// game, its rules as <see cref="AviatorVersions"/> gives them unless the test gives its own. Players are real rows; the game's switch, closed by its migration, is
/// opened unless the test keeps it closed. Round times move as the OWNER with the triggers off (<see cref="ShiftAsync"/>) so a
/// test need not wait for a phase; everything that decides still reads the database's clock.
/// </summary>
internal sealed class AviatorWorld
{
    public const short GameId = ClassicRules.GameId;

    private AviatorWorld(TestDatabase db, IConfiguration? configuration, short game, AviatorVersion version)
    {
        Db = db;
        Game = game;
        Version = version;
        Store = new AviatorRoundStore(db.App, db.Ledger, TimeProvider.System, game, version, configuration);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    /// <summary>The version this world plays: <see cref="GameId"/> unless the test named another.</summary>
    public short Game { get; }

    /// <summary>The rules its store plays the game under.</summary>
    public AviatorVersion Version { get; }

    public AviatorRoundStore Store { get; }

    /// <summary>The game's history reads, made when asked for: only a version of the line has them (a gid no version has throws).</summary>
    public AviatorHistoryStore History => new(Db.App, Game);

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    /// <summary>The lab gate down: a store made with it applies the admin's levers.</summary>
    public static IConfiguration SignUpClosed { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    /// <param name="game">The version's canonical id; Classic's by default.</param>
    /// <param name="open">False: the game's switch stays as its migration left it.</param>
    /// <param name="version">The rules the store plays the game under; the game's own (<see cref="AviatorVersions"/>) when null.</param>
    public static async Task<AviatorWorld> CreateAsync(
        TestDatabase db, CancellationToken cancellationToken, IConfiguration? configuration = null, short game = GameId, bool open = true,
        AviatorVersion? version = null)
    {
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(game, open: true, "the tests", "open for the tests", cancellationToken));
        }

        return new AviatorWorld(db, configuration, game, version ?? AviatorVersions.Of(game));
    }

    public async Task<AviatorLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    public async Task<AviatorRoundRecord> OpenAsync(AviatorLease lease, CancellationToken cancellationToken = default) =>
        await Store.OpenAsync(lease, Version.Schedule, 42, cancellationToken)
        ?? throw new InvalidOperationException("The round did not open.");

    /// <summary>
    /// A pop asked of <paramref name="game"/>'s round taking bets, on <paramref name="gate"/>, as the admin panel asks it: JackpotPopAdmin
    /// connected as backoffice_app, through the game's ask function (game.admin_ask_aviator_jackpot, V203) — sign-up closed, the game's
    /// jackpot switch on, asked by the admin "owner" (its row written the first time).
    /// </summary>
    public static async Task<JackpotPopAsked> AskPopAsync(
        TestDatabase db, CancellationToken cancellationToken, short game = GameId, int gate = AviatorRoundStore.JackpotGate)
    {
        var owner = await db.ScalarAsync<long>(
            """
            WITH added AS (
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret)
                VALUES ('owner', 'owner', 'AQAAAAIAAYagAAAAEPlaceholderHashForGameTestsOnly==', decode(repeat('00', 40), 'hex'))
                ON CONFLICT (username) DO NOTHING
                RETURNING id)
            SELECT id FROM added
            UNION ALL
            SELECT id FROM backoffice.admin_user WHERE username = 'owner'
            LIMIT 1
            """);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false", [$"Jackpot:Games:{game}:Enabled"] = "true" })
            .Build();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        return await new JackpotPopAdmin(backoffice, configuration).AskAsync(game, gate, room: null, owner, "owner", note: null, ip: null, cancellationToken);
    }

    public static AviatorBetRequest Bet(TestPlayer player, int panel, long stake, int? auto = null) =>
        new(player.Id, player.LoginId, panel, stake, auto);

    /// <summary>Closes the round and starts its flight at <paramref name="crashRate"/>, then moves it <paramref name="flownMs"/> into the flight.</summary>
    public async Task LiftAsync(AviatorLease lease, long roundId, int crashRate, long flownMs = 0, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, TimeSpan.FromSeconds(12), cancellationToken);
        Assert.True(await Store.CloseAsync(lease, roundId, cancellationToken));
        Assert.True(await Store.FlyAsync(lease, roundId, new AviatorFlightDraw(crashRate, 99), cancellationToken));
        if (flownMs > 0)
        {
            await ShiftAsync(roundId, TimeSpan.FromMilliseconds(flownMs), cancellationToken);
        }
    }

    /// <summary>Moves the round past its crash time — any crash: Classic's cap is 126.7 s into the flight — and settles it.</summary>
    public async Task CrashAsync(AviatorLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, TimeSpan.FromSeconds(200), cancellationToken);
        Assert.True(await Store.SettleAsync(lease, roundId, cancellationToken));
    }

    /// <summary>
    /// Moves every instant of a round <paramref name="back"/> in time, and the lease's stamp with it: whoever holds the lease was
    /// there all along.
    /// </summary>
    public async Task ShiftAsync(long roundId, TimeSpan back, CancellationToken cancellationToken = default)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var update = new NpgsqlCommand(
            """
            UPDATE game.aviator_round
               SET opens_at = opens_at - $2 * interval '1 millisecond', closes_at = closes_at - $2 * interval '1 millisecond',
                   flies_at = flies_at - $2 * interval '1 millisecond', ends_at = ends_at - $2 * interval '1 millisecond',
                   closed_at = closed_at - $2 * interval '1 millisecond', flying_at = flying_at - $2 * interval '1 millisecond',
                   crash_at = crash_at - $2 * interval '1 millisecond', settled_at = settled_at - $2 * interval '1 millisecond',
                   voided_at = voided_at - $2 * interval '1 millisecond'
             WHERE id = $1
            """,
            connection,
            transaction))
        {
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
        }

        await using (var bets = new NpgsqlCommand(
            "UPDATE game.aviator_bet SET cashed_at = cashed_at - $2 * interval '1 millisecond' WHERE round_id = $1",
            connection,
            transaction))
        {
            bets.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            bets.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            await bets.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var lease = new NpgsqlCommand(
            "UPDATE game.lease SET acquired_at = acquired_at - $1 * interval '1 millisecond' WHERE game_id = $2",
            connection,
            transaction))
        {
            lease.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            lease.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = Game });
            await lease.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one.</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.AviatorRoundEscrow, roundId, cancellationToken);

    /// <summary>The house capital: 0 when the account was never opened.</summary>
    public Task<long> HouseCapitalAsync() =>
        Db.ScalarAsync<long>($"SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = {(short)AccountKind.HouseCapital}), 0)");

    public async Task<AviatorBetRow> BetRowAsync(long roundId, long playerId, int panel, CancellationToken cancellationToken = default)
    {
        var rows = await Store.ReadRoundBetsAsync(roundId, cancellationToken);
        return rows.Single(b => b.PlayerId == playerId && b.Panel == panel);
    }

    /// <summary>The round's ledger transactions, by kind.</summary>
    public Task<long> TransactionsAsync(long roundId, TransactionKind kind) => Db.ScalarAsync<long>(
        $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.AviatorRound} AND reference_id = {roundId} AND kind = {(short)kind}");

    /// <summary>Every transaction of the game's rounds sums to zero, entry by entry, and returns how many there are.</summary>
    public async Task<long> AssertBooksBalanceAsync()
    {
        var unbalanced = await Db.ScalarAsync<long>(
            $"""
            SELECT count(*) FROM (SELECT t.id FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id
                                   WHERE t.reference_kind = {LedgerReferenceKind.AviatorRound} GROUP BY t.id HAVING sum(e.amount) <> 0) AS x
            """);
        Assert.Equal(0, unbalanced);
        return await Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.AviatorRound}");
    }
}
