using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// The admin's automatic-mail settings (game.lobby_auto_mail_settings, V487): each switch's instant (null: off) and the big win's threshold.
/// </summary>
public sealed record LobbyAutoMailSettings(DateTimeOffset? WelcomeSince, DateTimeOffset? JackpotSince, DateTimeOffset? BigWinSince, long BigWinThreshold);

/// <summary>A new account owed its welcome.</summary>
public sealed record LobbyWelcomeDue(long PlayerId, string Name);

/// <summary>A real player's paid jackpot share with no mail yet: the pop, its jackpot code (<see cref="JackpotCodes"/>) and round number.</summary>
public sealed record LobbyJackpotShareDue(long PopId, long PlayerId, long Won, int Code, long Gn);

/// <summary>
/// The automatic mails (News &amp; Mail lane, Phase 3; V487) in the worker: the settings, who is owed which mail, and the mail itself — each
/// exactly once by its marker written in the mail's own transaction (with its bell). Only READS identity, the jackpot's tables and the ledger:
/// no money moves here.
/// </summary>
public sealed class LobbyAutoMailStore(NpgsqlDataSource dataSource)
{
    /// <summary>Welcomes or jackpot shares a pass looks at.</summary>
    public const int PerPass = 50;

    /// <summary>game.lobby_jackpot_mail.source for a share of game.jackpot_share (its source_id is the pop).</summary>
    public const short JackpotShareSource = 1;

    /// <summary>Who the mails are from, in lobby.mail.sent_by.</summary>
    public const string WelcomeBy = "auto-welcome";

    public const string JackpotBy = "auto-jackpot";

    public const string BigWinBy = "auto-big-win";

    /// <summary>The settings, read each pass. The row is the migration's: missing, it is a fault, never "off" (CLAUDE.md rule 20).</summary>
    public async Task<LobbyAutoMailSettings> ReadSettingsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT welcome_since, jackpot_mail_since, big_win_since, big_win_threshold FROM game.lobby_auto_mail_settings WHERE only_row");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("game.lobby_auto_mail_settings has no row (V487 writes it).");
        }

        return new LobbyAutoMailSettings(Since(reader, 0), Since(reader, 1), Since(reader, 2), reader.GetInt64(3));
    }

    /// <summary>
    /// The accounts owed a welcome: real players (kind 1) created at or after <paramref name="since"/> that have logged in, with no welcome yet.
    /// The account's creation — not its oldest login row: ended logins are deleted after 180 days (IdentityHousekeeping), so a player back
    /// after half a year would look new. The players are filtered first; the logins only by player (ix_login_player), never the bots' rows.
    /// </summary>
    public async Task<IReadOnlyList<LobbyWelcomeDue>> ReadWelcomesDueAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT p.id, p.display_name
              FROM identity.player AS p
             WHERE p.kind = 1 AND p.created_at >= $1
               AND EXISTS (SELECT 1 FROM identity.login AS l WHERE l.player_id = p.id)
               AND NOT EXISTS (SELECT 1 FROM game.lobby_welcome_mail AS w WHERE w.player_id = p.id)
             ORDER BY p.id
             LIMIT {PerPass}
            """);
        command.Parameters.Add(Instant(since));
        var due = new List<LobbyWelcomeDue>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            due.Add(new LobbyWelcomeDue(reader.GetInt64(0), reader.GetString(1)));
        }

        return due;
    }

    /// <summary>Mails <paramref name="due"/> its welcome with its marker — exactly once. False when it was welcomed already.</summary>
    public Task<bool> SendWelcomeAsync(LobbyWelcomeDue due, string title, string content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(due);
        return SendAsync(
            due.PlayerId,
            title,
            content,
            WelcomeBy,
            "INSERT INTO game.lobby_welcome_mail (player_id, mail_id) VALUES ($1, $2) ON CONFLICT (player_id) DO NOTHING",
            mailId => [Bigint(due.PlayerId), Bigint(mailId)],
            cancellationToken);
    }

    /// <summary>
    /// The real players' (kind 1) shares owed a mail: a popped jackpot's wallet share whose payment — the pop's one ledger transaction to its
    /// real players (reference JackpotPop, JackpotStore.PayWalletSharesAsync) — has COMMITTED at or after <paramref name="since"/>, oldest
    /// first. A share is never mailed before its money is in the wallet (CLAUDE.md rule 19); the virtual table's names (wallet false) never.
    /// </summary>
    public async Task<IReadOnlyList<LobbyJackpotShareDue>> ReadJackpotSharesDueAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT s.pop_id, s.player_id, s.won, p.game_id, p.gn
              FROM game.jackpot_pop AS p
              JOIN game.jackpot_share AS s ON s.pop_id = p.id AND s.wallet AND s.won > 0
              JOIN identity.player AS pl ON pl.id = s.player_id AND pl.kind = 1
             WHERE p.status = 2
               AND EXISTS (SELECT 1 FROM ledger.transaction AS t
                            WHERE t.reference_kind = {LedgerReferenceKind.JackpotPop} AND t.reference_id = p.id AND t.created_at >= $1)
               AND NOT EXISTS (SELECT 1 FROM game.lobby_jackpot_mail AS m
                                WHERE m.source = {JackpotShareSource} AND m.source_id = s.pop_id AND m.player_id = s.player_id)
             ORDER BY p.id, s.player_id
             LIMIT {PerPass}
            """);
        command.Parameters.Add(Instant(since));
        var due = new List<LobbyJackpotShareDue>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            due.Add(new LobbyJackpotShareDue(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt16(3), reader.GetInt64(4)));
        }

        return due;
    }

    /// <summary>Mails <paramref name="due"/>'s share with its marker — exactly once. False when it was mailed already.</summary>
    public Task<bool> SendJackpotAsync(LobbyJackpotShareDue due, string title, string content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(due);
        return SendAsync(
            due.PlayerId,
            title,
            content,
            JackpotBy,
            "INSERT INTO game.lobby_jackpot_mail (source, source_id, player_id, mail_id) VALUES ($1, $2, $3, $4) ON CONFLICT (source, source_id, player_id) DO NOTHING",
            mailId => [Smallint(JackpotShareSource), Bigint(due.PopId), Bigint(due.PlayerId), Bigint(mailId)],
            cancellationToken);
    }

    /// <summary>The real players (kind 1) a big win may be mailed to, by id.</summary>
    public async Task<IReadOnlyList<long>> ReadPeopleAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT p.id FROM identity.player AS p WHERE p.kind = 1 ORDER BY p.id");
        var people = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            people.Add(reader.GetInt64(0));
        }

        return people;
    }

    /// <summary>The rounds of <paramref name="playerId"/> mailed as big wins already: what a pass skips before writing anything.</summary>
    public async Task<IReadOnlySet<(short Kind, long Id)>> ReadBigWinsMailedAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT ref_kind, ref_id FROM game.lobby_big_win_mail WHERE player_id = $1");
        command.Parameters.Add(Bigint(playerId));
        var mailed = new HashSet<(short, long)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            mailed.Add((reader.GetInt16(0), reader.GetInt64(1)));
        }

        return mailed;
    }

    /// <summary>Mails <paramref name="playerId"/> the big win of <paramref name="round"/> with its marker — exactly once. False when mailed already.</summary>
    public Task<bool> SendBigWinAsync(long playerId, DayRound round, string title, string content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(round);
        return SendAsync(
            playerId,
            title,
            content,
            BigWinBy,
            "INSERT INTO game.lobby_big_win_mail (player_id, ref_kind, ref_id, net, mail_id) VALUES ($1, $2, $3, $4, $5) ON CONFLICT (player_id, ref_kind, ref_id) DO NOTHING",
            mailId => [Bigint(playerId), Smallint(round.Kind), Bigint(round.Id), Bigint(round.Net), Bigint(mailId)],
            cancellationToken);
    }

    // The mail and its marker in one transaction: the marker conflicting (mailed already), nothing commits — the mail and its bell roll back.
    private async Task<bool> SendAsync(
        long playerId, string title, string content, string sentBy, string markerSql, Func<long, NpgsqlParameter[]> markerParameters,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var mailId = await LobbyMailbox.SendToPlayerAsync(connection, transaction, playerId, title, content, sentBy, cancellationToken).ConfigureAwait(false);

        await using (var marker = new NpgsqlCommand(markerSql, connection, transaction))
        {
            marker.Parameters.AddRange(markerParameters(mailId));
            if (await marker.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return false;
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static DateTimeOffset? Since(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Instant(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value.ToUniversalTime() };
}
