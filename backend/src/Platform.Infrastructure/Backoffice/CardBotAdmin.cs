using System.Data;
using System.Globalization;
using System.Net;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Tables;

namespace Platform.Infrastructure.Backoffice;

/// <summary>The bots' reserve at a glance: how many bots there are, and the coins in their main wallets.</summary>
public sealed record CardBotReserveSummary(long Bots, long Coins);

public enum CardBotSetResult
{
    Ok,
    NotACardGame,

    /// <summary>A value outside its bounds: the database's CHECK refused the row, and nothing changed.</summary>
    OutOfBounds,
}

/// <summary>
/// The admin panel's card-game bots (docs/THIET-KE-BOT-GAME-BAI.md §7.1), connected as backoffice_app: every card game's
/// settings (<c>game.card_bot_settings</c>, V094) and the reserve at a glance; one game's settings written in one
/// transaction with its audit line. The database bounds every value; the game host reads the rows every two seconds.
/// </summary>
public sealed class CardBotAdmin(NpgsqlDataSource dataSource)
{
    private const string SelectAll = "SELECT " + CardBotSettingsStore.Columns + " FROM game.card_bot_settings ORDER BY game_id";

    /// <summary>Every card game's row, by game.</summary>
    public async Task<IReadOnlyList<CardBotSettingsRow>> SettingsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(SelectAll);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<CardBotSettingsRow>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(CardBotSettingsStore.Read(reader));
        }

        return rows;
    }

    /// <summary>How many bots (kind 2) there are, and the coins in their main wallets (ledger.account kind 1).</summary>
    public async Task<CardBotReserveSummary> ReserveAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT count(*), coalesce(sum(a.balance), 0)::bigint
              FROM identity.player AS p
              LEFT JOIN ledger.account AS a ON a.owner_id = p.id AND a.kind = 1
             WHERE p.kind = 2
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new CardBotReserveSummary(reader.GetInt64(0), reader.GetInt64(1));
    }

    /// <summary>
    /// One card game's settings, as given: the row is made when the game has none, then every value of it set; a value out
    /// of its bounds is refused by the database and nothing changes. Audited <c>card.bots.set</c>.
    /// </summary>
    public async Task<CardBotSetResult> SetAsync(CardBotSettingsRow row, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        await using (var known = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM game.card_game WHERE game_id = $1)", connection, transaction))
        {
            known.Parameters.Add(Smallint(row.GameId));
            if (!(bool)(await known.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!)
            {
                return CardBotSetResult.NotACardGame;
            }
        }

        var by = $"admin:{actorUsername}";
        await using (var made = new NpgsqlCommand(
            "INSERT INTO game.card_bot_settings (game_id, updated_by) VALUES ($1, $2) ON CONFLICT (game_id) DO NOTHING", connection, transaction))
        {
            made.Parameters.Add(Smallint(row.GameId));
            made.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            await made.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var update = new NpgsqlCommand(
            """
            UPDATE game.card_bot_settings
               SET enabled = $2, bots_per_table = $3, join_min_ms = $4, join_max_ms = $5, stake_min = $6, stake_max = $7,
                   rounds_min = $8, rounds_max = $9, think_min_ms = $10, think_max_ms = $11, arrange_min_ms = $12, arrange_max_ms = $13,
                   skill = $14, decoy_tables = $15, buy_in_min_stakes = $16, buy_in_max_stakes = $17, loss_cap = $18,
                   recovery_mode = $19, recovery_exit = $20, recover_with_people_only = $21, list_peak = $23, updated_by = $22, updated_at = now()
             WHERE game_id = $1
            """,
            connection,
            transaction))
        {
            update.Parameters.Add(Smallint(row.GameId));
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = row.Enabled });
            update.Parameters.Add(Smallint(row.BotsPerTable));
            update.Parameters.Add(Integer(row.JoinMinMs));
            update.Parameters.Add(Integer(row.JoinMaxMs));
            update.Parameters.Add(Bigint(row.StakeMin));
            update.Parameters.Add(Bigint(row.StakeMax));
            update.Parameters.Add(Smallint(row.RoundsMin));
            update.Parameters.Add(Smallint(row.RoundsMax));
            update.Parameters.Add(Integer(row.ThinkMinMs));
            update.Parameters.Add(Integer(row.ThinkMaxMs));
            update.Parameters.Add(Integer(row.ArrangeMinMs));
            update.Parameters.Add(Integer(row.ArrangeMaxMs));
            update.Parameters.Add(Smallint(row.Skill));
            update.Parameters.Add(Smallint(row.DecoyTables));
            update.Parameters.Add(Smallint(row.BuyInMinStakes));
            update.Parameters.Add(Smallint(row.BuyInMaxStakes));
            update.Parameters.Add(Bigint(row.LossCap));
            update.Parameters.Add(Smallint(row.RecoveryMode));
            update.Parameters.Add(Bigint(row.RecoveryExit));
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = row.RecoverWithPeopleOnly });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            update.Parameters.Add(Smallint(row.ListPeak));
            try
            {
                await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.CheckViolation)
            {
                return CardBotSetResult.OutOfBounds;
            }
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "card.bots.set", $"game:{row.GameId.ToString(CultureInfo.InvariantCulture)}", Audited(row), ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return CardBotSetResult.Ok;
    }

    private static string Audited(CardBotSettingsRow row) => string.Create(
        CultureInfo.InvariantCulture,
        $"{{\"enabled\":{(row.Enabled ? "true" : "false")},\"botsPerTable\":{row.BotsPerTable},\"joinMs\":[{row.JoinMinMs},{row.JoinMaxMs}],\"rounds\":[{row.RoundsMin},{row.RoundsMax}],\"thinkMs\":[{row.ThinkMinMs},{row.ThinkMaxMs}],\"skill\":{row.Skill},\"lossCap\":{row.LossCap},\"recoveryMode\":{row.RecoveryMode},\"listPeak\":{row.ListPeak}}}");

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long? value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value is { } v ? v : DBNull.Value };
}
