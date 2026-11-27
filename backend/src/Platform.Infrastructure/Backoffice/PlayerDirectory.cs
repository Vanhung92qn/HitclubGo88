using System.Net;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// One row of the admin player list. <see cref="EffectiveLabel"/> is COALESCE(label, kind): the explicit label, or the kind when unset.
/// <see cref="Balance"/> is main + safe; <see cref="Main"/> the main account alone — what a money adjustment may take (display only:
/// the worker decides on the balance under its lock, docs/THIET-KE-NAP-RUT.md). <see cref="Phone"/> is the player's verified number,
/// masked (<c>*****45678</c>), or null (V491 identity.admin_phone_links; the full number only on the player's page, for a superadmin).
/// </summary>
public sealed record PlayerRow(
    long Id,
    string Username,
    string DisplayName,
    short Kind,
    short? Label,
    short EffectiveLabel,
    short Status,
    bool IsTestAccount,
    DateTimeOffset CreatedAt,
    long Balance,
    long Main,
    string? Phone = null);

public sealed record PlayerPage(IReadOnlyList<PlayerRow> Items, long Total);

/// <summary>
/// Filters for the player list. Null means "no filter". Label filters on the EFFECTIVE label (COALESCE with kind). HasPhone: with a
/// verified number (true) or without (false).
/// </summary>
public sealed record PlayerFilter(string? Search, short? Kind, short? Label, short? Status, int Page, int PageSize, bool? HasPhone = null);

/// <summary>
/// The admin panel's player directory over V034, connected as backoffice_app: a filtered, paged list with each player's
/// balance (the sum of its ledger.account rows of kind 1 + 2, as BotReportQuery), and setting a player's label. Reads the
/// non-secret player columns only (the role has no grant on password_hash). The label steers the card deals elsewhere: the
/// game host reads it for its deal levers (<see cref="CardDealAdmin"/> sets their dial).
/// </summary>
public sealed class PlayerDirectory(NpgsqlDataSource dataSource)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;

    public async Task<PlayerPage> ListAsync(PlayerFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var size = Math.Clamp(filter.PageSize <= 0 ? DefaultPageSize : filter.PageSize, 1, MaxPageSize);
        var page = Math.Max(filter.Page, 1);
        var offset = (long)(page - 1) * size;
        var search = string.IsNullOrWhiteSpace(filter.Search) ? null : filter.Search.Trim();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            """
            SELECT p.id, p.username, p.display_name, p.kind, p.label, COALESCE(p.label, p.kind) AS effective_label,
                   p.status, p.is_test_account, p.created_at, COALESCE(bal.balance, 0)::bigint AS balance,
                   count(*) OVER() AS total, COALESCE(bal.main, 0)::bigint AS main, pl.phone
              FROM identity.player p
              LEFT JOIN (SELECT owner_id, sum(balance) AS balance, sum(balance) FILTER (WHERE kind = 1) AS main
                           FROM ledger.account WHERE kind IN (1, 2) GROUP BY owner_id) bal
                ON bal.owner_id = p.id
              LEFT JOIN identity.admin_phone_links() AS pl ON pl.player_id = p.id
             WHERE ($1 IS NULL OR p.username LIKE '%' || $1 || '%' OR p.display_name LIKE '%' || $1 || '%')
               AND ($2 IS NULL OR p.kind = $2)
               AND ($3 IS NULL OR COALESCE(p.label, p.kind) = $3)
               -- Closed for good (3, V541) leaves the list unless asked for by its status (the owner's Q8, 2026-11-27).
               AND (($4 IS NULL AND p.status <> 3) OR p.status = $4)
               AND ($7 IS NULL OR (pl.player_id IS NOT NULL) = $7)
             ORDER BY p.id
             LIMIT $5 OFFSET $6
            """,
            connection);
        command.Parameters.Add(new NpgsqlParameter { Value = search ?? (object)DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        command.Parameters.Add(Nullable(filter.Kind));
        command.Parameters.Add(Nullable(filter.Label));
        command.Parameters.Add(Nullable(filter.Status));
        command.Parameters.Add(new NpgsqlParameter { Value = size, NpgsqlDbType = NpgsqlDbType.Integer });
        command.Parameters.Add(new NpgsqlParameter { Value = offset, NpgsqlDbType = NpgsqlDbType.Bigint });
        command.Parameters.Add(new NpgsqlParameter { Value = filter.HasPhone ?? (object)DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean });

        var items = new List<PlayerRow>(size);
        long total = 0;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            total = reader.GetInt64(10);
            items.Add(new PlayerRow(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt16(3),
                await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt16(4),
                reader.GetInt16(5),
                reader.GetInt16(6),
                reader.GetBoolean(7),
                reader.GetFieldValue<DateTimeOffset>(8),
                reader.GetInt64(9),
                reader.GetInt64(11),
                await reader.IsDBNullAsync(12, cancellationToken).ConfigureAwait(false) ? null : PhoneNumbers.Masked(reader.GetString(12))));
        }

        return new PlayerPage(items, total);
    }

    /// <summary>Sets (or clears, with null) a player's label and audits it. False when the player does not exist.</summary>
    public async Task<bool> SetLabelAsync(long playerId, short? label, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        int rows;
        await using (var update = new NpgsqlCommand("UPDATE identity.player SET label = $2 WHERE id = $1", connection, transaction))
        {
            update.Parameters.Add(new NpgsqlParameter { Value = playerId, NpgsqlDbType = NpgsqlDbType.Bigint });
            update.Parameters.Add(Nullable(label));
            rows = await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (rows == 0)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        var detail = label is { } code ? $"{{\"label\":{code}}}" : "{\"label\":null}";
        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "player.label.set", "player:" + playerId, detail, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static NpgsqlParameter Nullable(short? value) =>
        new() { Value = value.HasValue ? value.Value : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Smallint };
}
