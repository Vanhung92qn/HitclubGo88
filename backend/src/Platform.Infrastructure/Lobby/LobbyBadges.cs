using Npgsql;
using NpgsqlTypes;
using Platform.Core.Cluster;
using Platform.Infrastructure.Cluster;

namespace Platform.Infrastructure.Lobby;

/// <summary>What a lobby shows on its bell and on its news tab (cmd 104 <c>ur</c>, <c>na</c>): the unread mail, and news new to the player.</summary>
public readonly record struct InboxBadge(int UnreadMail, bool NewNews);

/// <summary>The players' badges as the game host's lobbies read them: after a LogIn's reply, and again after the bus came back.</summary>
public interface ILobbyBadges
{
    /// <summary>The badges of <paramref name="playerIds"/>, in one statement: every player answered — none of mail or news is <c>(0, false)</c>.</summary>
    Task<IReadOnlyDictionary<long, InboxBadge>> ReadAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken);
}

/// <summary>
/// The badges on PostgreSQL (docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4): unread mail not deleted, and whether news was published
/// after the player last read the news (one never read: any news is new). A change of them — a mail sent, read or deleted, the
/// news read — is told to the player's lobbies by <c>player.inbox</c>, sent inside the transaction that made it.
/// </summary>
public sealed class LobbyBadges(NpgsqlDataSource dataSource) : ILobbyBadges
{
    private const string BadgesSql =
        """
        SELECT p.id,
               (SELECT count(*)::integer
                  FROM lobby.mail AS m
                 WHERE m.player_id = p.id AND m.deleted_at IS NULL AND m.read_at IS NULL),
               coalesce(s.news_seen_at, '-infinity'::timestamptz) < coalesce(n.latest, '-infinity'::timestamptz)
          FROM unnest($1::bigint[]) AS p(id)
          LEFT JOIN lobby.player_setting AS s ON s.player_id = p.id
         CROSS JOIN (SELECT max(published_at) AS latest FROM lobby.news WHERE retracted_at IS NULL) AS n
        """;

    public async Task<IReadOnlyDictionary<long, InboxBadge>> ReadAsync(IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playerIds);
        await using var command = dataSource.CreateCommand(BadgesSql);
        return await ReadAsync(command, playerIds, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The player's badges as this transaction sees them, told to every lobby of the player when it commits
    /// (<see cref="PlayerInboxChanged"/>; nothing told if it rolls back).
    /// </summary>
    internal static async Task TellAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, CancellationToken cancellationToken)
    {
        InboxBadge badge;
        await using (var command = new NpgsqlCommand(BadgesSql, connection, transaction))
        {
            badge = (await ReadAsync(command, [playerId], cancellationToken).ConfigureAwait(false))[playerId];
        }

        await TransactionalNotify.SendAsync(connection, transaction, [new PlayerInboxChanged(playerId, badge.UnreadMail, badge.NewNews)], cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<IReadOnlyDictionary<long, InboxBadge>> ReadAsync(NpgsqlCommand command, IReadOnlyCollection<long> playerIds, CancellationToken cancellationToken)
    {
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = playerIds.ToArray() });
        var badges = new Dictionary<long, InboxBadge>(playerIds.Count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            badges[reader.GetInt64(0)] = new InboxBadge(reader.GetInt32(1), reader.GetBoolean(2));
        }

        return badges;
    }
}
