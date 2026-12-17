using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// One line of the lobby's game history (GameHistoryPopup.ts:140-157), one round: "Thời Gian" (<see cref="At"/>), "Dịch Vụ"
/// (<see cref="Service"/>), "Chi Tiết Chơi" (<see cref="Description"/>), "Thay Đổi" (<see cref="Change"/>, signed) and "Số
/// Tiền" (<see cref="Balance"/>: the main balance right after the round's last movement).
/// </summary>
public sealed record HistoryLine(DateTimeOffset At, string Service, string Description, long Change, long Balance);

/// <summary>
/// One ended round of a player as the server reckons it (<see cref="GameHistory.ReadRoundsAsync"/>): when its last movement on the main
/// account was, its ledger reference (kind — its game family — and id), its "Dịch Vụ" and its net on the main account. A jackpot share paid
/// to the player is a line of its own here, as in the history popup (kind <see cref="Platform.Core.Ledger.LedgerReferenceKind.JackpotPop"/>).
/// </summary>
public sealed record DayRound(DateTimeOffset At, short Kind, long Id, string Service, long Net);

/// <summary>
/// The lobby's game history of a player (docs/HOP-DONG-TAI-KHOAN-SANH.md §2), read from the ledger: a line per ROUND that has
/// ended — every movement of the player's main account in it, netted — and nothing else: the safe, the sign-up grant, coins
/// given are no bets (the owner, 2026-10-18: "lịch sử chơi = lịch sử cược"). Only what moved within the player's keep time
/// (0, 2, 15 or 60 minutes — the client's privacy setting) and since the player last cleared its history is shown; the ledger
/// keeps everything.
/// </summary>
/// <remarks>
/// The keep time bounds the read: the player's main entries are read newest first, by the (account, position) index, and the
/// read stops a minute before the window (an entry's time is its transaction's start, which may precede an entry placed
/// earlier in the account by a little — a transaction lives at most 30 s). A round's line shows once the round has ended, and
/// only if its net is not 0 (a void, a bet refunded whole: the client would print "-0" in red).
/// </remarks>
/// <param name="liveRules">The live games' rules, whose words a live round's line uses (absent: the lanes' catalog).</param>
public sealed class GameHistory(NpgsqlDataSource dataSource, ILiveRulesCatalog? liveRules = null)
{
    /// <summary>What the history keeps in view by default (base-popup/data/sprites/privacy_popup/baomat_3.png: "Mặc định").</summary>
    public const short DefaultKeepMinutes = 15;

    /// <summary>The most lines a page may ask for (the client asks for 5, GameHistoryPopup.ts:62).</summary>
    public const int MaxLimit = 50;

    // Entries read per query of the backward scan.
    private const int ScanBatch = 500;

    // How far before the window the scan goes on: an entry's time is its transaction's start (ledger.entry.created_at).
    private static readonly TimeSpan Slack = TimeSpan.FromMinutes(1);

    private static readonly ILiveRulesCatalog DefaultLiveRules = new LiveRulesCatalog();

    private readonly ILiveRulesCatalog _liveRules = liveRules ?? DefaultLiveRules;

    /// <summary>The keep times the client offers (PrivacySettings.ts:97-108).</summary>
    public static bool IsKeepTime(int minutes) => minutes is 0 or 2 or 15 or 60;

    public async Task<short> ReadKeepMinutesAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT s.history_keep_minutes FROM lobby.player_setting AS s WHERE s.player_id = $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is short minutes ? minutes : DefaultKeepMinutes;
    }

    public async Task SetKeepMinutesAsync(long playerId, int minutes, CancellationToken cancellationToken)
    {
        if (!IsKeepTime(minutes))
        {
            throw new ArgumentOutOfRangeException(nameof(minutes), minutes, "The history keeps 0, 2, 15 or 60 minutes.");
        }

        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO lobby.player_setting AS s (player_id, history_keep_minutes) VALUES ($1, $2)
            ON CONFLICT (player_id) DO UPDATE SET history_keep_minutes = excluded.history_keep_minutes
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)minutes });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>"Xoá lịch sử": nothing that moved before now is shown again. The ledger keeps it.</summary>
    public async Task HideAllAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO lobby.player_setting AS s (player_id, history_hidden_before) VALUES ($1, clock_timestamp())
            ON CONFLICT (player_id) DO UPDATE SET history_hidden_before = excluded.history_hidden_before
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A page of the player's lines, newest first: <paramref name="limit"/> lines after the first <paramref name="skip"/>.</summary>
    public async Task<IReadOnlyList<HistoryLine>> ReadPageAsync(long playerId, int skip, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MaxLimit);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        // One snapshot for every read below: a round that settles in between cannot be half seen.
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken)
            .ConfigureAwait(false);
        if (await WindowAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false) is not { } window)
        {
            return [];
        }

        var candidates = await ScanAsync(connection, transaction, window, cancellationToken).ConfigureAwait(false);
        var rounds = await RoundsAsync(connection, transaction, playerId, window.Main, candidates, _liveRules, cancellationToken).ConfigureAwait(false);

        var lines = new List<HistoryLine>();
        foreach (var candidate in candidates)
        {
            // Not ended yet, or nothing came of it: no line (yet).
            if (rounds.TryGetValue(candidate.Round, out var played) && played.Net != 0)
            {
                lines.Add(new HistoryLine(candidate.At, played.Service, played.Describe(), played.Net, candidate.BalanceAfter));
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return [.. lines.Skip(skip).Take(limit)];
    }

    /// <summary>
    /// The ended rounds of a player whose last movement on its main account falls in [<paramref name="from"/>, <paramref name="until"/>),
    /// oldest first — the server's own reckoning, for the golden board and the big-win mail (News &amp; Mail lane), never the player's
    /// history popup: no keep time and no "xoá lịch sử", which are the player's view of its own history. A round's net is every movement
    /// of it on the main account, a bet before <paramref name="from"/> included; a round not ended yet is left out (as a page leaves it).
    /// Both instants are the caller's clock (CLAUDE.md rule 14).
    /// </summary>
    public async Task<IReadOnlyList<DayRound>> ReadRoundsAsync(long playerId, DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        // One snapshot: a round that settles in between cannot be half seen.
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken)
            .ConfigureAwait(false);

        long main;
        await using (var account = new NpgsqlCommand(
            $"SELECT a.id FROM ledger.account AS a WHERE a.kind = {(short)AccountKind.PlayerMain} AND a.owner_id = $1 AND a.asset = 1",
            connection,
            transaction))
        {
            account.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
            if (await account.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long id)
            {
                return [];
            }

            main = id;
        }

        // The rounds the window touched, then each one whole: its last movement and its net on the main account.
        var touched = new List<(RoundRef Round, DateTimeOffset At, long Net)>();
        await using (var command = new NpgsqlCommand(
            """
            WITH touched AS (
                SELECT DISTINCT t.reference_kind AS kind, t.reference_id AS id
                  FROM ledger.entry AS e
                  JOIN ledger.transaction AS t ON t.id = e.transaction_id
                 WHERE e.account_id = $1 AND e.created_at >= $2 AND e.created_at < $3
                   AND t.reference_kind IS NOT NULL AND t.reference_id IS NOT NULL)
            SELECT r.kind, r.id, max(e.created_at), sum(e.amount)::bigint
              FROM touched AS r
              JOIN ledger.transaction AS t ON t.reference_kind = r.kind AND t.reference_id = r.id
              JOIN ledger.entry AS e ON e.transaction_id = t.id AND e.account_id = $1
             GROUP BY r.kind, r.id
            HAVING max(e.created_at) >= $2 AND max(e.created_at) < $3
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = main });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = from.ToUniversalTime() });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = until.ToUniversalTime() });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (RoundRef.Of(reader.GetInt16(0), reader.GetInt64(1)) is { } round)
                {
                    touched.Add((round, reader.GetFieldValue<DateTimeOffset>(2), reader.GetInt64(3)));
                }
            }
        }

        if (touched.Count == 0)
        {
            return [];
        }

        // Which have ended, and their service: the history's own reading for a round; a pop read here without the popup's words
        // (HistoryRounds.PopServicesAsync), which name the pops of the popup's games alone — any game's pop counts in this reckoning.
        var ended = (await HistoryRounds.ReadAsync(
                    connection,
                    transaction,
                    playerId,
                    [.. touched.Select(t => t.Round).Where(round => round.Kind != LedgerReferenceKind.JackpotPop)],
                    _liveRules,
                    cancellationToken)
                .ConfigureAwait(false))
            .ToDictionary(played => played.Ref, played => played.Service);
        var pops = touched.Where(t => t.Round.Kind == LedgerReferenceKind.JackpotPop).Select(t => t.Round.Id).ToArray();
        if (pops.Length > 0)
        {
            foreach (var (pop, service) in await HistoryRounds.PopServicesAsync(connection, transaction, playerId, pops, cancellationToken)
                .ConfigureAwait(false))
            {
                ended.Add(pop, service);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return [.. touched
            .Where(t => ended.ContainsKey(t.Round))
            .OrderBy(t => t.At)
            .Select(t => new DayRound(t.At, t.Round.Kind, t.Round.Id, ended[t.Round], t.Net))];
    }

    /// <summary>The player's main account, and the instant from which a line is shown; null when the player has no main account.</summary>
    private static async Task<HistoryWindow?> WindowAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT a.id,
                   greatest(clock_timestamp() - make_interval(mins => coalesce(s.history_keep_minutes, {DefaultKeepMinutes})),
                            coalesce(s.history_hidden_before, '-infinity'::timestamptz))
              FROM ledger.account AS a
              LEFT JOIN lobby.player_setting AS s ON s.player_id = a.owner_id
             WHERE a.kind = {(short)AccountKind.PlayerMain} AND a.owner_id = $1 AND a.asset = 1
            """,
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new HistoryWindow(new AccountId(reader.GetInt64(0)), reader.GetFieldValue<DateTimeOffset>(1))
            : null;
    }

    /// <summary>
    /// The rounds of the player's main entries within the window, newest first, one candidate line each: a round's newest
    /// entry (the first the backward read meets) gives the line's time and balance. An entry of no round (the safe, coins
    /// given) is read past, never a line.
    /// </summary>
    private static async Task<List<Candidate>> ScanAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, HistoryWindow window, CancellationToken cancellationToken)
    {
        var candidates = new List<Candidate>();
        var seenRounds = new HashSet<RoundRef>();
        var stopBefore = window.From - Slack;
        var before = long.MaxValue;
        while (true)
        {
            await using var command = new NpgsqlCommand(
                """
                SELECT e.account_seq, e.balance_after, e.created_at, t.reference_kind, t.reference_id
                  FROM ledger.entry AS e
                  JOIN ledger.transaction AS t ON t.id = e.transaction_id
                 WHERE e.account_id = $1 AND e.account_seq < $2
                 ORDER BY e.account_seq DESC
                 LIMIT $3
                """,
                connection,
                transaction);
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = window.Main.Value });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = before });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = ScanBatch });

            var read = 0;
            var passedTheWindow = false;
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    read++;
                    before = reader.GetInt64(0);
                    var at = reader.GetFieldValue<DateTimeOffset>(2);
                    if (at < stopBefore)
                    {
                        passedTheWindow = true;
                        break;
                    }

                    var round = RoundRef.Of(
                        await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt16(3),
                        await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt64(4));
                    // No round, no line: the history is the player's bets. An older movement of a round already met: the
                    // round's line is where its newest one is.
                    if (round is not { } r || !seenRounds.Add(r))
                    {
                        continue;
                    }

                    if (at >= window.From)
                    {
                        candidates.Add(new Candidate(at, reader.GetInt64(1), r));
                    }
                }
            }

            if (passedTheWindow || read < ScanBatch)
            {
                return candidates;
            }
        }
    }

    /// <summary>Every candidate round that has ended, with what the player bet and what came of it.</summary>
    private static async Task<Dictionary<RoundRef, PlayedRound>> RoundsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long playerId,
        AccountId main,
        List<Candidate> candidates,
        ILiveRulesCatalog liveRules,
        CancellationToken cancellationToken)
    {
        var played = new Dictionary<RoundRef, PlayedRound>();
        var rounds = candidates.Select(c => c.Round).ToList();
        if (rounds.Count == 0)
        {
            return played;
        }

        foreach (var round in await HistoryRounds.ReadAsync(connection, transaction, playerId, rounds, liveRules, cancellationToken).ConfigureAwait(false))
        {
            played[round.Ref] = round;
        }

        // What the round moved on the player's main account, all of it — a bet before the window included.
        await using var command = new NpgsqlCommand(
            """
            SELECT t.reference_kind, t.reference_id, sum(e.amount)::bigint
              FROM unnest($2::smallint[], $3::bigint[]) AS r(kind, id)
              JOIN ledger.transaction AS t ON t.reference_kind = r.kind AND t.reference_id = r.id
              JOIN ledger.entry AS e ON e.transaction_id = t.id AND e.account_id = $1
             GROUP BY t.reference_kind, t.reference_id
            """,
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = main.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = rounds.Select(r => r.Kind).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds.Select(r => r.Id).ToArray() });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var key = new RoundRef(reader.GetInt16(0), reader.GetInt64(1));
            if (played.TryGetValue(key, out var round))
            {
                played[key] = round with { Net = reader.GetInt64(2) };
            }
        }

        return played;
    }

    private sealed record HistoryWindow(AccountId Main, DateTimeOffset From);

    /// <summary>A round the window shows: the newest movement of it on the player's main account.</summary>
    private sealed record Candidate(DateTimeOffset At, long BalanceAfter, RoundRef Round);
}

/// <summary>A round a ledger transaction refers to: its reference kind (a game family) and its id.</summary>
internal readonly record struct RoundRef(short Kind, long Id)
{
    /// <summary>The round of a transaction's reference, or null when it refers to no round.</summary>
    public static RoundRef? Of(short? kind, long? id) => kind is { } k && id is { } i && IsRound(k) ? new RoundRef(k, i) : null;

    // A pop's payment to its real players is a line of its own (docs/THIET-KE-HU.md §6): what the history calls a round here.
    private static bool IsRound(short kind) => kind is LedgerReferenceKind.GameRound or LedgerReferenceKind.TableRound
        or LedgerReferenceKind.SicboRound or LedgerReferenceKind.XocDiaRound or LedgerReferenceKind.BauCuaRound
        or LedgerReferenceKind.RongHoRound or LedgerReferenceKind.BaccaratRound or LedgerReferenceKind.SlotSpin or LedgerReferenceKind.SlotGamble or LedgerReferenceKind.TrenDuoiSession or LedgerReferenceKind.RouletteRound or LedgerReferenceKind.AviatorRound
        or LedgerReferenceKind.KenoRound
        or LedgerReferenceKind.XiDachRound
        or LedgerReferenceKind.BanCaSession
        or LedgerReferenceKind.LiveRound
        or LedgerReferenceKind.JackpotPop;
}
