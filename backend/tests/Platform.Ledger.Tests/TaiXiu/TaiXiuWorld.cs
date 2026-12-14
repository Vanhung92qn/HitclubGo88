using Games.TaiXiu;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>A Tài Xỉu player as the tests use it: its id, its live login and its main account.</summary>
internal sealed record TestPlayer(long Id, long LoginId, AccountId Main);

internal static class TaiXiuStoreTestExtensions
{
    /// <summary>
    /// Settles a closed round NOW, without the delay a driver leaves the client to reveal the dice: what every test means
    /// but those of the settlement's time (they name the delay).
    /// </summary>
    public static Task<bool> SettleAsync(this ITaiXiuRoundStore store, TaiXiuLease lease, long roundId, CancellationToken cancellationToken) =>
        store.SettleAsync(lease, roundId, TimeSpan.Zero, cancellationToken);
}

/// <summary>
/// One database with Tài Xỉu's store over it, connected as the RUNTIME role like the hosts. Players are real rows —
/// identity.player, a live identity.login, main and safe accounts, coins issued — because bets join them in the money
/// transaction (the third money check). Rounds are opened through the store; <see cref="MakeDueAsync"/> moves a round's
/// times back as the OWNER (the transition trigger allows no other update), so a test need not wait for a real close —
/// and <see cref="MakePaidAsync"/> does the same for the paying time the database holds the next opening to.
/// </summary>
internal sealed class TaiXiuWorld(TestDatabase db)
{
    public static readonly RoundParameters Parameters = new(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 200, 1_000);

    public TestDatabase Db { get; } = db;

    // Set-result runs only while sign-up is closed (the lab gate); the store the tests drive is told so, so a pending
    // override applies at a close as it would in the sandbox.
    private static readonly IConfiguration LabClosed = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    public TaiXiuRoundStore Store { get; } = new(db.App, db.Ledger, TimeProvider.System, TaiXiuClassicGame.GameId, LabClosed);

    private static long _nextPlayer = 9_000;

    public async Task<TaiXiuLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    /// <summary>The next round, opened now: the last one's paying time is taken as over (<see cref="MakePaidAsync"/>).</summary>
    public async Task<RoundRecord> OpenAsync(TaiXiuLease lease, CancellationToken cancellationToken = default)
    {
        await MakePaidAsync(cancellationToken);
        return await Store.OpenAsync(lease, Parameters, cancellationToken) ?? throw new InvalidOperationException("The round did not open.");
    }

    /// <summary>
    /// Moves the close of a settled round still in its paying time back by that time: the next round may open now. As the
    /// OWNER with the triggers off, like <see cref="MakeDueAsync"/> — a closed round keeps its close time for everyone else.
    /// </summary>
    public async Task MakePaidAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var update = new NpgsqlCommand(
            """
            UPDATE game.round
               SET closed_at = closed_at - pay_ms * interval '1 millisecond'
             WHERE status = 3 AND clock_timestamp() < closed_at + pay_ms * interval '1 millisecond'
            """,
            connection,
            transaction))
        {
            await update.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>A player with a live login and <paramref name="funds"/> coins in its main account.</summary>
    public async Task<TestPlayer> PlayerAsync(long funds, CancellationToken cancellationToken = default)
    {
        var id = Interlocked.Increment(ref _nextPlayer);
        await using (var insert = Db.Admin.CreateCommand(
            """
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            VALUES ($1, 1, 'user' || $1, 'name' || $1, repeat('h', 20), $2, text2ltree($1::text))
            """))
        {
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = id });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = InviteCode(id) });
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        var login = await LoginAsync(id, cancellationToken);
        await Db.Ledger.EnsureAccountAsync(AccountKind.PlayerSafe, id, cancellationToken);
        var main = await Accounts.PlayerAsync(Db, id, funds, cancellationToken);
        return new TestPlayer(id, login, main);
    }

    /// <summary>A live login of the player (another device, or the same one again).</summary>
    public async Task<long> LoginAsync(long playerId, CancellationToken cancellationToken = default)
    {
        await using var insert = Db.Admin.CreateCommand(
            """
            INSERT INTO identity.login (player_id, handle, created_at, last_used_at, expires_at)
            VALUES ($1, 'ws_' || substr(md5(random()::text), 1, 22), now() - interval '1 hour', now(), now() + interval '1 day')
            RETURNING id
            """);
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        return (long)(await insert.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>Ends a login as a sign-out does.</summary>
    public async Task RevokeAsync(long loginId, CancellationToken cancellationToken = default)
    {
        await using var update = Db.Admin.CreateCommand("UPDATE identity.login SET revoked_at = now(), revoke_reason = 1 WHERE id = $1");
        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = loginId });
        await update.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Moves an open round an hour back in time: due to close, never to take a bet again. The lease moves back with it:
    /// whoever holds it now was there, an hour ago, when the round had to close (a lease taken AFTER this call was not).
    /// </summary>
    public async Task MakeDueAsync(long roundId, CancellationToken cancellationToken = default)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var update = new NpgsqlCommand(
            "UPDATE game.round SET opens_at = opens_at - interval '1 hour', closes_at = closes_at - interval '1 hour' WHERE id = $1 AND status = 1",
            connection,
            transaction))
        {
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
        }

        await using (var lease = new NpgsqlCommand("UPDATE game.lease SET acquired_at = acquired_at - interval '1 hour'", connection, transaction))
        {
            await lease.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Moves an open round's close time to <paramref name="fromNow"/> from now on the database's clock, its opening with
    /// it (as the OWNER, like <see cref="MakeDueAsync"/>; the lease is left alone: whoever holds it was there before).
    /// For a round on the edge of its close.
    /// </summary>
    public async Task CloseInAsync(long roundId, TimeSpan fromNow, CancellationToken cancellationToken = default)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var update = new NpgsqlCommand(
            """
            UPDATE game.round AS r
               SET opens_at = edge.at - r.bet_ms * interval '1 millisecond', closes_at = edge.at
              FROM (SELECT clock_timestamp() + $2 * interval '1 millisecond' AS at) AS edge
             WHERE r.id = $1 AND r.status = 1
            """,
            connection,
            transaction))
        {
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)fromNow.TotalMilliseconds });
            Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Lets the lease run out now, as that of a host that died — or stopped renewing — a lifetime ago: any host may take
    /// it, and whoever does is stamped with the time it took it.
    /// </summary>
    public async Task ExpireLeaseAsync(CancellationToken cancellationToken = default)
    {
        await using var expire = Db.Admin.CreateCommand("UPDATE game.lease SET expires_at = clock_timestamp() - interval '1 second' WHERE game_id = $1");
        expire.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = TaiXiuClassicGame.GameId });
        Assert.Equal(1, await expire.ExecuteNonQueryAsync(cancellationToken));
    }

    public static BetRequest Bet(TestPlayer player, Side side, long amount) =>
        new(Guid.NewGuid(), player.LoginId, player.Id, side, amount);

    public static BetBatch Batch(long roundId, params BetRequest[] bets) =>
        new(roundId, $"test-{Guid.NewGuid():N}", bets);

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>
    /// What the round's escrow holds — NULL when the round has no escrow account: a round nobody bet in never gets one
    /// (the account is made by the first batch that is taken). So an assertion tells "emptied" (0) from "never there"
    /// (null): a settlement that paid out of nothing does not pass for one that emptied its escrow (review P5.6
    /// round 3, M3-6).
    /// </summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.RoundEscrow, roundId, cancellationToken);

    public Task<long> HouseRakeAsync(CancellationToken cancellationToken = default) =>
        Db.ScalarAsync<long>("SELECT balance FROM ledger.account WHERE kind = 30");

    /// <summary>An invite code of the allowed alphabet, unique per id.</summary>
    private static string InviteCode(long id)
    {
        const string Alphabet = "23456789abcdefghjkmnpqrstuvwxyz";
        var code = new char[8];
        var value = id;
        for (var i = 7; i >= 0; i--)
        {
            code[i] = Alphabet[(int)(value % Alphabet.Length)];
            value /= Alphabet.Length;
        }

        return new string(code);
    }
}
