using Games.LoDe;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.LoDe;

/// <summary>
/// One database with Lô Đề's store over it, connected as the RUNTIME role like the hosts. Players are real rows (made the
/// way Tài Xỉu's tests make them, <see cref="TaiXiuWorld.PlayerAsync"/>); both games' switches, closed by V130, are opened.
/// A draw's times move as the OWNER with the triggers off (<see cref="MakeDueAsync"/>) — the update trigger lets nobody else
/// touch a schedule — so a test need not wait for a close.
/// </summary>
internal sealed class LoDeWorld
{
    public const short Nhanh = 303;
    public const short Classic = 302;

    /// <summary>The North draw of 28 October 2026 as published: lô 75, 41 and 61 twice (Games.LoDe.Tests' TestSheets).</summary>
    public static readonly PrizeSheet North28Oct2026 = new(
        SheetLayout.North,
        [
            "74175", "18190", "62731", "30468", "95839", "63573", "61608", "11741", "53427", "95088",
            "4748", "4683", "0750", "5861", "5728", "8517", "1385", "6152", "3575", "1561", "001", "997", "249",
            "58", "30", "05", "41",
        ]);

    private LoDeWorld(TestDatabase db)
    {
        Db = db;
        Store = new LoDeDrawStore(db.App, db.Ledger, TimeProvider.System);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public LoDeDrawStore Store { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    public static async Task<LoDeWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        var switches = new GameSwitchStore(db.App);
        Assert.NotNull(await switches.SetAsync(Nhanh, open: true, "the tests", "open for the tests", cancellationToken));
        Assert.NotNull(await switches.SetAsync(Classic, open: true, "the tests", "open for the tests", cancellationToken));
        return new LoDeWorld(db);
    }

    public async Task<LoDeLease> LeaseAsync(short gameId = Nhanh, string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(gameId, host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    /// <summary>A draw of the one-minute stream of 28 October 2026, open since a minute ago, closing in five.</summary>
    public static LoDeDrawPlan Plan(int sequence = 754, string stream = "60", TimeSpan? closesIn = null)
    {
        var now = DateTimeOffset.UtcNow;
        var closes = now + (closesIn ?? TimeSpan.FromMinutes(5));
        return new LoDeDrawPlan(
            stream, DrawStreamSchedule.KeyOf(new DateOnly(2026, 10, 28), sequence), new DateOnly(2026, 10, 28), Region.North,
            now - TimeSpan.FromMinutes(1), closes, closes + TimeSpan.FromSeconds(18));
    }

    public async Task<LoDeDrawRecord> OpenAsync(LoDeLease lease, LoDeDrawPlan? plan = null, CancellationToken cancellationToken = default) =>
        await Store.OpenAsync(lease, plan ?? Plan(), cancellationToken) ?? throw new InvalidOperationException("The draw did not open.");

    public static LoDeTicketOrder Order(TestPlayer player, long drawId, short category, long unit, long total, params string[] numbers) =>
        new(Guid.NewGuid(), Nhanh, drawId, player.Id, player.LoginId, category, numbers, unit, total);

    /// <summary>
    /// Moves a draw's close a second into the past and its settlement time <paramref name="settleIn"/> from now (a second
    /// ago by default) — as the owner, its triggers off: the draw is still open and due.
    /// </summary>
    public async Task MakeDueAsync(long drawId, TimeSpan? settleIn = null, CancellationToken cancellationToken = default)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var update = new NpgsqlCommand(
            """
            UPDATE game.lode_draw
               SET opens_at = least(opens_at, now() - interval '2 minutes'),
                   closes_at = now() - interval '1 second',
                   settles_at = greatest(now() - interval '1 second', now() + $2 * interval '1 millisecond')
             WHERE id = $1
            """,
            connection,
            transaction))
        {
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = drawId });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)(settleIn ?? TimeSpan.FromSeconds(-1)).TotalMilliseconds });
            Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>A statement as the RUNTIME role, as a host would send it.</summary>
    public async Task ExecuteAsAppAsync(string sql, CancellationToken cancellationToken = default)
    {
        await using var command = Db.App.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The draw's escrow: null when it never had one.</summary>
    public Task<long?> EscrowAsync(long drawId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.LoDeDrawEscrow, drawId, cancellationToken);

    public async Task<long> HouseCapitalAsync() =>
        await Db.ScalarAsync<long?>($"SELECT balance FROM ledger.account WHERE kind = {(short)AccountKind.HouseCapital}") ?? 0;

    /// <summary>The ledger transactions of a draw, by kind: "20:2 21:1" is two sales and one settlement.</summary>
    public Task<string> TransactionsAsync(long drawId) => Db.ScalarAsync<string>(
        $"""
        SELECT coalesce(string_agg(k.kind::text || ':' || k.n::text, ' ' ORDER BY k.kind), '')
          FROM (SELECT t.kind, count(*) AS n FROM ledger.transaction AS t
                 WHERE t.reference_kind = {LedgerReferenceKind.LoDeDraw} AND t.reference_id = {drawId}
                 GROUP BY t.kind) AS k
        """);
}

/// <summary>Gives the same sheet at every close, and remembers the tickets it was shown.</summary>
internal sealed class FixedSheet(PrizeSheet sheet) : ILoDeSheetChooser
{
    public IReadOnlyList<Ticket>? Seen { get; private set; }

    public (PrizeSheet Sheet, LoDeSheetSource From) Choose(LoDeDrawRecord draw, IReadOnlyList<Ticket> tickets)
    {
        Seen = tickets;
        return (sheet, LoDeSheetSource.Drawn);
    }
}
