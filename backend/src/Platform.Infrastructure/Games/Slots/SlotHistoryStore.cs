using Games.Slots;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Slots;

/// <summary>A spin in the history popup (MiniPokerBetHistoryView.ts:83-104, KimCuongBetHistoryView.ts:97-127, TT/ASBetHistoryView.ts:84-117).</summary>
/// <param name="Paid">Everything the spin paid, as its 1302's <c>mX</c>: its lines, its bonus round, its pop.</param>
/// <param name="TotalBet">What left the wallet: nothing for a free spin (docs/THIET-KE-SLOT-LON.md §8.3).</param>
public sealed record SlotPlayedSpin(long SpinId, long Stake, long Paid, DateTimeOffset At, IReadOnlyList<short> Symbols, long TotalBet, int NumLines, IReadOnlyList<short> PaidLines);

/// <summary>A spin in the ranking (MiniPokerBetRankView.ts:71-91): <see cref="Description"/> always text, for the client calls toString() on it.</summary>
public sealed record SlotRankedSpin(long Stake, string DisplayName, long Paid, string Description, DateTimeOffset At);

/// <summary>A real pop as the generation-B jackpot history shows it (T074/ItemLshMiniPoker.ts:25-40, T074/ItemLshKimCuong.ts:17-40).</summary>
/// <param name="SpinId">The spin that popped: its 1302's <c>sid</c>.</param>
/// <param name="Symbols">As the spin laid them: a machine's <c>HistorySymbols</c> turns them into what its client draws.</param>
public sealed record SlotPopLine(long SpinId, long Stake, string DisplayName, long JackpotWon, IReadOnlyList<short> Symbols, DateTimeOffset At);

/// <summary>
/// A spin of a generation-B big slot as its history popup shows it (docs/cong/go88/HOP-DONG-SLOT-LON.md §3.12): the spin's columns as
/// stored. Nothing is stored line by line: the dialect reads the lines again with the machine (THIET-KE-SLOT-LON.md §5, answer 3).
/// </summary>
/// <param name="TotalBet">What left the wallet: nothing for a free spin.</param>
/// <param name="Lines">The lines played.</param>
/// <param name="PaidLines">The lines that paid, the pop's among them, in the machine's order.</param>
/// <param name="Won">What the lines paid, the pop's line apart (game.slot_spin.won).</param>
/// <param name="FreeSpinsWon">The free spins the spin awarded.</param>
public sealed record SlotBigPlayedSpin(
    long SpinId,
    long Stake,
    DateTimeOffset At,
    IReadOnlyList<short> Symbols,
    long TotalBet,
    IReadOnlyList<short> Lines,
    IReadOnlyList<short> PaidLines,
    long Won,
    long BonusWon,
    long JackpotWon,
    bool FreeSpin,
    int FreeSpinsWon)
{
    /// <summary>Everything the spin paid, as its 1302's <c>mX</c>: its lines, its bonus round, its pop.</summary>
    public long Paid => checked(Won + BonusWon + JackpotWon);
}

/// <summary>
/// A real pop of a generation-B big slot as its jackpot history shows it (docs/cong/go88/HOP-DONG-SLOT-LON.md §3.12). A pop whose spin
/// P7b took (game.slot_pop_kept, V509) kept neither the lines played nor whether it was a free spin: both are null.
/// </summary>
public sealed record SlotBigPopLine(
    long SpinId, long Stake, string DisplayName, long JackpotWon, IReadOnlyList<short> Symbols, DateTimeOffset At, IReadOnlyList<short>? Lines, bool? FreeSpin);

/// <summary>A player's net winnings of a game over a business day: what its spins paid, less what left its wallet; always above 0.</summary>
public sealed record SlotDayWinner(long PlayerId, string DisplayName, long Net);

/// <summary>
/// What the slots' popups read: a player's own spins, a game's biggest wins (docs/HOP-DONG-MINI-SLOT.md §3), and a big slot's
/// pops (docs/HOP-DONG-SLOT-LON.md §9) — the last two with the game's virtual board among them while it is on
/// (<paramref name="virtualBoards"/>, docs/THIET-KE-SLOT-LON.md §19, VH1, VT1); none given, the real spins alone.
/// </summary>
public sealed class SlotHistoryStore(NpgsqlDataSource dataSource, SlotVirtualBoards? virtualBoards = null)
{
    /// <summary>How far the ranking goes: ten of the client's pages (Q9).</summary>
    public const int RankingDepth = 60;

    private static readonly TimeSpan Statement = TimeSpan.FromSeconds(5);

    /// <summary>A player's spins of a game, newest first, and how many it has.</summary>
    public async Task<(IReadOnlyList<SlotPlayedSpin> Items, long Count)> ReadHistoryAsync(long playerId, short gameId, int limit, int skip, CancellationToken cancellationToken)
    {
        long count;
        await using (var counted = dataSource.CreateCommand("SELECT count(*) FROM game.slot_spin AS s WHERE s.player_id = $1 AND s.game_id = $2", Statement))
        {
            counted.Parameters.Add(Bigint(playerId));
            counted.Parameters.Add(Smallint(gameId));
            count = (long)(await counted.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var items = new List<SlotPlayedSpin>(limit);
        await using var command = dataSource.CreateCommand(
            """
            SELECT s.id, s.stake, s.won + s.bonus_won + s.jackpot_won, s.created_at, s.symbols,
                   CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END, cardinality(s.lines), s.paid_lines
              FROM game.slot_spin AS s
             WHERE s.player_id = $1 AND s.game_id = $2
             ORDER BY s.id DESC
             LIMIT $3 OFFSET $4
            """,
            Statement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(limit));
        command.Parameters.Add(Integer(skip));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new SlotPlayedSpin(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetInt64(2),
                reader.GetFieldValue<DateTimeOffset>(3),
                reader.GetFieldValue<short[]>(4),
                reader.GetInt64(5),
                reader.GetInt32(6),
                reader.GetFieldValue<short[]>(7)));
        }

        return (items, count);
    }

    /// <summary>
    /// A game's biggest wins to <see cref="RankingDepth"/> places, ties by the newer: its real spins (<see cref="ReadRealTopAsync"/>)
    /// and, while its virtual board is on, the board's pops and big wins ranked among them (§19, VT1).
    /// </summary>
    public async Task<(IReadOnlyList<SlotRankedSpin> Items, long Count)> ReadTopAsync(short gameId, int limit, int skip, CancellationToken cancellationToken)
    {
        var invented = virtualBoards is null ? [] : await virtualBoards.WinsAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (invented.Count == 0)
        {
            return await ReadRealTopAsync(gameId, limit, skip, cancellationToken).ConfigureAwait(false);
        }

        var (real, _) = await ReadRealTopAsync(gameId, RankingDepth, 0, cancellationToken).ConfigureAwait(false);
        var ranked = real.Concat(invented.Select(Ranked)).OrderByDescending(spin => spin.Paid).ThenByDescending(spin => spin.At).Take(RankingDepth).ToList();
        return ([.. ranked.Skip(skip).Take(limit)], ranked.Count);
    }

    /// <summary>
    /// A game's pops, newest first (TT/ASJackpotHistoryView.ts:70-98): its real ones (<see cref="ReadRealPopsAsync"/>) and, while its
    /// virtual board is on, the board's among them (§19, VH1).
    /// </summary>
    public async Task<(IReadOnlyList<SlotRankedSpin> Items, long Count)> ReadPopsAsync(short gameId, int limit, int skip, CancellationToken cancellationToken)
    {
        var invented = virtualBoards is null ? [] : await virtualBoards.PopsAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (invented.Count == 0)
        {
            return await ReadRealPopsAsync(gameId, limit, skip, cancellationToken).ConfigureAwait(false);
        }

        // Every real pop up to the page's end, newest first: pops are rare, and an index holds them alone (V220).
        var (real, count) = await ReadRealPopsAsync(gameId, checked(skip + limit), 0, cancellationToken).ConfigureAwait(false);
        var merged = real.Concat(invented.Select(Ranked)).OrderByDescending(spin => spin.At).ToList();
        return ([.. merged.Skip(skip).Take(limit)], count + invented.Count);
    }

    /// <summary>
    /// The pops the generation-B jackpot history shows, newest first: the real ones (<see cref="ReadPopLinesAsync"/>) and, while the game's
    /// virtual board is on, the board's among them, each with its symbols and the number it is shown under.
    /// </summary>
    public async Task<(IReadOnlyList<SlotPopLine> Items, long Count)> ReadShownPopLinesAsync(short gameId, int limit, int skip, CancellationToken cancellationToken)
    {
        var invented = virtualBoards is null ? [] : await virtualBoards.PopsAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (invented.Count == 0)
        {
            return await ReadPopLinesAsync(gameId, limit, skip, cancellationToken).ConfigureAwait(false);
        }

        var (real, count) = await ReadPopLinesAsync(gameId, checked(skip + limit), 0, cancellationToken).ConfigureAwait(false);
        var merged = real.Concat(invented.Select(pop => new SlotPopLine(pop.SessionId, pop.Stake, pop.Name, pop.Paid, pop.Symbols, pop.At))).OrderByDescending(pop => pop.At);
        return ([.. merged.Skip(skip).Take(limit)], count + invented.Count);
    }

    /// <summary>
    /// <see cref="ReadShownPopLinesAsync"/> for a big slot (<see cref="ReadBigPopLinesAsync"/>): a virtual pop says neither the lines played nor
    /// a free spin, as a pop P7b kept.
    /// </summary>
    public async Task<(IReadOnlyList<SlotBigPopLine> Items, long Count)> ReadShownBigPopLinesAsync(short gameId, int limit, int skip, CancellationToken cancellationToken)
    {
        var invented = virtualBoards is null ? [] : await virtualBoards.PopsAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (invented.Count == 0)
        {
            return await ReadBigPopLinesAsync(gameId, limit, skip, cancellationToken).ConfigureAwait(false);
        }

        var (real, count) = await ReadBigPopLinesAsync(gameId, checked(skip + limit), 0, cancellationToken).ConfigureAwait(false);
        var merged = real.Concat(invented.Select(pop => new SlotBigPopLine(pop.SessionId, pop.Stake, pop.Name, pop.Paid, pop.Symbols, pop.At, null, null))).OrderByDescending(pop => pop.At);
        return ([.. merged.Skip(skip).Take(limit)], count + invented.Count);
    }

    private static SlotRankedSpin Ranked(VirtualWin win) => new(win.Stake, win.Name, win.Paid, win.Description, win.At);

    /// <summary>
    /// A game's biggest wins, real spins alone (Q9), to <see cref="RankingDepth"/> places; ties by the newer. A mini slot ranks its
    /// lines and its pop; a version with a bonus round ranks the whole spin, the round with it, and names the round (TC9).
    /// </summary>
    private async Task<(IReadOnlyList<SlotRankedSpin> Items, long Count)> ReadRealTopAsync(short gameId, int limit, int skip, CancellationToken cancellationToken)
    {
        var machine = SlotMachines.Of(gameId) ?? throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not a slot.");

        // Spelled as each index is, so the planner finds it: ix_slot_spin_top (V170) or ix_slot_spin_top_whole (V223).
        var amount = machine.Bonus is null ? "s.won + s.jackpot_won" : "s.won + s.bonus_won + s.jackpot_won";
        long count;
        await using (var counted = dataSource.CreateCommand(
            $"SELECT count(*) FROM (SELECT 1 FROM game.slot_spin AS s WHERE s.game_id = $1 AND {amount} > 0 LIMIT {RankingDepth}) AS top",
            Statement))
        {
            counted.Parameters.Add(Smallint(gameId));
            count = (long)(await counted.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var items = new List<SlotRankedSpin>(limit);
        var room = Math.Max(0, Math.Min(limit, RankingDepth - skip));
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT s.stake, p.display_name, {amount}, s.symbols, s.jackpot_won > 0, s.created_at, s.bonus_multiplier IS NOT NULL
              FROM game.slot_spin AS s
              JOIN identity.player AS p ON p.id = s.player_id
             WHERE s.game_id = $1 AND {amount} > 0
             ORDER BY {amount} DESC, s.id DESC
             LIMIT $2 OFFSET $3
            """,
            Statement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(room));
        command.Parameters.Add(Integer(skip));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new SlotRankedSpin(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetInt64(2),
                machine.Describe(reader.GetFieldValue<short[]>(3), reader.GetBoolean(4), reader.GetBoolean(6)),
                reader.GetFieldValue<DateTimeOffset>(5)));
        }

        return (items, count);
    }

    /// <summary>A game's real pops, newest first, the kind in words (<see cref="ReadPopLinesAsync"/>).</summary>
    private async Task<(IReadOnlyList<SlotRankedSpin> Items, long Count)> ReadRealPopsAsync(short gameId, int limit, int skip, CancellationToken cancellationToken)
    {
        var machine = SlotMachines.Of(gameId) ?? throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "Not a slot.");
        var (pops, count) = await ReadPopLinesAsync(gameId, limit, skip, cancellationToken).ConfigureAwait(false);
        return ([.. pops.Select(pop => new SlotRankedSpin(pop.Stake, pop.DisplayName, pop.JackpotWon, machine.Describe(pop.Symbols, jackpot: true), pop.At))], count);
    }

    /// <summary>
    /// A game's real pops, newest first: the spin, who, at what stake, the pool it took, its symbols. Every pop is counted - they are
    /// rare, and an index holds them alone (V220). The spins P7b took left their pops in game.slot_pop_kept (V509): each statement
    /// reads both as one, so a pop the compaction moves between them is counted and shown exactly once. Read by the lobby's popup
    /// (<see cref="ReadPopsAsync"/>) and the generation-B jackpot history, which shows the spin and its symbols.
    /// </summary>
    public async Task<(IReadOnlyList<SlotPopLine> Items, long Count)> ReadPopLinesAsync(short gameId, int limit, int skip, CancellationToken cancellationToken)
    {
        long count;
        await using (var counted = dataSource.CreateCommand(
            """
            SELECT (SELECT count(*) FROM game.slot_spin AS s WHERE s.game_id = $1 AND s.jackpot_won > 0)
                 + (SELECT count(*) FROM game.slot_pop_kept AS k WHERE k.game_id = $1)
            """,
            Statement))
        {
            counted.Parameters.Add(Smallint(gameId));
            count = (long)(await counted.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var items = new List<SlotPopLine>(limit);
        await using var command = dataSource.CreateCommand(
            """
            SELECT pop.id, pop.stake, p.display_name, pop.jackpot_won, pop.symbols, pop.created_at
              FROM (SELECT s.id, s.player_id, s.stake, s.jackpot_won, s.symbols, s.created_at
                      FROM game.slot_spin AS s
                     WHERE s.game_id = $1 AND s.jackpot_won > 0
                    UNION ALL
                    SELECT k.spin_id, k.player_id, k.stake, k.jackpot_won, k.symbols, k.created_at
                      FROM game.slot_pop_kept AS k
                     WHERE k.game_id = $1) AS pop
              JOIN identity.player AS p ON p.id = pop.player_id
             ORDER BY pop.id DESC
             LIMIT $2 OFFSET $3
            """,
            Statement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(limit));
        command.Parameters.Add(Integer(skip));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new SlotPopLine(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetInt64(3),
                reader.GetFieldValue<short[]>(4),
                reader.GetFieldValue<DateTimeOffset>(5)));
        }

        return (items, count);
    }

    /// <summary>
    /// A player's spins of a generation-B big slot, newest first, and how many it has: <see cref="ReadHistoryAsync"/>'s rows with what
    /// the big slot's history shows besides (docs/cong/go88/HOP-DONG-SLOT-LON.md §3.12): the lines played and paid, the money apart, the
    /// free spins.
    /// </summary>
    public async Task<(IReadOnlyList<SlotBigPlayedSpin> Items, long Count)> ReadBigHistoryAsync(
        long playerId, short gameId, int limit, int skip, CancellationToken cancellationToken)
    {
        long count;
        await using (var counted = dataSource.CreateCommand("SELECT count(*) FROM game.slot_spin AS s WHERE s.player_id = $1 AND s.game_id = $2", Statement))
        {
            counted.Parameters.Add(Bigint(playerId));
            counted.Parameters.Add(Smallint(gameId));
            count = (long)(await counted.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var items = new List<SlotBigPlayedSpin>(limit);
        await using var command = dataSource.CreateCommand(
            """
            SELECT s.id, s.stake, s.created_at, s.symbols, CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END,
                   s.lines, s.paid_lines, s.won, s.bonus_won, s.jackpot_won, s.free_spin, s.free_spins_won
              FROM game.slot_spin AS s
             WHERE s.player_id = $1 AND s.game_id = $2
             ORDER BY s.id DESC
             LIMIT $3 OFFSET $4
            """,
            Statement);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(limit));
        command.Parameters.Add(Integer(skip));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new SlotBigPlayedSpin(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetFieldValue<DateTimeOffset>(2),
                reader.GetFieldValue<short[]>(3),
                reader.GetInt64(4),
                reader.GetFieldValue<short[]>(5),
                reader.GetFieldValue<short[]>(6),
                reader.GetInt64(7),
                reader.GetInt64(8),
                reader.GetInt64(9),
                reader.GetBoolean(10),
                reader.GetInt16(11)));
        }

        return (items, count);
    }

    /// <summary>
    /// A generation-B big slot's real pops, newest first: <see cref="ReadPopLinesAsync"/>'s rows with the lines played and whether the
    /// spin was free, where the spin is still there; a pop P7b kept (game.slot_pop_kept, V509) has neither. Every pop is counted, as there.
    /// </summary>
    public async Task<(IReadOnlyList<SlotBigPopLine> Items, long Count)> ReadBigPopLinesAsync(short gameId, int limit, int skip, CancellationToken cancellationToken)
    {
        long count;
        await using (var counted = dataSource.CreateCommand(
            """
            SELECT (SELECT count(*) FROM game.slot_spin AS s WHERE s.game_id = $1 AND s.jackpot_won > 0)
                 + (SELECT count(*) FROM game.slot_pop_kept AS k WHERE k.game_id = $1)
            """,
            Statement))
        {
            counted.Parameters.Add(Smallint(gameId));
            count = (long)(await counted.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var items = new List<SlotBigPopLine>(limit);
        await using var command = dataSource.CreateCommand(
            """
            SELECT pop.id, pop.stake, p.display_name, pop.jackpot_won, pop.symbols, pop.created_at, pop.lines, pop.free_spin
              FROM (SELECT s.id, s.player_id, s.stake, s.jackpot_won, s.symbols, s.created_at, s.lines, s.free_spin
                      FROM game.slot_spin AS s
                     WHERE s.game_id = $1 AND s.jackpot_won > 0
                    UNION ALL
                    SELECT k.spin_id, k.player_id, k.stake, k.jackpot_won, k.symbols, k.created_at, NULL::smallint[], NULL::boolean
                      FROM game.slot_pop_kept AS k
                     WHERE k.game_id = $1) AS pop
              JOIN identity.player AS p ON p.id = pop.player_id
             ORDER BY pop.id DESC
             LIMIT $2 OFFSET $3
            """,
            Statement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(limit));
        command.Parameters.Add(Integer(skip));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new SlotBigPopLine(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetInt64(3),
                reader.GetFieldValue<short[]>(4),
                reader.GetFieldValue<DateTimeOffset>(5),
                reader.IsDBNull(6) ? null : reader.GetFieldValue<short[]>(6),
                reader.IsDBNull(7) ? null : reader.GetBoolean(7)));
        }

        return (items, count);
    }

    /// <summary>
    /// A game's winners of [<paramref name="from"/>, <paramref name="until"/>) - the bounds of a business day, as the caller has them from
    /// BusinessCalendar (CLAUDE.md rule 14) -, the most first, ties by the lower player id: each player's net of the spins it made in it
    /// (everything a spin paid, less what left the wallet: nothing for a free spin), above 0 only. The spins of the range are found
    /// through ix_slot_spin_created (V171); a player's spins of other games are never counted.
    /// </summary>
    public async Task<IReadOnlyList<SlotDayWinner>> ReadDayWinnersAsync(short gameId, DateTimeOffset from, DateTimeOffset until, int limit, CancellationToken cancellationToken)
    {
        var winners = new List<SlotDayWinner>(limit);
        await using var command = dataSource.CreateCommand(
            """
            SELECT w.player_id, p.display_name, w.net
              FROM (SELECT s.player_id,
                           sum(s.won + s.bonus_won + s.jackpot_won - CASE WHEN s.free_spin THEN 0 ELSE s.total_bet END)::bigint AS net
                      FROM game.slot_spin AS s
                     WHERE s.game_id = $1 AND s.created_at >= $2 AND s.created_at < $3
                     GROUP BY s.player_id) AS w
              JOIN identity.player AS p ON p.id = w.player_id
             WHERE w.net > 0
             ORDER BY w.net DESC, w.player_id
             LIMIT $4
            """,
            Statement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Timestamp(from));
        command.Parameters.Add(Timestamp(until));
        command.Parameters.Add(Integer(limit));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new SlotDayWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };
}
