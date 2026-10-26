using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Tables;

/// <summary>The lines a store wrote, in order: a test reads what an operator would.</summary>
internal sealed class StoreLog : ILogger<CardTableStore>
{
    private readonly ConcurrentQueue<(LogLevel Level, string Line)> _lines = new();

    public IReadOnlyList<(LogLevel Level, string Line)> Lines => [.. _lines];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        _lines.Enqueue((logLevel, formatter(state, exception)));
}

/// <summary>A round as its row has it.</summary>
internal sealed record RoundRow(CardRoundStatus Status, long? Collected, long? Rake, VoidReason? Reason, bool Ended, bool Quarantined, int Dealt, long Hold, int RakeBasisPoints);

/// <summary>
/// One database with the card tables' store over it, connected as the RUNTIME role like the hosts. Players are real rows —
/// identity.player, a live identity.login, main and safe accounts, coins issued (<see cref="TaiXiuWorld.PlayerAsync"/>) —
/// because a hold joins them in its money transaction. Game 1's switch is opened as an operator opens it (the migration
/// leaves it CLOSED), and slot 1 is claimed as a host's start-up claims it.
/// </summary>
internal sealed class CardTableWorld
{
    public const int Game = 1;
    public const long Stake = 1_000;

    /// <summary>What a round holds of a seat: Tiến Lên's 100 stakes.</summary>
    public const long Hold = 100 * Stake;

    public const int Rate = 200;
    public const long Funds = 1_000_000;

    public const string Refunded = "the round was voided: refunded";
    public const string UnderReview = "the round is under review";
    public const string TableClosed = "the table closed";

    public static readonly SweepNotices Notices = new(Refunded, UnderReview, TableClosed);

    private readonly TaiXiuWorld _players;

    private CardTableWorld(TestDatabase db, TimeProvider time)
    {
        Db = db;
        _players = new TaiXiuWorld(db);
        Store = new CardTableStore(db.App, db.Ledger, time, Log);
    }

    public TestDatabase Db { get; }

    public CardTableStore Store { get; }

    public StoreLog Log { get; } = new();

    /// <summary>The claim of the process start that holds slot 1.</summary>
    public SlotClaim Host { get; private set; } = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>From now on the world's requests name this claim: the slot's next start, after its sweep.</summary>
    public void HostIs(SlotClaim claim) => Host = claim;

    /// <param name="open">False: the game's switch is left as the migration left it — closed.</param>
    public static async Task<CardTableWorld> CreateAsync(TestDatabase db, bool open = true, TimeProvider? time = null)
    {
        var world = new CardTableWorld(db, time ?? TimeProvider.System);
        if (open)
        {
            await world.SwitchAsync(open: true);
        }

        world.Host = await world.ClaimAsync();
        return world;
    }

    /// <summary>Another store over the same database: another process, or another call path of the same one.</summary>
    public CardTableStore AnotherStore(NpgsqlDataSource? dataSource = null, PostgresLedger? ledger = null) =>
        new(dataSource ?? Db.App, ledger ?? Db.Ledger, TimeProvider.System, Log);

    /// <summary>The operator's command, as the worker runs it.</summary>
    public async Task SwitchAsync(bool open) =>
        Assert.NotNull(await new GameSwitchStore(Db.App).SetAsync(Game, open, "the operator", null, Ct));

    /// <summary>A process start takes the slot: every earlier claim of it is fenced from now.</summary>
    public async Task<SlotClaim> ClaimAsync(int slot = 1) =>
        Assert.IsType<StoreAnswer<SlotClaimed>.Done>(await Store.ClaimAsync(slot, Guid.NewGuid(), Ct)).Value.Claim;

    public Task<TestPlayer> PlayerAsync(long funds = Funds) => _players.PlayerAsync(funds, Ct);

    public Task<long> LoginAsync(TestPlayer player) => _players.LoginAsync(player.Id, Ct);

    public Task RevokeAsync(long loginId) => _players.RevokeAsync(loginId, Ct);

    public async Task<long> TableAsync(int seats = 4, long stake = Stake, SlotClaim? host = null, int game = Game) =>
        Assert.IsType<TableOpening.Opened>(await Store.OpenTableAsync(host ?? Host, game, stake, seats, Ct)).TableId;

    /// <summary>The player sits down: the id of its seat row.</summary>
    public async Task<long> SitAsync(long tableId, int seat, TestPlayer player, SlotClaim? host = null) =>
        Assert.IsType<Seating.Seated>(await Store.SeatAsync(host ?? Host, new SeatKey(tableId, seat, player.Id), Ct)).SeatRowId;

    /// <summary>A table with these players seated at places 0, 1, 2…</summary>
    public async Task<long> TableOfAsync(params TestPlayer[] players)
    {
        var table = await TableAsync(seats: Math.Max(2, players.Length));
        for (var seat = 0; seat < players.Length; seat++)
        {
            await SitAsync(table, seat, players[seat]);
        }

        return table;
    }

    public async Task<long> RoundIdAsync() =>
        Assert.IsType<StoreAnswer<RoundIdBlock>.Done>(await Store.DrawRoundIdsAsync(1, Ct)).Value.First;

    /// <summary>The hold of a round for the players at places 0, 1, 2… of the table.</summary>
    public HoldRequest HoldOf(long roundId, long tableId, params TestPlayer[] players) =>
        new(Host, roundId, tableId, Game, Stake, Hold, Rate, RulesVersion: 1, """{"opening":true}""",
            [.. players.Select((player, seat) => new HeldSeat(seat, player.Id, player.LoginId))], CardMoneyModel.HoldPerRound);

    /// <summary>A table of these players and a round of theirs whose hold is applied.</summary>
    public async Task<(long TableId, long RoundId)> HeldAsync(params TestPlayer[] players)
    {
        var table = await TableOfAsync(players);
        var round = await RoundIdAsync();
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await Store.HoldAsync(HoldOf(round, table, players), Ct));
        return (table, round);
    }

    /// <summary>A settlement whose nets are these, by place; the rake — paid by the seat with the highest net — is 2 % of the base, rounded down.</summary>
    public SettleRequest SettlementOf(long roundId, long collected, params long[] nets)
    {
        var rake = (long)((Int128)collected * Rate / 10_000);
        var winner = Array.IndexOf(nets, nets.Max());
        return new SettleRequest(
            Host,
            roundId,
            [.. nets.Select((net, seat) => new SeatSettlement(seat, seat == winner ? net - rake : net, seat == winner ? rake : 0, Turns: 7 + seat, MachineTurns: seat))],
            collected,
            rake,
            RecordFormat: 1,
            new byte[] { 1, 2, 3, (byte)roundId });
    }

    public Task<long> MainAsync(TestPlayer player) => Db.Ledger.GetBalanceAsync(player.Main, Ct);

    public async Task<long> StackAsync(TestPlayer player) =>
        await Db.Ledger.FindBalanceAsync(AccountKind.PlayerTableStack, player.Id, Ct) ?? 0;

    /// <summary>
    /// What the house has taken: its rake row, and the rake of card rounds still pending collection (the sixteen accounts
    /// a settlement books on — where exactly is CardTableSettleTests' to pin).
    /// </summary>
    public Task<long> HouseRakeAsync() => Db.ScalarAsync<long>("SELECT sum(balance)::bigint FROM ledger.account WHERE kind IN (30, 32)");

    /// <summary>Every coin of the players and the house: what a round may move but never change.</summary>
    public Task<long> CoinsAsync() =>
        Db.ScalarAsync<long>("SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account WHERE kind IN (1, 2, 3, 30, 32)");

    public async Task<RoundRow?> RoundAsync(long roundId)
    {
        await using var command = Db.Admin.CreateCommand(
            "SELECT status, collected, rake, void_reason, ended_at IS NOT NULL, quarantined_at IS NOT NULL, dealt, hold, rake_bp FROM game.card_round WHERE id = $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
        await using var reader = await command.ExecuteReaderAsync(Ct);
        return await reader.ReadAsync(Ct)
            ? new RoundRow(
                (CardRoundStatus)reader.GetInt16(0),
                reader.IsDBNull(1) ? null : reader.GetInt64(1),
                reader.IsDBNull(2) ? null : reader.GetInt64(2),
                reader.IsDBNull(3) ? null : (VoidReason)reader.GetInt16(3),
                reader.GetBoolean(4),
                reader.GetBoolean(5),
                reader.GetInt16(6),
                reader.GetInt64(7),
                reader.GetInt32(8))
            : null;
    }

    /// <summary>The notices a player has not been shown yet, oldest first.</summary>
    public async Task<ImmutableArray<string>> NoticesAsync(TestPlayer player)
    {
        var bodies = ImmutableArray.CreateBuilder<string>();
        await using var command = Db.Admin.CreateCommand("SELECT body FROM game.player_notice WHERE player_id = $1 AND shown_at IS NULL ORDER BY id");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = player.Id });
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            bodies.Add(reader.GetString(0));
        }

        return bodies.ToImmutable();
    }

    public Task<long> CountAsync(string fromAndWhere) => Db.ScalarAsync<long>($"SELECT count(*) FROM {fromAndWhere}");

    /// <summary>The ledger transactions that refer to a round, by kind, in the order they were applied.</summary>
    public async Task<ImmutableArray<TransactionKind>> TransactionsOfAsync(long roundId)
    {
        var kinds = ImmutableArray.CreateBuilder<TransactionKind>();
        await using var command = Db.Admin.CreateCommand(
            $"SELECT kind FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.TableRound} AND reference_id = $1 ORDER BY id");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            kinds.Add((TransactionKind)reader.GetInt16(0));
        }

        return kinds.ToImmutable();
    }

    /// <summary>
    /// Rewrites rows as the OWNER with the triggers off — what no role of the platform can do: a state a test needs that
    /// no statement of the store produces (a table closed long ago, a stack edited by hand).
    /// </summary>
    public async Task AsOwnerAsync(string sql)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>
    /// Moves coins between a player's main account and its table stack through the LEDGER, as nothing of the card tables
    /// does: money stranded by a fault (positive), or a stack drained by hand (negative).
    /// </summary>
    public async Task StrandAsync(TestPlayer player, long amount)
    {
        var stack = await Db.Ledger.EnsureAccountAsync(AccountKind.PlayerTableStack, player.Id, Ct);
        await Db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From($"test:strand:{Guid.NewGuid():N}"),
                TransactionKind.Transfer,
                [new Posting(player.Main, -amount), new Posting(stack, amount)]),
            Ct);
    }
}
