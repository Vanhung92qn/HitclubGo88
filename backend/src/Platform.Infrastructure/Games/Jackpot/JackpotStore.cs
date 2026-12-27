using System.Globalization;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;

namespace Platform.Infrastructure.Games.Jackpot;

/// <summary>
/// The games' jackpots in the database (V031; docs/THIET-KE-HU.md model A — LAB ONLY): a number beside a game, never money
/// itself. The worker's command asks a pop of a game's open round, through the game's family, which locks that round
/// (<see cref="AskWithinAsync"/>); the round's close adds the round to the pool and decides the ask in the close's own
/// transaction (<see cref="CloseRoundWithinAsync"/>, from the family's store); the narrators read what came of it. Version 2
/// (2026-11-05): a pop is shared by everyone on its gate, the virtual table's names and the real players alike, and the real
/// players' shares are the one money of a jackpot — the house pays them through the ledger before the round's settlement
/// (<see cref="PayWalletSharesAsync"/>). Built from server-39's Tứ Linh draft, one core for every game.
/// </summary>
public sealed class JackpotStore(NpgsqlDataSource dataSource)
{
    /// <summary>The names a pop's history shows: the clients' detail has 25 rows.</summary>
    public const int WinnersShown = 25;

    /// <summary>The client counts in JavaScript numbers: the pool never grows past 2^53 − 1 (V031's CHECK).</summary>
    public const long MostAmount = 9_007_199_254_740_991;

    private const string PoolColumns = "game_id, amount, seed, contribution_bps, cap, last_round_id, updated_at";

    private const string PopColumns =
        "p.id, p.game_id, p.round_id, p.gn, p.gate, p.asked_at, p.asked_by, p.note, p.status, p.decided_at, p.reason, p.amount, p.results";

    public async Task<JackpotPool?> ReadPoolAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"SELECT {PoolColumns} FROM game.jackpot_pool WHERE game_id = $1");
        command.Parameters.Add(Smallint(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadPool(reader) : null;
    }

    /// <summary>The pools of <paramref name="gameIds"/> that have one, by game: what a lobby or a Dual socket shows.</summary>
    public async Task<IReadOnlyList<JackpotPool>> ReadPoolsAsync(IReadOnlyCollection<short> gameIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gameIds);
        if (gameIds.Count == 0)
        {
            return [];
        }

        await using var command = dataSource.CreateCommand($"SELECT {PoolColumns} FROM game.jackpot_pool WHERE game_id = ANY ($1) ORDER BY game_id");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = gameIds.ToArray() });
        var pools = new List<JackpotPool>(gameIds.Count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pools.Add(ReadPool(reader));
        }

        return pools;
    }

    /// <summary>
    /// An operator asks round <paramref name="roundId"/> (#<paramref name="gn"/>) — the game's round open now, which the
    /// family's transaction holds FOR SHARE as a bet batch holds it, so the round's close waits for this ask and then reads it —
    /// to pop the jackpot on <paramref name="gate"/>. Written CANCELLED at once — no effect, the reason told — when an account
    /// with a wallet already bet in the round (<paramref name="anyWallet"/>; the owner, 2026-10-18: "đang có người thật").
    /// Refused, nothing written, when the round already has an ask that stands, or the game has no jackpot. Otherwise written
    /// ASKED: the round's close decides. The caller commits.
    /// </summary>
    public static Task<JackpotAsked> AskWithinAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        short gameId,
        long roundId,
        long gn,
        int gate,
        string by,
        string? note,
        bool anyWallet,
        CancellationToken cancellationToken) =>
        AskWithinAsync(connection, transaction, gameId, roundId, gn, gate, by, note, anyWallet ? Reasons.WalletsAtAsk(gn) : null, cancellationToken);

    /// <summary>
    /// <see cref="AskWithinAsync(NpgsqlConnection, NpgsqlTransaction, short, long, long, int, string, string?, bool, CancellationToken)"/>
    /// for a family that says itself why the round cannot pop (Rồng Hổ: a wallet on the asked gate, a result set for the round):
    /// a <paramref name="refusal"/> writes the ask CANCELLED at once, with it as the reason.
    /// </summary>
    public static async Task<JackpotAsked> AskWithinAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        short gameId,
        long roundId,
        long gn,
        int gate,
        string by,
        string? note,
        string? refusal,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentOutOfRangeException.ThrowIfNegative(gate);
        ArgumentException.ThrowIfNullOrWhiteSpace(by);
        await using (var pool = new NpgsqlCommand("SELECT 1 FROM game.jackpot_pool WHERE game_id = $1", connection, transaction))
        {
            pool.Parameters.Add(Smallint(gameId));
            if (await pool.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null)
            {
                return new JackpotAsked(null, $"Game {Number(gameId)} không có hũ.");
            }
        }

        if (refusal is not null)
        {
            var cancelled = await InsertAsync(connection, transaction, gameId, roundId, gn, gate, by, note, JackpotPopStatus.Cancelled, refusal, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"The jackpot ask of game {gameId} for round {roundId} was not written.");
            return new JackpotAsked(cancelled, refusal);
        }

        if (await InsertAsync(connection, transaction, gameId, roundId, gn, gate, by, note, JackpotPopStatus.Asked, null, cancellationToken).ConfigureAwait(false) is { } asked)
        {
            return new JackpotAsked(asked, null);
        }

        var standing = await ReadStandingAsync(connection, transaction, gameId, roundId, cancellationToken).ConfigureAwait(false);
        return new JackpotAsked(null, $"Ván #{Number(gn)} đã có lệnh nổ #{Number(standing?.Id ?? 0)} — mỗi ván một lệnh.");
    }

    public async Task<JackpotPop?> ReadPopAsync(long popId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"SELECT {PopColumns} FROM game.jackpot_pop AS p WHERE p.id = $1");
        command.Parameters.Add(Bigint(popId));
        return await ReadOneAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The round's popped ask, if it popped: what its narrators tell after the round's payment.</summary>
    public async Task<JackpotPop?> ReadPoppedAsync(short gameId, long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT {PopColumns} FROM game.jackpot_pop AS p WHERE p.game_id = $1 AND p.round_id = $2 AND p.status = {(short)JackpotPopStatus.Popped}");
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(roundId));
        return await ReadOneAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Who a popped ask was shared to, the largest share first (ties: the lower id), at most <paramref name="most"/>.</summary>
    public async Task<IReadOnlyList<JackpotShare>> ReadSharesAsync(long popId, int most, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(most);
        await using var command = dataSource.CreateCommand(
            "SELECT s.player_id, s.display_name, s.stake, s.won, s.wallet FROM game.jackpot_share AS s WHERE s.pop_id = $1 ORDER BY s.won DESC, s.player_id LIMIT $2");
        command.Parameters.Add(Bigint(popId));
        command.Parameters.Add(Integer(most));
        var shares = new List<JackpotShare>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            shares.Add(new JackpotShare(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetBoolean(4)));
        }

        return shares;
    }

    /// <summary>
    /// A page of the game's pops, newest first, each with its <see cref="WinnersShown"/> largest shares, and how many pops
    /// there are: the history the clients page through.
    /// </summary>
    public Task<(IReadOnlyList<(JackpotPop Pop, IReadOnlyList<JackpotShare> Winners)> Items, long Count)> ReadHistoryAsync(
        short gameId, int limit, int skip, CancellationToken cancellationToken) =>
        ReadHistoryAsync(gameId, limit, skip, WinnersShown, cancellationToken);

    /// <summary>
    /// A page of the game's pops, newest first, each with its <paramref name="winnersEach"/> largest shares, and how many pops
    /// there are.
    /// </summary>
    public async Task<(IReadOnlyList<(JackpotPop Pop, IReadOnlyList<JackpotShare> Winners)> Items, long Count)> ReadHistoryAsync(
        short gameId, int limit, int skip, int winnersEach, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(winnersEach);
        var pops = new List<JackpotPop>(limit);
        long count;
        await using (var counting = dataSource.CreateCommand(
            $"SELECT count(*) FROM game.jackpot_pop AS c WHERE c.game_id = $1 AND c.status = {(short)JackpotPopStatus.Popped}"))
        {
            counting.Parameters.Add(Smallint(gameId));
            count = (long)(await counting.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? 0L);
        }

        await using (var command = dataSource.CreateCommand(
            $"""
            SELECT {PopColumns}
              FROM game.jackpot_pop AS p
             WHERE p.game_id = $1 AND p.status = {(short)JackpotPopStatus.Popped}
             ORDER BY p.id DESC
             LIMIT $2 OFFSET $3
            """))
        {
            command.Parameters.Add(Smallint(gameId));
            command.Parameters.Add(Integer(limit));
            command.Parameters.Add(Integer(skip));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                pops.Add(ReadPop(reader));
            }
        }

        if (pops.Count == 0)
        {
            return ([], count);
        }

        var winners = pops.ToDictionary(pop => pop.Id, _ => new List<JackpotShare>());
        await using (var command = dataSource.CreateCommand(
            """
            SELECT ranked.pop_id, ranked.player_id, ranked.display_name, ranked.stake, ranked.won, ranked.wallet
              FROM (SELECT s.*, row_number() OVER (PARTITION BY s.pop_id ORDER BY s.won DESC, s.player_id) AS place
                      FROM game.jackpot_share AS s
                     WHERE s.pop_id = ANY ($1)) AS ranked
             WHERE ranked.place <= $2
             ORDER BY ranked.pop_id, ranked.place
            """))
        {
            command.Parameters.Add(Bigints(pops.Select(pop => pop.Id)));
            command.Parameters.Add(Integer(winnersEach));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                winners[reader.GetInt64(0)].Add(new JackpotShare(reader.GetInt64(1), reader.GetString(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetBoolean(5)));
            }
        }

        return ([.. pops.Select(pop => (pop, (IReadOnlyList<JackpotShare>)winners[pop.Id]))], count);
    }

    /// <summary>
    /// The names that took the most of a game's pops decided in [<paramref name="from"/>, <paramref name="until"/>) - the bounds of a
    /// business day or week, as the caller has them from BusinessCalendar (CLAUDE.md rule 14) -, the most first, ties by the lower id: each
    /// name's shares summed, above 0 only. Every share the history lists (<see cref="ReadHistoryAsync"/>): a real player's and a name of the
    /// virtual table's alike. The end-to-end harness's accounts (identity.player.is_test_account) are left out, as from Tài Xỉu's ranking
    /// (TaiXiuRankingStore). The pops are found through ix_jackpot_pop_popped (V031): a game pops a handful of times a day.
    /// </summary>
    public async Task<IReadOnlyList<JackpotWinner>> ReadTopWinnersAsync(
        short gameId, DateTimeOffset from, DateTimeOffset until, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        var winners = new List<JackpotWinner>(limit);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT s.player_id, (array_agg(s.display_name ORDER BY s.pop_id DESC))[1], sum(s.won)::bigint AS won
              FROM game.jackpot_pop AS p
              JOIN game.jackpot_share AS s ON s.pop_id = p.id
             WHERE p.game_id = $1 AND p.status = {(short)JackpotPopStatus.Popped} AND p.decided_at >= $2 AND p.decided_at < $3
               AND NOT EXISTS (SELECT FROM identity.player AS t WHERE t.id = s.player_id AND t.is_test_account)
             GROUP BY s.player_id
            HAVING sum(s.won) > 0
             ORDER BY won DESC, s.player_id
             LIMIT $4
            """);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Timestamp(from));
        command.Parameters.Add(Timestamp(until));
        command.Parameters.Add(Integer(limit));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            winners.Add(new JackpotWinner(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return winners;
    }

    /// <summary>The game's newest asks, whatever came of them, newest first: what the worker's status shows an operator.</summary>
    public async Task<IReadOnlyList<JackpotPop>> ReadAsksAsync(short gameId, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        await using var command = dataSource.CreateCommand(
            $"SELECT {PopColumns} FROM game.jackpot_pop AS p WHERE p.game_id = $1 ORDER BY p.id DESC LIMIT $2");
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(count));
        var asks = new List<JackpotPop>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            asks.Add(ReadPop(reader));
        }

        return asks;
    }

    /// <summary>
    /// Round <paramref name="roundId"/> (#<paramref name="gn"/>) of game <paramref name="gameId"/> closes, in the transaction
    /// that closes it — after the family's lock on the round waited for every bet batch and ask holding it FOR SHARE, so its
    /// positions (<paramref name="walletStake"/>, <paramref name="anyWallet"/>, read after that lock) and its ask are all
    /// there. The round adds to the pool once: its stakes — the wallets' positions and what the virtual table showed — times
    /// the pool's rate, up to its cap. Its ask, if any, is decided: CANCELLED when any account with a wallet bet in the round
    /// (the strict gate, docs/THIET-KE-HU.md §4), or when nobody of the virtual table was shown betting the gate; otherwise
    /// POPPED — the pool, the round's part in it, shared to the names on the gate (<see cref="JackpotShares"/>), the round's
    /// result as the game lays it for the gate (<paramref name="resultsOf"/>) recorded, and the pool back to its seed. An ask
    /// an earlier round's close left undecided is cancelled. No ledger, no wallet, no bet. The decided ask, or null when the
    /// round had none (or the game has no jackpot, or the round is in already); the caller lays the result and commits.
    /// </summary>
    public static Task<JackpotPop?> CloseRoundWithinAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        short gameId,
        long roundId,
        long gn,
        long walletStake,
        bool anyWallet,
        JackpotClose jackpot,
        Func<int, IReadOnlyList<int>> resultsOf,
        CancellationToken cancellationToken) =>
        CloseRoundWithinAsync(connection, transaction, gameId, roundId, gn, walletStake, anyWallet, forced: false, jackpot, resultsOf, cancellationToken);

    /// <summary>
    /// <see cref="CloseRoundWithinAsync(NpgsqlConnection, NpgsqlTransaction, short, long, long, long, bool, JackpotClose, Func{int, IReadOnlyList{int}}, CancellationToken)"/>
    /// for a game whose levers may force a round's result with nobody betting (Rồng Hổ's set result): a <paramref name="forced"/>
    /// round cancels its ask as a wallet bet does, with its own reason (<see cref="Reasons.ForcedAtClose"/>).
    /// </summary>
    public static Task<JackpotPop?> CloseRoundWithinAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        short gameId,
        long roundId,
        long gn,
        long walletStake,
        bool anyWallet,
        bool forced,
        JackpotClose jackpot,
        Func<int, IReadOnlyList<int>> resultsOf,
        CancellationToken cancellationToken) =>
        CloseRoundWithinAsync(
            connection, transaction, gameId, roundId, gn, walletStake, NoWallets, _ => anyWallet, Reasons.WalletsAtClose, forced, jackpot, resultsOf, byRule: null, askGate: null, cancellationToken);

    /// <summary>
    /// <see cref="CloseRoundWithinAsync(NpgsqlConnection, NpgsqlTransaction, short, long, long, long, bool, bool, JackpotClose, Func{int, IReadOnlyList{int}}, CancellationToken)"/>
    /// for a game whose ask a wallet cancels only on its own gate (Rồng Hổ, the owner 2026-10-29: "không nổ hũ khi có người thật
    /// đặt cược cửa đó"): <paramref name="walletGates"/> are the gates a wallet bet in the round; an ask on any other gate pops
    /// over the wallets' bets — the round's result, laid for the gate, settles them as any result does.
    /// </summary>
    public static Task<JackpotPop?> CloseRoundWithinAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        short gameId,
        long roundId,
        long gn,
        long walletStake,
        IReadOnlySet<int> walletGates,
        bool forced,
        JackpotClose jackpot,
        Func<int, IReadOnlyList<int>> resultsOf,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(walletGates);
        return CloseRoundWithinAsync(
            connection, transaction, gameId, roundId, gn, walletStake, NoWallets, walletGates.Contains, Reasons.WalletOnGateAtClose, forced, jackpot, resultsOf, byRule: null, askGate: null, cancellationToken);
    }

    /// <summary>
    /// The close of version 2 (docs/THIET-KE-HU.md §4–§5, the owner 2026-11-05): no wallet stops a pop. The ask pops over every
    /// bet of the round and is shared to everyone on its gate by one rule — the names the virtual table showed there
    /// (<paramref name="jackpot"/>) and the accounts with a wallet that bet it (<paramref name="wallets"/>: by gate, each a
    /// <see cref="JackpotStake"/> marked <c>Wallet</c>, read after the family's lock) — a real player's share written as one,
    /// for <see cref="PayWalletSharesAsync"/> to pay at the round's settlement. Cancelled only when nobody stands on the gate, or
    /// when <paramref name="forced"/> (its own reason): the caller passes whether a result was set over what the pop lays — Tài Xỉu,
    /// Rồng Hổ, Aviator. One passes false whatever was set: Bầu Cua FourReels (2012) lays its pop on the four slot cells and keeps the
    /// dice an admin or auto-lose set, so its ask stands over a set result (the lead, L-B3 and L-B4; docs/cong/go88/HOP-DONG-BAU-CUA.md §9.2).
    /// The rest as the other closes.
    /// </summary>
    public static Task<JackpotPop?> CloseRoundWithinAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        short gameId,
        long roundId,
        long gn,
        long walletStake,
        IReadOnlyDictionary<int, IReadOnlyList<JackpotStake>> wallets,
        bool forced,
        JackpotClose jackpot,
        Func<int, IReadOnlyList<int>> resultsOf,
        CancellationToken cancellationToken) =>
        CloseRoundWithinAsync(connection, transaction, gameId, roundId, gn, walletStake, wallets, forced, jackpot, resultsOf, byRule: null, cancellationToken);

    /// <summary>
    /// <see cref="CloseRoundWithinAsync(NpgsqlConnection, NpgsqlTransaction, short, long, long, long, IReadOnlyDictionary{int, IReadOnlyList{JackpotStake}}, bool, JackpotClose, Func{int, IReadOnlyList{int}}, CancellationToken)"/>
    /// for a game whose round pops its jackpot by its own result too (Tài Xỉu 100, docs/THIET-KE-HU.md §13.8): <paramref name="byRule"/>,
    /// when the round's final result is the rule's, is the gate it pops and its result. The ask is decided first, as ever; when it
    /// did not pop — none, cancelled — and anyone stands on the rule's gate, the round pops there: one row of game.jackpot_pop born
    /// popped (<see cref="JackpotPopOrigin.Rule"/>), shared by the same rule to the same names and wallets, the pool back to its seed.
    /// An ask that popped the round leaves the rule nothing to do: one round, one pop (ux_jackpot_pop_round refuses a second one, and
    /// the whole jackpot step with it). Nobody on the rule's gate with anything there: no pop and no row. What is returned is the
    /// round's pop when it popped, otherwise the ask decided, or null.
    /// </summary>
    public static Task<JackpotPop?> CloseRoundWithinAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        short gameId,
        long roundId,
        long gn,
        long walletStake,
        IReadOnlyDictionary<int, IReadOnlyList<JackpotStake>> wallets,
        bool forced,
        JackpotClose jackpot,
        Func<int, IReadOnlyList<int>> resultsOf,
        JackpotByRule? byRule,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wallets);
        return CloseRoundWithinAsync(
            connection,
            transaction,
            gameId,
            roundId,
            gn,
            walletStake,
            gate => wallets.GetValueOrDefault(gate) ?? [],
            _ => false,
            Reasons.WalletsAtClose,
            forced,
            jackpot,
            resultsOf,
            byRule,
            askGate: null,
            cancellationToken);
    }

    /// <summary>
    /// <see cref="CloseRoundWithinAsync(NpgsqlConnection, NpgsqlTransaction, short, long, long, long, IReadOnlyDictionary{int, IReadOnlyList{JackpotStake}}, bool, JackpotClose, Func{int, IReadOnlyList{int}}, JackpotByRule?, CancellationToken)"/>
    /// for a game whose operator asks a pop without a gate — the round's own result names it (Xóc Đĩa 2009's Phoenix room: the gate of
    /// the bowl's figure, docs/cong/go88/HOP-DONG-XOC-DIA.md "Hũ Phụng"; the lead 2026-12-18): the ask was written on the game's sentinel
    /// gate, and the close decides it on <paramref name="askGate"/> — who stands there, what it lays — and, when it pops, writes
    /// <paramref name="askGate"/> in the same conditional UPDATE that takes the ask from asked to popped (CLAUDE.md rule 18). Cancelled,
    /// it keeps the gate it was asked on. The other closes' statements are not this one's: their asks pop on the gate they name.
    /// </summary>
    public static Task<JackpotPop?> CloseRoundWithinAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        short gameId,
        long roundId,
        long gn,
        long walletStake,
        IReadOnlyDictionary<int, IReadOnlyList<JackpotStake>> wallets,
        bool forced,
        JackpotClose jackpot,
        Func<int, IReadOnlyList<int>> resultsOf,
        JackpotByRule? byRule,
        int askGate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wallets);
        ArgumentOutOfRangeException.ThrowIfNegative(askGate);
        return CloseRoundWithinAsync(
            connection,
            transaction,
            gameId,
            roundId,
            gn,
            walletStake,
            gate => wallets.GetValueOrDefault(gate) ?? [],
            _ => false,
            Reasons.WalletsAtClose,
            forced,
            jackpot,
            resultsOf,
            byRule,
            askGate,
            cancellationToken);
    }

    // Version 1's closes: no wallet shares a pop.
    private static IReadOnlyList<JackpotStake> NoWallets(int gate) => [];

    // The close of all: walletsOn gives the wallets' stakes on a gate — they share a pop there beside the virtual table's
    // names (version 2; none in version 1) —, walletBlocks whether a wallet on a gate cancels an ask there (version 1's gates),
    // walletReason what the operator is told then, byRule the pop the round's own result makes when no ask popped it, askGate the
    // gate an ask is decided on when the round names it (null: the ask's own).
    private static async Task<JackpotPop?> CloseRoundWithinAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        short gameId,
        long roundId,
        long gn,
        long walletStake,
        Func<int, IReadOnlyList<JackpotStake>> walletsOn,
        Func<int, bool> walletBlocks,
        Func<long, string> walletReason,
        bool forced,
        JackpotClose jackpot,
        Func<int, IReadOnlyList<int>> resultsOf,
        JackpotByRule? byRule,
        int? askGate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(jackpot);
        ArgumentNullException.ThrowIfNull(resultsOf);
        ArgumentOutOfRangeException.ThrowIfNegative(walletStake);
        JackpotPool pool;
        await using (var read = new NpgsqlCommand($"SELECT {PoolColumns} FROM game.jackpot_pool WHERE game_id = $1 FOR UPDATE", connection, transaction))
        {
            read.Parameters.Add(Smallint(gameId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                // No jackpot for the game.
                return null;
            }

            pool = ReadPool(reader);
        }

        if (pool.LastRoundId >= roundId)
        {
            // The round is in already.
            return null;
        }

        var amount = Grown(pool, walletStake, jackpot.VirtualStake);

        await using (var orphans = new NpgsqlCommand(
            $"""
            UPDATE game.jackpot_pop
               SET status = {(short)JackpotPopStatus.Cancelled}, decided_at = clock_timestamp(),
                   reason = 'Ván #' || gn || ' không khoá cược theo lệ (hoàn tiền hoặc lỗi) — lệnh nổ bị huỷ.'
             WHERE game_id = $1 AND status = {(short)JackpotPopStatus.Asked} AND round_id < $2
            """,
            connection,
            transaction))
        {
            orphans.Parameters.Add(Smallint(gameId));
            orphans.Parameters.Add(Bigint(roundId));
            await orphans.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        JackpotPop? decided = null;
        if (await ReadAskedAsync(connection, transaction, gameId, roundId, cancellationToken).ConfigureAwait(false) is { } ask)
        {
            var gate = askGate ?? ask.Gate;
            var standing = StandingOn(gate, $"The jackpot ask {ask.Id}");
            var blocked = walletBlocks(gate);
            var shares = blocked || forced ? [] : JackpotShares.Split(amount, standing);
            if (shares.Count == 0)
            {
                // Nobody on the gate before forced: a gate-scoped game's auto-lose may strike a round whose ask could not pop for
                // want of names, and no result was set there (the review of 2026-10-29). A set result the round's own result pops by
                // says so: the ask did nothing, the round popped (the lead's review of 2026-12-17).
                var reason = blocked ? walletReason(gn)
                    : (standing.Count == 0 || !forced) ? Reasons.NobodyOnTheGate(gn)
                    : byRule is not null && ByRuleShares(byRule).Count > 0 ? Reasons.ForcedAtClosePoppedByRule(gn)
                    : Reasons.ForcedAtClose(gn);
                decided = await CancelAsync(connection, transaction, ask.Id, reason, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                decided = askGate is null
                    ? await PopAsync(connection, transaction, ask.Id, amount, resultsOf(ask.Gate), shares, cancellationToken).ConfigureAwait(false)
                    : await PopOnGateAsync(connection, transaction, ask.Id, gate, amount, resultsOf(gate), shares, cancellationToken).ConfigureAwait(false);
                amount = pool.Seed;
            }
        }

        // The round's own result (docs/THIET-KE-HU.md §13.8): only when no ask popped it — one round, one pop.
        if (decided is not { Status: JackpotPopStatus.Popped } && byRule is not null)
        {
            var shares = ByRuleShares(byRule);
            if (shares.Count > 0)
            {
                decided = await PopByRuleAsync(connection, transaction, gameId, roundId, gn, byRule, amount, shares, cancellationToken).ConfigureAwait(false);
                amount = pool.Seed;
            }
        }

        await using var update = new NpgsqlCommand(
            "UPDATE game.jackpot_pool SET amount = $2, last_round_id = $3, updated_at = clock_timestamp() WHERE game_id = $1", connection, transaction);
        update.Parameters.Add(Smallint(gameId));
        update.Parameters.Add(Bigint(amount));
        update.Parameters.Add(Bigint(roundId));
        await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return decided;

        // What the round's own result shares: the pool as no ask popped it (read only then — an ask that pops leaves the rule nothing).
        IReadOnlyList<JackpotShare> ByRuleShares(JackpotByRule rule) =>
            JackpotShares.Split(amount, StandingOn(rule.Gate, $"The jackpot of round {roundId} by the game's rule"));

        // Everyone on a gate: the virtual table's names and the wallets, each marked as what it is.
        IReadOnlyList<JackpotStake> StandingOn(int gate, string what)
        {
            var names = jackpot.NamesByGate.GetValueOrDefault(gate) ?? [];
            var wallets = walletsOn(gate);
            if (names.Any(name => name.Wallet) || wallets.Any(stake => !stake.Wallet))
            {
                throw new InvalidOperationException($"{what}: a name of the virtual table was marked a wallet, or a wallet's stake was not marked one.");
            }

            return [.. names, .. wallets];
        }
    }

    /// <summary>
    /// The pool once a round of <paramref name="walletStake"/> + <paramref name="virtualStake"/> is in: its rate of them added,
    /// never past its cap — a cap below the amount stops the growth and takes nothing away — nor past 2^53 − 1. Pure.
    /// </summary>
    public static long Grown(JackpotPool pool, long walletStake, long virtualStake)
    {
        ArgumentNullException.ThrowIfNull(pool);
        var staked = (Int128)Math.Max(0, walletStake) + Math.Max(0, virtualStake);
        var added = (staked * pool.ContributionBasisPoints) / 10_000;
        var ceiling = Math.Min(pool.Cap ?? MostAmount, MostAmount);
        if (pool.Amount >= ceiling)
        {
            return pool.Amount;
        }

        return (long)Int128.Min((Int128)pool.Amount + added, ceiling);
    }

    private static async Task<JackpotPop?> InsertAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        short gameId,
        long roundId,
        long gn,
        int gate,
        string by,
        string? note,
        JackpotPopStatus status,
        string? reason,
        CancellationToken cancellationToken)
    {
        var decided = status == JackpotPopStatus.Asked ? "NULL" : "clock_timestamp()";
        await using var insert = new NpgsqlCommand(
            $"""
            INSERT INTO game.jackpot_pop AS p (game_id, round_id, gn, gate, asked_at, asked_by, note, status, decided_at, reason)
            VALUES ($1, $2, $3, $4, clock_timestamp(), $5, $6, $7, {decided}, $8)
            ON CONFLICT (game_id, round_id) WHERE status IN ({(short)JackpotPopStatus.Asked}, {(short)JackpotPopStatus.Popped}) DO NOTHING
            RETURNING {PopColumns}
            """,
            connection,
            transaction);
        insert.Parameters.Add(Smallint(gameId));
        insert.Parameters.Add(Bigint(roundId));
        insert.Parameters.Add(Bigint(gn));
        insert.Parameters.Add(Smallint((short)gate));
        insert.Parameters.Add(Text(by.Trim()));
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
        insert.Parameters.Add(Smallint((short)status));
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)reason ?? DBNull.Value });
        return await ReadOneAsync(insert, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<JackpotPop?> ReadStandingAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, long roundId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT {PopColumns} FROM game.jackpot_pop AS p
             WHERE p.game_id = $1 AND p.round_id = $2 AND p.status IN ({(short)JackpotPopStatus.Asked}, {(short)JackpotPopStatus.Popped})
            """,
            connection,
            transaction);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(roundId));
        return await ReadOneAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The ask of round <paramref name="roundId"/> not decided yet, locked, in the close's transaction — for a family whose levers
    /// give way to it (Rồng Hổ's auto-lose does not run over an ask that will pop) — or null.
    /// </summary>
    public static Task<JackpotPop?> ReadAskedWithinAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        return ReadAskedAsync(connection, transaction, gameId, roundId, cancellationToken);
    }

    private static async Task<JackpotPop?> ReadAskedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, long roundId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"SELECT {PopColumns} FROM game.jackpot_pop AS p WHERE p.game_id = $1 AND p.round_id = $2 AND p.status = {(short)JackpotPopStatus.Asked} FOR UPDATE",
            connection,
            transaction);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(roundId));
        return await ReadOneAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Every ask of the game still standing up to round <paramref name="roundId"/> cancelled for <paramref name="reason"/>, in the caller's
    /// transaction: for a table whose jackpot rests (docs/THIET-KE-HU.md §13.10). The one of <paramref name="roundId"/> itself, or null.
    /// </summary>
    public static async Task<JackpotPop?> CancelAsksWithinAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, long roundId, string reason, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        await using var command = new NpgsqlCommand(
            $"""
            UPDATE game.jackpot_pop AS p SET status = {(short)JackpotPopStatus.Cancelled}, decided_at = clock_timestamp(), reason = $3
             WHERE p.game_id = $1 AND p.round_id <= $2 AND p.status = {(short)JackpotPopStatus.Asked}
            RETURNING {PopColumns}
            """,
            connection,
            transaction);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Text(reason));
        JackpotPop? ofTheRound = null;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var pop = ReadPop(reader);
            ofTheRound = pop.RoundId == roundId ? pop : ofTheRound;
        }

        return ofTheRound;
    }

    private static async Task<JackpotPop> CancelAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long popId, string reason, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"""
            UPDATE game.jackpot_pop AS p SET status = {(short)JackpotPopStatus.Cancelled}, decided_at = clock_timestamp(), reason = $2
             WHERE p.id = $1 AND p.status = {(short)JackpotPopStatus.Asked}
            RETURNING {PopColumns}
            """,
            connection,
            transaction);
        command.Parameters.Add(Bigint(popId));
        command.Parameters.Add(Text(reason));
        return await ReadOneAsync(command, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"The jackpot ask {popId} was not cancelled.");
    }

    private static async Task<JackpotPop> PopAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long popId,
        long amount,
        IReadOnlyList<int> results,
        IReadOnlyList<JackpotShare> shares,
        CancellationToken cancellationToken)
    {
        var stored = StoredResults(results, shares, amount, $"The jackpot ask {popId}");
        JackpotPop popped;
        await using (var update = new NpgsqlCommand(
            $"""
            UPDATE game.jackpot_pop AS p SET status = {(short)JackpotPopStatus.Popped}, decided_at = clock_timestamp(), amount = $2, results = $3
             WHERE p.id = $1 AND p.status = {(short)JackpotPopStatus.Asked}
            RETURNING {PopColumns}
            """,
            connection,
            transaction))
        {
            update.Parameters.Add(Bigint(popId));
            update.Parameters.Add(Bigint(amount));
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = stored });
            popped = await ReadOneAsync(update, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"The jackpot ask {popId} was not popped.");
        }

        await InsertSharesAsync(connection, transaction, popId, shares, cancellationToken).ConfigureAwait(false);
        return popped;
    }

    // PopAsync for an ask the round names the gate of: the gate written in the one conditional UPDATE that pops it (asked → popped),
    // never in a statement of its own. A statement of its own, not PopAsync's with a gate: every other game's pop stays as it was.
    private static async Task<JackpotPop> PopOnGateAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long popId,
        int gate,
        long amount,
        IReadOnlyList<int> results,
        IReadOnlyList<JackpotShare> shares,
        CancellationToken cancellationToken)
    {
        var stored = StoredResults(results, shares, amount, $"The jackpot ask {popId}");
        JackpotPop popped;
        await using (var update = new NpgsqlCommand(
            $"""
            UPDATE game.jackpot_pop AS p SET status = {(short)JackpotPopStatus.Popped}, decided_at = clock_timestamp(), amount = $2, results = $3, gate = $4
             WHERE p.id = $1 AND p.status = {(short)JackpotPopStatus.Asked}
            RETURNING {PopColumns}
            """,
            connection,
            transaction))
        {
            update.Parameters.Add(Bigint(popId));
            update.Parameters.Add(Bigint(amount));
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = stored });
            update.Parameters.Add(Smallint(checked((short)gate)));
            popped = await ReadOneAsync(update, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"The jackpot ask {popId} was not popped.");
        }

        await InsertSharesAsync(connection, transaction, popId, shares, cancellationToken).ConfigureAwait(false);
        return popped;
    }

    /// <summary>What a pop by the game's rule is asked by (game.jackpot_pop.asked_by): nobody — <see cref="JackpotPopOrigin.Rule"/> says so.</summary>
    public const string RuleAskedBy = "rule";

    /// <summary>What a pop of a live table's source is asked by: nobody of ours — <see cref="JackpotPopOrigin.Source"/> says so.</summary>
    public const string SourceAskedBy = "source";

    /// <summary>
    /// The pop of a live table's source shared on our round (docs/THIET-KE-HU.md §13.10), in the caller's transaction: the row born popped and its
    /// shares, which add up to <paramref name="amount"/>. The game's own pool is not touched. A round that has an ask standing or a pop already
    /// refuses it loudly; so does the database one its source did not tell (V813). Paid by <see cref="PayWalletSharesAsync"/>, as every pop.
    /// </summary>
    public static Task<JackpotPop> PopOfSourceWithinAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        short gameId,
        long roundId,
        long gn,
        int gate,
        IReadOnlyList<int> results,
        long amount,
        IReadOnlyList<JackpotShare> shares,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(shares);
        return PopBornAsync(
            connection, transaction, gameId, roundId, gn, new JackpotByRule(gate, results), JackpotPopOrigin.Source, SourceAskedBy, amount, shares, cancellationToken);
    }

    // The round's own result pops it (docs/THIET-KE-HU.md §13.8).
    private static Task<JackpotPop> PopByRuleAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        short gameId,
        long roundId,
        long gn,
        JackpotByRule rule,
        long amount,
        IReadOnlyList<JackpotShare> shares,
        CancellationToken cancellationToken) =>
        PopBornAsync(connection, transaction, gameId, roundId, gn, rule, JackpotPopOrigin.Rule, RuleAskedBy, amount, shares, cancellationToken);

    // One row born popped, with its shares. No ON CONFLICT: a round that has an ask standing or a pop already (ux_jackpot_pop_round) refuses
    // this one loudly, and the jackpot step with it.
    private static async Task<JackpotPop> PopBornAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        short gameId,
        long roundId,
        long gn,
        JackpotByRule rule,
        JackpotPopOrigin origin,
        string askedBy,
        long amount,
        IReadOnlyList<JackpotShare> shares,
        CancellationToken cancellationToken)
    {
        var stored = StoredResults(rule.Results, shares, amount, $"The jackpot of round {roundId}, popped by the {askedBy}");
        JackpotPop popped;
        await using (var insert = new NpgsqlCommand(
            $"""
            INSERT INTO game.jackpot_pop AS p (game_id, round_id, gn, gate, asked_at, asked_by, note, status, decided_at, amount, results, origin)
            VALUES ($1, $2, $3, $4, clock_timestamp(), $5, NULL, {(short)JackpotPopStatus.Popped}, clock_timestamp(), $6, $7, $8)
            RETURNING {PopColumns}
            """,
            connection,
            transaction))
        {
            insert.Parameters.Add(Smallint(gameId));
            insert.Parameters.Add(Bigint(roundId));
            insert.Parameters.Add(Bigint(gn));
            insert.Parameters.Add(Smallint((short)rule.Gate));
            insert.Parameters.Add(Text(askedBy));
            insert.Parameters.Add(Bigint(amount));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = stored });
            insert.Parameters.Add(Smallint((short)origin));
            popped = await ReadOneAsync(insert, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"The jackpot of round {roundId}, popped by the {askedBy}, was not written.");
        }

        await InsertSharesAsync(connection, transaction, popped.Id, shares, cancellationToken).ConfigureAwait(false);
        return popped;
    }

    // A pop's result as its column holds it, once its shares are checked to add up to the jackpot.
    private static short[] StoredResults(IReadOnlyList<int> results, IReadOnlyList<JackpotShare> shares, long amount, string what)
    {
        ArgumentNullException.ThrowIfNull(results);

        // 🔴 Each result as its column holds it (smallint[], V031): one it cannot hold is refused before anything is written, never
        // wrapped — an Aviator Classic crash of 119727 was written as -11345 (AviatorPopResults records it in two parts). Rules 16, 20.
        var stored = new short[results.Count];
        for (var i = 0; i < results.Count; i++)
        {
            stored[i] = results[i] is >= short.MinValue and <= short.MaxValue
                ? (short)results[i]
                : throw new ArgumentOutOfRangeException(nameof(results), results[i], $"{what}: a result its column (smallint) cannot hold.");
        }

        if (shares.Sum(share => share.Won) != amount)
        {
            throw new InvalidOperationException($"{what}: the shares do not add up to the jackpot of {amount}.");
        }

        return stored;
    }

    private static async Task InsertSharesAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long popId, IReadOnlyList<JackpotShare> shares, CancellationToken cancellationToken)
    {
        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO game.jackpot_share (pop_id, player_id, display_name, stake, won, wallet)
            SELECT $1, s.player_id, s.display_name, s.stake, s.won, s.wallet
              FROM unnest($2::bigint[], $3::text[], $4::bigint[], $5::bigint[], $6::boolean[]) AS s (player_id, display_name, stake, won, wallet)
            """,
            connection,
            transaction);
        insert.Parameters.Add(Bigint(popId));
        insert.Parameters.Add(Bigints(shares.Select(share => share.PlayerId)));
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = shares.Select(share => share.DisplayName).ToArray() });
        insert.Parameters.Add(Bigints(shares.Select(share => share.Stake)));
        insert.Parameters.Add(Bigints(shares.Select(share => share.Won)));
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Boolean, Value = shares.Select(share => share.Wallet).ToArray() });
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The real players' shares of round <paramref name="roundId"/>'s pop paid (docs/THIET-KE-HU.md §6): ONE ledger transfer of
    /// the house's capital into each one's main account, referenced to the pop (<see cref="LedgerReferenceKind.JackpotPop"/>) and
    /// keyed by it (<see cref="PayoutKey"/>) — sent again, it is applied once. The family's store calls it at its round's
    /// settlement, BEFORE the round's own transaction, and settles only once it returned: the payment frame then reads the
    /// players' balances with their shares in them (the clients add nothing for a pop), and no balance moves before the
    /// round's result is out. Nothing to pay — no pop, or no real player in it — is null. A real player without a main account
    /// is a fault, never skipped (CLAUDE.md rule 20); an outcome not known throws as the ledger's do — the settlement is retried
    /// with the same key (rule 10).
    /// </summary>
    /// <param name="ofSource">
    /// A live table's round, whose two kinds of pop are paid apart: true, its source's (<see cref="JackpotPopOrigin.Source"/>), which never holds
    /// a settlement (LiveBetStore.SourceJackpot); false, any but that one. Null, the pop of a game that has no such source.
    /// </param>
    public static async Task<JackpotPayout?> PayWalletSharesAsync(
        NpgsqlDataSource dataSource, PostgresLedger ledger, short gameId, long roundId, CancellationToken cancellationToken, bool? ofSource = null)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(ledger);
        long? popId = null;
        var shares = new List<(long PlayerId, long Won)>();
        await using (var command = dataSource.CreateCommand(
            $"""
            SELECT p.id, s.player_id, s.won
              FROM game.jackpot_pop AS p
              JOIN game.jackpot_share AS s ON s.pop_id = p.id
             WHERE p.game_id = $1 AND p.round_id = $2 AND p.status = {(short)JackpotPopStatus.Popped} AND s.wallet AND s.won > 0
               {(ofSource is null ? "" : $"AND (p.origin = {(short)JackpotPopOrigin.Source}) = $3")}
             ORDER BY s.player_id
            """))
        {
            command.Parameters.Add(Smallint(gameId));
            command.Parameters.Add(Bigint(roundId));
            if (ofSource is { } source)
            {
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = source });
            }

            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                popId = reader.GetInt64(0);
                shares.Add((reader.GetInt64(1), reader.GetInt64(2)));
            }
        }

        if (popId is not { } pop)
        {
            return null;
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [.. shares.Select(share => share.PlayerId)], cancellationToken).ConfigureAwait(false);
        var unpaid = shares.Where(share => !mains.ContainsKey(share.PlayerId)).Select(share => share.PlayerId).ToList();
        if (unpaid.Count > 0)
        {
            throw new InvalidOperationException($"The jackpot pop {pop}: real players without a main account: {string.Join(", ", unpaid)}.");
        }

        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var paid = shares.Sum(share => share.Won);
        var postings = shares.Select(share => new Posting(mains[share.PlayerId], share.Won)).Append(new Posting(house, -paid));
        var result = await ledger.PostAsync(
                LedgerCommand.Create(
                    IdempotencyKey.From(PayoutKey(pop)),
                    TransactionKind.Transfer,
                    postings,
                    new LedgerReference(LedgerReferenceKind.JackpotPop, pop)),
                cancellationToken)
            .ConfigureAwait(false);
        return new JackpotPayout(pop, paid, shares.Count, result.TransactionId, result.Status == PostingStatus.Applied);
    }

    /// <summary>The key of a pop's payment to its real players: one per pop, for ever.</summary>
    public static string PayoutKey(long popId) => $"jackpot:pop:{Number(popId)}";

    private static async Task<JackpotPop?> ReadOneAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadPop(reader) : null;
    }

    private static JackpotPool ReadPool(NpgsqlDataReader reader) => new(
        reader.GetInt16(0),
        reader.GetInt64(1),
        reader.GetInt64(2),
        reader.GetInt32(3),
        reader.IsDBNull(4) ? null : reader.GetInt64(4),
        reader.GetInt64(5),
        reader.GetFieldValue<DateTimeOffset>(6));

    private static JackpotPop ReadPop(NpgsqlDataReader reader) =>
        new(
            reader.GetInt64(0),
            reader.GetInt16(1),
            reader.GetInt64(2),
            reader.GetInt64(3),
            reader.GetInt16(4),
            reader.GetFieldValue<DateTimeOffset>(5),
            reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetString(7),
            (JackpotPopStatus)reader.GetInt16(8),
            reader.IsDBNull(9) ? null : reader.GetFieldValue<DateTimeOffset>(9),
            reader.IsDBNull(10) ? null : reader.GetString(10),
            reader.IsDBNull(11) ? null : reader.GetInt64(11),
            reader.IsDBNull(12) ? null : [.. reader.GetFieldValue<short[]>(12).Select(result => (int)result)]);

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Bigints(IEnumerable<long> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = values.ToArray() };

    /// <summary>What an operator is told of an ask that does nothing, in the owner's words (2026-10-18; server-39's).</summary>
    public static class Reasons
    {
        public static string WalletsAtAsk(long gn) => $"Ván #{Number(gn)} đang có người thật cược — lệnh nổ bị huỷ, không tác dụng.";

        public static string WalletsAtClose(long gn) => $"Ván #{Number(gn)} có người thật vào cược sau lệnh nổ — lệnh nổ bị huỷ, không tác dụng.";

        public static string ForcedAtClose(long gn) => $"Ván #{Number(gn)} đã được đặt kết quả (chỉnh cầu) — lệnh nổ bị huỷ, không tác dụng.";

        /// <summary>A set result the round's own result pops the jackpot by (Tài Xỉu 100, docs/THIET-KE-HU.md §13.8): the ask is not needed.</summary>
        public static string ForcedAtClosePoppedByRule(long gn) =>
            $"Ván #{Number(gn)} đã được đặt kết quả (chỉnh cầu) — lệnh nổ bị huỷ; ván nổ hũ theo luật, lệnh admin không cần.";

        public static string NobodyOnTheGate(long gn) => $"Ván #{Number(gn)} không có ai cược cửa nổ — lệnh nổ bị huỷ.";

        public static string WalletOnGateAtAsk(long gn) => $"Ván #{Number(gn)} đang có người thật cược đúng cửa nổ — lệnh nổ bị huỷ, không tác dụng.";

        public static string WalletOnGateAtClose(long gn) => $"Ván #{Number(gn)} có người thật cược đúng cửa nổ sau lệnh nổ — lệnh nổ bị huỷ, không tác dụng.";

        public static string ForcedAtAsk(long gn) => $"Ván #{Number(gn)} đã được đặt kết quả (chỉnh cầu) — lệnh nổ bị huỷ, không tác dụng.";
    }
}
