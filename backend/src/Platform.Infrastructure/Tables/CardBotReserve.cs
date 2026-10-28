using System.Globalization;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Tables;

/// <summary>
/// A bot of the card-game reserve that can sit down now (docs/THIET-KE-BOT-GAME-BAI.md §4.4): a kind 2 player with a live
/// login — the session a seat is taken with, and the login a table's hold checks — and its main balance, what a table asks
/// of a player before seating it. The balance is a moment old: the table reads it again under its own lock.
/// </summary>
public sealed record CardBotRow(long PlayerId, long LoginId, string Username, string DisplayName, long Balance);

/// <summary>What the GAME HOST reads of the bots' reserve, connected as platform_app: every period, never on a table's loop.</summary>
public interface ICardBotReserve
{
    /// <summary>Every bot with a live login — its newest live login — and its main balance, by id.</summary>
    Task<IReadOnlyList<CardBotRow>> ReadAsync(CancellationToken cancellationToken);
}

public sealed class CardBotReserveStore(NpgsqlDataSource dataSource, TimeProvider time) : ICardBotReserve
{
    // The bot's main wallet: ledger.account kind 1, player_main (V002).
    private const short MainWallet = 1;

    // $1 now · $2 now less the idle limit: the application's clock, as every path of the live-login predicate (LoginStateSql).
    private static readonly string SelectReserve = string.Create(
        CultureInfo.InvariantCulture,
        $"""
        SELECT p.id, live.id, p.username, p.display_name, coalesce(a.balance, 0)
          FROM identity.player AS p
         CROSS JOIN LATERAL (SELECT l.id
                               FROM identity.login AS l
                              WHERE l.player_id = p.id AND {LoginStateSql.IsLive("$1", "$2")}
                              ORDER BY l.id DESC
                              LIMIT 1) AS live
          LEFT JOIN ledger.account AS a ON a.owner_id = p.id AND a.kind = {MainWallet}
         WHERE p.kind = 2
         ORDER BY p.id
        """);

    public async Task<IReadOnlyList<CardBotRow>> ReadAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var command = dataSource.CreateCommand(SelectReserve);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now - LoginPolicy.IdleLimit });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var bots = new List<CardBotRow>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bots.Add(new CardBotRow(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3), reader.GetInt64(4)));
        }

        return bots;
    }
}
