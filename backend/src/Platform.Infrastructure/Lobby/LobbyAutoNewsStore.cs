using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Lobby;

/// <summary>The admin's automatic-news settings (game.lobby_auto_news_settings, V481).</summary>
public sealed record LobbyAutoNewsSettings(bool JackpotNewsOn, long JackpotThreshold, int JackpotPerHour, bool GoldenBoardOn, int AutoRetractHours);

/// <summary>A real jackpot pop with no jackpot news yet: <see cref="Code"/> is the pool's jackpot code (mapped by <see cref="JackpotCodes"/>).</summary>
public sealed record LobbyNewPop(long PopId, int Code, long Amount);

/// <summary>
/// The automatic jackpot news (News &amp; Mail lane, Phase 2b; V481) in the worker: the settings, the recent real pops with no news
/// yet, and the publish of one jackpot news per pop — exactly once by its marker (game.lobby_jackpot_news, keyed by the pop), written
/// in the same transaction as the news. The pop's game_id is a jackpot CODE (<see cref="JackpotCodes"/>); an unknown code is skipped.
/// </summary>
public sealed class LobbyAutoNewsStore(NpgsqlDataSource dataSource)
{
    /// <summary>Jackpot pops a pass looks at.</summary>
    public const int PopsPerPass = 10;

    /// <summary>The settings, read each pass.</summary>
    public async Task<LobbyAutoNewsSettings> ReadSettingsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT jackpot_news_on, jackpot_threshold, jackpot_per_hour, golden_board_on, auto_retract_hours FROM game.lobby_auto_news_settings WHERE only_row");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return new LobbyAutoNewsSettings(false, 50_000_000, 6, false, 12);
        }

        return new LobbyAutoNewsSettings(reader.GetBoolean(0), reader.GetInt64(1), reader.GetInt32(2), reader.GetBoolean(3), reader.GetInt32(4));
    }

    /// <summary>How many jackpot news were published since <paramref name="since"/> — the per-hour rate limit.</summary>
    public async Task<int> JackpotNewsSinceAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT count(*)::integer FROM game.lobby_jackpot_news WHERE published_at >= $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = since });
        return (int)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>The newest real pops at/above <paramref name="threshold"/>, popped since <paramref name="since"/>, with no news yet.</summary>
    public async Task<IReadOnlyList<LobbyNewPop>> NewPopsAsync(long threshold, DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT p.id, p.game_id, p.amount
              FROM game.jackpot_pop AS p
             WHERE p.status = 2 AND p.amount >= $1 AND p.decided_at >= $2
               AND NOT EXISTS (SELECT 1 FROM game.lobby_jackpot_news AS j WHERE j.pop_id = p.id)
             ORDER BY p.id DESC
             LIMIT {PopsPerPass}
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = threshold });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = since });
        var pops = new List<LobbyNewPop>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pops.Add(new LobbyNewPop(reader.GetInt64(0), reader.GetInt16(1), reader.GetInt64(2)));
        }

        return pops;
    }

    /// <summary>
    /// Publishes one jackpot news for <paramref name="pop"/> and records its marker in the same transaction — exactly once. False when
    /// the pop already has news (the marker conflicts) or its code is not a known jackpot (nothing published). The item self-retracts at
    /// <paramref name="autoRetractAt"/>.
    /// </summary>
    public async Task<bool> PublishJackpotNewsAsync(LobbyNewPop pop, DateTimeOffset autoRetractAt, CancellationToken cancellationToken)
    {
        if (JackpotCodes.NameOf(pop.Code) is not { } game)
        {
            return false; // an unknown jackpot code: nothing to name, so no news (and no marker — a later mapping may cover it).
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var newsId = await LobbyNews.PublishAutoAsync(
            connection,
            transaction,
            "Nổ hũ lớn!",
            $"{game} vừa nổ hũ {LobbyMoney.Brief(pop.Amount)}! Chúc mừng người chơi may mắn.",
            null,
            "auto-jackpot",
            autoRetractAt,
            cancellationToken).ConfigureAwait(false);

        await using (var marker = new NpgsqlCommand(
            "INSERT INTO game.lobby_jackpot_news (pop_id, news_id) VALUES ($1, $2) ON CONFLICT (pop_id) DO NOTHING", connection, transaction))
        {
            marker.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = pop.PopId });
            marker.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = newsId });
            if (await marker.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return false; // already has news: no commit, the dispose rolls the published news and its notify back.
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }
}
