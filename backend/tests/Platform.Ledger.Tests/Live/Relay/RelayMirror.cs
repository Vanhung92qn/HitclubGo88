using Npgsql;

namespace Platform.Ledger.Tests.Live.Relay;

/// <summary>
/// What a relay's receiving server must hold as its source does (docs/THIET-KE-NGUON-LIVE-CHUNG.md §8.3, §11): the contract's columns of the
/// four relayed tables, each row as text in key order — every instant to the microsecond, a null told from an empty string —, and each row's
/// mark: the source's writer (<c>written_xid</c>) on the source, the receiver's <c>relay_xid</c> on the receiver. Each database's own
/// <c>written_xid</c> and <c>updated_at</c> are its own, outside the contract.
/// </summary>
internal static class RelayMirror
{
    private const string Rows =
        """
        SELECT concat_ws(E'\n',
          'live_round',
          (SELECT string_agg(ROW(game_id, session_id, phase, bet_open_at, bet_close_at, time_bet, first_seen_at, dealer_name, round_key, is_jackpot,
                                 jackpot_amount, jackpot_amount_at_result, jackpot_accumulation, jackpot_amount_minor, jackpot_raw, locked_at, lightning,
                                 result_raw, result::text, bet_type_result, result_at, result_recorded_at)::text, E'\n' ORDER BY game_id, session_id)
             FROM game.live_round),
          'live_video_token',
          (SELECT string_agg(ROW(game_id, provider, stream_name, token, obtained_at, renew_at, expires_at, player_page, player_page_nosound)::text,
                             E'\n' ORDER BY game_id)
             FROM game.live_video_token),
          'volta_match',
          (SELECT string_agg(ROW(game_id, event_id, home, away, home_logo, away_logo, starts_at, finishes_at, video_link, hash, result_code,
                                 head_to_head::text)::text, E'\n' ORDER BY game_id, event_id)
             FROM game.volta_match),
          'volta_feed',
          (SELECT string_agg(ROW(game_id, video_base, last_frame_at, jackpot_amount, jackpot_slots, jackpot_won, jackpot_seen_at)::text, E'\n' ORDER BY game_id)
             FROM game.volta_feed))
        """;

    /// <summary>The four tables' rows, as the contract says them.</summary>
    public static async Task<string> RowsAsync(NpgsqlDataSource db, CancellationToken cancellationToken)
    {
        await using var command = db.CreateCommand(Rows);
        return (string)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>Each row's mark, by key: <paramref name="column"/> is <c>written_xid</c> on a source, <c>relay_xid</c> on a receiver.</summary>
    public static async Task<string> MarksAsync(NpgsqlDataSource db, string column, CancellationToken cancellationToken)
    {
        await using var command = db.CreateCommand(
            $"""
            SELECT concat_ws(' ',
              (SELECT string_agg(concat('r', game_id, ':', session_id, '=', coalesce({column}::text, '-')), ' ' ORDER BY game_id, session_id) FROM game.live_round),
              (SELECT string_agg(concat('t', game_id, '=', coalesce({column}::text, '-')), ' ' ORDER BY game_id) FROM game.live_video_token),
              (SELECT string_agg(concat('m', game_id, ':', event_id, '=', coalesce({column}::text, '-')), ' ' ORDER BY game_id, event_id) FROM game.volta_match),
              (SELECT string_agg(concat('f', game_id, '=', coalesce({column}::text, '-')), ' ' ORDER BY game_id) FROM game.volta_feed))
            """);
        return (string)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>Asserts the receiver holds the source's rows, each marked with the source's writer of it.</summary>
    public static async Task AssertMirrorsAsync(NpgsqlDataSource source, NpgsqlDataSource receiver, CancellationToken cancellationToken)
    {
        Assert.Equal(await RowsAsync(source, cancellationToken), await RowsAsync(receiver, cancellationToken));
        Assert.Equal(await MarksAsync(source, "written_xid", cancellationToken), await MarksAsync(receiver, "relay_xid", cancellationToken));
    }
}
