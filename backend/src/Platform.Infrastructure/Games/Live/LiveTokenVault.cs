using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// The shared store of the Live lane's derived tokens (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.2): the worker's broker writes
/// them, the feed and the game host read them, so no process holds the truth in its own memory (CLAUDE.md §2). Rows are
/// rewritten in place as tokens renew — this is a cache, not a money ledger.
/// </summary>
public sealed class LiveTokenVault(NpgsqlDataSource dataSource)
{
    /// <summary>The access token in force for an upstream system, and when it was obtained; null when none is stored yet.</summary>
    public async Task<LiveAccessToken?> ReadAccessTokenAsync(string key, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT access_token, obtained_at, refresh_token FROM game.live_token_vault WHERE key = $1");
        command.Parameters.Add(Text(key));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new LiveAccessToken(
            reader.GetString(0),
            reader.GetFieldValue<DateTimeOffset>(1),
            await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(2));
    }

    /// <summary>Stores the access token the broker just obtained (and the refresh token in force, if upstream rotated it).</summary>
    public async Task WriteAccessTokenAsync(string key, string accessToken, string? refreshToken, DateTimeOffset obtainedAt, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO game.live_token_vault (key, access_token, obtained_at, refresh_token, updated_at)
            VALUES ($1, $2, $3, $4, now())
            ON CONFLICT (key) DO UPDATE
               SET access_token = EXCLUDED.access_token,
                   obtained_at = EXCLUDED.obtained_at,
                   refresh_token = COALESCE(EXCLUDED.refresh_token, game.live_token_vault.refresh_token),
                   updated_at = now()
            """);
        command.Parameters.Add(Text(key));
        command.Parameters.Add(Text(accessToken));
        command.Parameters.Add(TimestampTz(obtainedAt));
        command.Parameters.Add(NullableText(refreshToken));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The video ticket in force for a game; null when none is stored yet.</summary>
    public async Task<LiveVideoToken?> ReadVideoTokenAsync(int gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT game_id, provider, stream_name, token, obtained_at, renew_at FROM game.live_video_token WHERE game_id = $1");
        command.Parameters.Add(Integer(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadVideo(reader) : null;
    }

    /// <summary>Every video ticket stored, for the broker to see which are due to renew.</summary>
    public async Task<IReadOnlyList<LiveVideoToken>> ReadVideoTokensAsync(CancellationToken cancellationToken)
    {
        var tokens = new List<LiveVideoToken>();
        await using var command = dataSource.CreateCommand(
            "SELECT game_id, provider, stream_name, token, obtained_at, renew_at FROM game.live_video_token ORDER BY game_id");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            tokens.Add(ReadVideo(reader));
        }

        return tokens;
    }

    /// <summary>Stores the video ticket the broker just obtained for a game.</summary>
    public async Task WriteVideoTokenAsync(LiveVideoToken token, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO game.live_video_token (game_id, provider, stream_name, token, obtained_at, renew_at, updated_at)
            VALUES ($1, $2, $3, $4, $5, $6, now())
            ON CONFLICT (game_id) DO UPDATE
               SET provider = EXCLUDED.provider,
                   stream_name = EXCLUDED.stream_name,
                   token = EXCLUDED.token,
                   obtained_at = EXCLUDED.obtained_at,
                   renew_at = EXCLUDED.renew_at,
                   updated_at = now()
            """);
        command.Parameters.Add(Integer(token.GameId));
        command.Parameters.Add(Text(token.Provider));
        command.Parameters.Add(Text(token.StreamName));
        command.Parameters.Add(Text(token.Token));
        command.Parameters.Add(TimestampTz(token.ObtainedAt));
        command.Parameters.Add(TimestampTz(token.RenewAt));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static LiveVideoToken ReadVideo(NpgsqlDataReader reader) => new(
        reader.GetInt32(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.GetFieldValue<DateTimeOffset>(4),
        reader.GetFieldValue<DateTimeOffset>(5));

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter NullableText(string? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter TimestampTz(DateTimeOffset value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };
}

/// <summary>An upstream system's current access token as the vault holds it.</summary>
public readonly record struct LiveAccessToken(string AccessToken, DateTimeOffset ObtainedAt, string? RefreshToken);

/// <summary>A game's current video ticket as the vault holds it: what the game host hands the client.</summary>
public readonly record struct LiveVideoToken(
    int GameId, string Provider, string StreamName, string Token, DateTimeOffset ObtainedAt, DateTimeOffset RenewAt);
