using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.MoneyAdjustments;

namespace Platform.Infrastructure.Lobby;

/// <summary>A player's request that ended and has no mail yet, as the worker reads it from game.admin_money_adjust.</summary>
public sealed record LobbyMoneyResult(long Id, long PlayerId, long Amount, short Status, short? Decision, string? Note, long? BalanceAfter);

/// <summary>
/// The mails of finished deposit and withdrawal requests (News &amp; Mail lane, Phase 3; V484) in the worker: the requests that ended at
/// or after the feature's start with no mail yet, and the mail of one — exactly once by its marker (game.lobby_money_mail, keyed by the
/// request), written in the same transaction as the mail and its bell. Only READS the Nạp/Rút lane's table: no money moves here.
/// </summary>
public sealed class LobbyMoneyMailStore(NpgsqlDataSource dataSource)
{
    /// <summary>Requests a pass looks at.</summary>
    public const int RequestsPerPass = 50;

    /// <summary>Who the mails are from, in lobby.mail.sent_by.</summary>
    public const string SentBy = "auto-money";

    /// <summary>
    /// The finished player requests (source 2) that ended at or after the start with no mail yet, oldest first: a withdrawal done, or a
    /// request refused — never a deposit done (the Nạp/Rút lane's mail), never a stuck one. The same choice as
    /// <see cref="MoneyResultMail.KindOf"/>.
    /// </summary>
    public async Task<IReadOnlyList<LobbyMoneyResult>> ReadDueAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT a.id, a.player_id, a.amount, a.status, a.decision, a.note, a.balance_after
              FROM game.admin_money_adjust AS a
             WHERE a.source = 2
               AND (a.status = 3 OR (a.status = 2 AND a.amount < 0))
               AND a.done_at >= (SELECT s.since FROM game.lobby_money_mail_start AS s WHERE s.only_row)
               AND NOT EXISTS (SELECT 1 FROM game.lobby_money_mail AS m WHERE m.adjust_id = a.id)
             ORDER BY a.id
             LIMIT {RequestsPerPass}
            """);
        var due = new List<LobbyMoneyResult>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            due.Add(new LobbyMoneyResult(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetInt64(2),
                reader.GetInt16(3),
                reader.IsDBNull(4) ? null : reader.GetInt16(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetInt64(6)));
        }

        return due;
    }

    /// <summary>
    /// Mails the player the end of <paramref name="request"/> and records its marker in the same transaction — exactly once. False when
    /// the request has its mail already (the marker conflicts: no commit, the mail and its bell roll back) or gets none.
    /// </summary>
    public async Task<bool> SendAsync(LobbyMoneyResult request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (MoneyResultMail.KindOf(request.Amount, request.Status, request.Decision) is not { } kind)
        {
            return false;
        }

        var (title, content) = MoneyResultMail.Of(kind, MoneyCode.Of(request.Id), request.Amount, request.Note, request.BalanceAfter);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var mailId = await LobbyMailbox.SendToPlayerAsync(connection, transaction, request.PlayerId, title, content, SentBy, cancellationToken)
            .ConfigureAwait(false);

        await using (var marker = new NpgsqlCommand(
            "INSERT INTO game.lobby_money_mail (adjust_id, mail_id, kind) VALUES ($1, $2, $3) ON CONFLICT (adjust_id) DO NOTHING",
            connection,
            transaction))
        {
            marker.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = request.Id });
            marker.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = mailId });
            marker.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)kind });
            if (await marker.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return false; // mailed already: no commit, the dispose rolls this mail and its bell back.
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }
}
