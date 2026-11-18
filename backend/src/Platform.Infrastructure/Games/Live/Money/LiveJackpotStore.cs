using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>Why a Sunwin pop on one of our rounds paid what it paid (<c>game.live_jackpot_pop.reason</c>, V389).</summary>
public enum LiveJackpotReason : short
{
    /// <summary>Shared among those on the popped gates by stake, the players' shares paid by the house.</summary>
    Shared = 0,

    /// <summary>Our round is voided: every stake went back, nobody stands on the gates (the owner's Q-J5).</summary>
    RoundVoided = 1,

    /// <summary>The jackpot Sunwin's round opened with (1955), or the one its result came with (1956), is not known: nothing on a guess.</summary>
    NoAmount = 2,

    /// <summary>1955's amount and 1956's disagree: nothing on an amount upstream itself contradicts.</summary>
    AmountsDisagree = 3,

    /// <summary>What the virtual table showed of its guests at close is not known: their shares could not be reckoned (Q-J6).</summary>
    GuestsUnknown = 4,

    /// <summary>Nobody, player or guest, staked on the popped gates.</summary>
    Nobody = 5,

    /// <summary>Our round's escrow does not hold its stakes: its settlement's brake holds, and no pop is paid on stakes it does not back.</summary>
    EscrowShort = 6,
}

/// <summary>A Sunwin pop on one of our rounds as decided (<c>game.live_jackpot_pop</c>).</summary>
public sealed record LiveJackpotPop(
    int GameId,
    long SessionId,
    long RoundId,
    IReadOnlyList<short> Gates,
    string ResultRaw,
    string JackpotRaw,
    long? Jackpot,
    long Staked,
    long Paid,
    LiveJackpotReason Reason,
    DateTimeOffset DecidedAt,
    IReadOnlyList<LiveJackpotShare> Shares);

/// <summary>One share of a pop: a player's (<paramref name="Wallet"/>, paid in coins) or a guest's (shown only), its stake on the popped gates, what it came to.</summary>
public sealed record LiveJackpotShare(bool Wallet, long PersonId, string Name, long Stake, long Won);

/// <summary>
/// Sunwin's jackpot shared on our tables (docs/THIET-KE-LIVE.md §5.14, live-core-4; the owner's answers of 2026-11-13). When the game's
/// rules (<see cref="ILiveJackpotRules"/>) say the Dealer's result and its jackpot result pop on some of our gates, the WHOLE amount
/// Sunwin's round opened with (1955, Q-J3) is shared among those staked on those gates — our players and the guests the virtual table showed
/// at close — by stake, the shares adding up to the amount exactly (<see cref="JackpotShares.Split"/>, Q-J4). The players' shares are paid by
/// the house: ONE ledger transfer HouseCapital → each player's main account, referenced <see cref="LedgerReferenceKind.LiveJackpotPop"/> by
/// our round and keyed <see cref="KeyOf"/>, written with the pop and its shares in the SAME transaction (F1: the house pays what is due,
/// no cap — so the fund is never short, and there is no "pay pro rata" branch). The round's driver decides it BEFORE the round's settlement,
/// and settles only once it is decided; a voided round is decided too (Q-J5: it pays nothing).
/// <para>
/// Brakes — the pop is recorded, nothing is paid, the reason kept (CLAUDE.md rule 16): the round voided, the amount at open or at result
/// unknown, the two disagreeing, the guests not known (Q-J6), nobody on the gates, our round's escrow not holding its stakes. A round whose
/// jackpot result is missing or unreadable is not known to have popped: nothing is recorded (the reconciliation names a settled round
/// whose rules say it popped).
/// </para>
/// </summary>
/// <remarks>
/// The error contract is <see cref="PostgresLedger.PostWithinLockedAsync"/>'s: an outcome not known throws, and the driver decides the
/// round again next turn — the same inputs (all frozen once our round is closed and the Dealer's result is in) make the same pop under the
/// same key: it is applied once.
/// </remarks>
public sealed class LiveJackpotStore(NpgsqlDataSource dataSource, PostgresLedger ledger, ILiveRulesCatalog catalog)
{
    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The games whose Dealer's table has a jackpot we share: Sunwin's Tài Xỉu Live 305 and Xóc Đĩa Live 306, and the C5 jackpot tables
    /// Baccarat 324, Tài Xỉu JP 327 and Xóc Đĩa JP 329 (the owner, 2026-11-17). This drives the pop recorder, the lobby jackpot icons and
    /// the reconciliation (which further takes only the ones whose rules are in the catalog). The paying driver is wired per game, not from
    /// this set: only a game here whose rules are jackpot rules gets a jackpot store — all five since the C5 jackpot's step B (V434 widened the
    /// pop and guest checks of V389 to 324/327, V435 to 329).
    /// </summary>
    public static IReadOnlySet<short> Games { get; } = new HashSet<short> { 305, 306, 324, 327, 329 };

    /// <summary>The key of a pop's transfer: one per round of ours, for ever.</summary>
    public static string KeyOf(long roundId) => $"live:jackpot:{roundId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The most times a decision is made again when its round moved between its read and its transaction.</summary>
    private const int MostAttempts = 3;

    // The games this store has marked started (StartAsync): asked once per game, then never again.
    private readonly ConcurrentDictionary<int, bool> _started = new();

    /// <summary>
    /// Decides round <paramref name="roundId"/>'s pop, once, under <paramref name="lease"/> (the game's driver's): the pop as decided (now or
    /// before), or null when the round did not pop — not a jackpot game, no Dealer result, no or no readable jackpot result, no popped gate.
    /// Either way the guests kept at its close are let go. A round still open (or unknown, or another game's) is not decided. The decision
    /// is read, then taken again UNDER the round's lock in its own transaction (CLAUDE.md rule 11): the round fenced by the lease and its
    /// status (rule 18), its inputs read again and compared — a round that moved meanwhile (a freeze, a lease handed over) is decided anew.
    /// </summary>
    public async Task<LiveJackpotPop?> DecideAsync(LiveLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await StartAsync(lease.GameId, cancellationToken).ConfigureAwait(false);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await DecideOnceAsync(lease, roundId, cancellationToken).ConfigureAwait(false);
            }
            catch (DecideAgainException) when (attempt < MostAttempts)
            {
                // The round moved between the read and the transaction: decided again on what is there now.
            }
        }
    }

    /// <summary>
    /// Marks, before this store's first decision of the game, that the game's pops are decided from now on (<c>game.live_jackpot_start</c>,
    /// V434): set once, from 'not yet' ('infinity', a game just turned on) to the database's instant; a game already started, or with no row,
    /// is left as it is. The rounds of ours settled before it were settled by a host that decided no pop for the game, and the reconciliation
    /// does not hold them to its rules. Before a decision, so every round it decides is settled after it. It throws as any read: the round is
    /// then decided next turn.
    /// </summary>
    private async Task StartAsync(int gameId, CancellationToken cancellationToken)
    {
        if (_started.ContainsKey(gameId))
        {
            return;
        }

        await using (var command = dataSource.CreateCommand(
            "UPDATE game.live_jackpot_start SET since = clock_timestamp() WHERE game_id = $1 AND since = 'infinity'::timestamptz",
            QuickStatement))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = checked((short)gameId) });
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        _started.TryAdd(gameId, true);
    }

    private async Task<LiveJackpotPop?> DecideOnceAsync(LiveLease lease, long roundId, CancellationToken cancellationToken)
    {
        if (await ReadRoundAsync(roundId, cancellationToken).ConfigureAwait(false) is not { } round
            || round.Status is LiveBetRoundStatus.Open
            || round.GameId != lease.GameId)
        {
            return null;
        }

        if (round.Decided)
        {
            return await ReadPopAsync(round.GameId, round.SessionId, cancellationToken).ConfigureAwait(false);
        }

        // Decided before the settlement or the refund, never after: a round settled or voided undecided (before live-core-4, or voided by an
        // operator) is not paid late — its guests are let go.
        var gates = round.Status is LiveBetRoundStatus.Settled or LiveBetRoundStatus.Voided ? null : PoppedGates(round);
        if (gates is null)
        {
            await ForgetGuestsAsync(roundId, cancellationToken).ConfigureAwait(false);
            return null;
        }

        var inputs = await ReadInputsAsync(sql => dataSource.CreateCommand(sql, QuickStatement), roundId, gates, cancellationToken).ConfigureAwait(false);
        if (inputs.Status is not (LiveBetRoundStatus.Closed or LiveBetRoundStatus.Voiding))
        {
            throw new DecideAgainException();
        }

        // Where the pool is read (the C5 jackpot's step B): Sunwin fixes it at open and open must equal result; a C5 table's pool is the
        // progressive frozen at the result (jackpot_amount_at_result), its open meter ticking and not compared. The gates being known here
        // means the round's rules are jackpot rules, so the cast holds; the default pool source (Sunwin's) is the safe one if it ever did not.
        var poolSource = catalog.RulesOf((short)round.GameId) is ILiveJackpotRules jackpotRules
            ? jackpotRules.PoolSource
            : LiveJackpotPoolSource.OpenAmount;
        var pool = poolSource == LiveJackpotPoolSource.ResultAmount ? round.JackpotAtResult : round.Jackpot;
        var reason = inputs.Status is LiveBetRoundStatus.Voiding ? LiveJackpotReason.RoundVoided
            : inputs.Escrow != inputs.Positions ? LiveJackpotReason.EscrowShort
            : poolSource == LiveJackpotPoolSource.OpenAmount
                ? (round.Jackpot is not > 0 || round.JackpotAtResult is null ? LiveJackpotReason.NoAmount
                    : round.Jackpot != round.JackpotAtResult ? LiveJackpotReason.AmountsDisagree
                    : inputs.GuestsKnown is not true ? LiveJackpotReason.GuestsUnknown
                    : LiveJackpotReason.Shared)
                : (pool is not > 0 ? LiveJackpotReason.NoAmount
                    : inputs.GuestsKnown is not true ? LiveJackpotReason.GuestsUnknown
                    : LiveJackpotReason.Shared);
        IReadOnlyList<JackpotShare> shares = [];
        long staked = 0;
        if (reason == LiveJackpotReason.Shared)
        {
            var total = inputs.Stakes.Aggregate(Int128.Zero, (sum, stake) => sum + stake.Amount);
            if (total > MoneyLimits.MaxAbsoluteAmount)
            {
                // The guests' stakes beside the players' past what a client can count: what the table showed cannot be shared on.
                reason = LiveJackpotReason.GuestsUnknown;
            }
            else if (total == 0)
            {
                reason = LiveJackpotReason.Nobody;
            }
            else
            {
                staked = (long)total;
                shares = JackpotShares.Split(pool!.Value, inputs.Stakes);
            }
        }

        await WriteAsync(lease, new Decided(round, gates, staked, reason, shares, inputs, pool), cancellationToken).ConfigureAwait(false);
        return await ReadPopAsync(round.GameId, round.SessionId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A round's pop with its shares (players' first, then the largest), or null when it has none.</summary>
    public async Task<LiveJackpotPop?> ReadPopAsync(int gameId, long sessionId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {PopColumns}, s.wallet, s.person_id, s.name, s.stake, s.won
              FROM game.live_jackpot_pop AS p
              LEFT JOIN game.live_jackpot_share AS s ON s.game_id = p.game_id AND s.session_id = p.session_id
             WHERE p.game_id = $1 AND p.session_id = $2
             ORDER BY s.wallet DESC, s.won DESC, s.person_id
            """,
            QuickStatement);
        command.Parameters.Add(Integer(gameId));
        command.Parameters.Add(Bigint(sessionId));
        return (await ReadPopsAsync(command, cancellationToken).ConfigureAwait(false)).SingleOrDefault();
    }

    /// <summary>
    /// The pops of a game, newest first, a page of <paramref name="count"/> after skipping <paramref name="skip"/> (the clients' 1963: 5 a
    /// page), each with its first <paramref name="sharesEach"/> shares (largest first; the clients show 25), and how many pops the game has.
    /// </summary>
    public async Task<(IReadOnlyList<LiveJackpotPop> Pops, int Total)> ReadPopsAsync(
        int gameId, int skip, int count, int sharesEach, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(sharesEach, 0);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH page AS (SELECT p.game_id, p.session_id FROM game.live_jackpot_pop AS p WHERE p.game_id = $1
                           ORDER BY p.session_id DESC OFFSET $2 LIMIT $3)
            SELECT {PopColumns}, s.wallet, s.person_id, s.name, s.stake, s.won
              FROM page JOIN game.live_jackpot_pop AS p USING (game_id, session_id)
              LEFT JOIN LATERAL (SELECT x.* FROM game.live_jackpot_share AS x WHERE x.game_id = p.game_id AND x.session_id = p.session_id
                                  ORDER BY x.won DESC, x.wallet DESC, x.person_id LIMIT $4) AS s ON true
             ORDER BY p.session_id DESC, s.won DESC, s.wallet DESC, s.person_id
            """,
            QuickStatement);
        command.Parameters.Add(Integer(gameId));
        command.Parameters.Add(Integer(skip));
        command.Parameters.Add(Integer(count));
        command.Parameters.Add(Integer(sharesEach));
        var pops = await ReadPopsAsync(command, cancellationToken).ConfigureAwait(false);
        await using var total = dataSource.CreateCommand("SELECT count(*) FROM game.live_jackpot_pop WHERE game_id = $1", QuickStatement);
        total.Parameters.Add(Integer(gameId));
        return (pops, Convert.ToInt32(await total.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture));
    }

    /// <summary>The most Sunwin pops a page reads, and the most shares of ours read with each.</summary>
    public const int MostSunwinPopsPerPage = 100;

    /// <summary>
    /// Sunwin's own pops on <paramref name="gameId"/> (305, 306; live-core-7: the clients' jackpot history, 1963) — every one the feed saw,
    /// whether our table had a round on it or anyone bet there (<see cref="LiveSunwinPopRecorder"/>) — newest first by the Dealer's number, a
    /// page of <paramref name="count"/> (1 … <see cref="MostSunwinPopsPerPage"/>) after skipping <paramref name="skip"/>, each with what OUR
    /// table shared on it, if it had a round there (<see cref="LiveSunwinPop.Ours"/>: its first <paramref name="sharesEach"/> shares, largest
    /// first, as <see cref="ReadPopsAsync(int, int, int, int, CancellationToken)"/>), and how many pops the game has in all.
    /// </summary>
    public async Task<LiveSunwinPops> ReadSunwinPopsAsync(int gameId, int skip, int count, int sharesEach, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, MostSunwinPopsPerPage);
        ArgumentOutOfRangeException.ThrowIfNegative(sharesEach);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sharesEach, MostSunwinPopsPerPage);

        var page = new List<(long SessionId, DateTimeOffset PoppedAt, DateTimeOffset? OpensAt, long? Jackpot, string Result, string Raw, short[] Gates)>(count);
        await using (var command = dataSource.CreateCommand(
            """
            SELECT s.session_id, s.popped_at, s.opens_at, s.jackpot, s.result_raw, s.jackpot_raw, s.gates
              FROM game.live_sunwin_pop AS s
             WHERE s.game_id = $1
             ORDER BY s.session_id DESC
             OFFSET $2 LIMIT $3
            """,
            QuickStatement))
        {
            command.Parameters.Add(Integer(gameId));
            command.Parameters.Add(Integer(skip));
            command.Parameters.Add(Integer(count));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                page.Add((
                    reader.GetInt64(0),
                    reader.GetFieldValue<DateTimeOffset>(1),
                    reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2),
                    reader.IsDBNull(3) ? null : reader.GetInt64(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetFieldValue<short[]>(6)));
            }
        }

        Dictionary<long, LiveJackpotPop> ours = [];
        if (page.Count > 0)
        {
            await using var command = dataSource.CreateCommand(
                $"""
                SELECT {PopColumns}, s.wallet, s.person_id, s.name, s.stake, s.won
                  FROM game.live_jackpot_pop AS p
                  LEFT JOIN LATERAL (SELECT x.* FROM game.live_jackpot_share AS x WHERE x.game_id = p.game_id AND x.session_id = p.session_id
                                      ORDER BY x.won DESC, x.wallet DESC, x.person_id LIMIT $3) AS s ON true
                 WHERE p.game_id = $1 AND p.session_id = ANY ($2)
                 ORDER BY p.session_id DESC, s.won DESC, s.wallet DESC, s.person_id
                """,
                QuickStatement);
            command.Parameters.Add(Integer(gameId));
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = page.Select(p => p.SessionId).ToArray() });
            command.Parameters.Add(Integer(sharesEach));
            ours = (await ReadPopsAsync(command, cancellationToken).ConfigureAwait(false)).ToDictionary(p => p.SessionId);
        }

        await using var total = dataSource.CreateCommand("SELECT count(*) FROM game.live_sunwin_pop WHERE game_id = $1", QuickStatement);
        total.Parameters.Add(Integer(gameId));
        var all = Convert.ToInt32(await total.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        return new LiveSunwinPops(
            all,
            [.. page.Select(p => new LiveSunwinPop(gameId, p.SessionId, p.PoppedAt, p.OpensAt, p.Jackpot, p.Result, p.Raw, p.Gates, ours.GetValueOrDefault(p.SessionId)))]);
    }

    /// <summary>The gates the round popped on, by the game's rules; null when it did not pop or cannot be known to have.</summary>
    private List<short>? PoppedGates(RoundRead round) =>
        round.ResultRaw is null || round.JackpotRaw is null ? null : GatesOf(catalog, (short)round.GameId, round.ResultRaw, round.JackpotRaw, round.SunwinPopped);

    /// <summary>
    /// The gates a Dealer round of <paramref name="gameId"/> popped Sunwin's jackpot on: ONLY when Sunwin itself says the round popped
    /// (<paramref name="sunwinPopped"/>: the feed's <c>is_jackpot</c>, written once with the result — live-core-8), and then on the gates the
    /// game's own rules name (<see cref="ILiveJackpotRules.PoppedGates"/>), distinct, in order. Null when Sunwin did not say so (not popped, or
    /// not known: its 1956 missed — closed on failure), the game has no jackpot rules, or the rules cannot read the round (they throw, name
    /// no gate, or a gate the game does not have). The rules say WHICH gates, never WHETHER: on 13/11 Xóc Đĩa's rules took four alike slot
    /// faces for a pop whatever the result, and Sunwin popped only when that face's gate won (prod rounds 2586621 and 2586636). The one
    /// reading the shares (here), the pops' record (<see cref="LiveSunwinPopRecorder"/>) and the reconciliation go by.
    /// </summary>
    internal static List<short>? GatesOf(ILiveRulesCatalog catalog, short gameId, string resultRaw, string jackpotRaw, bool sunwinPopped)
    {
        if (!sunwinPopped || catalog.RulesOf(gameId) is not { } rules || rules is not ILiveJackpotRules jackpot)
        {
            return null;
        }

        IReadOnlyList<short>? gates;
        try
        {
            gates = jackpot.PoppedGates(resultRaw, jackpotRaw);
        }
#pragma warning disable CA1031 // Rules that throw are rules that cannot read the round: nothing is recorded (the reconciliation names it).
        catch (Exception unread) when (unread is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return null;
        }

        if (gates is not { Count: > 0 })
        {
            return null;
        }

        // A gate the game does not have is no gate of ours: the rules are wrong, nothing is shared on them.
        var distinct = gates.Distinct().Order().ToList();
        return distinct.All(gate => rules.Gates.Contains(gate)) && distinct.Count <= 16 ? distinct : null;
    }

    private async Task<RoundRead?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT r.game_id, r.session_id, r.status, l.result_raw, l.jackpot_raw, l.jackpot_amount, l.jackpot_amount_at_result,
                   g.known, EXISTS (SELECT 1 FROM game.live_jackpot_pop AS p WHERE p.round_id = r.id), l.is_jackpot
              FROM game.live_bet_round AS r
              JOIN game.live_round AS l ON l.game_id = r.game_id AND l.session_id = r.session_id
              LEFT JOIN game.live_guest_close AS g ON g.round_id = r.id
             WHERE r.id = $1
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new RoundRead(
            roundId,
            reader.GetInt16(0),
            reader.GetInt64(1),
            (LiveBetRoundStatus)reader.GetInt16(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetInt64(5),
            reader.IsDBNull(6) ? null : reader.GetInt64(6),
            reader.IsDBNull(7) ? null : reader.GetBoolean(7),
            reader.GetBoolean(8),
            reader.GetBoolean(9));
    }

    /// <summary>
    /// What a decision rests on that can still move once the Dealer's round is final: our round's status, whether its guests are known,
    /// its escrow beside its positions (the settlement's own brake), and everyone's stake on the popped gates — each player's bets on them
    /// added up (one share however many gates), each guest's as shown. A guest is numbered apart from the players
    /// (<see cref="GuestNumber"/>): the split keys on one id, and a guest's id is the lane's, not a player's.
    /// </summary>
    private static async Task<RoundInputs> ReadInputsAsync(
        Func<string, NpgsqlCommand> create, long roundId, IReadOnlyList<short> gates, CancellationToken cancellationToken)
    {
        LiveBetRoundStatus status;
        bool? known;
        long escrow;
        long positions;
        await using (var round = create(
            $"""
            SELECT r.status, g.known,
                   coalesce((SELECT a.balance FROM ledger.account AS a WHERE a.kind = {(short)AccountKind.LiveRoundEscrow} AND a.owner_id = r.id), 0),
                   coalesce((SELECT sum(p.stake) FROM game.live_bet_player AS p WHERE p.round_id = r.id), 0)::bigint
              FROM game.live_bet_round AS r
              LEFT JOIN game.live_guest_close AS g ON g.round_id = r.id
             WHERE r.id = $1
            """))
        {
            round.Parameters.Add(Bigint(roundId));
            await using var reader = await round.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new DecideAgainException();
            }

            status = (LiveBetRoundStatus)reader.GetInt16(0);
            known = reader.IsDBNull(1) ? null : reader.GetBoolean(1);
            escrow = reader.GetInt64(2);
            positions = reader.GetInt64(3);
        }

        var stakes = new List<JackpotStake>();
        await using (var command = create(
            """
            SELECT true, b.player_id, p.display_name, sum(b.amount)::bigint
              FROM game.live_bet AS b JOIN identity.player AS p ON p.id = b.player_id
             WHERE b.round_id = $1 AND b.gate = ANY ($2)
             GROUP BY b.player_id, p.display_name
            UNION ALL
            SELECT false, g.guest_id, min(g.name), sum(g.amount)::bigint
              FROM game.live_guest_stake AS g
             WHERE g.round_id = $1 AND g.gate = ANY ($2)
             GROUP BY g.guest_id
            """))
        {
            command.Parameters.Add(Bigint(roundId));
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = gates.ToArray() });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var wallet = reader.GetBoolean(0);
                var id = reader.GetInt64(1);
                stakes.Add(new JackpotStake(wallet ? id : GuestNumber(id), reader.GetString(2), reader.GetInt64(3), wallet));
            }
        }

        stakes.Sort((a, b) => a.PlayerId.CompareTo(b.PlayerId));
        return new RoundInputs(status, known, escrow, positions, stakes);
    }

    /// <summary>
    /// Writes the pop, its shares and lets the guests go — in the pop's ledger transaction when a player is paid, in a plain one otherwise.
    /// Either way the transaction first fences the round (<see cref="FenceAsync"/>) and reads its inputs again under that lock: a round that
    /// moved since the decision was read is decided again (<see cref="DecideAgainException"/>); a pop already written elsewhere rolls this
    /// one back.
    /// </summary>
    private async Task WriteAsync(LiveLease lease, Decided pop, CancellationToken cancellationToken)
    {
        var paid = pop.Shares.Where(share => share.Wallet && share.Won > 0).ToList();
        if (paid.Count == 0)
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            NpgsqlCommand Create(string sql) => new(sql, connection, transaction);
            await FenceAsync(Create, lease, pop, paidAny: false, cancellationToken).ConfigureAwait(false);
            await WritePopAsync(Create, pop, 0, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        var players = paid.Select(share => share.PlayerId).ToList();
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, players, cancellationToken).ConfigureAwait(false);
        var missing = players.Where(player => !mains.ContainsKey(player)).ToList();
        if (missing.Count > 0)
        {
            // A player without a main account is a broken invariant (sign-up opens it), never a share skipped (CLAUDE.md rule 20).
            throw new InvalidOperationException($"Live round {pop.Round.Id}'s jackpot pop: players without a main account: {string.Join(", ", missing)}.");
        }

        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var total = paid.Sum(share => share.Won);
        try
        {
            await ledger.PostWithinLockedAsync(
                IdempotencyKey.From(KeyOf(pop.Round.Id)),
                TransactionKind.Transfer,
                new LedgerReference(LedgerReferenceKind.LiveJackpotPop, pop.Round.Id),
                Intent(pop),
                [house, .. paid.Select(share => mains[share.PlayerId])],
                async (context, _, ct) =>
                {
                    // The accounts are locked (ascending); then the round, as a settlement locks them.
                    await FenceAsync(context.CreateCommand, lease, pop, paidAny: true, ct).ConfigureAwait(false);

                    // Decided on another host meanwhile: its pop stands, this transaction pays nothing — the key already makes a second
                    // payment under the same inputs impossible; this holds even if they ever differed.
                    if (!await WritePopAsync(context.CreateCommand, pop, total, ct).ConfigureAwait(false))
                    {
                        throw new DecidedElsewhereException();
                    }

                    return [new Posting(house, -total), .. paid.Select(share => new Posting(mains[share.PlayerId], share.Won))];
                },
                cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DecidedElsewhereException)
        {
            // Rolled back, nothing moved: the pop written elsewhere is the round's.
        }
    }

    /// <summary>
    /// Takes the round in the decision's transaction (rules 11, 18): ONE conditional update — the round still in the status the decision
    /// read, its pop not paid yet, the lease still held — that marks it paid when players are (no freeze voids it then: V389), and locks
    /// it either way. Then its inputs are read again under that lock and must be what the decision was made on.
    /// </summary>
    private static async Task FenceAsync(Func<string, NpgsqlCommand> create, LiveLease lease, Decided pop, bool paidAny, CancellationToken cancellationToken)
    {
        await using (var fence = create(
            $"""
            UPDATE game.live_bet_round AS r
               SET jackpot_paid = $5
             WHERE r.id = $4 AND r.game_id = $3 AND r.status = $6 AND NOT r.jackpot_paid
               AND {LiveBetStore.HeldBy("$1", "$2", "$3")}
            """))
        {
            LiveBetStore.AddLease(fence, lease);
            fence.Parameters.Add(Bigint(pop.Round.Id));
            fence.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = paidAny });
            fence.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)pop.Inputs.Status });
            if (await fence.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new DecideAgainException();
            }
        }

        if (!(await ReadInputsAsync(create, pop.Round.Id, pop.Gates, cancellationToken).ConfigureAwait(false)).SameAs(pop.Inputs))
        {
            throw new DecideAgainException();
        }
    }

    /// <summary>The round moved between the decision's read and its transaction: rolled back, decided again.</summary>
    private sealed class DecideAgainException : Exception;

    /// <summary>The round's pop was written by another decision: the transaction that found it rolls back.</summary>
    private sealed class DecidedElsewhereException : Exception;

    /// <summary>
    /// The pop, its shares, and the round's guests let go: one statement, in the caller's transaction. Returns whether THIS wrote the pop
    /// (false: a pop of the round was there already, nothing of its shares is written).
    /// </summary>
    private static async Task<bool> WritePopAsync(Func<string, NpgsqlCommand> create, Decided pop, long paid, CancellationToken cancellationToken)
    {
        var round = pop.Round;
        await using var command = create(
            """
            WITH pop AS (
                INSERT INTO game.live_jackpot_pop (game_id, session_id, round_id, gates, result_raw, jackpot_raw, jackpot, staked, paid, reason)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)
                ON CONFLICT (game_id, session_id) DO NOTHING
                RETURNING game_id, session_id),
            shares AS (
                INSERT INTO game.live_jackpot_share (game_id, session_id, wallet, person_id, name, stake, won)
                SELECT pop.game_id, pop.session_id, s.wallet, s.person_id, s.name, s.stake, s.won
                  FROM pop, unnest($11::boolean[], $12::bigint[], $13::text[], $14::bigint[], $15::bigint[]) AS s (wallet, person_id, name, stake, won)
                RETURNING 1),
            guests AS (DELETE FROM game.live_guest_close WHERE round_id = $3 RETURNING 1)
            SELECT (SELECT count(*) FROM pop), (SELECT count(*) FROM shares), (SELECT count(*) FROM guests)
            """);
        command.Parameters.Add(Integer(round.GameId));
        command.Parameters.Add(Bigint(round.SessionId));
        command.Parameters.Add(Bigint(round.Id));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = pop.Gates.ToArray() });
        command.Parameters.Add(Text(round.ResultRaw!));
        command.Parameters.Add(Text(round.JackpotRaw!));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = pop.Pool is > 0 ? pop.Pool.Value : DBNull.Value });
        command.Parameters.Add(Bigint(pop.Staked));
        command.Parameters.Add(Bigint(paid));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)pop.Reason });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Boolean, Value = pop.Shares.Select(s => s.Wallet).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = pop.Shares.Select(s => s.Wallet ? s.PlayerId : GuestNumber(s.PlayerId)).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = pop.Shares.Select(s => s.DisplayName).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = pop.Shares.Select(s => s.Stake).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = pop.Shares.Select(s => s.Won).ToArray() });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) && reader.GetInt64(0) == 1;
    }

    /// <summary>
    /// A guest's number in the split, and back (its own inverse): above every player's id (all below 2^53), so a tie between a player and
    /// a guest for the floors' leftover coin goes to the player — a coin left to a guest is a coin nobody is paid.
    /// </summary>
    private static long GuestNumber(long id) => long.MaxValue - id;

    /// <summary>Lets go of the guests kept at a round's close: nothing to share on them.</summary>
    private async Task ForgetGuestsAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("DELETE FROM game.live_guest_close WHERE round_id = $1", QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Everything the pop's transaction writes, stated: the same inputs, the same intent; anything else under its key is refused.</summary>
    private static string Intent(Decided pop)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"live-jackpot|{pop.Round.GameId}|{pop.Round.SessionId}|{pop.Round.Id}|{string.Join(',', pop.Gates)}|");
        text.Append(CultureInfo.InvariantCulture, $"{pop.Pool}|{pop.Staked}|{(short)pop.Reason}");
        foreach (var share in pop.Shares.OrderBy(s => s.Wallet).ThenBy(s => s.PlayerId))
        {
            text.Append(CultureInfo.InvariantCulture, $"|{share.Wallet}:{share.PlayerId}:{share.Stake}:{share.Won}");
        }

        return text.ToString();
    }

    private const string PopColumns =
        "p.game_id, p.session_id, p.round_id, p.gates, p.result_raw, p.jackpot_raw, p.jackpot, p.staked, p.paid, p.reason, p.decided_at";

    private static async Task<IReadOnlyList<LiveJackpotPop>> ReadPopsAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var pops = new List<LiveJackpotPop>();
        var shares = new List<LiveJackpotShare>();
        LiveJackpotPop? current = null;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var gameId = reader.GetInt32(0);
            var sessionId = reader.GetInt64(1);
            if (current is null || current.GameId != gameId || current.SessionId != sessionId)
            {
                if (current is not null)
                {
                    pops.Add(current with { Shares = [.. shares] });
                }

                shares.Clear();
                current = new LiveJackpotPop(
                    gameId,
                    sessionId,
                    reader.GetInt64(2),
                    [.. reader.GetFieldValue<short[]>(3)],
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.IsDBNull(6) ? null : reader.GetInt64(6),
                    reader.GetInt64(7),
                    reader.GetInt64(8),
                    (LiveJackpotReason)reader.GetInt16(9),
                    reader.GetFieldValue<DateTimeOffset>(10),
                    []);
            }

            if (!reader.IsDBNull(11))
            {
                shares.Add(new LiveJackpotShare(reader.GetBoolean(11), reader.GetInt64(12), reader.GetString(13), reader.GetInt64(14), reader.GetInt64(15)));
            }
        }

        if (current is not null)
        {
            pops.Add(current with { Shares = [.. shares] });
        }

        return pops;
    }

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    /// <summary>What the decision read of a round of ours that no longer moves — its Dealer round, its jackpot — and whether a pop is written.</summary>
    private sealed record RoundRead(
        long Id,
        int GameId,
        long SessionId,
        LiveBetRoundStatus Status,
        string? ResultRaw,
        string? JackpotRaw,
        long? Jackpot,
        long? JackpotAtResult,
        bool? GuestsKnown,
        bool Decided,
        bool SunwinPopped);

    private sealed record Decided(
        RoundRead Round, IReadOnlyList<short> Gates, long Staked, LiveJackpotReason Reason, IReadOnlyList<JackpotShare> Shares, RoundInputs Inputs,
        // The amount shared and recorded as the pop's jackpot: the round opened with (Sunwin) or the one at its result (a C5 table). For
        // Sunwin it equals Round.Jackpot, so its pops and their idempotency are unchanged.
        long? Pool);

    /// <summary>What a decision rests on that a transaction reads again (<see cref="ReadInputsAsync"/>); stakes ordered by id.</summary>
    private sealed record RoundInputs(LiveBetRoundStatus Status, bool? GuestsKnown, long Escrow, long Positions, IReadOnlyList<JackpotStake> Stakes)
    {
        public bool SameAs(RoundInputs other) =>
            Status == other.Status && GuestsKnown == other.GuestsKnown && Escrow == other.Escrow && Positions == other.Positions
            && Stakes.SequenceEqual(other.Stakes);
    }
}
