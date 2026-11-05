using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Keno;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Lobby;

namespace Platform.Infrastructure.Backoffice;

/// <summary>A pending Keno admin set-result (chỉnh cầu): the ten balls the next close lays, rising; the close draws the order they fall in.</summary>
public sealed record KenoResultOverrideRow(short GameId, IReadOnlyList<int> Balls, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

public enum KenoResultSetResult
{
    Ok,
    Disabled,
}

public sealed record KenoResultSetOutcome(KenoResultSetResult Result, KenoResultOverrideRow? Pending);

/// <summary>
/// What ten balls would do to the newest round's money, by the game's own rules: the gates they make win, what the round would take and give back, what the house would keep,
/// and whether a ticket would hit a jackpot in full — such a set is cancelled by the close while the jackpots do not pop (docs/THIET-KE-KENO.md §4.7).
/// </summary>
public sealed record KenoPreview(IReadOnlyList<int> Balls, int Total, IReadOnlyList<int> Wins, long Staked, long Returned, long HouseNet, bool HitsAJackpot);

/// <summary>
/// The admin panel's set-result (chỉnh cầu, P8) for Keno, connected as backoffice_app. The game host lays the pending ten balls at the CLOSE of the next round
/// (KenoRoundStore.CloseAsync, with precedence over auto-lose; a set a jackpot ticket would hit in full is cancelled there with its reason). A SET replaces any pending one; it
/// is refused while public sign-up is open (the lab gate). Clearing cancels a pending one. Every set, refusal and clear writes an audit.event row in the same transaction.
/// Mirrors <see cref="RouletteResultAdmin"/>; what ten balls would do is worked out here by <see cref="RoundRules.Settle"/>, on the board's money, never by a copy of the rules.
/// </summary>
public sealed class KenoResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    private const string PendingSql =
        "SELECT game_id, balls, created_by, created_at, note FROM game.keno_result_override WHERE game_id = $1 AND status = 1";

    /// <summary>
    /// The chỉnh cầu page's board (game.keno_admin_table, V242): the newest round — its balls only once closed —, its gates, tickets and real bettors, the last settled rounds,
    /// the pending set result; with what only the game's rules know (<see cref="Decorate"/>).
    /// </summary>
    public async Task<string> TableAsync(short gameId, CancellationToken cancellationToken)
    {
        var board = await BoardAsync(gameId, cancellationToken).ConfigureAwait(false);
        Decorate(board);
        // Whether the game's jackpots run (V243; JackpotSwitch: the game's switch and sign-up closed — this host reads the same settings as the game's).
        if (board["jackpot"] is JsonObject jackpot)
        {
            jackpot["on"] = JackpotSwitch.Read(configuration, gameId).On;
        }

        return board.ToJsonString();
    }

    /// <summary>
    /// The admin's "nổ hũ" for Keno (docs/THIET-KE-KENO.md §4.15): asks the game's open round to pop JP<paramref name="tier"/> through the narrow SECURITY DEFINER
    /// function game.admin_ask_keno_jackpot (V243 — this role reads no round and writes no jackpot_pop itself); the round's close lays it on a ticket of the
    /// tier, or cancels it with the reason. Refused while the game's jackpots do not run (<see cref="JackpotSwitch"/>: an ask nobody's close reads would stand
    /// for ever). Every ask writes an audit.event row in the same transaction.
    /// </summary>
    public async Task<JackpotPopAsked> AskJackpotAsync(
        short gameId, int tier, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var by = $"admin:{actorUsername}";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        if (!JackpotSwitch.Read(configuration, gameId).On)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "jackpot.pop.refused", $"game:{gameId}",
                string.Create(CultureInfo.InvariantCulture, $"{{\"tier\":{tier},\"reason\":\"jackpot_off\"}}"), ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new JackpotPopAsked(JackpotPopAskResult.Disabled);
        }

        long? popId;
        string? refused;
        long? gn;
        await using (var ask = new NpgsqlCommand("SELECT game.admin_ask_keno_jackpot($1, $2, $3, $4)::text", connection, transaction))
        {
            ask.Parameters.Add(Smallint(gameId));
            ask.Parameters.Add(Smallint((short)tier));
            ask.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            ask.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            using var answer = System.Text.Json.JsonDocument.Parse((string)(await ask.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!);
            var root = answer.RootElement;
            popId = root.TryGetProperty("id", out var id) ? id.GetInt64() : null;
            refused = root.TryGetProperty("refused", out var why) ? why.GetString() : null;
            gn = root.TryGetProperty("gn", out var number) ? number.GetInt64() : null;
        }

        var detail = string.Create(
            CultureInfo.InvariantCulture,
            $"{{\"tier\":{tier}{(popId is { } pid ? $",\"popId\":{pid}" : string.Empty)}{(refused is null ? string.Empty : $",\"refused\":\"{refused}\"")}}}");
        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, popId is null ? "jackpot.pop.not_asked" : "jackpot.pop.asked", $"game:{gameId}", detail, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new JackpotPopAsked(popId is null ? JackpotPopAskResult.NotAsked : JackpotPopAskResult.Asked, refused, gn);
    }

    /// <summary>What <paramref name="balls"/> would do to the newest round's money, as its close would settle it.</summary>
    public async Task<KenoPreview> PreviewAsync(short gameId, IReadOnlyList<int> balls, CancellationToken cancellationToken)
    {
        var draw = Draw.Of(Ten(balls));
        var board = await BoardAsync(gameId, cancellationToken).ConfigureAwait(false);
        var (bets, tickets) = MoneyOf(board);
        return PreviewOf(draw, bets, tickets);
    }

    /// <summary>
    /// The draw the house keeps the most on of <see cref="AutoLose.Candidates"/> fair draws over the newest round's money, as auto-lose chooses (<see cref="AutoLose.Worst"/>,
    /// none hitting a jackpot ticket in full): the page's "Nhà lời nhất". Null in the unreachable case that every draw would hit one.
    /// </summary>
    public async Task<KenoPreview?> BestForTheHouseAsync(short gameId, IRandomSource random, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(random);
        var board = await BoardAsync(gameId, cancellationToken).ConfigureAwait(false);
        var (bets, tickets) = MoneyOf(board);
        var worst = AutoLose.Worst(bets, tickets, AutoLose.Candidates, random);
        return worst is null ? null : PreviewOf(worst, bets, tickets);
    }

    /// <summary>
    /// What the page shows beyond the rows, from the game's own rules so that it cannot differ from them: each gate's name and rate, the tickets by how many numbers they
    /// pick, what a closed round's balls leave the house, each settled round's total and road code, and the hot and cold balls as the ticket panel marks them.
    /// </summary>
    internal static void Decorate(JsonObject board)
    {
        ArgumentNullException.ThrowIfNull(board);
        foreach (var gate in board["gates"]!.AsArray().Select(gate => gate!.AsObject()))
        {
            var id = (int)gate["gate"]!;
            gate["name"] = HistoryWords.KenoGate((short)id);
            gate["rate"] = Paytable.ReturnHundredths(Gates.Of(id));
        }

        var kinds = new JsonArray();
        foreach (var size in Enumerable.Range(TicketPaytable.FewestNumbers, TicketPaytable.MostNumbers - TicketPaytable.FewestNumbers + 1))
        {
            var ofSize = board["tickets"]!.AsArray().Where(ticket => ticket!["numbers"]!.AsArray().Count == size).ToList();
            kinds.Add(new JsonObject
            {
                ["numbers"] = size,
                ["tickets"] = ofSize.Count,
                ["amount"] = ofSize.Sum(ticket => (long)ticket!["amount"]!),
            });
        }

        board["ticketKinds"] = kinds;
        if (board["round"] is JsonObject round && round["balls"] is JsonArray drawn)
        {
            var (bets, tickets) = MoneyOf(board);
            var preview = PreviewOf(Draw.Of(drawn.Select(ball => (int)ball!)), bets, tickets);
            round["total"] = preview.Total;
            round["houseNet"] = preview.HouseNet;
        }

        var history = new List<Draw>();
        foreach (var line in board["history"]!.AsArray().Select(line => line!.AsObject()))
        {
            var draw = Draw.Of(line["balls"]!.AsArray().Select(ball => (int)ball!));
            line["total"] = draw.Total;
            line["code"] = Gates.TaiXiuCode(draw);
            history.Add(draw);
        }

        // No round yet: no ball is hot or cold (the table's own marks, KenoNarration.Facts, say nothing then either).
        var (hot, cold) = history.Count == 0 ? ([], []) : RoundStatistics.TableMarksOf(history);
        board["hot"] = new JsonArray([.. hot.Select(ball => (JsonNode)ball)]);
        board["cold"] = new JsonArray([.. cold.Select(ball => (JsonNode)ball)]);
    }

    public async Task<KenoResultOverrideRow?> PendingAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(PendingSql, connection);
        command.Parameters.Add(Smallint(gameId));
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sets (or replaces) the ten balls the game's next close lays. Refused while sign-up is open.</summary>
    public async Task<KenoResultSetOutcome> SetAsync(
        short gameId, IReadOnlyList<int> balls, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var rising = Ten(balls);
        var by = $"admin:{actorUsername}";
        var detail = string.Create(CultureInfo.InvariantCulture, $"\"balls\":[{string.Join(',', rising)}]");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "keno.result.set.refused", $"game:{gameId}",
                $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new KenoResultSetOutcome(KenoResultSetResult.Disabled, null);
        }

        await CancelPendingAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.keno_result_override (game_id, balls, created_by, note) VALUES ($1, $2, $3, $4)",
            connection,
            transaction))
        {
            insert.Parameters.Add(Smallint(gameId));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = rising.Select(ball => (short)ball).ToArray() });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "keno.result.set", $"game:{gameId}", $"{{{detail}}}", ip, cancellationToken).ConfigureAwait(false);

        KenoResultOverrideRow? pending;
        await using (var read = new NpgsqlCommand(PendingSql, connection, transaction))
        {
            read.Parameters.Add(Smallint(gameId));
            pending = await ReadRowAsync(read, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new KenoResultSetOutcome(KenoResultSetResult.Ok, pending);
    }

    public async Task<bool> ClearAsync(short gameId, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        var cancelled = await CancelPendingAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "keno.result.clear", $"game:{gameId}", null, ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    /// <summary>Ten different balls of 1..40, rising; anything else is the caller's mistake.</summary>
    internal static IReadOnlyList<int> Ten(IReadOnlyList<int> balls)
    {
        ArgumentNullException.ThrowIfNull(balls);
        if (balls.Count != Balls.Drawn || balls.Distinct().Count() != Balls.Drawn || !balls.All(Balls.IsBall))
        {
            throw new ArgumentOutOfRangeException(nameof(balls), "A Keno result is ten different balls of 1 to 40.");
        }

        return [.. balls.Order()];
    }

    private static KenoPreview PreviewOf(Draw draw, IReadOnlyList<PlacedBet> bets, IReadOnlyList<PlacedTicket> tickets)
    {
        var outcome = RoundRules.Settle(draw, bets, tickets);
        return new KenoPreview(
            draw.Rising, draw.Total, Gates.Winning(draw), outcome.TotalStake, outcome.TotalReturned, outcome.HouseNet, Jackpots.HitsAny(draw, tickets));
    }

    /// <summary>The newest round's money as the board has it: one bet per gate of the gate's whole stake, and every ticket.</summary>
    private static (IReadOnlyList<PlacedBet> Bets, IReadOnlyList<PlacedTicket> Tickets) MoneyOf(JsonObject board)
    {
        var bets = new List<PlacedBet>();
        foreach (var gate in board["gates"]!.AsArray().Select(gate => gate!.AsObject()))
        {
            var stake = (long)gate["stake"]!;
            if (stake > 0)
            {
                bets.Add(new PlacedBet(bets.Count + 1, 0, (int)gate["gate"]!, stake));
            }
        }

        var tickets = new List<PlacedTicket>();
        foreach (var ticket in board["tickets"]!.AsArray().Select(ticket => ticket!.AsObject()))
        {
            tickets.Add(new PlacedTicket(
                tickets.Count + 1,
                (long)ticket["player"]!,
                (int)ticket["index"]!,
                [.. ticket["numbers"]!.AsArray().Select(number => (int)number!)],
                (long)ticket["amount"]!));
        }

        return (bets, tickets);
    }

    private async Task<JsonObject> BoardAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.keno_admin_table($1)::text", connection);
        command.Parameters.Add(Smallint(gameId));
        var board = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The board function returned nothing.");
        return JsonNode.Parse(board)!.AsObject();
    }

    private static async Task<int> CancelPendingAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.keno_result_override SET status = 3 WHERE game_id = $1 AND status = 1", connection, transaction);
        command.Parameters.Add(Smallint(gameId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<KenoResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new KenoResultOverrideRow(
            reader.GetInt16(0),
            [.. reader.GetFieldValue<short[]>(1).Select(ball => (int)ball)],
            reader.GetString(2),
            reader.GetFieldValue<DateTimeOffset>(3),
            await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(4));
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };
}
