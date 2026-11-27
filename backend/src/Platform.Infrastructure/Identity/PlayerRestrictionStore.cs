using System.Globalization;
using Npgsql;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Identity;

/// <summary>A person banned from a game, in force now (identity.player_restriction, what 2): until a time, or for good (null).</summary>
public sealed record GameBan(long PlayerId, short GameId, DateTimeOffset? Until);

/// <summary>A person whose chat is closed, in force now (what 3): in one game, or everywhere (<paramref name="GameId"/> null); until a time, or for good.</summary>
public sealed record ChatBan(long PlayerId, short? GameId, DateTimeOffset? Until);

/// <summary>The restrictions a game host acts on, in force at one read: the game bans (part B2) and the chat bans (part B3).</summary>
public sealed record InForceRestrictions(IReadOnlyList<GameBan> GameBans, IReadOnlyList<ChatBan> ChatBans);

/// <summary>
/// What a game host asks of the admin's restrictions (parts B2, B3 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, §4, §5): the game bans and the
/// chat bans in force, read whole in one statement — few rows, every two seconds and on player.restricted. The rule itself is
/// <see cref="PlayerRestrictionSql"/>: one definition of "in force", for the hosts' read and for the statements that take money (the card
/// tables' hold and deal: game bans only).
/// </summary>
public interface IPlayerRestrictionStore
{
    Task<InForceRestrictions> ReadInForceAsync(CancellationToken cancellationToken);
}

public sealed class PlayerRestrictionStore(NpgsqlDataSource dataSource) : IPlayerRestrictionStore
{
    /// <summary>A read of a small table by a partial index, from the hosts' background lane.</summary>
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(2);

    public async Task<InForceRestrictions> ReadInForceAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT pr.player_id, pr.what, pr.game_id, pr.until
              FROM identity.player_restriction AS pr
             WHERE pr.what IN ({PlayerRestrictionSql.GameBan}, {PlayerRestrictionSql.ChatBan}) AND pr.lifted_at IS NULL
               AND {PlayerRestrictionSql.Ahead("pr.until", "clock_timestamp()")}
            """,
            Quick);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var games = new List<GameBan>();
        var chats = new List<ChatBan>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var player = reader.GetInt64(0);
            short? game = reader.IsDBNull(2) ? null : reader.GetInt16(2);
            DateTimeOffset? until = reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3);
            if (reader.GetInt16(1) == PlayerRestrictionSql.ChatBan)
            {
                chats.Add(new ChatBan(player, game, until));
            }
            else
            {
                games.Add(new GameBan(player, game ?? throw new InvalidOperationException("A game ban with no game (V541 forbids it)."), until));
            }
        }

        return new InForceRestrictions(games, chats);
    }
}

/// <summary>
/// The ONE definition of a restriction in force (V541): not lifted, and not past its until. Its time passing lifts no game ban (V542):
/// a row past its until is simply not in force here.
/// </summary>
public static class PlayerRestrictionSql
{
    /// <summary>identity.player_restriction.what of a game ban.</summary>
    public const short GameBan = 2;

    /// <summary>identity.player_restriction.what of a chat ban (part B3): game_id NULL closes the chat everywhere.</summary>
    public const short ChatBan = 3;

    /// <summary>The until <paramref name="until"/> (a column) is null, or after <paramref name="now"/> (an expression of the current time).</summary>
    internal static string Ahead(string until, string now) => $"({until} IS NULL OR {until} > {now})";

    /// <summary>
    /// The condition a statement that takes a person's money for a game carries (the card tables' hold and deal, Poker AOF's sittings
    /// and deal, Cờ Úp's and Chắn's start): the person <paramref name="player"/> is banned from no game <paramref name="game"/> (each a
    /// parameter or a column). On the database's clock, always — the one a ban's until is written on (V542): it takes no time from the
    /// caller, so no statement can hand it the host's (B2 review: two card table statements did). Read inside the statement's
    /// transaction: a failed read fails the transaction (closed).
    /// </summary>
    public static string MayPlay(string player, string game) => string.Create(
        CultureInfo.InvariantCulture,
        $"""
        NOT EXISTS (SELECT 1 FROM identity.player_restriction AS pr
                     WHERE pr.player_id = {player} AND pr.what = {GameBan} AND pr.game_id = {game} AND pr.lifted_at IS NULL
                       AND {Ahead("pr.until", "clock_timestamp()")})
        """);
}
