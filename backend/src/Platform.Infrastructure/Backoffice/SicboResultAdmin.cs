using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Sicbo;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Lobby;

namespace Platform.Infrastructure.Backoffice;

/// <summary>A pending Sicbo set result: the round it is for, three dice in order, a bonus or none.</summary>
public sealed record SicboResultOverrideRow(long RoundId, Dice Dice, RoundBonus? Bonus, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

public enum SicboResultSetResult
{
    Ok,

    /// <summary>Public sign-up is open: the levers are off (the lab gate).</summary>
    Disabled,

    /// <summary>No round is taking bets a second from its close: between two rounds, or about to close.</summary>
    Closed,
}

/// <summary>What a set came to; <paramref name="Gn"/> is the round it is for, when one took it.</summary>
public sealed record SicboResultSetOutcome(SicboResultSetResult Result, SicboResultOverrideRow? Pending, long? Gn = null);

/// <summary>A bonus as the page reads it: a gate and its multiplier.</summary>
public sealed record SicboBonusView(int Gate, int Multiple);

/// <summary>
/// "If the round came out so" over the real money on the table now (docs/HOP-DONG-SICBO-ADMIN.md §4.2): the result, its total and
/// type as the client draws it (3 Tài, 4 Xỉu, 11 Bão), every gate it wins, and what it would take, pay and leave the house.
/// </summary>
public sealed record SicboPreview(int[] Dice, int Total, int Type, int[] Winning, SicboBonusView? Bonus, long Staked, long Returned, long HouseNet);

/// <summary>
/// The admin panel's set result (chỉnh cầu, P8) for ONE version of Sicbo (<paramref name="gameId"/>: 407 Tài Phú,
/// 2407 Dragon; docs/THIET-KE-SICBO-ADMIN.md §3.5–3.6), connected as
/// backoffice_app. A set is for the round taking bets (the owner's Q1 of 2026-11-06, as Rồng Hổ's V104):
/// game.admin_set_sicbo_result (V300) writes it for that round — refused between two rounds and in its last second — replacing
/// any pending one, and only that round's CLOSE applies it (SicboRoundStore close, before auto-lose). Its dice and bonus are
/// checked by the game's own rules before anything is written (<see cref="ResultOrder"/>: the caller hands one in). Refused
/// while public sign-up is open (the lab gate). Clearing cancels a pending one. Every set, refusal and clear writes an
/// audit.event row in the same transaction.
/// </summary>
/// <param name="gameId">The version this page is of: every read and every write it makes names it, and never another's rounds.</param>
public sealed class SicboResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration, BusinessCalendar calendar, short gameId = SicboVariants.TaiPhuGameId)
{
    /// <summary>The version this one serves (<see cref="SicboVariants"/>).</summary>
    public SicboVariant Variant { get; } = SicboVariants.Find(gameId)
        ?? throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Sicbo has this game id.");

    /// <summary>The version this one serves, by its canonical id.</summary>
    public short GameId => Variant.GameId;

    /// <summary>
    /// Whether this version has the Thiềm Thừ bonus at all (<see cref="SicboVariant.HasBonus"/>): Tài Phú does, Dragon does not — its
    /// bundle has no gate bonus of any kind, so no frame of its client could tell one (HOP-DONG-SICBO-DRAGON.md §11). A version
    /// without it takes no order carrying one: the page is told so here (the board's <c>hasBonus</c>) and the gate refuses one
    /// (AdminSicboEndpoints.OrderOf) — a bonus written for 2407 would pay a multiple the client never names and stretch the round's
    /// schedule (RoundSchedule.TimesFrom).
    /// </summary>
    public bool HasBonus => Variant.HasBonus;

    /// <summary>
    /// The board (docs/HOP-DONG-SICBO-ADMIN.md §4.1): V301's game.sicbo_admin_table, and, worked out here by the game's own rules
    /// (one copy of them): all 52 gates with their names, rates and real money; the round's total, type and house net once its
    /// dice are shown; the house's net on each of the 56 results (no bonus) and the most it can keep; each settled round's.
    /// </summary>
    public async Task<string> TableAsync(CancellationToken cancellationToken)
    {
        var board = await ReadBoardAsync(cancellationToken).ConfigureAwait(false);
        var stakes = StakesOf(board);
        var players = new Dictionary<int, long>();
        foreach (var gate in board["gates"]?.AsArray() ?? [])
        {
            players[(int)gate!["gate"]!] = (long)gate["players"]!;
        }

        var gates = new JsonArray();
        foreach (var gate in Gates.All)
        {
            gates.Add(new JsonObject
            {
                ["gate"] = gate.Id,
                ["name"] = HistoryWords.SicboGate((short)gate.Id),
                ["kind"] = (int)gate.Kind,
                ["rate"] = Paytable.ListedReturn(gate),
                ["stake"] = stakes.GetValueOrDefault(gate.Id),
                ["players"] = players.GetValueOrDefault(gate.Id),
            });
        }

        board["gates"] = gates;
        if (board["round"] is JsonObject round && round["dice"] is JsonArray shown)
        {
            var dice = DiceOf(shown);
            round["total"] = dice.Total;
            round["type"] = TypeOf(dice);
            round["houseNet"] = Preview.HouseNetOf(stakes, dice, BonusOf(round["bonus"]));
        }

        var combos = new JsonArray();
        for (var first = 1; first <= 6; first++)
        {
            for (var second = first; second <= 6; second++)
            {
                for (var third = second; third <= 6; third++)
                {
                    var dice = new Dice(first, second, third);
                    combos.Add(new JsonObject
                    {
                        ["dice"] = new JsonArray(first, second, third),
                        ["total"] = dice.Total,
                        ["type"] = TypeOf(dice),
                        ["houseNet"] = Preview.HouseNetOf(stakes, dice, null),
                    });
                }
            }
        }

        board["combos"] = combos;
        board["bestNet"] = AutoLose.MostKept(stakes);
        // The page draws the bonus picker, the "Có thưởng" filter and the Thiềm Thừ words by this, not by a game id of its own.
        board["hasBonus"] = HasBonus;
        foreach (var settled in board["history"]?.AsArray() ?? [])
        {
            var dice = DiceOf(settled!["dice"]!.AsArray());
            settled["total"] = dice.Total;
            settled["type"] = TypeOf(dice);
            settled["houseNet"] = (long)settled["staked"]! - (long)settled["returned"]!;
        }

        return board.ToJsonString();
    }

    /// <summary>What <paramref name="order"/> would leave the house over the real money of the newest round, as it stands now.</summary>
    public async Task<SicboPreview> PreviewAsync(ResultOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        var stakes = StakesOf(await ReadBoardAsync(cancellationToken).ConfigureAwait(false));
        return PreviewOf(stakes, order.Dice, order.Bonus);
    }

    /// <summary>"Nhà lời nhất": the roll auto-lose would lay over the real money of the newest round now — no bonus (the owner's Q3).</summary>
    public async Task<SicboPreview> BestAsync(IRandomSource tieBreak, CancellationToken cancellationToken)
    {
        var stakes = StakesOf(await ReadBoardAsync(cancellationToken).ConfigureAwait(false));
        return PreviewOf(stakes, AutoLose.Worst(stakes, tieBreak), null);
    }

    /// <summary>
    /// The house's net over the business days <paramref name="from"/> … <paramref name="to"/> (docs/HOP-DONG-SICBO-ADMIN.md §4.4):
    /// each day's instants come from <see cref="BusinessCalendar"/> (CLAUDE.md rule 14), read by V301's game.sicbo_admin_period.
    /// </summary>
    public async Task<string> PeriodAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var days = new List<DateOnly>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            days.Add(day);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.sicbo_admin_period($1, $2, $3, $4)::text", connection);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Date, Value = days.ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, Value = days.Select(calendar.StartOf).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, Value = days.Select(day => calendar.StartOf(day.AddDays(1))).ToArray() });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>
    /// The rounds that ended since <paramref name="since"/> — the start of the business day, which the caller computes with the
    /// business calendar (CLAUDE.md rule 14) — as one JSON document built by the read-only V302 gate: totals, what the dice showed,
    /// each person, the rounds people bet in.
    /// </summary>
    public async Task<string> DayAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.sicbo_admin_day($1, $2)::text", connection);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = since.ToUniversalTime() });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>Round <paramref name="gn"/> as the page opens it (V302): its schedule and result once closed, its gates, its people, its set results; null when there is none.</summary>
    public async Task<string?> RoundAsync(long gn, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.sicbo_admin_round($1, $2)::text", connection);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = gn });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    private const string PendingSql =
        """
        SELECT round_id, die1, die2, die3, bonus_gate, bonus_multiplier, created_by, created_at, note
          FROM game.sicbo_result_override
         WHERE game_id = $1 AND status = 1
        """;

    public async Task<SicboResultOverrideRow?> PendingAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(PendingSql, connection);
        command.Parameters.Add(Smallint(GameId));
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets (or replaces) what the round taking bets is laid with at its close. Refused while sign-up is open
    /// (<see cref="SicboResultSetResult.Disabled"/>) and when no round is taking bets (<see cref="SicboResultSetResult.Closed"/>).
    /// </summary>
    public async Task<SicboResultSetOutcome> SetAsync(
        ResultOrder order, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        var by = $"admin:{actorUsername}";
        var detail = Detail(order);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "sicbo.result.set.refused", $"game:{GameId}",
                $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new SicboResultSetOutcome(SicboResultSetResult.Disabled, null);
        }

        JsonElement answer;
        await using (var set = new NpgsqlCommand("SELECT game.admin_set_sicbo_result($1, $2, $3, $4, $5, $6, $7, $8)::text", connection, transaction))
        {
            set.Parameters.Add(Smallint(GameId));
            set.Parameters.Add(Smallint((short)order.Dice.First));
            set.Parameters.Add(Smallint((short)order.Dice.Second));
            set.Parameters.Add(Smallint((short)order.Dice.Third));
            set.Parameters.Add(OptionalSmallint(order.Bonus?.GateId));
            set.Parameters.Add(OptionalSmallint(order.Bonus?.Multiplier));
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            var text = (string?)await set.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("game.admin_set_sicbo_result answered NULL.");
            using var document = JsonDocument.Parse(text);
            answer = document.RootElement.Clone();
        }

        if (answer.TryGetProperty("refused", out _))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "sicbo.result.set.refused", $"game:{GameId}",
                $"{{{detail},\"reason\":\"closed\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new SicboResultSetOutcome(SicboResultSetResult.Closed, null);
        }

        var gn = answer.GetProperty("gn").GetInt64();
        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "sicbo.result.set", $"game:{GameId}",
            $"{{{detail},\"gn\":{gn.ToString(CultureInfo.InvariantCulture)}}}", ip, cancellationToken).ConfigureAwait(false);

        SicboResultOverrideRow? pending;
        await using (var read = new NpgsqlCommand(PendingSql, connection, transaction))
        {
            read.Parameters.Add(Smallint(GameId));
            pending = await ReadRowAsync(read, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new SicboResultSetOutcome(SicboResultSetResult.Ok, pending, gn);
    }

    /// <summary>Cancels the pending set result, if any: a brake, allowed whether sign-up is open or not.</summary>
    public async Task<bool> ClearAsync(long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int cancelled;
        await using (var command = new NpgsqlCommand(
            "UPDATE game.sicbo_result_override SET status = 3, reason = 'Admin huỷ lệnh.' WHERE game_id = $1 AND status = 1", connection, transaction))
        {
            command.Parameters.Add(Smallint(GameId));
            cancelled = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "sicbo.result.clear", $"game:{GameId}", null, ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    private async Task<JsonObject> ReadBoardAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.sicbo_admin_table($1)::text", connection);
        command.Parameters.Add(Smallint(GameId));
        var text = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("game.sicbo_admin_table answered NULL.");
        return JsonNode.Parse(text)?.AsObject() ?? throw new InvalidOperationException("game.sicbo_admin_table answered no object.");
    }

    /// <summary>The real money on each gate of the board's round (V301 lists the gates with a stake).</summary>
    private static Dictionary<int, long> StakesOf(JsonObject board)
    {
        var stakes = new Dictionary<int, long>();
        foreach (var gate in board["gates"]?.AsArray() ?? [])
        {
            stakes[(int)gate!["gate"]!] = (long)gate["stake"]!;
        }

        return stakes;
    }

    private static SicboPreview PreviewOf(IReadOnlyDictionary<int, long> stakes, Dice dice, RoundBonus? bonus)
    {
        var outcome = Preview.Of(stakes, dice, bonus);
        return new SicboPreview(
            [dice.First, dice.Second, dice.Third],
            dice.Total,
            TypeOf(dice),
            [.. outcome.WinningGates],
            bonus is { } given ? new SicboBonusView(given.GateId, given.Multiplier) : null,
            outcome.TotalStake,
            outcome.TotalReturned,
            outcome.HouseNet);
    }

    /// <summary>The result type the client draws (GameWriter3979.ts:89-106): 11 a triple (Bão), 3 Tài (11–17), 4 Xỉu (4–10).</summary>
    private static int TypeOf(Dice dice) => dice.IsTriple ? 11 : dice.Total >= 11 ? 3 : 4;

    private static Dice DiceOf(JsonArray faces) => new((int)faces[0]!, (int)faces[1]!, (int)faces[2]!);

    private static RoundBonus? BonusOf(JsonNode? bonus) => bonus is JsonObject given ? new RoundBonus((int)given["gate"]!, (int)given["multiple"]!) : null;

    private static string Detail(ResultOrder order) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"\"dice\":[{order.Dice.First},{order.Dice.Second},{order.Dice.Third}],\"bonus\":{(order.Bonus is { } bonus ? $"{{\"gate\":{bonus.GateId},\"multiple\":{bonus.Multiplier}}}" : "null")}");

    private static async Task<SicboResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new SicboResultOverrideRow(
            reader.GetInt64(0),
            new Dice(reader.GetInt16(1), reader.GetInt16(2), reader.GetInt16(3)),
            await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : new RoundBonus(reader.GetInt16(4), reader.GetInt16(5)),
            reader.GetString(6),
            reader.GetFieldValue<DateTimeOffset>(7),
            await reader.IsDBNullAsync(8, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(8));
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter OptionalSmallint(int? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value is { } given ? (object)(short)given : DBNull.Value };
}
