using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What an admin's change to the quests' catalog came to.</summary>
public enum QuestCatalogOutcome
{
    /// <summary>Written, with its audit row.</summary>
    Done,

    /// <summary>No such quest (or, for a move, it is already first / last of its group): nothing written.</summary>
    NotFound,

    /// <summary>The fields cannot be a quest's (<see cref="QuestCatalogResult.Reason"/>): nothing written.</summary>
    Refused,

    /// <summary>The catalog is full: nothing written.</summary>
    Full,

    /// <summary>Somebody has claimed this quest's reward, so it is never removed — turn it off instead: nothing written.</summary>
    Claimed,
}

/// <summary>A change's outcome; <see cref="Id"/> is the quest's, <see cref="Reason"/> a refusal's code.</summary>
public sealed record QuestCatalogResult(QuestCatalogOutcome Outcome, short? Id = null, string? Reason = null);

/// <summary>
/// A quest as the page writes it (V775's lobby.quest, its group apart — a quest never changes group, see <see cref="QuestCatalogAdmin"/>).
/// <paramref name="Games"/> null: every game counts.
/// </summary>
public sealed record QuestFields(
    string Code,
    bool Daily,
    string Title,
    string Content,
    short Measure,
    IReadOnlyList<short>? Games,
    bool CardTables,
    long Target,
    long Reward,
    string? LobbyGameId,
    bool Enabled);

/// <summary>
/// The quests at the admin panel ("Nhiệm vụ", ticket 06 item 2; V841 over V775), connected as backoffice_app: each change through a
/// SECURITY DEFINER function (quest_writer) with its audit row, in one transaction; the catalog and the rewards paid through
/// admin_board_reader's reads. Every field is checked here first, by the same rules as the table's CHECKs — the table has the last word.
/// <list type="bullet">
/// <item>A quest never changes GROUP (daily): lobby.quest_claim's foreign key carries it, so a quest already paid for would lose its
///   claims. A quest of the other group is a new quest.</item>
/// <item>A quest somebody has claimed is never removed (the same foreign key): <see cref="QuestCatalogOutcome.Claimed"/>. Turning it off
///   takes it off every player's board at once, and its claims stay as they were.</item>
/// </list>
/// No money is moved here: a reward is paid by the Api's claim out of the promotion budget (<c>QuestReward</c> 41). Changing a quest's
/// reward changes what the NEXT claim pays; a claim already paid keeps the amount in its own row.
/// </summary>
public sealed partial class QuestCatalogAdmin(NpgsqlDataSource dataSource, BusinessCalendar calendar, TimeProvider time)
{
    /// <summary>Quests at the most (lobby.admin_add_quest's cap).</summary>
    public const int MostQuests = 40;

    /// <summary>Claims a page of the "who has been paid" list holds at the most (lobby.admin_quest_claims caps it too).</summary>
    public const int MostClaims = 200;

    /// <summary>
    /// The words the client looks for in a quest's text: finding one, it turns the quest's button into its coin-deposit popup
    /// (T587/ItemData.ts:46, :107-122). A quest with no lobby tile may not carry one — ck_quest_content_no_top_up.
    /// </summary>
    public static readonly string[] TopUpWords = ["ngân hàng", "1 pay", "cào thẻ", "thẻ cào", "momo", "codepay", "code pay", "tổng nạp"];

    /// <summary>Every quest in the board's order, with what it has paid in all and today, as JSON.</summary>
    public async Task<string> ListAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT lobby.admin_quests($1)::text", connection);
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.TimestampTz,
            Value = calendar.StartOf(AdminDays.Today(calendar, time)).ToUniversalTime(),
        });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "[]";
    }

    /// <summary>
    /// Who has been paid, newest first: one page of <paramref name="limit"/> claims from before <paramref name="before"/> (null: the
    /// newest), of quest <paramref name="questId"/> (null: every quest), as JSON.
    /// </summary>
    public async Task<string> ClaimsAsync(short? questId, DateTimeOffset? before, int limit, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT lobby.admin_quest_claims($1, $2, $3)::text", connection);
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.Smallint,
            Value = questId is { } quest ? quest : DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.TimestampTz,
            Value = before is { } at ? at.ToUniversalTime() : DBNull.Value,
        });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = Math.Clamp(limit, 1, MostClaims) });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "[]";
    }

    /// <summary>Adds <paramref name="fields"/> as a new quest, at the end of its group.</summary>
    public Task<QuestCatalogResult> AddAsync(QuestFields fields, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        if (RefusalOf(fields) is { } reason)
        {
            return Task.FromResult(new QuestCatalogResult(QuestCatalogOutcome.Refused, Reason: reason));
        }

        return WriteAsync(
            "SELECT lobby.admin_add_quest($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)",
            command =>
            {
                command.Parameters.Add(Text(fields.Code));
                command.Parameters.Add(Boolean(fields.Daily));
                Bind(command, fields);
            },
            "lobby.quest.add",
            answer => answer is short id ? (id, Detail(fields, withGroup: true)) : (null, null),
            actorUserId,
            ip,
            cancellationToken);
    }

    /// <summary>Changes quest <paramref name="id"/> to <paramref name="fields"/>; its group (daily) is not touched.</summary>
    public Task<QuestCatalogResult> UpdateAsync(short id, QuestFields fields, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        if (RefusalOf(fields) is { } reason)
        {
            return Task.FromResult(new QuestCatalogResult(QuestCatalogOutcome.Refused, Reason: reason));
        }

        return WriteAsync(
            "SELECT lobby.admin_update_quest($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)",
            command =>
            {
                command.Parameters.Add(Smallint(id));
                command.Parameters.Add(Text(fields.Code));
                Bind(command, fields);
            },
            "lobby.quest.update",
            answer => answer is true ? (id, Detail(fields, withGroup: false)) : (null, null),
            actorUserId,
            ip,
            cancellationToken);
    }

    /// <summary>Turns quest <paramref name="id"/> on or off (off: it is on nobody's board).</summary>
    public Task<QuestCatalogResult> SetEnabledAsync(short id, bool enabled, long actorUserId, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            "SELECT lobby.admin_set_quest_enabled($1, $2)",
            command =>
            {
                command.Parameters.Add(Smallint(id));
                command.Parameters.Add(Boolean(enabled));
            },
            "lobby.quest.enabled",
            answer => answer is true ? (id, JsonSerializer.Serialize(new { enabled })) : (null, null),
            actorUserId,
            ip,
            cancellationToken);

    /// <summary>Moves quest <paramref name="id"/> one place up (<paramref name="up"/>) or down within its group; <see cref="QuestCatalogOutcome.NotFound"/> at its edge.</summary>
    public Task<QuestCatalogResult> MoveAsync(short id, bool up, long actorUserId, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            "SELECT lobby.admin_move_quest($1, $2)",
            command =>
            {
                command.Parameters.Add(Smallint(id));
                command.Parameters.Add(Boolean(up));
            },
            "lobby.quest.move",
            answer => answer is true ? (id, JsonSerializer.Serialize(new { up })) : (null, null),
            actorUserId,
            ip,
            cancellationToken);

    /// <summary>Removes quest <paramref name="id"/>; its audit row keeps what it was. <see cref="QuestCatalogOutcome.Claimed"/> when somebody has been paid for it.</summary>
    public Task<QuestCatalogResult> DeleteAsync(short id, long actorUserId, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            "SELECT lobby.admin_delete_quest($1)::text",
            command => command.Parameters.Add(Smallint(id)),
            "lobby.quest.delete",
            answer => answer is string was ? (id, was) : (null, null),
            actorUserId,
            ip,
            cancellationToken);

    /// <summary>
    /// Why <paramref name="fields"/> cannot be a quest's, or null — the table's CHECKs in C# (V775), so that a bad field is answered by
    /// name instead of a check violation: <c>bad_code</c> (not <c>^[A-Z][A-Z0-9]{0,15}$</c>, or <c>KDG01</c>, which opens the client's
    /// coin-deposit popup), <c>bad_title</c> / <c>bad_content</c> (empty, or past 60 / 200 characters), <c>top_up_word</c> (a quest with no
    /// lobby tile whose text turns its button into the deposit popup), <c>bad_measure</c>, <c>bad_games</c> (none, past 50, or an id below
    /// 1), <c>bad_target</c>, <c>bad_reward</c>, <c>bad_lobby_game</c>.
    /// </summary>
    public static string? RefusalOf(QuestFields fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (fields.Code is null || !CodePattern().IsMatch(fields.Code) || fields.Code == "KDG01")
        {
            return "bad_code";
        }

        if (fields.Title is null || fields.Title.Trim().Length is < 1 or > 60)
        {
            return "bad_title";
        }

        if (fields.Content is null || fields.Content.Trim().Length is < 1 or > 200)
        {
            return "bad_content";
        }

        if (fields.LobbyGameId is null && TopUpWords.Any(word => fields.Content.ToLowerInvariant().Contains(word, StringComparison.Ordinal)))
        {
            return "top_up_word";
        }

        if (fields.Measure is not (1 or 2 or 3))
        {
            return "bad_measure";
        }

        if (fields.Games is { } games && (games.Count is < 1 or > 50 || games.Any(game => game < 1)))
        {
            return "bad_games";
        }

        if (fields.Target is < 1 or > 9007199254740991)
        {
            return "bad_target";
        }

        if (fields.Reward is < 1 or > 1000000000)
        {
            return "bad_reward";
        }

        return fields.LobbyGameId is { } tile && !LobbyGamePattern().IsMatch(tile) ? "bad_lobby_game" : null;
    }

    // Runs one write function, turning its answer into the quest it touched and the audit's detail ((null, _) = nothing done), and writes
    // the audit row in the same transaction.
    private async Task<QuestCatalogResult> WriteAsync(
        string sql, Action<NpgsqlCommand> bind, string action, Func<object?, (short? Id, string? Detail)> read, long actorUserId,
        IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        object? answer;
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            bind(command);
            try
            {
                answer = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == "QST02")
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return new QuestCatalogResult(QuestCatalogOutcome.Full);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
            {
                // lobby.quest_claim points at this quest: it has been paid for, and is never removed (CLAUDE.md rule 18's backstop).
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return new QuestCatalogResult(QuestCatalogOutcome.Claimed);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return new QuestCatalogResult(QuestCatalogOutcome.Refused, Reason: "code_taken");
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.CheckViolation)
            {
                // The table's CHECKs are the last word (a rule here that let something through they refuse).
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return new QuestCatalogResult(QuestCatalogOutcome.Refused, Reason: "refused");
            }
        }

        var (id, detail) = read(answer is DBNull ? null : answer);
        if (id is null)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return new QuestCatalogResult(QuestCatalogOutcome.NotFound);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, action, "quest:" + id.Value.ToString(CultureInfo.InvariantCulture), detail, ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new QuestCatalogResult(QuestCatalogOutcome.Done, id);
    }

    // The fields every write but the group carries, in the functions' order.
    private static void Bind(NpgsqlCommand command, QuestFields fields)
    {
        command.Parameters.Add(Text(fields.Title.Trim()));
        command.Parameters.Add(Text(fields.Content.Trim()));
        command.Parameters.Add(Smallint(fields.Measure));
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint,
            Value = fields.Games is { } games ? games.ToArray() : (object)DBNull.Value,
        });
        command.Parameters.Add(Boolean(fields.CardTables));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = fields.Target });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = fields.Reward });
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.Text,
            Value = (object?)fields.LobbyGameId ?? DBNull.Value,
        });
        command.Parameters.Add(Boolean(fields.Enabled));
    }

    // What the audit row keeps of a write; the group is in an add's alone, for an update never touches it.
    private static string Detail(QuestFields fields, bool withGroup) =>
        JsonSerializer.Serialize(new
        {
            code = fields.Code,
            daily = withGroup ? fields.Daily : (bool?)null,
            title = fields.Title.Trim(),
            content = fields.Content.Trim(),
            measure = fields.Measure,
            games = fields.Games,
            cardTables = fields.CardTables,
            target = fields.Target,
            reward = fields.Reward,
            lobbyGameId = fields.LobbyGameId,
            enabled = fields.Enabled,
        });

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Boolean(bool value) => new() { NpgsqlDbType = NpgsqlDbType.Boolean, Value = value };

    [GeneratedRegex("^[A-Z][A-Z0-9]{0,15}$")]
    private static partial Regex CodePattern();

    [GeneratedRegex("^[a-z][a-z0-9_]{0,31}$")]
    private static partial Regex LobbyGamePattern();
}
