using System.Data;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// What the audit page asks (docs/THIET-KE-VONG-DOI-DU-LIEU.md §21): every filter optional, all of them together. <see cref="Actor"/> an
/// admin's id, or <see cref="NoActor"/>: the acts with no admin known (a failed login under a name no admin has, a bootstrap).
/// <see cref="Action"/> one code, or a family when it ends with a dot ("login." is login.success and login.failure). <see cref="Target"/>
/// one target exactly ("player:12" is not "player:120"); <see cref="TargetKind"/> the part of a target before its first colon ("player").
/// <see cref="From"/> and <see cref="To"/> business days, both counted. <see cref="Before"/> an event id: the page after it, newest first.
/// </summary>
public sealed record AuditQuery(
    long? Actor = null,
    bool NoActor = false,
    string? Action = null,
    string? Target = null,
    string? TargetKind = null,
    DateOnly? From = null,
    DateOnly? To = null,
    long? Before = null,
    int Limit = AuditAdmin.DefaultPage);

/// <summary>One act: when (the database's clock at its transaction), who (null: no admin known), what, on what, the detail, from where.</summary>
public sealed record AuditLine(
    long Id, DateTimeOffset At, long? ActorId, string? Actor, string Action, string? Target, JsonNode? Detail, string? Ip);

/// <summary>A value of a filter and how many acts carry it.</summary>
public sealed record AuditFacet(string Name, long Count);

/// <summary>An admin, and how many acts are theirs: every admin, those who never acted too.</summary>
public sealed record AuditAdminFacet(long Id, string Username, long Count);

/// <summary>
/// What the filters can be (asked with the first page only): every action, every kind of target, every admin, the acts with no admin
/// known, all the acts.
/// </summary>
public sealed record AuditFacets(
    IReadOnlyList<AuditFacet> Actions, IReadOnlyList<AuditFacet> TargetKinds, IReadOnlyList<AuditAdminFacet> Admins, long NoActor, long Total);

/// <summary>
/// A page of acts, newest first. <see cref="Next"/> the event id to ask the next page before; null at the last page. <see cref="Matched"/>
/// and <see cref="Facets"/> come with the first page only (no <see cref="AuditQuery.Before"/>): the acts the filters match, all pages.
/// </summary>
public sealed record AuditPage(IReadOnlyList<AuditLine> Rows, long? Next, long? Matched, AuditFacets? Facets);

/// <summary>Why the page refuses a query: nothing is read.</summary>
public enum AuditRefusal
{
    None,
    BadActor,
    BadAction,
    BadTarget,
    BadTargetKind,
    BadRange,
    BadPage,
}

/// <summary>
/// Hệ thống › Nhật ký kiểm toán (B8, docs/THIET-KE-VONG-DOI-DU-LIEU.md §21; 3.3 of the review): audit.event as the page reads it, by
/// backoffice_app, in one snapshot — filtered by admin, action, target and business days (the business calendar's, the one place the
/// days are turned into instants). Read only: the log is append-only to every runtime role (V030), and no page writes it but by acting.
/// A superadmin's page: the acts carry the admins' addresses and the names typed at failed logins.
/// </summary>
public sealed partial class AuditAdmin(NpgsqlDataSource dataSource, BusinessCalendar calendar)
{
    /// <summary>The acts a page shows when no size is asked.</summary>
    public const int DefaultPage = 100;

    /// <summary>The most acts a page shows.</summary>
    public const int MostPage = 200;

    /// <summary>The longest target the page looks for (the targets written are a kind and an id).</summary>
    public const int MostTarget = 200;

    private const string Filters = """
         WHERE ($1::bigint IS NULL OR e.actor_user_id = $1)
           AND (NOT $2 OR e.actor_user_id IS NULL)
           AND ($3::text IS NULL OR e.action = $3)
           AND ($4::text IS NULL OR left(e.action, length($4)) = $4)
           AND ($5::text IS NULL OR e.target = $5)
           AND ($6::text IS NULL OR split_part(e.target, ':', 1) = $6)
           AND ($7::timestamptz IS NULL OR e.occurred_at >= $7)
           AND ($8::timestamptz IS NULL OR e.occurred_at < $8)
        """;

    /// <summary>Why a query is refused, or <see cref="AuditRefusal.None"/>: the same checks <see cref="ReadAsync"/> makes before it reads.</summary>
    public static AuditRefusal RefusalOf(AuditQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Actor is <= 0 || (query.Actor is not null && query.NoActor))
        {
            return AuditRefusal.BadActor;
        }

        if (query.Action is not null && !ActionPattern().IsMatch(query.Action))
        {
            return AuditRefusal.BadAction;
        }

        if (query.Target is not null && (query.Target.Length is 0 or > MostTarget))
        {
            return AuditRefusal.BadTarget;
        }

        if (query.TargetKind is not null && !KindPattern().IsMatch(query.TargetKind))
        {
            return AuditRefusal.BadTargetKind;
        }

        if (query.From is { } from && query.To is { } to && from > to)
        {
            return AuditRefusal.BadRange;
        }

        return query.Before is <= 0 || query.Limit is < 1 or > MostPage ? AuditRefusal.BadPage : AuditRefusal.None;
    }

    /// <summary>A page of acts, or null when <see cref="RefusalOf"/> refuses the query.</summary>
    public async Task<AuditPage?> ReadAsync(AuditQuery query, CancellationToken cancellationToken)
    {
        if (RefusalOf(query) is not AuditRefusal.None)
        {
            return null;
        }

        var family = query.Action is { } action && action.EndsWith('.') ? action : null;
        var exact = family is null ? query.Action : null;
        var since = query.From is { } from ? calendar.StartOf(from) : (DateTimeOffset?)null;
        var until = query.To is { } to ? calendar.StartOf(to.AddDays(1)) : (DateTimeOffset?)null;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);

        var rows = new List<AuditLine>();
        await using (var page = new NpgsqlCommand(
            $"""
            SELECT e.id, e.occurred_at, e.actor_user_id, u.username, e.action, e.target, e.detail::text, host(e.client_ip)
              FROM audit.event AS e
              LEFT JOIN backoffice.admin_user AS u ON u.id = e.actor_user_id
            {Filters}
               AND ($9::bigint IS NULL OR e.id < $9)
             ORDER BY e.id DESC
             LIMIT $10
            """,
            connection, transaction))
        {
            AddFilters(page, query, exact, family, since, until);
            page.Parameters.Add(Value(query.Before, NpgsqlDbType.Bigint));
            page.Parameters.Add(new NpgsqlParameter { Value = query.Limit + 1, NpgsqlDbType = NpgsqlDbType.Integer });
            await using var reader = await page.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rows.Add(new AuditLine(
                    reader.GetInt64(0),
                    reader.GetFieldValue<DateTimeOffset>(1),
                    reader.IsDBNull(2) ? null : reader.GetInt64(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5),
                    reader.IsDBNull(6) ? null : JsonNode.Parse(reader.GetString(6)),
                    reader.IsDBNull(7) ? null : reader.GetString(7)));
            }
        }

        // One more than the page asked for: whether a page follows. The next page starts before the page's last act.
        long? next = null;
        if (rows.Count > query.Limit)
        {
            rows.RemoveAt(rows.Count - 1);
            next = rows[^1].Id;
        }

        long? matched = null;
        AuditFacets? facets = null;
        if (query.Before is null)
        {
            await using (var count = new NpgsqlCommand($"SELECT count(*) FROM audit.event AS e {Filters}", connection, transaction))
            {
                AddFilters(count, query, exact, family, since, until);
                matched = (long)(await count.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
            }

            facets = await ReadFacetsAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new AuditPage(rows, next, matched, facets);
    }

    private static async Task<AuditFacets> ReadFacetsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        // Byte order, whatever the database's collation: a natural-language one weighs the dot last ("loginbot.set" before
        // "login.failure"), which splits a family that the page groups by its prefix.
        var actions = await FacetsAsync(
            connection, transaction, "SELECT action, count(*) FROM audit.event GROUP BY action ORDER BY action COLLATE \"C\"", cancellationToken).ConfigureAwait(false);
        var kinds = await FacetsAsync(
            connection, transaction,
            "SELECT split_part(target, ':', 1), count(*) FROM audit.event WHERE target IS NOT NULL GROUP BY 1 ORDER BY split_part(target, ':', 1) COLLATE \"C\"",
            cancellationToken).ConfigureAwait(false);

        var admins = new List<AuditAdminFacet>();
        await using (var command = new NpgsqlCommand(
            """
            SELECT u.id, u.username, count(e.id)
              FROM backoffice.admin_user AS u
              LEFT JOIN audit.event AS e ON e.actor_user_id = u.id
             GROUP BY u.id, u.username
             ORDER BY u.id
            """,
            connection, transaction))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                admins.Add(new AuditAdminFacet(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
            }
        }

        await using var totals = new NpgsqlCommand(
            "SELECT count(*) FILTER (WHERE actor_user_id IS NULL), count(*) FROM audit.event", connection, transaction);
        await using var row = await totals.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await row.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new AuditFacets(actions, kinds, admins, row.GetInt64(0), row.GetInt64(1));
    }

    private static async Task<List<AuditFacet>> FacetsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, CancellationToken cancellationToken)
    {
        var facets = new List<AuditFacet>();
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            facets.Add(new AuditFacet(reader.GetString(0), reader.GetInt64(1)));
        }

        return facets;
    }

    private static void AddFilters(
        NpgsqlCommand command, AuditQuery query, string? exact, string? family, DateTimeOffset? since, DateTimeOffset? until)
    {
        command.Parameters.Add(Value(query.Actor, NpgsqlDbType.Bigint));
        command.Parameters.Add(new NpgsqlParameter { Value = query.NoActor, NpgsqlDbType = NpgsqlDbType.Boolean });
        command.Parameters.Add(Value(exact, NpgsqlDbType.Text));
        command.Parameters.Add(Value(family, NpgsqlDbType.Text));
        command.Parameters.Add(Value(query.Target, NpgsqlDbType.Text));
        command.Parameters.Add(Value(query.TargetKind, NpgsqlDbType.Text));
        command.Parameters.Add(Value(since, NpgsqlDbType.TimestampTz));
        command.Parameters.Add(Value(until, NpgsqlDbType.TimestampTz));
    }

    private static NpgsqlParameter Value(object? value, NpgsqlDbType type) =>
        new() { Value = value ?? DBNull.Value, NpgsqlDbType = type };

    /// <summary>An action as V030's CHECK has them (a dotted verb), or a family of them: the leading part and its dot.</summary>
    [GeneratedRegex("^[a-z0-9_.]{1,64}$")]
    private static partial Regex ActionPattern();

    /// <summary>A kind of target as the acts write them: "player", "game_switch", "giftcode-code".</summary>
    [GeneratedRegex("^[A-Za-z0-9_.-]{1,64}$")]
    private static partial Regex KindPattern();
}
