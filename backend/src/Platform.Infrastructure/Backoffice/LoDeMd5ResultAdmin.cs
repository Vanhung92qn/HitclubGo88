using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.LoDe;
using Games.LoDe.Md5;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

public enum LoDeMd5SetOutcome
{
    Ok,

    /// <summary>Public sign-up is open: the lab gate (docs/TINH-NANG-CHO-PHEP.md) refuses every set.</summary>
    Disabled,

    /// <summary>The numbers do not read as a northern sheet's.</summary>
    Refused,
}

/// <summary>What a set came to: when it was taken, the whole special prize it set and, of a whole sheet, its 27 numbers.</summary>
public sealed record LoDeMd5SetResultOutcome(LoDeMd5SetOutcome Outcome, string? Special = null, IReadOnlyList<string>? Numbers = null);

/// <summary>
/// The admin panel's Lô Đề Siêu Tốc MD5 page (2303; docs/cong/go88/HOP-DONG-LO-DE.md §7.1), connected as backoffice_app: the board and one
/// draw (V850's reads, with what only the rules know worked out here by the rules themselves), and the set result (chỉnh cầu, P8) of a
/// stream's NEXT draw to open (V680's game.admin_set_lode_md5_result): the draw on sale is committed to by its md5, so nothing here changes
/// it. The game host lays a pending set at the opening (LoDeMd5Store.OpenAsync). A set replaces the stream's pending one; it is refused while
/// public sign-up is open. Every set, refusal and clear writes an audit.event row in the same transaction. Whether the portal serves the
/// game is the endpoints' question, never this class's.
/// </summary>
public sealed class LoDeMd5ResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration, BusinessCalendar calendar)
{
    public const short GameId = LoDeMd5Game.GameId;

    /// <summary>The fewest digits of a special prize the admin types ("hai số cuối"): the others are drawn.</summary>
    public const int FewestSpecialDigits = 2;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The streams by their column value: "1", "3", "5".</summary>
    private static readonly IReadOnlyDictionary<string, DrawStreamSchedule> Streams = LoDeMd5Game.StreamMinutes.ToDictionary(
        minutes => minutes.ToString(CultureInfo.InvariantCulture), minutes => new DrawStreamSchedule(minutes * 60), StringComparer.Ordinal);

    /// <summary>How many digits each number of the sheet has, in the sheet's order: the special first.</summary>
    private static readonly int[] Digits = [.. SheetLayout.North.Tiers.SelectMany(tier => Enumerable.Repeat(tier.Digits, tier.Count))];

    public static bool IsStream(string? stream) => stream is not null && Streams.ContainsKey(stream);

    /// <summary>
    /// The page's board (V850), one JSON document, with, worked out here: <c>streams</c> — each stream's next draw to open, the one a set
    /// result is for —; for each live draw read whole, its money number by number (<c>exposure</c>, <see cref="Exposure"/>) and its
    /// bettors, and once its sheet is drawn what its tickets get back from it (<see cref="Settlement"/>: what its settlement will pay).
    /// </summary>
    public async Task<string> BoardAsync(string historyStream, CancellationToken cancellationToken)
    {
        if (!IsStream(historyStream))
        {
            throw new ArgumentException($"No stream \"{historyStream}\".", nameof(historyStream));
        }

        await using var command = dataSource.CreateCommand("SELECT game.lode_md5_admin_board($1, $2)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = Streams.Keys.ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = historyStream });
        var text = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("game.lode_md5_admin_board answered NULL.");
        var board = JsonNode.Parse(text)!.AsObject();
        Decorate(board);
        return board.ToJsonString();
    }

    /// <summary>One draw of a stream by its key, one JSON document (V850); null when there is none.</summary>
    public async Task<string?> DrawAsync(string stream, string drawKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(drawKey);
        await using var command = dataSource.CreateCommand("SELECT game.lode_md5_admin_draw($1, $2)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = stream });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = drawKey });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    /// <summary>
    /// Sets (or replaces) what <paramref name="stream"/>'s next draw to open is given. <paramref name="special"/>: the special prize, or
    /// its last digits (two at the least), the ones before them drawn from <paramref name="random"/>. <paramref name="numbers"/>: null —
    /// the 26 other numbers are drawn at the opening — or the whole sheet, 27 in the sheet's order, the special's place empty and any
    /// number left empty drawn here.
    /// </summary>
    public async Task<LoDeMd5SetResultOutcome> SetAsync(
        string stream,
        string special,
        IReadOnlyList<string?>? numbers,
        IRandomSource random,
        long actorUserId,
        string actorUsername,
        string? note,
        IPAddress? ip,
        CancellationToken cancellationToken)
    {
        if (!IsStream(stream) || Completed(special, numbers, random) is not { } set)
        {
            return new LoDeMd5SetResultOutcome(LoDeMd5SetOutcome.Refused);
        }

        var by = $"admin:{actorUsername}";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await AuditAsync(connection, transaction, actorUserId, "lode.result.set.refused", Detail(stream, set, "sign_up_open"), ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new LoDeMd5SetResultOutcome(LoDeMd5SetOutcome.Disabled);
        }

        await using (var command = new NpgsqlCommand("SELECT game.admin_set_lode_md5_result($1, $2, $3, $4, $5)::text", connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = stream });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = set.Special });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = (object?)set.Numbers ?? DBNull.Value });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            var text = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("game.admin_set_lode_md5_result answered NULL.");
            using var answer = JsonDocument.Parse(text);
            if (answer.RootElement.TryGetProperty("refused", out var refused))
            {
                // What was completed above fits the sheet: the function and this class no longer agree on it.
                throw new InvalidOperationException($"game.admin_set_lode_md5_result refused a completed set: {refused.GetString()}.");
            }
        }

        await AuditAsync(connection, transaction, actorUserId, "lode.result.set", Detail(stream, set, null), ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new LoDeMd5SetResultOutcome(LoDeMd5SetOutcome.Ok, set.Special, set.Numbers);
    }

    /// <summary>
    /// Cancels the stream's pending set result: false when it has none — an opening may have laid it a moment before: it holds the row, so
    /// this waits for it and then finds it applied.
    /// </summary>
    public async Task<bool> ClearAsync(string stream, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int cancelled;
        await using (var clear = new NpgsqlCommand(
            "UPDATE game.lode_md5_result_set SET status = 3, reason = 'Admin huỷ lệnh.' WHERE game_id = $1 AND stream = $2 AND status = 1",
            connection,
            transaction))
        {
            clear.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId });
            clear.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = stream });
            cancelled = await clear.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (cancelled > 0)
        {
            await AuditAsync(connection, transaction, actorUserId, "lode.result.clear", JsonSerializer.Serialize(new { stream }, Json), ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    /// <summary>The set as it is stored: the special's five digits and, of a whole sheet, all 27 numbers; null when what was typed cannot be one.</summary>
    internal static (string Special, string[]? Numbers)? Completed(string? special, IReadOnlyList<string?>? numbers, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (special is null || special.Length < FewestSpecialDigits || special.Length > Digits[0] || !special.All(char.IsAsciiDigit))
        {
            return null;
        }

        var whole = Drawn(Digits[0] - special.Length, random) + special;
        if (numbers is null)
        {
            return (whole, null);
        }

        if (numbers.Count != Digits.Length || !string.IsNullOrEmpty(numbers[0]))
        {
            return null;
        }

        var sheet = new string[Digits.Length];
        sheet[0] = whole;
        for (var at = 1; at < sheet.Length; at++)
        {
            var typed = numbers[at] ?? string.Empty;
            if (typed.Length != 0 && (typed.Length != Digits[at] || !typed.All(char.IsAsciiDigit)))
            {
                return null;
            }

            sheet[at] = typed.Length == 0 ? Drawn(Digits[at], random) : typed;
        }

        return (whole, sheet);
    }

    private static string Drawn(int digits, IRandomSource random) =>
        string.Concat(Enumerable.Range(0, digits).Select(_ => (char)('0' + random.NextBelow(10))));

    private void Decorate(JsonObject board)
    {
        var now = board["now"]!.GetValue<DateTimeOffset>();
        var live = board["live"]!.AsArray().Select(draw => draw!.AsObject()).ToList();
        var streams = new JsonArray();
        foreach (var (stream, schedule) in Streams)
        {
            // The draw on sale by the clock is the one before the next to open — or, when none is open, the one the host opens now.
            var current = schedule.OpenAt(calendar, now);
            var onSale = live.Any(draw => (string)draw["stream"]! == stream && (string)draw["drawKey"]! == current.Key && (short)draw["status"]! != (short)0);
            var next = onSale ? schedule.Next(calendar, current) : current;
            streams.Add(new JsonObject
            {
                ["stream"] = stream,
                ["seconds"] = schedule.PeriodSeconds,
                ["next"] = new JsonObject { ["drawKey"] = next.Key, ["opensAt"] = next.ClosesAt - schedule.Period, ["closesAt"] = next.ClosesAt },
            });
        }

        board["streams"] = streams;
        foreach (var draw in live)
        {
            if (draw["rows"] is not JsonArray rows)
            {
                continue;
            }

            var tickets = rows.Select(row => TicketOf(row!.AsObject())).ToList();
            draw.Remove("rows");
            draw["exposure"] = JsonSerializer.SerializeToNode(Exposure.Of(SheetLayout.North, tickets), Json);
            var outcome = draw["sheet"] is JsonArray sheet
                ? Settlement.Settle(new PrizeSheet(SheetLayout.North, [.. sheet.Select(number => (string)number!)]), tickets)
                : null;
            draw["returned"] = outcome?.TotalReturned;
            draw["bettors"] = new JsonArray([.. tickets.GroupBy(ticket => ticket.PlayerId)
                .Select(own => (JsonNode)new JsonObject
                {
                    ["playerId"] = own.Key,
                    ["tickets"] = own.Count(),
                    ["cost"] = own.Aggregate(0L, (sum, ticket) => checked(sum + ticket.Cost)),
                    ["returned"] = outcome?.Players.Single(player => player.PlayerId == own.Key).Returned,
                })]);
        }
    }

    private static Ticket TicketOf(JsonObject row) => new(
        (long)row["id"]!,
        (long)row["playerId"]!,
        (BetKind)(int)row["kind"]!,
        [.. row["numbers"]!.AsArray().Select(number => (string)number!)],
        (long)row["unitStake"]!,
        new Price((int)row["payCount"]!, (long)row["rateBp"]!),
        (long)row["cost"]!);

    private static string Detail(string stream, (string Special, string[]? Numbers) set, string? reason) =>
        JsonSerializer.Serialize(new { stream, special = set.Special, numbers = set.Numbers, reason }, Json);

    private static Task AuditAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long actorUserId, string action, string detail, IPAddress? ip, CancellationToken cancellationToken) =>
        BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, action, string.Create(CultureInfo.InvariantCulture, $"game:{GameId}"), detail, ip, cancellationToken);
}
