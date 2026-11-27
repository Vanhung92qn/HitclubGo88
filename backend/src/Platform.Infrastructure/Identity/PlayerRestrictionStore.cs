using System.Globalization;
using Npgsql;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Identity;

/// <summary>A person banned from a game, in force now (identity.player_restriction, what 2): until a time, or for good (null).</summary>
public sealed record GameBan(long PlayerId, short GameId, DateTimeOffset? Until);

/// <summary>
/// What a game host asks of the admin's restrictions (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, §4): the game bans in force, read
/// whole — few rows, every two seconds and on player.restricted. The rule itself is <see cref="PlayerRestrictionSql"/>: one definition of
/// "in force", for the hosts' read and for the statements that take money (the card tables' hold and deal).
/// </summary>
public interface IPlayerRestrictionStore
{
    Task<IReadOnlyList<GameBan>> ReadGameBansAsync(CancellationToken cancellationToken);
}

public sealed class PlayerRestrictionStore(NpgsqlDataSource dataSource) : IPlayerRestrictionStore
{
    /// <summary>A read of a small table by a partial index, from the hosts' background lane.</summary>
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(2);

    public async Task<IReadOnlyList<GameBan>> ReadGameBansAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT pr.player_id, pr.game_id, pr.until
              FROM identity.player_restriction AS pr
             WHERE pr.what = {PlayerRestrictionSql.GameBan} AND pr.lifted_at IS NULL AND {PlayerRestrictionSql.Ahead("pr.until", "clock_timestamp()")}
            """,
            Quick);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var bans = new List<GameBan>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bans.Add(new GameBan(
                reader.GetInt64(0),
                reader.GetInt16(1),
                reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return bans;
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
