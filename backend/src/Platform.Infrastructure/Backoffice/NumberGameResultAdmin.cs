using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.NumberGame;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// A pending Number Game 609 set result (chỉnh cầu) of one table: the one, two or three balls the table's NEXT round lays, in the order
/// its windows take them.
/// </summary>
public sealed record NumberGameResultOverrideRow(short TableId, IReadOnlyList<int> Balls, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

/// <summary>
/// A gate as the page names it: its kind and, for the numbered families, which one. The wire name is ambiguous on purpose — three
/// kinds share <c>next_h</c> and three <c>next_l</c> (<see cref="NumberGameBetTypes.WireName"/>) — so the page is told the pair.
/// </summary>
public sealed record NumberGameGateKey(short Kind, short Index);

/// <summary>What one window of a draw would do to the round's money: the ball, the gates it makes win, and the coins.</summary>
public sealed record NumberGameSegmentPreview(
    int Segment, int Ball, IReadOnlyList<NumberGameGateKey> Wins, long Staked, long Returned, long HouseNet);

/// <summary>
/// What a set of balls would do to a table's newest round, by the version's own rules, window by window and in total. A draw of fewer
/// than three balls settles only the windows it covers — the third is the one that pays Warrior, so it counts only when it is given.
/// </summary>
public sealed record NumberGamePreview(
    short TableId, IReadOnlyList<int> Balls, IReadOnlyList<NumberGameSegmentPreview> Segments, long Staked, long Returned, long HouseNet);

/// <summary>
/// The admin panel's set result (chỉnh cầu, P8) for Number Game 609, connected as backoffice_app. The game host lays a table's pending
/// balls on its NEXT round: the round's first close binds the set to it, and the later windows read it again by applied_round_id
/// (V900). A SET replaces any pending one of that table; it is refused while public sign-up is open (the lab gate,
/// docs/TINH-NANG-CHO-PHEP.md). Clearing cancels a pending one. Every set, refusal and clear writes an audit.event row in the same
/// transaction.
/// <para>
/// What a draw would do is worked out here by <see cref="NumberGameRules.SettleSegment"/> on the board's money — never by a copy of the
/// rules. The money it is tried on is the table's newest round, which is a STAND-IN: the balls fall on the round after it.
/// </para>
/// </summary>
public sealed class NumberGameResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    public const short GameId = NumberGameGame.GameId;

    private const string PendingSql =
        "SELECT table_id, balls, created_by, created_at, note FROM game.number_game_result_override WHERE game_id = $1 AND table_id = $2 AND status = 1";

    /// <summary>The chỉnh cầu page's board for one table (<c>game.number_game_admin_table</c>, V902), with what only the rules know.</summary>
    public async Task<string> TableAsync(short tableId, CancellationToken cancellationToken)
    {
        var board = await BoardAsync(Table(tableId), cancellationToken).ConfigureAwait(false);
        Decorate(Table(tableId), board);
        return board.ToJsonString();
    }

    /// <summary>What <paramref name="balls"/> would do to the newest round's money, window by window.</summary>
    public async Task<NumberGamePreview> PreviewAsync(short tableId, IReadOnlyList<int> balls, CancellationToken cancellationToken)
    {
        var table = Table(tableId);
        var board = await BoardAsync(table, cancellationToken).ConfigureAwait(false);
        return PreviewOf(table, Balls(table, balls), MoneyOf(board));
    }

    /// <summary>
    /// The three balls the house keeps the most on, each window weighed as auto-lose weighs it
    /// (<see cref="NumberGameAutoLose.Worst"/>) over the newest round's money: the page's "Nhà lời nhất".
    /// </summary>
    public async Task<NumberGamePreview> BestForTheHouseAsync(short tableId, INumberGameRandomSource random, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(random);
        var table = Table(tableId);
        var board = await BoardAsync(table, cancellationToken).ConfigureAwait(false);
        var bets = MoneyOf(board);
        var balls = new List<int>(NumberGameGame.Segments);
        var pool = NumberGamePool.Opening(table.Board);
        for (var segment = 1; segment <= NumberGameGame.Segments; segment++)
        {
            var ball = NumberGameAutoLose.Worst(pool, segment, bets, random);
            balls.Add(ball);
            pool = pool.Draw(ball);
        }

        return PreviewOf(table, balls, bets);
    }

    /// <summary>
    /// What the page shows beyond the rows, from the rules so that it cannot differ from them: each gate's name on the wire, and what
    /// the balls already out of the live round have left the house.
    /// </summary>
    internal static void Decorate(NumberGameTable table, JsonObject board)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(board);
        foreach (var gate in board["gates"]!.AsArray().Select(gate => gate!.AsObject()))
        {
            gate["wire"] = NumberGameBetTypes.WireName(GateOf(gate));
        }

        foreach (var bettor in board["bettors"]!.AsArray().Select(bettor => bettor!.AsObject()))
        {
            foreach (var gate in bettor["gates"]!.AsArray().Select(gate => gate!.AsObject()))
            {
                gate["wire"] = NumberGameBetTypes.WireName(GateOf(gate));
            }
        }

        if (board["round"] is JsonObject round && round["segments"] is JsonArray segments)
        {
            var drawn = segments.Select(segment => segment!.AsObject())
                .OrderBy(segment => (int)segment["segment"]!)
                .TakeWhile(segment => segment["ball"] is not null)
                .Select(segment => (int)segment["ball"]!)
                .ToList();
            if (drawn.Count > 0)
            {
                var so = PreviewOf(table, drawn, MoneyOf(board));
                round["staked"] = so.Staked;
                round["returned"] = so.Returned;
                round["houseNet"] = so.HouseNet;
                round["wins"] = new JsonArray([.. so.Segments
                    .SelectMany(segment => segment.Wins)
                    .Distinct()
                    .Select(gate => (JsonNode)new JsonObject { ["kind"] = gate.Kind, ["index"] = gate.Index })]);
            }
        }
    }

    public async Task<NumberGameResultOverrideRow?> PendingAsync(short tableId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(PendingSql, connection);
        AddTable(command, Table(tableId).TableId);
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets (or replaces) the balls the table's next round lays; the pending set as written. Null: refused while public sign-up is open
    /// (the lab gate) — audited, nothing set.
    /// </summary>
    public async Task<NumberGameResultOverrideRow?> SetAsync(
        short tableId, IReadOnlyList<int> balls, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var table = Table(tableId);
        var laid = Balls(table, balls);
        var by = $"admin:{actorUsername}";
        var detail = string.Create(CultureInfo.InvariantCulture, $"\"table\":{table.TableId},\"balls\":[{string.Join(',', laid)}]");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "numbergame.result.set.refused", Target, $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken)
                .ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return null;
        }

        await CancelPendingAsync(connection, transaction, table.TableId, cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.number_game_result_override (game_id, table_id, balls, created_by, note) VALUES ($1, $2, $3, $4, $5)",
            connection,
            transaction))
        {
            AddTable(insert, table.TableId);
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = laid.Select(ball => (short)ball).ToArray() });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "numbergame.result.set", Target, $"{{{detail}}}", ip, cancellationToken)
            .ConfigureAwait(false);

        NumberGameResultOverrideRow? pending;
        await using (var read = new NpgsqlCommand(PendingSql, connection, transaction))
        {
            AddTable(read, table.TableId);
            pending = await ReadRowAsync(read, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return pending ?? throw new InvalidOperationException("The set result just written is not pending.");
    }

    /// <summary>Cancels the table's pending set; whether there was one (audited only then).</summary>
    public async Task<bool> ClearAsync(short tableId, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        var table = Table(tableId);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        var cancelled = await CancelPendingAsync(connection, transaction, table.TableId, cancellationToken).ConfigureAwait(false);
        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "numbergame.result.clear", Target,
                string.Create(CultureInfo.InvariantCulture, $"{{\"table\":{table.TableId}}}"), ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    /// <summary>Whether <paramref name="tableId"/> is one of the game's six tables.</summary>
    public static bool IsTable(long tableId) => NumberGameTable.Find(tableId) is not null;

    /// <summary>Whether <paramref name="balls"/> are one, two or three different balls of the table's board.</summary>
    public static bool AreBalls(short tableId, IReadOnlyList<int> balls)
    {
        ArgumentNullException.ThrowIfNull(balls);
        if (NumberGameTable.Find(tableId) is not { } table || balls.Count is < 1 or > NumberGameGame.Segments)
        {
            return false;
        }

        return balls.All(table.Board.IsBall) && balls.Distinct().Count() == balls.Count;
    }

    /// <summary>The balls as they will be laid; anything else is the caller's mistake.</summary>
    private static IReadOnlyList<int> Balls(NumberGameTable table, IReadOnlyList<int> balls)
    {
        ArgumentNullException.ThrowIfNull(balls);
        if (!AreBalls(table.TableId, balls))
        {
            throw new ArgumentOutOfRangeException(
                nameof(balls), "A Number Game 609 set result is one, two or three different balls of the table's board.");
        }

        return [.. balls];
    }

    private static NumberGameTable Table(short tableId) =>
        NumberGameTable.Find(tableId) ?? throw new ArgumentOutOfRangeException(nameof(tableId), tableId, "Number Game 609 has six tables.");

    /// <summary>The audit rows' target: the game, as every Number Game set names it (numbergame.result.*); the table is in the detail.</summary>
    private static string Target => string.Create(CultureInfo.InvariantCulture, $"game:{GameId}");

    private static NumberGameBet GateOf(JsonObject gate) => new((NumberGameBetKind)(short)gate["kind"]!, (short)gate["index"]!);

    /// <summary>
    /// Every window the draw covers, settled on the money as the round holds it: window k is paid on the pool after k balls, and the
    /// third pays the Warrior bets of the first as well.
    /// </summary>
    private static NumberGamePreview PreviewOf(NumberGameTable table, IReadOnlyList<int> balls, IReadOnlyList<NumberGamePlacedBet> bets)
    {
        var windows = new List<NumberGameSegmentPreview>(balls.Count);
        var pool = NumberGamePool.Opening(table.Board);
        long staked = 0;
        long returned = 0;
        for (var segment = 1; segment <= balls.Count; segment++)
        {
            pool = pool.Draw(balls[segment - 1]);
            var settlement = NumberGameRules.SettleSegment(pool, segment, bets);
            var wins = bets
                .Where(bet => bet.SettlesAt == segment && pool.Wins(bet.Bet, bet.Segment))
                .Select(bet => new NumberGameGateKey((short)bet.Bet.Kind, bet.Bet.Index))
                .Distinct()
                .ToList();
            windows.Add(new NumberGameSegmentPreview(segment, balls[segment - 1], wins, settlement.Staked, settlement.Paid, settlement.HouseNet));
            staked += settlement.Staked;
            returned += settlement.Paid;
        }

        return new NumberGamePreview(table.TableId, balls, windows, staked, returned, staked - returned);
    }

    /// <summary>
    /// The newest round's money as the board has it: each gate's stake at each rate it was taken at, cut in bets of at most what one
    /// bet takes (a return is the stake times the rate, nothing rounded, so the cut changes no sum). The player id is 0: a preview
    /// counts coins, never who holds them.
    /// </summary>
    private static List<NumberGamePlacedBet> MoneyOf(JsonObject board)
    {
        var most = NumberGameRules.CoinsOf(NumberGameRules.MostStakeUnits);
        var bets = new List<NumberGamePlacedBet>();
        foreach (var gate in board["gates"]!.AsArray().Select(gate => gate!.AsObject()))
        {
            var bet = GateOf(gate);
            var segment = (int)gate["segment"]!;
            var rate = (int)gate["rate"]!;
            for (var left = (long)gate["stake"]!; left > 0; left -= most)
            {
                bets.Add(new NumberGamePlacedBet(0, bet, segment, Math.Min(left, most), rate));
            }
        }

        return bets;
    }

    private async Task<JsonObject> BoardAsync(NumberGameTable table, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.number_game_admin_table($1, $2)::text", connection);
        AddTable(command, table.TableId);
        var board = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The board function returned nothing.");
        return JsonNode.Parse(board)!.AsObject();
    }

    private static async Task<int> CancelPendingAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short tableId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.number_game_result_override SET status = 3 WHERE game_id = $1 AND table_id = $2 AND status = 1", connection, transaction);
        AddTable(command, tableId);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<NumberGameResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new NumberGameResultOverrideRow(
            reader.GetInt16(0),
            [.. reader.GetFieldValue<short[]>(1).Select(ball => (int)ball)],
            reader.GetString(2),
            reader.GetFieldValue<DateTimeOffset>(3),
            await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(4));
    }

    /// <summary>$1 the game, $2 the table.</summary>
    private static void AddTable(NpgsqlCommand command, short tableId)
    {
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = tableId });
    }
}
