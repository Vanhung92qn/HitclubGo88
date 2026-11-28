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
            $"{Columns} WHERE v.game_id = $1");
        command.Parameters.Add(Integer(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadVideo(reader) : null;
    }

    /// <summary>Every video ticket stored, for the broker to see which are due to renew.</summary>
    public async Task<IReadOnlyList<LiveVideoToken>> ReadVideoTokensAsync(CancellationToken cancellationToken)
    {
        var tokens = new List<LiveVideoToken>();
        await using var command = dataSource.CreateCommand(
            $"{Columns} ORDER BY v.game_id");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            tokens.Add(ReadVideo(reader));
        }

        return tokens;
    }

    /// <summary>
    /// The video ticket a player may be handed for a game (C3a.2): one that still opens a NEW connection at
    /// <paramref name="openingBy"/> (its JWT expiry after it — the caller adds the time a page takes to connect), of a game whose
    /// switch is open (the owner, 13/11: a closed game shows no video). Null otherwise: the client then shows none and asks again at
    /// its next video load. One statement: the switch and the ticket are read together.
    /// </summary>
    public async Task<LiveVideoToken?> ReadPlayableVideoTokenAsync(int gameId, DateTimeOffset openingBy, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            {Columns}
             WHERE v.game_id = $1
               AND v.expires_at > $2
               AND {GameSwitchStore.IsOpen("v.game_id")}
            """);
        command.Parameters.Add(Integer(gameId));
        command.Parameters.Add(TimestampTz(openingBy));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadVideo(reader) : null;
    }

    /// <summary>Stores the video ticket the broker just obtained for a game.</summary>
    public Task WriteVideoTokenAsync(LiveVideoToken token, CancellationToken cancellationToken) =>
        WriteAsync(null, null, token, cancellationToken);

    /// <summary>
    /// <see cref="WriteVideoTokenAsync(LiveVideoToken, CancellationToken)"/> on a transaction of the caller's (a relay's receiving server,
    /// docs/THIET-KE-NGUON-LIVE-CHUNG.md §11: the source's ticket, written with the row's own bookkeeping). The caller commits.
    /// </summary>
    public Task WriteVideoTokenAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, LiveVideoToken token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        return WriteAsync(connection, transaction, token, cancellationToken);
    }

    private async Task WriteAsync(NpgsqlConnection? connection, NpgsqlTransaction? transaction, LiveVideoToken token, CancellationToken cancellationToken)
    {
        await using var command = connection is null ? dataSource.CreateCommand(VideoTokenUpsert) : new NpgsqlCommand(VideoTokenUpsert, connection, transaction);
        command.Parameters.Add(Integer(token.GameId));
        command.Parameters.Add(Text(token.Provider));
        command.Parameters.Add(Text(token.StreamName));
        command.Parameters.Add(Text(token.Token));
        command.Parameters.Add(TimestampTz(token.ObtainedAt));
        command.Parameters.Add(TimestampTz(token.RenewAt));
        command.Parameters.Add(TimestampTz(token.ExpiresAt));
        command.Parameters.Add(Text(token.PlayerPage));
        command.Parameters.Add(NullableText(token.PlayerPageNoSound));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private const string VideoTokenUpsert =
            """
            INSERT INTO game.live_video_token
                   (game_id, provider, stream_name, token, obtained_at, renew_at, expires_at, player_page, player_page_nosound, updated_at)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, now())
            ON CONFLICT (game_id) DO UPDATE
               SET provider = EXCLUDED.provider,
                   stream_name = EXCLUDED.stream_name,
                   token = EXCLUDED.token,
                   obtained_at = EXCLUDED.obtained_at,
                   renew_at = EXCLUDED.renew_at,
                   expires_at = EXCLUDED.expires_at,
                   player_page = EXCLUDED.player_page,
                   player_page_nosound = EXCLUDED.player_page_nosound,
                   updated_at = now()
            """;

    private const string Columns =
        "SELECT v.game_id, v.provider, v.stream_name, v.token, v.obtained_at, v.renew_at, v.expires_at, v.player_page, v.player_page_nosound"
        + " FROM game.live_video_token AS v";

    private static LiveVideoToken ReadVideo(NpgsqlDataReader reader) => new(
        reader.GetInt32(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.GetFieldValue<DateTimeOffset>(4),
        reader.GetFieldValue<DateTimeOffset>(5),
        reader.GetFieldValue<DateTimeOffset>(6),
        reader.GetString(7),
        reader.IsDBNull(8) ? null : reader.GetString(8));

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter NullableText(string? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter TimestampTz(DateTimeOffset value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };
}

/// <summary>An upstream system's current access token as the vault holds it.</summary>
public readonly record struct LiveAccessToken(string AccessToken, DateTimeOffset ObtainedAt, string? RefreshToken);

/// <summary>
/// A game's current video ticket as the vault holds it, and where it plays: what the Api hands the client (C3a.2). The pages are the
/// operator's own, absolute, without a query (the client adds the stream name and the ticket); <paramref name="PlayerPageNoSound"/>
/// only for Tài Xỉu and Xóc Đĩa. <paramref name="ExpiresAt"/> is the JWT's exp: past it the ticket opens no new connection.
/// </summary>
public readonly record struct LiveVideoToken(
    int GameId,
    string Provider,
    string StreamName,
    string Token,
    DateTimeOffset ObtainedAt,
    DateTimeOffset RenewAt,
    DateTimeOffset ExpiresAt,
    string PlayerPage,
    string? PlayerPageNoSound);
