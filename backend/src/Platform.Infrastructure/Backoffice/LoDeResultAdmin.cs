using System.Data;
using System.Net;
using System.Text.Json;
using Games.LoDe;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

public enum LoDeResultSetResult
{
    Ok,
    Disabled,

    /// <summary>The stream has no draw on sale a second from its close: between two draws, or about to close.</summary>
    Closed,

    /// <summary>The special prize, or a whole sheet's numbers, do not read as the North's (V133's function).</summary>
    Refused,
}

/// <summary>What a set came to; <paramref name="DrawKey"/> is the draw it is for, when it was set.</summary>
public sealed record LoDeResultSetOutcome(LoDeResultSetResult Result, string? DrawKey = null);

/// <summary>A Lô Đề Nhanh stream's draw on sale, and what its tickets stand to pay number by number.</summary>
public sealed record LoDeStreamExposure(string Stream, string DrawKey, DateTimeOffset ClosesAt, DrawExposure Exposure);

/// <summary>
/// The admin panel's Lô Đề page, connected as backoffice_app (docs/THIET-KE-LO-DE.md §20; owner 2026-10-29: "theo dõi thống
/// kê trên admin, set kết quả theo ý muốn" — set kết quả for Lô Đề Nhanh only). The board — Lô Đề's or Lô Đề Nhanh's draws of a
/// span of business days, as V133's game.lode_admin_board builds it. Lô Đề Nhanh's set result (chỉnh cầu, P8): for a stream's
/// draw on sale (game.admin_set_lode_result: refused between two draws or in a draw's last second), its special prize — every
/// other number drawn at the close — or its whole sheet, replacing the stream's pending one; only that draw's CLOSE applies it
/// (LoDeDrawStore.CloseAsync, ahead of auto-lose). Refused while public sign-up is open (the lab gate). Clearing cancels the
/// stream's pending one. Every set, refusal and clear writes an audit.event row in the same transaction, as Rồng Hổ's
/// (<see cref="RongHoResultAdmin"/>).
/// </summary>
public sealed class LoDeResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    /// <summary>The game whose results the admin sets: Lô Đề Nhanh (302's are the state's).</summary>
    public const short SetGameId = 303;

    /// <summary>The board of <paramref name="gameId"/> (302 or 303) over the business days [<paramref name="from"/>, <paramref name="to"/>], one JSON document.</summary>
    public async Task<string> BoardAsync(short gameId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.lode_admin_board($1, $2, $3)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = from });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = to });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>
    /// Lô Đề Nhanh's draws on sale, a stream each, with what their tickets stand to pay number by number (V134's
    /// game.lode_admin_exposure, mapped by <see cref="Exposure"/> on the North's layout — 303's sheet): the admin sets a special
    /// prize by it. A stored ticket the rules cannot settle throws, as its settlement would (CLAUDE.md rule 20).
    /// </summary>
    public async Task<IReadOnlyList<LoDeStreamExposure>> ExposureAsync(CancellationToken cancellationToken)
    {
        var draws = new List<(string Stream, string DrawKey, DateTimeOffset ClosesAt, List<Ticket> Tickets)>();
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false))
        await using (var command = new NpgsqlCommand(
            "SELECT stream, draw_key, closes_at, ticket_id, player_id, bet_kind, numbers, unit_stake, pay_count, rate_bp, cost FROM game.lode_admin_exposure()",
            connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var stream = reader.GetString(0);
                if (draws.Count == 0 || draws[^1].Stream != stream)
                {
                    draws.Add((stream, reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2), []));
                }

                if (!reader.IsDBNull(3))
                {
                    draws[^1].Tickets.Add(new Ticket(
                        reader.GetInt64(3),
                        reader.GetInt64(4),
                        (BetKind)reader.GetInt16(5),
                        reader.GetFieldValue<string[]>(6),
                        reader.GetInt64(7),
                        new Price(reader.GetInt16(8), reader.GetInt64(9)),
                        reader.GetInt64(10)));
                }
            }
        }

        return [.. draws.Select(draw => new LoDeStreamExposure(draw.Stream, draw.DrawKey, draw.ClosesAt, Exposure.Of(SheetLayout.North, draw.Tickets)))];
    }

    /// <summary>
    /// Sets (or replaces) what <paramref name="stream"/>'s draw on sale is drawn at its close: its special prize, or the whole
    /// sheet (<paramref name="numbers"/>, the North's 27, the special first). Refused while sign-up is open, when no draw of the
    /// stream is on sale a second from its close (<see cref="LoDeResultSetResult.Closed"/>), and when the numbers do not read
    /// (<see cref="LoDeResultSetResult.Refused"/>).
    /// </summary>
    public async Task<LoDeResultSetOutcome> SetAsync(
        string stream, string special, IReadOnlyList<string>? numbers, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(special);
        var by = $"admin:{actorUsername}";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await AuditAsync(connection, transaction, actorUserId, "lode.result.set.refused", Detail(stream, special, numbers, "sign_up_open", null), ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new LoDeResultSetOutcome(LoDeResultSetResult.Disabled);
        }

        JsonElement answer;
        await using (var set = new NpgsqlCommand("SELECT game.admin_set_lode_result($1, $2, $3, $4, $5)::text", connection, transaction))
        {
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = stream });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = special });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = numbers is null ? DBNull.Value : numbers.ToArray() });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            var text = (string?)await set.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("game.admin_set_lode_result answered NULL.");
            using var document = JsonDocument.Parse(text);
            answer = document.RootElement.Clone();
        }

        if (answer.TryGetProperty("refused", out var refused))
        {
            var why = refused.GetString() ?? "closed";
            await AuditAsync(connection, transaction, actorUserId, "lode.result.set.refused", Detail(stream, special, numbers, why, null), ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new LoDeResultSetOutcome(why == "closed" ? LoDeResultSetResult.Closed : LoDeResultSetResult.Refused);
        }

        var drawKey = answer.GetProperty("drawKey").GetString();
        await AuditAsync(connection, transaction, actorUserId, "lode.result.set", Detail(stream, special, numbers, null, drawKey), ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new LoDeResultSetOutcome(LoDeResultSetResult.Ok, drawKey);
    }

    /// <summary>Cancels <paramref name="stream"/>'s pending set result: false when it had none.</summary>
    public async Task<bool> ClearAsync(string stream, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int cancelled;
        await using (var clear = new NpgsqlCommand(
            "UPDATE game.lode_result_override SET status = 3, reason = 'Admin huỷ lệnh.' WHERE game_id = $1 AND stream = $2 AND status = 1",
            connection,
            transaction))
        {
            clear.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = SetGameId });
            clear.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = stream });
            cancelled = await clear.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (cancelled > 0)
        {
            await AuditAsync(connection, transaction, actorUserId, "lode.result.clear", JsonSerializer.Serialize(new { stream }), ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    private static string Detail(string stream, string special, IReadOnlyList<string>? numbers, string? reason, string? drawKey) =>
        JsonSerializer.Serialize(new { stream, special, whole = numbers is not null, reason, drawKey });

    private static Task AuditAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long actorUserId, string action, string detail, IPAddress? ip, CancellationToken cancellationToken) =>
        BackofficeAudit.WriteAsync(connection, transaction, actorUserId, action, $"game:{SetGameId}", detail, ip, cancellationToken);
}
