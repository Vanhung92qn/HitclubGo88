using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.XocDia.SevenGates;

/// <summary>
/// The names of 2009's chat writers (docs/cong/go88/HOP-DONG-XOC-DIA.md §11): the generation-B client writes a line's writer by its
/// <c>dn</c> in the table's chat log (GameController.ts processIngameUserChat / showChat), and a line read from the chat names its
/// writer by id alone (<see cref="XocDiaChatStore"/>). A writer seated on the narrator's own host is named by its session; this reads
/// the others.
/// </summary>
public interface IXocDiaSevenGatesNames
{
    /// <summary>
    /// The display names of <paramref name="playerIds"/> — at most <see cref="XocDiaSevenGatesNameStore.Most"/> — in ONE statement,
    /// read now (never copied: a renamed player's lines show its new name). An id with no player is not in the answer.
    /// </summary>
    Task<IReadOnlyDictionary<long, string>> ReadAsync(IReadOnlyList<long> playerIds, CancellationToken cancellationToken);
}

/// <summary>2009's chat writers' names from <c>identity.player</c>, as Tài Xỉu's chat joins them (TaiXiuChatStore).</summary>
public sealed class XocDiaSevenGatesNameStore(NpgsqlDataSource dataSource) : IXocDiaSevenGatesNames
{
    /// <summary>The most ids one read names: a tick's chat reads at most a page of lines, each of one writer.</summary>
    public const int Most = 100;

    /// <summary>One statement of the narrator's tick: a page by the primary key.</summary>
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(2);

    public async Task<IReadOnlyDictionary<long, string>> ReadAsync(IReadOnlyList<long> playerIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playerIds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(playerIds.Count, Most);
        var names = new Dictionary<long, string>(playerIds.Count);
        if (playerIds.Count == 0)
        {
            return names;
        }

        await using var command = dataSource.CreateCommand("SELECT p.id, p.display_name FROM identity.player AS p WHERE p.id = ANY ($1)", Quick);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = playerIds.Distinct().ToArray() });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names[reader.GetInt64(0)] = reader.GetString(1);
        }

        return names;
    }
}
