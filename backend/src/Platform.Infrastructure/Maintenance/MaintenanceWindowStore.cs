using System.Data;
using System.Globalization;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Infrastructure.Games;

namespace Platform.Infrastructure.Maintenance;

/// <summary>What one pass of the maintenance schedule did (<see cref="MaintenanceWindowStore.PassAsync"/>).</summary>
/// <param name="Closed">Game windows begun that closed their game.</param>
/// <param name="FoundClosed">Game windows begun on a game already closed: it stays as it is, and is not reopened at the end.</param>
/// <param name="Reopened">Game windows ended that reopened their game.</param>
/// <param name="LeftAlone">Game windows ended whose game is left as it is: not closed by the window, or changed by hand since.</param>
/// <param name="SiteBegun">Windows of the whole site begun.</param>
/// <param name="SiteEnded">Windows of the whole site ended.</param>
/// <param name="Missed">Windows that ended without ever beginning: the worker did not run through them.</param>
/// <param name="Revoked">Logins revoked because the whole site is in maintenance.</param>
public sealed record MaintenancePass(int Closed, int FoundClosed, int Reopened, int LeftAlone, int SiteBegun, int SiteEnded, int Missed, int Revoked)
{
    public bool DidAnything => Closed + FoundClosed + Reopened + LeftAlone + SiteBegun + SiteEnded + Missed + Revoked > 0;
}

/// <summary>
/// THE MAINTENANCE SCHEDULE in the worker (V561, docs/THIET-KE-VONG-DOI-DU-LIEU.md §23). One pass, every
/// <see cref="MaintenanceWindowService.Period"/>, by the database's clock — the one the admin's functions and the sign-in judge a window by:
/// <list type="number">
/// <item>The game windows over (their end come, or cancelled while running) are ended first: the game reopens only if the window closed
/// it AND the switch still says so (closed, by <see cref="By"/> of this window) — a game an admin opened, or closed again by hand, is left as
/// it is. Ending first lets a window that follows another on the same game close it again in the same pass.</item>
/// <item>The game windows due are begun: the game closed through the one switch path (<see cref="GameSwitchStore.ToggleAsync"/>) — no new
/// round opens, a round in play plays on. A game already closed is not touched, and the window remembers it did not close it.</item>
/// <item>The windows of the whole site are begun and ended (bookkeeping), and while one runs every login of a person (kind 1) not on the pass
/// list is revoked (reason 9). Never a bot's (kind 2) or a crowd name's (kind 3): a bot never signs in again (BotLoginKeeper), and the
/// card bots' reserve needs its logins alive. The game hosts are told after COMMIT (<see cref="LoginsEnded"/>), their sweep catches a missed
/// telling.</item>
/// </list>
/// Each window is handled in a transaction of its own, its row locked and read again: a pass made twice, or two workers at once during a
/// deploy, change nothing more. A worker that does not run leaves a game closed longer, never opens one early (CLAUDE.md rule 16); a sign-in
/// is refused through the site's window by the clock whether the worker runs or not.
/// </summary>
public sealed class MaintenanceWindowStore(NpgsqlDataSource dataSource, IClusterBus bus)
{
    /// <summary>The switch's <c>changed_by</c> of a window's closing and reopening: what tells the end that the closing is still its own.</summary>
    public static string By(long windowId) => string.Create(CultureInfo.InvariantCulture, $"schedule:{windowId}");

    /// <summary>One pass of the schedule.</summary>
    public async Task<MaintenancePass> PassAsync(CancellationToken cancellationToken)
    {
        int reopened = 0, leftClosed = 0, missed = 0, closed = 0, foundClosed = 0;
        foreach (var id in await IdsAsync(OverGameWindowsSql, cancellationToken).ConfigureAwait(false))
        {
            switch (await EndGameWindowAsync(id, cancellationToken).ConfigureAwait(false))
            {
                case GameWindowEnd.Reopened: reopened++; break;
                case GameWindowEnd.LeftAlone: leftClosed++; break;
                case GameWindowEnd.Missed: missed++; break;
            }
        }

        foreach (var id in await IdsAsync(DueGameWindowsSql, cancellationToken).ConfigureAwait(false))
        {
            switch (await BeginGameWindowAsync(id, cancellationToken).ConfigureAwait(false))
            {
                case true: closed++; break;
                case false: foundClosed++; break;
            }
        }

        var (siteBegun, siteEnded, siteMissed) = await SiteBookkeepingAsync(cancellationToken).ConfigureAwait(false);
        var revoked = await RevokeAsync(cancellationToken).ConfigureAwait(false);
        return new MaintenancePass(closed, foundClosed, reopened, leftClosed, siteBegun, siteEnded, missed + siteMissed, revoked);
    }

    /// <summary>Game windows over and not yet ended: begun (cancelled, or past their end), or never begun and past their end (missed).</summary>
    private const string OverGameWindowsSql =
        """
        SELECT id FROM game.maintenance_window
         WHERE game_id IS NOT NULL AND ended_at IS NULL
           AND (began_at IS NOT NULL OR cancelled_at IS NULL)
           AND (cancelled_at IS NOT NULL OR ends_at <= clock_timestamp())
         ORDER BY ends_at, id
        """;

    /// <summary>Game windows due: not cancelled, not begun, their start come and their end not.</summary>
    private const string DueGameWindowsSql =
        """
        SELECT id FROM game.maintenance_window
         WHERE game_id IS NOT NULL AND began_at IS NULL AND ended_at IS NULL AND cancelled_at IS NULL
           AND starts_at <= clock_timestamp() AND clock_timestamp() < ends_at
         ORDER BY starts_at, id
        """;

    private async Task<IReadOnlyList<long>> IdsAsync(string sql, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(sql);
        var ids = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            ids.Add(reader.GetInt64(0));
        }

        return ids;
    }

    private enum GameWindowEnd
    {
        /// <summary>Ended by another pass meanwhile, or no longer over: nothing done.</summary>
        Nothing,
        Reopened,
        LeftAlone,
        Missed,
    }

    private async Task<GameWindowEnd> EndGameWindowAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        short game;
        bool begun;
        bool? closedSwitch;
        await using (var read = new NpgsqlCommand(
            """
            SELECT game_id, began_at IS NOT NULL, closed_switch
              FROM game.maintenance_window
             WHERE id = $1 AND game_id IS NOT NULL AND ended_at IS NULL
               AND (began_at IS NOT NULL OR cancelled_at IS NULL)
               AND (cancelled_at IS NOT NULL OR ends_at <= clock_timestamp())
               FOR UPDATE
            """,
            connection,
            transaction))
        {
            read.Parameters.Add(Bigint(id));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return GameWindowEnd.Nothing;
            }

            game = reader.GetInt16(0);
            begun = reader.GetBoolean(1);
            closedSwitch = reader.IsDBNull(2) ? null : reader.GetBoolean(2);
        }

        var outcome = GameWindowEnd.Missed;
        if (begun)
        {
            outcome = GameWindowEnd.LeftAlone;
            if (closedSwitch == true && await StillClosedByAsync(connection, transaction, game, By(id), cancellationToken).ConfigureAwait(false))
            {
                var toggled = await GameSwitchStore.ToggleAsync(
                    connection, transaction, game, open: true, By(id), NoteOf(id, "Hết lịch bảo trì"), cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException($"Maintenance window {id}: game {game} has no switch row.");
                outcome = toggled.Changed ? GameWindowEnd.Reopened : GameWindowEnd.LeftAlone;
            }
        }

        await MarkAsync(connection, transaction, "UPDATE game.maintenance_window SET ended_at = clock_timestamp() WHERE id = $1 AND ended_at IS NULL",
            id, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return outcome;
    }

    /// <summary>Whether the game's switch is closed and its last change is <paramref name="by"/>'s — under the switch row's lock.</summary>
    private static async Task<bool> StillClosedByAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short game, string by, CancellationToken cancellationToken)
    {
        await using var read = new NpgsqlCommand(
            "SELECT NOT open AND changed_by = $2 FROM game.game_switch WHERE game_id = $1 FOR UPDATE", connection, transaction);
        read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game });
        read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>Begins a due game window: true when it closed the game, false when the game was already closed, null when nothing was due.</summary>
    private async Task<bool?> BeginGameWindowAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        short game;
        string? note;
        await using (var read = new NpgsqlCommand(
            """
            SELECT game_id, note
              FROM game.maintenance_window
             WHERE id = $1 AND game_id IS NOT NULL AND began_at IS NULL AND ended_at IS NULL AND cancelled_at IS NULL
               AND starts_at <= clock_timestamp() AND clock_timestamp() < ends_at
               FOR UPDATE
            """,
            connection,
            transaction))
        {
            read.Parameters.Add(Bigint(id));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            game = reader.GetInt16(0);
            note = reader.IsDBNull(1) ? null : reader.GetString(1); // a window may have no note (the page sends none for an empty field)
        }

        var words = note is null ? "Lịch bảo trì" : $"Lịch bảo trì: {note}";
        var toggled = await GameSwitchStore.ToggleAsync(
            connection, transaction, game, open: false, By(id), NoteOf(id, words), cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"Maintenance window {id}: game {game} has no switch row.");
        await using (var mark = new NpgsqlCommand(
            "UPDATE game.maintenance_window SET began_at = clock_timestamp(), closed_switch = $2 WHERE id = $1 AND began_at IS NULL",
            connection,
            transaction))
        {
            mark.Parameters.Add(Bigint(id));
            mark.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = toggled.Changed });
            if (await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Maintenance window {id}: begun under its own lock by someone else.");
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return toggled.Changed;
    }

    /// <summary>The site's windows begun and ended (no switch to move): how many begun, ended, missed.</summary>
    private async Task<(int Begun, int Ended, int Missed)> SiteBookkeepingAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        int ended = 0, missed = 0, begun;
        await using (var end = new NpgsqlCommand(
            """
            UPDATE game.maintenance_window
               SET ended_at = clock_timestamp()
             WHERE game_id IS NULL AND ended_at IS NULL
               AND (began_at IS NOT NULL OR cancelled_at IS NULL)
               AND (cancelled_at IS NOT NULL OR ends_at <= clock_timestamp())
            RETURNING began_at IS NULL
            """,
            connection))
        {
            await using var reader = await end.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (reader.GetBoolean(0))
                {
                    missed++;
                }
                else
                {
                    ended++;
                }
            }
        }

        await using (var begin = new NpgsqlCommand(
            """
            UPDATE game.maintenance_window
               SET began_at = clock_timestamp()
             WHERE game_id IS NULL AND began_at IS NULL AND ended_at IS NULL AND cancelled_at IS NULL
               AND starts_at <= clock_timestamp() AND clock_timestamp() < ends_at
            """,
            connection))
        {
            begun = await begin.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        return (begun, ended, missed);
    }

    /// <summary>
    /// While a window of the whole site runs (not cancelled, by the clock — begun or not by a pass), every login not revoked of a person
    /// (kind 1) not on the pass list is revoked, reason <see cref="LoginEnd.Maintenance"/>: one statement, the logins locked in id order. A
    /// login opened by a sign-in that judged the window a moment before it began is caught by the next pass. The game hosts are told after
    /// COMMIT; nothing that can fail runs after it but the telling, which the hosts' sweep backs.
    /// </summary>
    private async Task<int> RevokeAsync(CancellationToken cancellationToken)
    {
        var ended = new List<long>();
        await using (var command = dataSource.CreateCommand(
            $"""
            WITH due AS (
                SELECT l.id
                  FROM identity.login AS l
                  JOIN identity.player AS p ON p.id = l.player_id
                 WHERE l.revoked_at IS NULL
                   AND p.kind = 1
                   AND NOT EXISTS (SELECT 1 FROM game.maintenance_pass AS mp WHERE mp.player_id = p.id)
                   AND EXISTS (SELECT 1 FROM game.maintenance_window AS w
                                WHERE w.game_id IS NULL AND w.cancelled_at IS NULL
                                  AND w.starts_at <= clock_timestamp() AND clock_timestamp() < w.ends_at)
                 ORDER BY l.id
                   FOR UPDATE OF l
            )
            UPDATE identity.login AS l
               SET revoked_at = clock_timestamp(), revoke_reason = {(short)LoginEnd.Maintenance}
              FROM due
             WHERE l.id = due.id AND l.revoked_at IS NULL
            RETURNING l.id
            """))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                ended.Add(reader.GetInt64(0));
            }
        }

        if (ended.Count > 0)
        {
            // After COMMIT (one statement, its own transaction): the game hosts kick the sockets of these logins.
            bus.Publish(new LoginsEnded(ended, LoginEnd.Maintenance));
        }

        return ended.Count;
    }

    private static async Task MarkAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, long id, CancellationToken cancellationToken)
    {
        await using var mark = new NpgsqlCommand(sql, connection, transaction);
        mark.Parameters.Add(Bigint(id));
        if (await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Maintenance window {id}: changed under its own lock by someone else.");
        }
    }

    /// <summary>The switch's note: "<paramref name="words"/> (#id)", within the switch's 500 characters.</summary>
    private static string NoteOf(long id, string words)
    {
        var note = string.Create(CultureInfo.InvariantCulture, $"{words} (#{id})");
        return note.Length <= 500 ? note : note[..500];
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };
}
