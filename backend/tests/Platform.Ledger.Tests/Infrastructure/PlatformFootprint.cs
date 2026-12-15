using System.Text;
using Npgsql;

namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>
/// What of the platform a database holds, as facts read from PostgreSQL itself: one key and one value for every object of every schema
/// (its definition, owner, privileges, comment), every row of every table, the database's own settings, event triggers and extensions,
/// and the roles its objects name (their attributes and memberships). Taken before and after a line's migration stream runs, the two say
/// what the stream changed of the platform (<see cref="ChangesOfALine"/>; docs/KE-HOACH-TAI-CAU-TRUC.md §2.5) — whatever SQL did it, a
/// DO block or EXECUTE included, since it reads what is there and not what a script says.
/// </summary>
/// <remarks>
/// <para>What a line's stream may do (the lead, 2026-12-15: schema game "default-deny" with claims; no DML on the platform outside game):</para>
/// <list type="bullet">
/// <item>every schema but <c>game</c> is the platform's — <c>public</c> too: a line's stream changes, adds or removes nothing there, rows
///   included (the closed lists <c>ledger.account_kind</c>, <c>ledger.transaction_kind</c>, <c>identity.player_kind</c>, and the base
///   stream's history). The one exception is the running stream's own history table, by its name;</item>
/// <item>in <c>game</c>, what the base stream made is the platform's too, unless the line CLAIMS it (a table, function or type of its
///   own family, by name — reviewed by the lead at step C): its definition stays, its rows stay. Rows may be ADDED to it (a line's game
///   brings its switch, lease and pools that way); what is new in <c>game</c> is the line's;</item>
/// <item>a new role is the line's; a membership of a role the database named before, either way round, is not;</item>
/// <item>the database itself — its settings, event triggers, extensions, default privileges, schemas — is the platform's.</item>
/// </list>
/// <para>Not read: sequences' current values (a row added to a game table moves one), statistics, and the internal triggers PostgreSQL
/// puts on a table another table's foreign key references (a line's table referencing <c>identity.player</c> is the ordinary case).</para>
/// </remarks>
internal sealed class PlatformFootprint
{
    /// <summary>The one schema a line's stream may add to.</summary>
    public const string GameSchema = "game";

    /// <summary>Every row of every table, in batches of this many tables a statement.</summary>
    private const int TablesPerStatement = 100;

    private PlatformFootprint(IReadOnlyDictionary<string, string> facts) => Facts = facts;

    /// <summary>The facts: kind|object[|part] → value.</summary>
    public IReadOnlyDictionary<string, string> Facts { get; }

    /// <summary>The schemas the database holds (system schemas apart).</summary>
    public IReadOnlySet<string> Schemas =>
        Facts.Keys.Where(key => key.StartsWith("schema|", StringComparison.Ordinal)).Select(key => key["schema|".Length..]).ToHashSet(StringComparer.Ordinal);

    /// <summary>The footprint as one session of <paramref name="dataSource"/> reads it.</summary>
    public static async Task<PlatformFootprint> TakeAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await TakeAsync(connection, transaction: null, cancellationToken);
    }

    /// <summary>The footprint as <paramref name="connection"/> sees it — inside <paramref name="transaction"/>, when one is given.</summary>
    public static async Task<PlatformFootprint> TakeAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var facts = new Dictionary<string, string>(StringComparer.Ordinal);
        var tables = new List<string>();
        await using (var command = new NpgsqlCommand(CatalogSql, connection, transaction))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var key = reader.GetString(0);
                facts[key] = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
                if (!reader.IsDBNull(2))
                {
                    tables.Add(reader.GetString(2));
                }
            }
        }

        foreach (var batch in tables.Chunk(TablesPerStatement))
        {
            var sql = new StringBuilder();
            foreach (var table in batch)
            {
                if (sql.Length > 0)
                {
                    sql.Append("\nUNION ALL ");
                }

                // The table's name as the facts write it (schema.name, unquoted), and each row's text, hashed.
                sql.Append("SELECT ").Append(Literal(Unquoted(table))).Append(", md5(t::text) FROM ").Append(table).Append(" AS t");
            }

            await using var rows = new NpgsqlCommand(sql.ToString(), connection, transaction);
            await using var reader = await rows.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                facts[$"row|{reader.GetString(0)}|{reader.GetString(1)}"] = string.Empty;
            }
        }

        return new PlatformFootprint(facts);
    }

    /// <summary>
    /// What a line's stream changed of the platform between <paramref name="before"/> and <paramref name="after"/>, one line each; empty when
    /// nothing. <paramref name="historyTable"/> is the running stream's own history table (in <c>public</c>); <paramref name="claimed"/> the
    /// objects of <c>game</c> the line claims, as <c>game.name</c>.
    /// </summary>
    /// <exception cref="ArgumentException">A claim is outside <c>game</c>, or names nothing the database held before.</exception>
    public static IReadOnlyList<string> ChangesOfALine(PlatformFootprint before, PlatformFootprint after, string historyTable, IReadOnlyCollection<string> claimed)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentException.ThrowIfNullOrWhiteSpace(historyTable);
        ArgumentNullException.ThrowIfNull(claimed);
        foreach (var claim in claimed)
        {
            if (SchemaOf(claim) != GameSchema)
            {
                throw new ArgumentException($"A line claims only what is in {GameSchema}: '{claim}'.", nameof(claimed));
            }

            if (!before.Facts.Keys.Any(key => Kind(key) is "rel" or "fn" or "type" && NameOf(ObjectOf(key)) == claim))
            {
                throw new ArgumentException($"The claim '{claim}' names nothing the database held.", nameof(claimed));
            }
        }

        var ownHistory = $"public.{historyTable}";
        bool Exempt(string key)
        {
            var name = NameOf(ObjectOf(key));
            return name == ownHistory || claimed.Contains(name);
        }

        var changes = new List<string>();
        foreach (var (key, value) in before.Facts.OrderBy(fact => fact.Key, StringComparer.Ordinal))
        {
            if (Exempt(key))
            {
                continue;
            }

            if (!after.Facts.TryGetValue(key, out var now))
            {
                changes.Add($"removed {key}");
            }
            else if (now != value)
            {
                changes.Add($"changed {key}: {Short(value)} -> {Short(now)}");
            }
        }

        foreach (var (key, _) in after.Facts.Where(fact => !before.Facts.ContainsKey(fact.Key)).OrderBy(fact => fact.Key, StringComparer.Ordinal))
        {
            if (Exempt(key) || IsTheLines(key, before))
            {
                continue;
            }

            changes.Add($"added {key}");
        }

        return changes;
    }

    /// <summary>Whether a fact <paramref name="before"/> did not have is the line's to add.</summary>
    private static bool IsTheLines(string key, PlatformFootprint before)
    {
        var kind = Kind(key);
        var obj = ObjectOf(key);
        switch (kind)
        {
            // A row of a table in game: of a table the line made, or a new row of one the base stream made (its switch, its lease).
            case "row":
                return SchemaOf(obj) == GameSchema;

            // A part of a table: only of a table the line made — a column, constraint, index, trigger, policy or rule added to one the base
            // stream made changes the platform's table.
            case "col" or "con" or "idx" or "trg" or "pol" or "rule":
                return SchemaOf(obj) == GameSchema && !before.Facts.ContainsKey($"rel|{obj}");

            // A new table, view, sequence, function or type: in game.
            case "rel" or "fn" or "type":
                return SchemaOf(obj) == GameSchema;

            // A new role is the line's; a membership is not when either of its roles is one the database named before.
            case "role":
                return true;
            case "member":
                var parts = key.Split('|');
                return !before.Facts.ContainsKey($"role|{parts[1]}") && !before.Facts.ContainsKey($"role|{parts[2]}");

            // The database's own: its schemas, default privileges, event triggers, extensions, settings.
            default:
                return false;
        }
    }

    private static string Kind(string key) => key[..key.IndexOf('|', StringComparison.Ordinal)];

    /// <summary>The object a fact is about: the second field (a relation, function, type, schema or role).</summary>
    private static string ObjectOf(string key)
    {
        var parts = key.Split('|');
        return parts.Length > 1 ? parts[1] : string.Empty;
    }

    /// <summary>An object's name without a function's arguments.</summary>
    private static string NameOf(string obj)
    {
        var open = obj.IndexOf('(', StringComparison.Ordinal);
        return open < 0 ? obj : obj[..open];
    }

    private static string SchemaOf(string obj)
    {
        var dot = obj.IndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? string.Empty : obj[..dot];
    }

    private static string Short(string value) => value.Length <= 160 ? value : $"{value[..160]}…";

    private static string Literal(string text) => $"'{text.Replace("'", "''", StringComparison.Ordinal)}'";

    /// <summary>schema.name from a name quoted for SQL (<c>format('%I.%I')</c>).</summary>
    private static string Unquoted(string quoted)
    {
        var text = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < quoted.Length; i++)
        {
            var c = quoted[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < quoted.Length && quoted[i + 1] == '"')
                {
                    text.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else
            {
                text.Append(c);
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// The catalog's facts: key, value, and — for a table whose rows are read next — its name quoted for SQL. Schemas are every schema but
    /// the system's; the roles are those the database's objects name (owners, grantees, default privileges).
    /// </summary>
    private const string CatalogSql = """
        WITH ns AS (
            SELECT n.oid, n.nspname, n.nspowner, n.nspacl
              FROM pg_namespace AS n
             WHERE n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast')
               AND n.nspname NOT LIKE 'pg\_temp\_%' AND n.nspname NOT LIKE 'pg\_toast\_temp\_%'),
        rel AS (
            SELECT c.oid, ns.nspname || '.' || c.relname AS name, ns.nspname, c.relname, c.relkind, c.relowner, c.relacl, c.reloptions, c.relpersistence,
                   c.relrowsecurity, c.relforcerowsecurity, c.relreplident, c.relpartbound, c.relispartition
              FROM pg_class AS c JOIN ns ON ns.oid = c.relnamespace
             WHERE c.relkind IN ('r', 'p', 'v', 'm', 'S', 'f', 'c')),
        named_roles AS (
            SELECT relowner AS role FROM rel
            UNION SELECT p.proowner FROM pg_proc AS p JOIN ns ON ns.oid = p.pronamespace
            UNION SELECT nspowner FROM ns
            UNION SELECT t.typowner FROM pg_type AS t JOIN ns ON ns.oid = t.typnamespace
            UNION SELECT (aclexplode(relacl)).grantee FROM rel WHERE relacl IS NOT NULL
            UNION SELECT (aclexplode(p.proacl)).grantee FROM pg_proc AS p JOIN ns ON ns.oid = p.pronamespace WHERE p.proacl IS NOT NULL
            UNION SELECT (aclexplode(nspacl)).grantee FROM ns WHERE nspacl IS NOT NULL
            UNION SELECT (aclexplode(t.typacl)).grantee FROM pg_type AS t JOIN ns ON ns.oid = t.typnamespace WHERE t.typacl IS NOT NULL
            UNION SELECT (aclexplode(a.attacl)).grantee FROM pg_attribute AS a JOIN rel ON rel.oid = a.attrelid WHERE a.attacl IS NOT NULL
            UNION SELECT defaclrole FROM pg_default_acl),
        roles AS (SELECT r.* FROM pg_roles AS r WHERE r.oid IN (SELECT role FROM named_roles))
        SELECT 'schema|' || nspname, concat_ws(' | ', pg_get_userbyid(nspowner), nspacl::text, obj_description(oid, 'pg_namespace')), NULL
          FROM ns
        UNION ALL
        SELECT 'rel|' || name,
               concat_ws(' | ', relkind, pg_get_userbyid(relowner), relacl::text, reloptions::text, relpersistence, relrowsecurity,
                         relforcerowsecurity, relreplident, relispartition, pg_get_expr(relpartbound, oid), obj_description(oid, 'pg_class'),
                         CASE WHEN relkind IN ('v', 'm') THEN pg_get_viewdef(oid) END,
                         (SELECT concat_ws(' ', s.seqtypid::regtype, s.seqstart, s.seqincrement, s.seqmax, s.seqmin, s.seqcache, s.seqcycle)
                            FROM pg_sequence AS s WHERE s.seqrelid = rel.oid)),
               CASE WHEN relkind = 'r' THEN format('%I.%I', nspname, relname) END
          FROM rel
        UNION ALL
        SELECT 'col|' || rel.name || '|' || a.attname,
               concat_ws(' | ', format_type(a.atttypid, a.atttypmod), a.attnotnull, pg_get_expr(d.adbin, d.adrelid), a.attidentity, a.attgenerated,
                         (SELECT co.collname FROM pg_collation AS co WHERE co.oid = a.attcollation), a.attacl::text, col_description(rel.oid, a.attnum)),
               NULL
          FROM pg_attribute AS a JOIN rel ON rel.oid = a.attrelid
          LEFT JOIN pg_attrdef AS d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
         WHERE a.attnum > 0 AND NOT a.attisdropped AND rel.relkind <> 'S'
        UNION ALL
        SELECT 'con|' || rel.name || '|' || co.conname,
               concat_ws(' | ', pg_get_constraintdef(co.oid), co.convalidated, co.condeferrable, co.condeferred, co.connoinherit), NULL
          FROM pg_constraint AS co JOIN rel ON rel.oid = co.conrelid
        UNION ALL
        SELECT 'idx|' || rel.name || '|' || i.relname,
               concat_ws(' | ', pg_get_indexdef(i.oid), x.indisvalid, x.indisready, obj_description(i.oid, 'pg_class')), NULL
          FROM pg_index AS x JOIN pg_class AS i ON i.oid = x.indexrelid JOIN rel ON rel.oid = x.indrelid
        UNION ALL
        SELECT 'trg|' || rel.name || '|' || tg.tgname, concat_ws(' | ', pg_get_triggerdef(tg.oid), tg.tgenabled), NULL
          FROM pg_trigger AS tg JOIN rel ON rel.oid = tg.tgrelid
         WHERE NOT tg.tgisinternal
        UNION ALL
        SELECT 'pol|' || rel.name || '|' || po.polname,
               concat_ws(' | ', po.polcmd, po.polpermissive, po.polroles::regrole[]::text, pg_get_expr(po.polqual, po.polrelid),
                         pg_get_expr(po.polwithcheck, po.polrelid)), NULL
          FROM pg_policy AS po JOIN rel ON rel.oid = po.polrelid
        UNION ALL
        SELECT 'rule|' || rel.name || '|' || ru.rulename, concat_ws(' | ', pg_get_ruledef(ru.oid), ru.ev_enabled), NULL
          FROM pg_rewrite AS ru JOIN rel ON rel.oid = ru.ev_class
         WHERE ru.rulename <> '_RETURN'
        UNION ALL
        SELECT 'fn|' || ns.nspname || '.' || p.proname || '(' || pg_get_function_identity_arguments(p.oid) || ')',
               concat_ws(' | ', p.prokind, pg_get_userbyid(p.proowner), p.prosecdef, p.proacl::text, p.proconfig::text,
                         CASE WHEN p.prokind <> 'a' THEN md5(pg_get_functiondef(p.oid)) END, obj_description(p.oid, 'pg_proc')),
               NULL
          FROM pg_proc AS p JOIN ns ON ns.oid = p.pronamespace
        UNION ALL
        SELECT 'type|' || ns.nspname || '.' || t.typname,
               concat_ws(' | ', t.typtype, pg_get_userbyid(t.typowner), t.typacl::text, obj_description(t.oid, 'pg_type'),
                         (SELECT string_agg(e.enumlabel, ',' ORDER BY e.enumsortorder) FROM pg_enum AS e WHERE e.enumtypid = t.oid),
                         CASE WHEN t.typtype = 'd' THEN concat_ws(' ', format_type(t.typbasetype, t.typtypmod), t.typnotnull, t.typdefault) END,
                         (SELECT string_agg(pg_get_constraintdef(co.oid), ',' ORDER BY co.conname) FROM pg_constraint AS co WHERE co.contypid = t.oid)),
               NULL
          FROM pg_type AS t JOIN ns ON ns.oid = t.typnamespace
         WHERE t.typtype IN ('e', 'd', 'r')
            OR (t.typtype = 'c' AND (SELECT c.relkind FROM pg_class AS c WHERE c.oid = t.typrelid) = 'c')
        UNION ALL
        SELECT 'defacl|' || pg_get_userbyid(da.defaclrole) || '|' || coalesce(n.nspname, '*') || '|' || da.defaclobjtype::text, da.defaclacl::text, NULL
          FROM pg_default_acl AS da LEFT JOIN pg_namespace AS n ON n.oid = da.defaclnamespace
        UNION ALL
        SELECT 'evt|' || ev.evtname, concat_ws(' | ', ev.evtevent, pg_get_userbyid(ev.evtowner), ev.evtfoid::regprocedure, ev.evtenabled, ev.evttags::text), NULL
          FROM pg_event_trigger AS ev
        UNION ALL
        SELECT 'ext|' || x.extname, concat_ws(' | ', x.extversion, x.extnamespace::regnamespace, x.extconfig::text), NULL
          FROM pg_extension AS x
        UNION ALL
        SELECT 'database|', concat_ws(' | ', pg_get_userbyid(d.datdba), d.datacl::text, d.datconnlimit, d.datallowconn), NULL
          FROM pg_database AS d WHERE d.datname = current_database()
        UNION ALL
        SELECT 'dbset|' || coalesce(pg_get_userbyid(nullif(s.setrole, 0)), '*'), s.setconfig::text, NULL
          FROM pg_db_role_setting AS s
         WHERE s.setdatabase = (SELECT d.oid FROM pg_database AS d WHERE d.datname = current_database())
        UNION ALL
        SELECT 'role|' || r.rolname,
               concat_ws(' | ', r.rolsuper, r.rolinherit, r.rolcreaterole, r.rolcreatedb, r.rolcanlogin, r.rolreplication, r.rolbypassrls,
                         r.rolconnlimit, r.rolvaliduntil,
                         (SELECT s.setconfig::text FROM pg_db_role_setting AS s WHERE s.setrole = r.oid AND s.setdatabase = 0)),
               NULL
          FROM roles AS r
        UNION ALL
        SELECT 'member|' || pg_get_userbyid(m.roleid) || '|' || pg_get_userbyid(m.member) || '|' || pg_get_userbyid(m.grantor),
               concat_ws(' | ', m.admin_option, m.inherit_option, m.set_option), NULL
          FROM pg_auth_members AS m
         WHERE m.roleid IN (SELECT oid FROM roles) OR m.member IN (SELECT oid FROM roles)
        """;
}
