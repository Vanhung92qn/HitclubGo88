using Npgsql;
using NpgsqlTypes;
using Games.BauCua.Bonus;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.BauCua.Bonus;
using Platform.Infrastructure.Games.DaoVang;
using Platform.Infrastructure.Games.LoDe;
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
/// One line of the generation-B all-games history (<see cref="GameHistory.ReadAllGamesAsync"/>): a round of the player's that has ended, as
/// the line of its game names it — what the dialect maps onto the client's row (docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.9).
/// </summary>
/// <param name="At">The round's last movement of the player's money: the line's time.</param>
/// <param name="Kind">The round's ledger reference kind (its game family).</param>
/// <param name="Id">The round's ledger reference id.</param>
/// <param name="Game">The round's game, its canonical id.</param>
/// <param name="Service">The game's name, as every history tells it (the lobby's "Dịch Vụ").</param>
/// <param name="Number">The round as its game shows it, the "#" of its own history.</param>
/// <param name="Line">The line of its game the client names apart (Lô Đề Siêu Tốc's stream minutes); null for any other game.</param>
/// <param name="Stake">
/// What the player staked: the table's stake at a card table, a slot spin's own (its row's: the ledger nets its stake and its win), else every
/// movement out of its main account in the round less what came back in it unplayed (<see cref="PlayedRound.Refund"/>) — Tài Xỉu's balancing
/// leaves "Cược 3,000, Thắng 2,940" of a 6,000 bet half of which was unmatched, never the 6,000 placed.
/// </param>
/// <param name="Net">What the round moved on the player's money, all of it: its main account; its table stack for a table-stack card round.</param>
/// <param name="BalanceAfter">The main balance right after the round's last movement; null for a table-stack card round, which moves none.</param>
/// <param name="Played">What the player put in, in the history's words.</param>
/// <param name="Result">The round's result in its game's words; null when none is told (a voided round never has one).</param>
/// <param name="End">How the round ended: settled, voided (every stake given back), or settled with the whole stake given back unmatched.</param>
/// <param name="Detail">What the round's line tells beyond its words, for the cells that read more (<see cref="RoundDetail"/>); null for
/// the others.</param>
public sealed record AllGamesLine(
    DateTimeOffset At,
    short Kind,
    long Id,
    short Game,
    string Service,
    string Number,
    string? Line,
    long Stake,
    long Net,
    long? BalanceAfter,
    string Played,
    string? Result,
    HistoryEnd End,
    RoundDetail? Detail);

/// <summary>How a round a history shows ended (ticket C, C2b; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.9).</summary>
public enum HistoryEnd
{
    /// <summary>Settled on its result.</summary>
    Settled = 0,

    /// <summary>Voided: every stake given back by its game's VoidRefund, no result. The client's "Huỷ".</summary>
    Voided = 1,

    /// <summary>
    /// Settled, but the whole stake came back unmatched (Tài Xỉu 100's balancing, round_player.refund = stake): the player played nothing
    /// (the lead, C2b Q2). A part of it given back is a settled round.
    /// </summary>
    WhollyRefunded = 2,
}

/// <summary>
/// What a round of a history tells beyond its words, by its family, for the generation-B all-games cells that read it (ticket C, C2b-2;
/// docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.9): the game's own facts, never wire words — the dialect writes those.
/// </summary>
public abstract record RoundDetail;

/// <summary>A slot spin's lines: the ones played (game.slot_spin.lines) and the ones that paid (paid_lines).</summary>
public sealed record SpinLinesDetail(IReadOnlyList<short> Lines, IReadOnlyList<short> PaidLines) : RoundDetail;

/// <summary>An Aviator round: its number, and the highest rate in hundredths a bet of the player's cashed out at — null when none did.</summary>
public sealed record CashOutDetail(long Gn, int? BestRate) : RoundDetail;

/// <summary>
/// A round of a gated game (Bầu Cua, Xóc Đĩa): the player's stake on each gate, ascending, and the round's faces — Bầu Cua's three animals,
/// Xóc Đĩa's four coins (1 white) —, none when it was voided.
/// </summary>
public sealed record GateStakesDetail(IReadOnlyList<(short Gate, long Amount)> Bets, IReadOnlyList<short> Faces) : RoundDetail;

/// <summary>A live round: the gates the player bet on, ascending, and its result as its source told it — null when it was voided.</summary>
public sealed record LiveGatesDetail(IReadOnlyList<short> Gates, string? ResultRaw) : RoundDetail;

/// <summary>A Lô Đề draw: the player's tickets in it, as they were placed (each with its sub-mode's name).</summary>
public sealed record LoDeTicketsDetail(IReadOnlyList<LoDeTicketLine> Tickets) : RoundDetail;

/// <summary>A Bầu Cua Bonus round, as its own history reads it (<see cref="BauCuaBonusHistoryStore"/>).</summary>
public sealed record BauCuaBonusDetail(BauCuaBonusPlayerRound Round) : RoundDetail;

/// <summary>
/// A Plinko spin (game.plinko_spin, V890): the bet level it played, how many balls it dropped (0 for the mini game a won "Thử Vận May"
/// opened), what its bins and its lucky wheel paid, what each level of its mini game paid - the first round's levels, then a second round's -
/// and what its jackpot paid.
/// </summary>
public sealed record PlinkoDetail(
    long Stake,
    int Balls,
    long BinsWon,
    long WheelWon,
    IReadOnlyList<long> FirstMiniGame,
    IReadOnlyList<long> SecondMiniGame,
    long JackpotWon) : RoundDetail;

/// <summary>An Đào Vàng session, as its own history reads it (<see cref="DaoVangHistoryStore"/>): the factor it ended at and how.</summary>
public sealed record DaoVangDetail(DaoVangSessionLine Session) : RoundDetail;

/// <summary>A jackpot pop: its round's number and the gate it popped on.</summary>
public sealed record PopDetail(long Gn, short Gate) : RoundDetail;

/// <summary>
/// One round of a player's that has ended, as the generation-B quests count it (<see cref="GameHistory.ReadEndedRoundsAsync"/>; V775's
/// lobby.quest_round).
/// </summary>
/// <param name="Kind">The round's ledger reference kind (its game family).</param>
/// <param name="Id">The round's ledger reference id.</param>
/// <param name="Game">The round's game, its canonical id.</param>
/// <param name="EndedAt">Its last ledger transaction's time, whoever's money it moved: the round's end.</param>
/// <param name="Placed">
/// What the round took from the player: the table's stake at a card table, a slot spin's own (its row's: the ledger nets its stake and its
/// win), else every movement out of its account in the round. A round that took nothing (a free spin) is no round here — this is that test,
/// never <paramref name="Stake"/>, which a round given back whole leaves at 0.
/// </param>
/// <param name="Stake">
/// What of <paramref name="Placed"/> was played: the balancing's refund off (<see cref="PlayedRound.Refund"/>), as the history's "Cược"
/// counts it, and what lobby.quest_round.stake holds. A quest "cược đủ N xu" counts the played alone (the lead, 2026-12-27: betting alone
/// and being given it back would take the promotion budget's reward for money that never stood against anything), while the round still
/// counts as a round played.
/// </param>
/// <param name="Net">What the round moved on the player's money: its main account; its table stack for a table-stack card round.</param>
public sealed record EndedRound(short Kind, long Id, short Game, DateTimeOffset EndedAt, long Placed, long Stake, long Net);

/// <summary>A page of the all-games history and how many lines it has in all (the client's page count).</summary>
public sealed record AllGamesPage(IReadOnlyList<AllGamesLine> Lines, int Total);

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

    /// <summary>The most rounds the all-games history shows: the newest 100 of its window (the lead, 2026-12-18, plan C Q4).</summary>
    public const int AllGamesMostLines = 100;

    // Candidates read at a time by the all-games history, newest first, until it has its lines.
    private const int AllGamesChunk = 200;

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
        // (HistoryRounds.PopRoundsAsync), which name the pops of the popup's games alone — any game's pop counts in this reckoning.
        var ended = (await HistoryRounds.ReadAsync(
                    connection,
                    transaction,
                    playerId,
                    [.. touched.Select(t => t.Round).Where(round => round.Kind != LedgerReferenceKind.JackpotPop)],
                    _liveRules,
                    withVoided: false,
                    cancellationToken)
                .ConfigureAwait(false))
            .ToDictionary(played => played.Ref, played => played.Service);
        var pops = touched.Where(t => t.Round.Kind == LedgerReferenceKind.JackpotPop).Select(t => t.Round.Id).ToArray();
        if (pops.Length > 0)
        {
            foreach (var pop in await HistoryRounds.PopRoundsAsync(connection, transaction, playerId, pops, cancellationToken).ConfigureAwait(false))
            {
                ended.Add(pop.Ref, pop.Service);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return [.. touched
            .Where(t => ended.ContainsKey(t.Round))
            .OrderBy(t => t.At)
            .Select(t => new DayRound(t.At, t.Round.Kind, t.Round.Id, ended[t.Round], t.Net))];
    }

    /// <summary>
    /// The generation-B all-games history (docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.9; the lead, 2026-12-18, plan C): the player's rounds that
    /// have ended whose last movement is at or after <paramref name="since"/>, the newest <see cref="AllGamesMostLines"/> of them, newest first —
    /// <paramref name="take"/> lines after the first <paramref name="skip"/>, and how many there are. Not the Sunwin popup's history: no keep
    /// time, no "xoá lịch sử", and a round that netted to nothing is a line (the client says "Hoà"). A round read from the player's main account
    /// as <see cref="ReadPageAsync"/> reads it; a table-stack card round (2005, 2007, 6) from the player's table stack, the only money it moves
    /// (the lead, C2a Q-A: its net there, no balance after). A round still in play is no line yet, nor one whose void is not over (frozen,
    /// quarantined); a round voided and refunded is a line of its own, <see cref="HistoryEnd.Voided"/> — the client's "Huỷ" (ticket C, C2b,
    /// <see cref="HistoryRounds.ReadAsync"/>: the families a generation-B game plays). <paramref name="since"/> is the caller's clock (CLAUDE.md
    /// rule 14).
    /// </summary>
    public async Task<AllGamesPage> ReadAllGamesAsync(long playerId, DateTimeOffset since, int skip, int take, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        // One snapshot for every read below: a round that settles in between cannot be half seen.
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken)
            .ConfigureAwait(false);

        var candidates = await CandidatesAsync(connection, transaction, playerId, since, cancellationToken).ConfigureAwait(false);

        // The newest rounds that have ended, a chunk of candidates at a time, until the history has its lines.
        var lines = new List<AllGamesLine>();
        for (var at = 0; at < candidates.Count && lines.Count < AllGamesMostLines; at += AllGamesChunk)
        {
            var chunk = candidates.Skip(at).Take(AllGamesChunk).ToList();
            var played = new Dictionary<RoundRef, PlayedRound>();
            var rounds = chunk.Where(c => c.Candidate.Round.Kind != LedgerReferenceKind.JackpotPop).Select(c => c.Candidate.Round).ToList();
            foreach (var round in await HistoryRounds.ReadAsync(connection, transaction, playerId, rounds, _liveRules, withVoided: true, cancellationToken)
                .ConfigureAwait(false))
            {
                played[round.Ref] = round;
            }

            await AllGamesDetailsAsync(connection, transaction, playerId, played, cancellationToken).ConfigureAwait(false);

            // A pop without the popup's words (they name the popup's games alone, and throw for any other).
            var pops = chunk.Where(c => c.Candidate.Round.Kind == LedgerReferenceKind.JackpotPop).Select(c => c.Candidate.Round.Id).ToArray();
            if (pops.Length > 0)
            {
                foreach (var pop in await HistoryRounds.PopRoundsAsync(connection, transaction, playerId, pops, cancellationToken).ConfigureAwait(false))
                {
                    played[pop.Ref] = pop;
                }
            }

            var moved = new Dictionary<RoundRef, (long Net, long Out)>();
            foreach (var account in chunk.GroupBy(c => c.Account))
            {
                foreach (var (round, sums) in await MovedAsync(connection, transaction, account.Key, [.. account.Select(c => c.Candidate.Round)], cancellationToken)
                    .ConfigureAwait(false))
                {
                    moved[round] = sums;
                }
            }

            foreach (var (candidate, _, onMain) in chunk)
            {
                if (lines.Count == AllGamesMostLines)
                {
                    break;
                }

                // Not ended yet (or its void not over): no line.
                if (!played.TryGetValue(candidate.Round, out var round) || !moved.TryGetValue(candidate.Round, out var sums))
                {
                    continue;
                }

                lines.Add(new AllGamesLine(
                    candidate.At,
                    candidate.Round.Kind,
                    candidate.Round.Id,
                    round.Game,
                    round.Service,
                    round.Number,
                    round.Line,
                    round.TableStake ?? round.SpinStake ?? (sums.Out - round.Refund),
                    sums.Net,
                    onMain ? candidate.BalanceAfter : null,
                    round.Played,
                    round.Result,
                    round.End,
                    round.Detail));
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new AllGamesPage([.. lines.Skip(skip).Take(take)], lines.Count);
    }

    /// <summary>
    /// The details the all-games cells read that a round's own reader has not in its row (ticket C, C2b-2): a Lô Đề draw's tickets, and a Bầu
    /// Cua Bonus round as its own history writes it — one read each, only for a chunk that holds such a round. A round read without its
    /// detail is a fault (CLAUDE.md rule 20), never a line without it.
    /// </summary>
    private static async Task AllGamesDetailsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, Dictionary<RoundRef, PlayedRound> played, CancellationToken cancellationToken)
    {
        var draws = played.Keys.Where(round => round.Kind == LedgerReferenceKind.LoDeDraw).ToList();
        if (draws.Count > 0)
        {
            var tickets = await LoDeHistoryStore.ReadDrawTicketsAsync(connection, transaction, playerId, [.. draws.Select(draw => draw.Id)], cancellationToken)
                .ConfigureAwait(false);
            foreach (var draw in draws)
            {
                played[draw] = played[draw] with
                {
                    Detail = new LoDeTicketsDetail(tickets.GetValueOrDefault(draw.Id)
                        ?? throw new InvalidOperationException($"Lô Đề draw {draw.Id} has a line of player {playerId}'s without a ticket.")),
                };
            }
        }

        var bonus = played.Values.Where(round => round.Ref.Kind == LedgerReferenceKind.BauCuaRound && round.Game == BauCuaBonusGame.GameId)
            .Select(round => round.Ref)
            .ToList();
        if (bonus.Count > 0)
        {
            var rounds = await BauCuaBonusHistoryStore.ReadPlayerRoundsAsync(
                    connection, transaction, BauCuaBonusGame.GameId, playerId, [.. bonus.Select(round => round.Id)], cancellationToken)
                .ConfigureAwait(false);
            foreach (var round in bonus)
            {
                played[round] = played[round] with
                {
                    Detail = new BauCuaBonusDetail(rounds.GetValueOrDefault(round.Id)
                        ?? throw new InvalidOperationException($"Bầu Cua Bonus round {round.Id} was read without player {playerId}'s bets.")),
                };
            }
        }
    }

    /// <summary>
    /// The player's rounds that have ended whose last movement of its money is at or after <paramref name="since"/>, but those of
    /// <paramref name="known"/> — as the generation-B quests count them (ticket C, C3b; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.8): read as the
    /// all-games history reads them (<see cref="ReadAllGamesAsync"/>: the main account, and the table stack for a table-stack card round; a round
    /// in play is none — and, unlike the history's, a voided one is none: settled rounds alone, C2b), each with its game, what it took from the
    /// player and what of that was played (the balancing's refund off, <see cref="EndedRound.Stake"/>), its net,
    /// and its END: its last ledger transaction's time, whoever's it moved — a round's settlement, never the player's last movement in it (a
    /// loser's is its bet). A jackpot pop is no round here, and a round the player staked nothing in (a free spin) is none either.
    /// <paramref name="known"/>: the rounds the caller has counted already, left unread. <paramref name="since"/> is the caller's clock
    /// (CLAUDE.md rule 14).
    /// </summary>
    public async Task<IReadOnlyList<EndedRound>> ReadEndedRoundsAsync(
        long playerId, DateTimeOffset since, IReadOnlySet<(short Kind, long Id)> known, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(known);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        // One snapshot for every read below: a round that settles in between cannot be half seen.
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken)
            .ConfigureAwait(false);

        var candidates = (await CandidatesAsync(connection, transaction, playerId, since, cancellationToken).ConfigureAwait(false))
            .Where(c => c.Candidate.Round.Kind != LedgerReferenceKind.JackpotPop && !known.Contains((c.Candidate.Round.Kind, c.Candidate.Round.Id)))
            .ToList();

        var ended = new List<EndedRound>();
        for (var at = 0; at < candidates.Count; at += AllGamesChunk)
        {
            var chunk = candidates.Skip(at).Take(AllGamesChunk).ToList();
            var rounds = chunk.Select(c => c.Candidate.Round).ToList();
            var played = new Dictionary<RoundRef, PlayedRound>();
            // Settled rounds alone: a voided one is no quest's round (ticket C, C2b: the all-games history alone shows it).
            foreach (var round in await HistoryRounds.ReadAsync(connection, transaction, playerId, rounds, _liveRules, withVoided: false, cancellationToken)
                .ConfigureAwait(false))
            {
                played[round.Ref] = round;
            }

            var moved = new Dictionary<RoundRef, (long Net, long Out)>();
            foreach (var account in chunk.GroupBy(c => c.Account))
            {
                foreach (var (round, sums) in await MovedAsync(connection, transaction, account.Key, [.. account.Select(c => c.Candidate.Round)], cancellationToken)
                    .ConfigureAwait(false))
                {
                    moved[round] = sums;
                }
            }

            var ends = await EndsAsync(connection, transaction, rounds, cancellationToken).ConfigureAwait(false);
            foreach (var (candidate, _, _) in chunk)
            {
                // Not ended yet (or refunded): not counted (yet).
                if (!played.TryGetValue(candidate.Round, out var round)
                    || !moved.TryGetValue(candidate.Round, out var sums)
                    || !ends.TryGetValue(candidate.Round, out var end))
                {
                    continue;
                }

                // What the round took from the account, and what of it was played: the balancing's refund is off the second alone, so that a
                // round given back whole is still a round played (the guard is on the first) and counts 0 towards a quest's stake.
                var placed = round.TableStake ?? round.SpinStake ?? sums.Out;
                if (placed > 0)
                {
                    // Never below 0: a refund is part of what was placed. A reading that said otherwise would be a round counting against
                    // the player's quests, and no reason to refuse it the rest of its board.
                    ended.Add(new EndedRound(
                        candidate.Round.Kind, candidate.Round.Id, round.Game, end, placed, Math.Max(0, placed - round.Refund), sums.Net));
                }
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return ended;
    }

    /// <summary>
    /// Every round the player's money moved in at or after <paramref name="since"/>, from either account, newest first, each a candidate line:
    /// the main account's rounds but table-stack ones, the table stack's table-stack rounds. A main account's table-stack rounds and a table
    /// stack's other rounds cannot be: a table-stack round moves no main account, and a table stack moves only by those and by its sittings
    /// (V050). Two rounds of one instant in the same order on every read.
    /// </summary>
    private static async Task<List<(Candidate Candidate, AccountId Account, bool OnMain)>> CandidatesAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        // The player's main account and its table stack (one each, V002), either absent.
        AccountId? main = null;
        AccountId? stack = null;
        await using (var accounts = new NpgsqlCommand(
            $"""
            SELECT a.kind, a.id FROM ledger.account AS a
             WHERE a.owner_id = $1 AND a.asset = 1 AND a.kind IN ({(short)AccountKind.PlayerMain}, {(short)AccountKind.PlayerTableStack})
            """,
            connection,
            transaction))
        {
            accounts.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
            await using var reader = await accounts.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (reader.GetInt16(0) == (short)AccountKind.PlayerMain)
                {
                    main = new AccountId(reader.GetInt64(1));
                }
                else
                {
                    stack = new AccountId(reader.GetInt64(1));
                }
            }
        }

        var candidates = new List<(Candidate Candidate, AccountId Account, bool OnMain)>();
        if (main is { } mainAccount)
        {
            candidates.AddRange((await ScanAsync(connection, transaction, new HistoryWindow(mainAccount, since), cancellationToken).ConfigureAwait(false))
                .Where(c => c.Round.Kind != LedgerReferenceKind.TableStackRound)
                .Select(c => (c, mainAccount, true)));
        }

        if (stack is { } stackAccount)
        {
            candidates.AddRange((await ScanAsync(connection, transaction, new HistoryWindow(stackAccount, since), cancellationToken).ConfigureAwait(false))
                .Where(c => c.Round.Kind == LedgerReferenceKind.TableStackRound)
                .Select(c => (c, stackAccount, false)));
        }

        return [.. candidates
            .OrderByDescending(c => c.Candidate.At)
            .ThenByDescending(c => c.Candidate.Round.Kind)
            .ThenByDescending(c => c.Candidate.Round.Id)];
    }

    /// <summary>When each round ended: its last ledger transaction's time, whoever's money it moved (read by ix_transaction_reference).</summary>
    private static async Task<Dictionary<RoundRef, DateTimeOffset>> EndsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, List<RoundRef> rounds, CancellationToken cancellationToken)
    {
        var ends = new Dictionary<RoundRef, DateTimeOffset>();
        await using var command = new NpgsqlCommand(
            """
            SELECT t.reference_kind, t.reference_id, max(t.created_at)
              FROM unnest($1::smallint[], $2::bigint[]) AS r(kind, id)
              JOIN ledger.transaction AS t ON t.reference_kind = r.kind AND t.reference_id = r.id
             GROUP BY t.reference_kind, t.reference_id
            """,
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = rounds.Select(r => r.Kind).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds.Select(r => r.Id).ToArray() });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            ends[new RoundRef(reader.GetInt16(0), reader.GetInt64(1))] = reader.GetFieldValue<DateTimeOffset>(2);
        }

        return ends;
    }

    /// <summary>What each round moved on <paramref name="account"/>, all of it: its net, and what went out of the account in it.</summary>
    private static async Task<Dictionary<RoundRef, (long Net, long Out)>> MovedAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, AccountId account, List<RoundRef> rounds, CancellationToken cancellationToken)
    {
        var moved = new Dictionary<RoundRef, (long, long)>();
        await using var command = new NpgsqlCommand(
            """
            SELECT t.reference_kind, t.reference_id, sum(e.amount)::bigint, coalesce(sum(-e.amount) FILTER (WHERE e.amount < 0), 0)::bigint
              FROM unnest($2::smallint[], $3::bigint[]) AS r(kind, id)
              JOIN ledger.transaction AS t ON t.reference_kind = r.kind AND t.reference_id = r.id
              JOIN ledger.entry AS e ON e.transaction_id = t.id AND e.account_id = $1
             GROUP BY t.reference_kind, t.reference_id
            """,
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = account.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = rounds.Select(r => r.Kind).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds.Select(r => r.Id).ToArray() });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            moved[new RoundRef(reader.GetInt16(0), reader.GetInt64(1))] = (reader.GetInt64(2), reader.GetInt64(3));
        }

        return moved;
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

        foreach (var round in await HistoryRounds.ReadAsync(connection, transaction, playerId, rounds, liveRules, withVoided: false, cancellationToken)
            .ConfigureAwait(false))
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

    /// <summary>A round the window shows: the newest movement of it on the account the window reads (the main one, or the table stack).</summary>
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
        or LedgerReferenceKind.Cc30SlotSession
        or LedgerReferenceKind.BanCaSession
        or LedgerReferenceKind.LiveRound
        or LedgerReferenceKind.JackpotPop
        // The generation-B families (the lead, 2026-12-18, C2a Q-B: one set for every reader — the golden board and the big-win mail
        // count them too, once their switches are on). Lô Đề's kind is every version's (302, 303, 2303).
        or LedgerReferenceKind.BatMonRound
        or LedgerReferenceKind.TamHoaRound
        or LedgerReferenceKind.HacHongRound
        or LedgerReferenceKind.RussianRouletteRound
        or LedgerReferenceKind.LongTuRound
        or LedgerReferenceKind.LoDeDraw
        or LedgerReferenceKind.KenoTwentyOfEightyRound
        or LedgerReferenceKind.NumberGameRound
        // A Plinko spin: one transaction holds its bet, its balls, its wheel, its mini games and its jackpot (docs/cong/go88/HOP-DONG-PLINKO.md
        // §9), so the spin's own row says what was staked - its SpinStake, as a slot spin's does.
        or LedgerReferenceKind.PlinkoSpin
        or LedgerReferenceKind.DaoVangSession
        // A table-stack card round (2005, 2007, 6) moves the seats' table stacks, never a main account (V050): only a read of the
        // player's table stack meets it — the all-games history's (C2a Q-A).
        or LedgerReferenceKind.TableStackRound;
}
