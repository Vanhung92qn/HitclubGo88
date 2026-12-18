using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>What the generation-B quests' tests share (V775; ticket C, C3b): the stores over a test database, the budget filled, rounds counted.</summary>
internal static class QuestTesting
{
    /// <summary>The catalog's codes in the board's order: the day's first, each group by its position (V775's seed).</summary>
    public static readonly string[] Codes = ["D1", "D2", "D3", "D4", "D5", "N1", "N2", "N3"];

    private static long _nextRound = 7_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static BusinessCalendar Calendar { get; } = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>The API's store over the database, as the runtime role.</summary>
    public static QuestStore StoreOver(TestDatabase db, TimeProvider? time = null) =>
        new(db.App, db.Ledger, new GameHistory(db.App), Calendar, time ?? TimeProvider.System, NullLogger<QuestStore>.Instance);

    public static PromoBudgetStore BudgetOver(TestDatabase db) => new(db.App, db.Ledger, NullLogger<PromoBudgetStore>.Instance);

    /// <summary>The promotion budget filled by <paramref name="amount"/>, as the operator's command fills it: what it holds after.</summary>
    public static async Task<long> FundAsync(TestDatabase db, long amount) =>
        Assert.IsType<PromoBudgetOutcome.Done>(await BudgetOver(db).MoveAsync($"test-{Guid.NewGuid():N}", amount, "worker:tester", "the tests", Ct)).BudgetAfter;

    public static async Task<long> BudgetAsync(TestDatabase db) =>
        await db.Ledger.GetBalanceAsync(await db.Ledger.EnsureAccountAsync(AccountKind.PromoBudget, null, Ct), Ct);

    /// <summary>
    /// <paramref name="rounds"/> rounds of the player's counted as the store counts them (lobby.quest_round), ended now on the database's clock
    /// (or at <paramref name="endedAt"/>): for a test of what a quest counts, or of a claim, without playing each round through its game.
    /// </summary>
    public static async Task CountedAsync(
        TestDatabase db, long playerId, short kind, short game, int rounds, long stake = 1_000, long net = 0, DateTimeOffset? endedAt = null)
    {
        var first = Interlocked.Add(ref _nextRound, rounds) - rounds + 1;
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO lobby.quest_round (player_id, reference_kind, round_id, game_id, ended_at, stake, net)
            SELECT $1, $2, $3 + i, $4, coalesce($5, now()), $6, $7 FROM generate_series(0, $8 - 1) AS i
            """);
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = kind });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = first });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = endedAt is { } at ? at.ToUniversalTime() : DBNull.Value });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = stake });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = net });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = rounds });
        Assert.Equal(rounds, await insert.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>D1 done: twenty Tài Xỉu rounds (gid 100, a game round) today.</summary>
    public static Task DailyTaiXiuDoneAsync(TestDatabase db, long playerId) => CountedAsync(db, playerId, LedgerReferenceKind.GameRound, 100, 20);

    /// <summary>D5 done: five Xóc Đĩa rounds (2009) won today.</summary>
    public static Task DailyXocDiaWonAsync(TestDatabase db, long playerId) =>
        CountedAsync(db, playerId, LedgerReferenceKind.XocDiaRound, 2009, 5, net: 1_000);

    public static QuestView Quest(IReadOnlyList<QuestView> board, string code) => Assert.Single(board, quest => quest.Code == code);

    /// <summary>Runs SQL as the owner.</summary>
    public static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>Runs SQL as the owner, the triggers off.</summary>
    public static async Task AsOwnerAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var change = new NpgsqlCommand(sql, connection, transaction))
        {
            await change.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }
}
