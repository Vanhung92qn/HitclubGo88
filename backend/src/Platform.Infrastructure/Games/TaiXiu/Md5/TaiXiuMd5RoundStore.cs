using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.TaiXiu.Md5;

/// <summary>
/// What a closed round of Tài Xỉu MD5 reveals (the generation-B 2006, docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md): the dice and key drawn at
/// its open, and the dice its board shows — the same, unless an admin lever steered them at the close.
/// </summary>
public sealed record Md5Reveal(long Sid, Dice Drawn, string Key, Dice Shown)
{
    /// <summary>
    /// The <c>rs</c> of the dice shown: what the md5 shown before the bets was made from when nothing steered them, and a string that
    /// does not hash to it when something did — the steer shows, as the owner accepted (2026-12-14). Never anything that hides it.
    /// </summary>
    public string ResultString => Md5Commitment.ResultString(Sid, Shown, Key);

    /// <summary>Whether an admin lever changed the dice drawn at the open.</summary>
    public bool Steered => Drawn != Shown;
}

/// <summary>
/// A session of Tài Xỉu MD5 as its detail shows it (2009, docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §3.7), once it has ENDED: settled — the
/// dice shown and the <c>rs</c> they make — or refunded whole — neither. Never the key: the <c>rs</c> holds it, of a settled round alone.
/// </summary>
/// <param name="Md5">The md5 the round showed before its bets.</param>
/// <param name="Shown">The dice the round paid on; null for one refunded whole.</param>
/// <param name="ResultString">The <c>rs</c> of the dice shown (<see cref="Md5Reveal.ResultString"/>); null for a round refunded whole.</param>
/// <param name="Bets">Every bet of the round, in the order they were placed.</param>
public sealed record Md5Session(long Sid, DateTimeOffset OpensAt, string Md5, Dice? Shown, string? ResultString, IReadOnlyList<Md5SessionBet> Bets)
{
    /// <summary>Whether the round paid on its dice; false for one refunded whole.</summary>
    public bool Settled => Shown is not null;

    /// <summary>When the round stopped taking bets: with <see cref="OpensAt"/>, the betting its virtual table's chips went down over.</summary>
    public DateTimeOffset ClosesAt { get; init; }
}

/// <summary>One bet of an ended session: its player — the detail groups their bets —, the name shown, the side, the stake and when it went in.</summary>
public sealed record Md5SessionBet(long PlayerId, string DisplayName, Side Side, long Amount, DateTimeOffset PlacedAt);

/// <summary>
/// What the narrator of a committed round reads of its commitment (docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §5): the md5 at any time — it is
/// shown before the bets —, and what the round reveals once it has closed, never before (§6).
/// </summary>
public interface ITaiXiuMd5Commitments
{
    /// <inheritdoc cref="TaiXiuMd5RoundStore.ReadMd5Async"/>
    Task<string?> ReadMd5Async(long roundId, CancellationToken cancellationToken);

    /// <inheritdoc cref="TaiXiuMd5RoundStore.ReadRevealAsync"/>
    Task<Md5Reveal?> ReadRevealAsync(long roundId, CancellationToken cancellationToken);

    /// <inheritdoc cref="TaiXiuMd5RoundStore.ReadLimitsAsync"/>
    Task<Md5Limits?> ReadLimitsAsync(long roundId, CancellationToken cancellationToken);

    /// <inheritdoc cref="TaiXiuMd5RoundStore.ReadSessionAsync"/>
    Task<Md5Session?> ReadSessionAsync(long sid, int limit, CancellationToken cancellationToken);
}

/// <summary>
/// Tài Xỉu MD5's rounds (2100, the gen-B clients' gid 101) in the database: the family's round tables — game.round, its sides, positions
/// and bets — under the family's lease and transitions (<see cref="TaiXiuRoundStore"/>, which this store reads and fences through), with
/// what makes the version a game of its own:
/// <list type="bullet">
/// <item>The result is drawn when the round OPENS (<see cref="Md5RoundDraw"/>) and its commitment written in the opening's transaction
/// (game.taixiu_md5_round, V581): the dice, the key and the md5 the client is shown before the bets — checked against them by the
/// database. The close shows the dice drawn, unless an admin lever steers them: a set result, then auto-lose (the owner, 2026-12-14:
/// both act on the round being closed, and the <c>rs</c> then no longer hashes to the md5 — accepted).</item>
/// <item>The house takes every side (<see cref="Md5Settlement"/>): no balancing, no rake; a winning bet returns ⌊1.98 × stake⌋.</item>
/// <item>The house pays out of its capital (<see cref="AccountKind.HouseCapital"/>, allowed below zero), with no limit: no bet is ever
/// refused for the house (the owner, 2026-12-17: "cứ để như tài xỉu thường, không giới hạn"; until then a fund of the game's own,
/// <see cref="AccountKind.HouseFund"/>, which V770 leaves untouched for step 4). Each bet batch moves into the round's escrow, beside its
/// stakes, what the winners could take above them — the book's exposure (<see cref="Md5Book"/>) — out of the capital, in the batch's own
/// ledger transaction. So the escrow always holds what any result pays, and the settlement gives the capital the rest: the stakes and the
/// reserve less the winners' returns.</item>
/// <item>Caps of a bet and of a player's round (<see cref="Md5Limits"/>), copied into the commitment at the open; an all-in stakes the
/// main balance its batch reads under lock (<see cref="BetRequest.AllIn"/>).</item>
/// </list>
/// Its own keys (<c>tx:md5-bet:</c>, <c>tx:md5-settle:</c>, <c>tx:md5-void:</c>): a round of this game is never paid under the balanced
/// store's keys, nor one of the balanced game under these.
/// </summary>
/// <param name="gameId">The game whose rounds these are, house-banked (game.house_fund names it: what the reconciliation reads).</param>
/// <param name="limits">The caps a round opened here is given.</param>
/// <param name="configuration">The settings the host runs with: the admin's levers read their lab gate from them. Null: no lever acts.</param>
/// <param name="random">What the open draws the dice and the key from: the operating system's cryptographic source unless a test passes its own.</param>
public sealed class TaiXiuMd5RoundStore(
    NpgsqlDataSource dataSource,
    PostgresLedger ledger,
    TimeProvider time,
    short gameId,
    Md5Limits limits,
    IConfiguration? configuration = null,
    IRandomSource? random = null) : ITaiXiuRoundStore, ITaiXiuMd5Commitments
{
    /// <summary>The family's store of the same game: the lease, the fence, the reads that do not tell the versions apart.</summary>
    private readonly TaiXiuRoundStore _rounds = new(dataSource, ledger, time, gameId);

    private readonly IRandomSource _random = random ?? new CryptoRandomSource();

    /// <summary>Where auto-lose rolls dice on the side it chose (<see cref="Dice.RollOn"/>), when the dice drawn are not on it.</summary>
    private static readonly IDieSource AutoLoseDice = new CryptoDieSource();

    /// <summary>The game whose rounds this store reads and writes.</summary>
    public short Game => gameId;

    // ---------------------------------------------------------------------------------------------------------------------
    // What the family's store does for every version
    // ---------------------------------------------------------------------------------------------------------------------

    public Task<TaiXiuLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken) =>
        _rounds.TryAcquireLeaseAsync(host, holderId, lifetime, cancellationToken);

    public Task<bool> RenewLeaseAsync(TaiXiuLease lease, TimeSpan lifetime, CancellationToken cancellationToken) =>
        _rounds.RenewLeaseAsync(lease, lifetime, cancellationToken);

    public Task<bool> OfferLeaseAsync(TaiXiuLease lease, CancellationToken cancellationToken) =>
        _rounds.OfferLeaseAsync(lease, cancellationToken);

    public Task<RoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken) =>
        _rounds.ReadLatestRoundAsync(cancellationToken);

    public Task<RoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken) =>
        _rounds.ReadLatestRoundSeenAsync(cancellationToken);

    public Task<GameStanding> ReadStandingAsync(CancellationToken cancellationToken) =>
        _rounds.ReadStandingAsync(cancellationToken);

    public Task<RoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken) =>
        _rounds.ReadRoundAsync(roundId, cancellationToken);

    public Task<IReadOnlyList<RoundRecord>> ReadHistoryAsync(int count, CancellationToken cancellationToken) =>
        _rounds.ReadHistoryAsync(count, cancellationToken);

    public Task<SideTotals> ReadSideTotalsAsync(long roundId, CancellationToken cancellationToken) =>
        _rounds.ReadSideTotalsAsync(roundId, cancellationToken);

    public Task<IReadOnlyList<PositionRecord>> ReadPositionsAsync(long roundId, CancellationToken cancellationToken) =>
        _rounds.ReadPositionsAsync(roundId, cancellationToken);

    public Task<PositionRecord?> ReadPositionAsync(long roundId, long playerId, CancellationToken cancellationToken) =>
        _rounds.ReadPositionAsync(roundId, playerId, cancellationToken);

    public Task<IReadOnlyDictionary<(long RoundId, long PlayerId), PositionRecord>> ReadPositionsAsync(
        IReadOnlyList<(long RoundId, long PlayerId)> pairs, CancellationToken cancellationToken) =>
        _rounds.ReadPositionsAsync(pairs, cancellationToken);

    public Task<IReadOnlyList<RefundedBettorRecord>> ReadRefundedBettorsAsync(
        long fromSid, long untilSid, DateTimeOffset since, CancellationToken cancellationToken) =>
        _rounds.ReadRefundedBettorsAsync(fromSid, untilSid, since, cancellationToken);

    public Task<SessionDetailRecord?> ReadSessionDetailAsync(long sid, int limit, CancellationToken cancellationToken) =>
        _rounds.ReadSessionDetailAsync(sid, limit, cancellationToken);

    public Task<IReadOnlyList<BetHistoryRecord>> ReadBetHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken) =>
        _rounds.ReadBetHistoryAsync(playerId, skip, take, cancellationToken);

    public Task<bool> FreezeForVoidAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken) =>
        _rounds.FreezeForVoidAsync(lease, roundId, cancellationToken);

    public Task<bool> FreezeMissedCloseAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken) =>
        _rounds.FreezeMissedCloseAsync(lease, roundId, cancellationToken);

    /// <summary>Read by request id and the round's status, whatever the version: what the balanced store reads (<see cref="TaiXiuRoundStore.ReadBetBatchFateAsync"/>).</summary>
    public Task<BetBatchOutcome?> ReadBetBatchFateAsync(BetBatch batch, CancellationToken cancellationToken) =>
        _rounds.ReadBetBatchFateAsync(batch, cancellationToken);

    // No jackpot: the MD5 screen's has no pool of ours behind it (the lead's C7: its node is off in the client).

    public Task<long?> ReadJackpotShownAsync(CancellationToken cancellationToken) => Task.FromResult<long?>(null);

    public Task<TaiXiuJackpotAtClose?> ReadJackpotAtCloseAsync(long roundId, CancellationToken cancellationToken) =>
        Task.FromResult<TaiXiuJackpotAtClose?>(null);

    public Task<TaiXiuJackpotPage> ReadJackpotPopsAsync(int skip, int limit, CancellationToken cancellationToken) =>
        Task.FromResult(new TaiXiuJackpotPage([], 0, 0));

    // ---------------------------------------------------------------------------------------------------------------------
    // The commitment
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The md5 round <paramref name="roundId"/> shows before its bets (2005). Null when the round is not one of this game's. Never the dice
    /// or the key: of a round still taking bets they are its result.
    /// </summary>
    public async Task<string?> ReadMd5Async(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT c.md5 FROM game.taixiu_md5_round AS c WHERE c.round_id = $1 AND c.game_id = $2",
            TaiXiuRoundStore.QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(gameId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    /// <summary>
    /// What round <paramref name="roundId"/> reveals once it has CLOSED (status 2 or 3: its dice are stored); null before — and for a
    /// round refunded whole, or not this game's. The status is asked in the same statement that reads the key: a round still taking bets
    /// never gives it away, however the caller times its question.
    /// </summary>
    public async Task<Md5Reveal?> ReadRevealAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT c.sid, c.die1, c.die2, c.die3, c.key, r.die1, r.die2, r.die3
              FROM game.taixiu_md5_round AS c
              JOIN game.round AS r ON r.id = c.round_id
             WHERE c.round_id = $1 AND c.game_id = $2
               AND r.status IN ({(short)RoundStatus.Closed}, {(short)RoundStatus.Settled})
            """,
            TaiXiuRoundStore.QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new Md5Reveal(
                reader.GetInt64(0),
                new Dice(reader.GetInt16(1), reader.GetInt16(2), reader.GetInt16(3)),
                reader.GetString(4),
                new Dice(reader.GetInt16(5), reader.GetInt16(6), reader.GetInt16(7)))
            : null;
    }

    /// <summary>
    /// The caps round <paramref name="roundId"/> was opened with, as its commitment holds them — what its bets are judged against, whatever
    /// the host's settings say now: the numbers a refusal for a cap names. Null when the round is not one of this game's.
    /// </summary>
    public async Task<Md5Limits?> ReadLimitsAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT c.bet_cap, c.round_cap FROM game.taixiu_md5_round AS c WHERE c.round_id = $1 AND c.game_id = $2",
            TaiXiuRoundStore.QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new Md5Limits(reader.GetInt64(0), reader.GetInt64(1))
            : null;
    }

    /// <summary>
    /// Session <paramref name="sid"/> as its detail shows it (2009), once it has ENDED — settled or refunded whole —, with up to
    /// <paramref name="limit"/> of its newest bets in the order they were placed; null for a session still running, closed and not yet
    /// paid, or not this game's. The status is asked in the statement that reads the key: a round still taking bets never gives it away,
    /// however the caller times its question (§6). Unlike the family's detail (<see cref="TaiXiuRoundStore.ReadSessionDetailAsync"/>) a
    /// refunded session is told as itself: the MD5 popup shows "Phiên lỗi - Hoàn tiền" for one (TKP5:128).
    /// </summary>
    public async Task<Md5Session?> ReadSessionAsync(long sid, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        long roundId;
        DateTimeOffset opensAt;
        DateTimeOffset closesAt;
        string md5;
        Dice? shown = null;
        string? resultString = null;
        await using (var command = dataSource.CreateCommand(
            $"""
            SELECT r.id, r.status, r.opens_at, r.die1, r.die2, r.die3, c.md5, c.key, r.closes_at
              FROM game.round AS r
              JOIN game.taixiu_md5_round AS c ON c.round_id = r.id
             WHERE r.game_id = $1 AND r.sid = $2
               AND r.status IN ({(short)RoundStatus.Settled}, {(short)RoundStatus.Voided})
            """))
        {
            command.Parameters.Add(Smallint(gameId));
            command.Parameters.Add(Bigint(sid));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            roundId = reader.GetInt64(0);
            opensAt = reader.GetFieldValue<DateTimeOffset>(2);
            closesAt = reader.GetFieldValue<DateTimeOffset>(8);
            md5 = reader.GetString(6);
            if ((RoundStatus)reader.GetInt16(1) == RoundStatus.Settled)
            {
                shown = reader.IsDBNull(3)
                    ? throw new InvalidOperationException($"Round {roundId} is settled without dice.")
                    : new Dice(reader.GetInt16(3), reader.GetInt16(4), reader.GetInt16(5));
                resultString = Md5Commitment.ResultString(sid, shown.Value, reader.GetString(7));
            }
        }

        // The newest bets, shown in the order they were placed. Names are joined now, never copied.
        await using var bets = dataSource.CreateCommand(
            """
            SELECT b.player_id, p.display_name, b.side, b.amount, b.placed_at
              FROM game.bet AS b
              JOIN identity.player AS p ON p.id = b.player_id
             WHERE b.round_id = $1
             ORDER BY b.id DESC
             LIMIT $2
            """);
        bets.Parameters.Add(Bigint(roundId));
        bets.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
        var read = new List<Md5SessionBet>();
        await using (var reader = await bets.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                read.Add(new Md5SessionBet(
                    reader.GetInt64(0), reader.GetString(1), (Side)reader.GetInt16(2), reader.GetInt64(3), reader.GetFieldValue<DateTimeOffset>(4)));
            }
        }

        read.Reverse();
        return new Md5Session(sid, opensAt, md5, shown, resultString, read) { ClosesAt = closesAt };
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Transitions
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens the next round as the family opens one (<see cref="TaiXiuRoundStore.OpenAsync"/>: the same rule of what may open, in the
    /// same statement) and writes its commitment in the same transaction: the dice and the key drawn now, the md5, the caps. Null when
    /// no round was opened. The parameters' rake must be zero: the house's edge is the return below twice the stake.
    /// </summary>
    public Task<RoundRecord?> OpenAsync(TaiXiuLease lease, RoundParameters parameters, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(parameters);
        if (parameters.RakeBasisPoints != 0)
        {
            throw new ArgumentException("Tài Xỉu MD5 takes no rake: the house's edge is the return below twice the stake.", nameof(parameters));
        }

        return _rounds.InsertRoundAsync(lease, parameters, WriteCommitmentAsync, cancellationToken);
    }

    /// <summary>The round's commitment, in the transaction that inserted the round: drawn for its session, which only the round knows.</summary>
    private async Task WriteCommitmentAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, CancellationToken cancellationToken)
    {
        long sid;
        await using (var read = new NpgsqlCommand("SELECT r.sid FROM game.round AS r WHERE r.id = $1", connection, transaction))
        {
            read.Parameters.Add(Bigint(roundId));
            sid = await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long found
                ? found
                : throw new InvalidOperationException($"Round {roundId} is not in the transaction that inserted it.");
        }

        var draw = Md5RoundDraw.Draw(sid, _random);

        // The game and the session come from the round row itself: the md5's CHECK holds the commitment to the round's own session.
        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO game.taixiu_md5_round (round_id, game_id, sid, die1, die2, die3, key, md5, bet_cap, round_cap)
            SELECT r.id, r.game_id, r.sid, $2, $3, $4, $5, $6, $7, $8
              FROM game.round AS r
             WHERE r.id = $1
            """,
            connection,
            transaction);
        insert.Parameters.Add(Bigint(roundId));
        insert.Parameters.Add(Smallint((short)draw.Dice.First));
        insert.Parameters.Add(Smallint((short)draw.Dice.Second));
        insert.Parameters.Add(Smallint((short)draw.Dice.Third));
        insert.Parameters.Add(Text(draw.Key));
        insert.Parameters.Add(Text(draw.Md5));
        insert.Parameters.Add(Bigint(limits.BetCap));
        insert.Parameters.Add(Bigint(limits.RoundCap));
        if (await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Round {roundId}: its commitment was not written.");
        }
    }

    /// <summary>
    /// Closes betting (1 → 2) — no money moves — as the family closes a round (the claim waits for every bet batch in flight; refused, and
    /// nothing changed, when the round is not open, not due, or the lease is not held or was taken after the close time), with the
    /// round's OWN dice: those drawn at its open, unless an admin lever steers them — a set result first, then auto-lose (the owner,
    /// 2026-12-14), each only while public sign-up is closed (the levers' lab gate). <paramref name="dice"/>, the driver's roll, is not
    /// used: this game's result was drawn before its bets. Each bet is settled on its own (<see cref="Md5Settlement"/>): no refund, no
    /// rake; each player's payout is what their winning bets return, stake included.
    /// </summary>
    public async Task<bool> CloseAsync(TaiXiuLease lease, long roundId, Dice dice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        await using (var claim = new NpgsqlCommand(
            $"""
            SELECT r.sid
              FROM game.round AS r
             WHERE r.id = $4 AND r.status = {(short)RoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {TaiXiuRoundStore.HeldBy("r", "$1", "$2", "$3", TaiXiuRoundStore.PresentAtClose)}
               FOR NO KEY UPDATE
            """,
            connection,
            transaction))
        {
            _rounds.AddLease(claim, lease);
            claim.Parameters.Add(Bigint(roundId));
            if (await claim.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long)
            {
                return false;
            }
        }

        Dice shown;
        await using (var commitment = new NpgsqlCommand(
            "SELECT c.die1, c.die2, c.die3 FROM game.taixiu_md5_round AS c WHERE c.round_id = $1 AND c.game_id = $2",
            connection,
            transaction))
        {
            commitment.Parameters.Add(Bigint(roundId));
            commitment.Parameters.Add(Smallint(gameId));
            await using var row = await commitment.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await row.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                // Written in the transaction that opened the round: a round without one is never played on anything else.
                throw new InvalidOperationException($"Round {roundId} of game {gameId} has no commitment: it is not closed.");
            }

            shown = new Dice(row.GetInt16(0), row.GetInt16(1), row.GetInt16(2));
        }

        var leversOn = configuration is not null && IdentityOptions.RegistrationClosed(configuration);

        // Admin set-result (V037, by game): as the family's close takes it — the pending override of this game, locked SKIP LOCKED, refused
        // (cancelled) when a blocking stake is on the round (game.round_has_blocking_stake), consumed once with the close.
        var overrideApplied = false;
        if (leversOn)
        {
            (long Id, Dice Dice)? forced = null;
            await using (var pending = new NpgsqlCommand(
                """
                SELECT o.id, o.die1, o.die2, o.die3
                  FROM game.taixiu_result_override AS o
                 WHERE o.game_id = $1 AND o.status = 1
                 FOR UPDATE SKIP LOCKED
                """,
                connection,
                transaction))
            {
                pending.Parameters.Add(Smallint(gameId));
                await using var row = await pending.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await row.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    forced = (row.GetInt64(0), new Dice(row.GetInt16(1), row.GetInt16(2), row.GetInt16(3)));
                }
            }

            if (forced is { } waiting)
            {
                bool blocked;
                await using (var gate = new NpgsqlCommand("SELECT game.round_has_blocking_stake($1)", connection, transaction))
                {
                    gate.Parameters.Add(Bigint(roundId));
                    blocked = (bool)(await gate.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
                }

                await using var mark = new NpgsqlCommand(
                    blocked
                        ? "UPDATE game.taixiu_result_override SET status = 3 WHERE id = $1"
                        : "UPDATE game.taixiu_result_override SET status = 2, applied_round_id = $2, applied_at = clock_timestamp() WHERE id = $1",
                    connection,
                    transaction);
                mark.Parameters.Add(Bigint(waiting.Id));
                if (!blocked)
                {
                    mark.Parameters.Add(Bigint(roundId));
                    shown = waiting.Dice;
                    overrideApplied = true;
                }

                await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        // The claim waited out every batch that held the row FOR SHARE; a new statement sees them all, and none can follow.
        var bets = await TaiXiuRoundStore.ReadBetsAsync(connection, transaction, roundId, cancellationToken).ConfigureAwait(false);

        // Admin auto-lose (game.result_control, by game): only when no set result won this close. The side the real players (kind 1)
        // staked LESS on wins — their heavier side loses; nobody real bet, the lighter side of all (AutoLose.Winner). The dice drawn are
        // kept when they already land there, so the rs still hashes to the md5 shown; otherwise dice are rolled on that side.
        if (leversOn && !overrideApplied && bets.Count > 0)
        {
            int percent;
            await using (var control = new NpgsqlCommand(
                "SELECT coalesce((SELECT auto_lose_percent FROM game.result_control WHERE game_id = $1), 0)",
                connection,
                transaction))
            {
                control.Parameters.Add(Smallint(gameId));
                // coalesce(smallint, 0) comes back as int4.
                percent = (int)(await control.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
            }

            if (AutoLose.Strikes(percent, RandomNumberGenerator.GetInt32(100)))
            {
                long taiReal = 0;
                long xiuReal = 0;
                await using (var real = new NpgsqlCommand(
                    $"""
                    SELECT b.side, sum(b.amount)::bigint
                      FROM game.bet AS b
                      JOIN identity.player AS p ON p.id = b.player_id
                     WHERE b.round_id = $1 AND p.kind = {RealPlayerKind}
                     GROUP BY b.side
                    """,
                    connection,
                    transaction))
                {
                    real.Parameters.Add(Bigint(roundId));
                    await using var row = await real.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                    while (await row.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        if ((Side)row.GetInt16(0) == Side.Tai)
                        {
                            taiReal = row.GetInt64(1);
                        }
                        else
                        {
                            xiuReal = row.GetInt64(1);
                        }
                    }
                }

                var winner = taiReal > 0 || xiuReal > 0 ? (taiReal <= xiuReal ? Side.Tai : Side.Xiu) : AutoLose.Winner(bets);
                if (shown.Winner != winner)
                {
                    shown = Dice.RollOn(AutoLoseDice, winner);
                }
            }
        }

        var outcome = Md5Settlement.Resolve(bets, shown);

        // No balancing: no bet gets anything back but its return, which the position carries as its payout.
        await using (var refunds = new NpgsqlCommand("UPDATE game.bet AS b SET refund = 0 WHERE b.round_id = $1", connection, transaction))
        {
            refunds.Parameters.Add(Bigint(roundId));
            await refunds.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var players = new NpgsqlCommand(
            """
            UPDATE game.round_player AS p
               SET refund = 0, payout = v.payout, rake = 0
              FROM unnest($2::bigint[], $3::bigint[]) AS v(player_id, payout)
             WHERE p.round_id = $1 AND p.player_id = v.player_id
            """,
            connection,
            transaction))
        {
            players.Parameters.Add(Bigint(roundId));
            players.Parameters.Add(Bigints(outcome.Players.Select(p => p.PlayerId)));
            players.Parameters.Add(Bigints(outcome.Players.Select(p => p.Returned)));
            var written = await players.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (written != outcome.Players.Count)
            {
                throw new InvalidOperationException($"Round {roundId}: {written} positions written for {outcome.Players.Count} players.");
            }
        }

        // matched: the balanced game's matched amount; a round the house takes whole balances nothing.
        await using (var close = new NpgsqlCommand(
            $"""
            UPDATE game.round AS r
               SET status = {(short)RoundStatus.Closed}, closed_at = clock_timestamp(), die1 = $5, die2 = $6, die3 = $7, matched = 0
             WHERE r.id = $4 AND r.status = {(short)RoundStatus.Open} AND {TaiXiuRoundStore.HeldBy("r", "$1", "$2", "$3")}
            """,
            connection,
            transaction))
        {
            _rounds.AddLease(close, lease);
            close.Parameters.Add(Bigint(roundId));
            close.Parameters.Add(Smallint((short)shown.First));
            close.Parameters.Add(Smallint((short)shown.Second));
            close.Parameters.Add(Smallint((short)shown.Third));
            if (await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                // The lease lapsed while the outcome was being written: nothing of it is kept.
                return false;
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    // identity.player.kind (V003): the owner's accounts, whom auto-lose makes lose.
    private const short RealPlayerKind = 1;

    /// <summary>
    /// Settles a closed round (2 → 3) in ONE ledger transaction, as the family's settlement does (<see cref="TaiXiuRoundStore.SettleAsync"/>:
    /// the same answers, the same time condition), paying the outcome stored at the close: each player's payout, and the house's capital
    /// the rest of what the escrow holds — the stakes and the reserve, less the payouts.
    /// </summary>
    public Task<bool> SettleAsync(TaiXiuLease lease, long roundId, TimeSpan after, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: true, after, cancellationToken);

    /// <summary>Refunds every stake of a frozen round (5 → 4) in ONE ledger transaction, and gives the house's capital its reserve back.</summary>
    public Task<bool> VoidAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: false, TimeSpan.Zero, cancellationToken);

    /// <summary>
    /// Where a test hears why a settlement or a void answered false (the lead's M3b, 2026-12-14: two settlements raced at once both
    /// answered false, once, under load, and never again on demand — the next time it happens, it says why). Each false names its reason;
    /// a transition that did not apply adds the round as the refusing statement's transaction then saw it. Null in production: nothing is
    /// read for it.
    /// </summary>
    internal Action<long, string>? Refusals { get; set; }

    private async Task<bool> PayOutAsync(TaiXiuLease lease, long roundId, bool settle, TimeSpan after, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentOutOfRangeException.ThrowIfLessThan(after, TimeSpan.Zero);
        var (from, to) = settle ? (RoundStatus.Closed, RoundStatus.Settled) : (RoundStatus.Voiding, RoundStatus.Voided);
        var stampColumn = settle ? "settled_at" : "voided_at";

        // As the family's: "not yet" from a look that locks nothing; the transition below keeps the condition and decides.
        if (after > TimeSpan.Zero && await _rounds.NotYetDueAsync(roundId, from, after, cancellationToken).ConfigureAwait(false))
        {
            Refusals?.Invoke(roundId, "not yet due");
            return false;
        }

        // Which accounts to lock, and nothing more: the transaction reads the positions again after its transition.
        var seen = await _rounds.ReadPositionsAsync(roundId, cancellationToken).ConfigureAwait(false);
        var transition = $"""
            UPDATE game.round AS r
               SET status = {(short)to}, {stampColumn} = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)from} AND {TaiXiuRoundStore.HeldBy("r", "$1", "$2", "$3")}
               AND r.closed_at + $5 * interval '1 millisecond' <= clock_timestamp()
            """;

        if (seen.Count == 0)
        {
            // Nobody bet: no batch ever applied, so no stake and no reserve is held. The statement requires it.
            await using var command = dataSource.CreateCommand(
                $"{transition} AND NOT EXISTS (SELECT 1 FROM game.round_player AS p WHERE p.round_id = r.id)");
            _rounds.AddLease(command, lease);
            command.Parameters.Add(Bigint(roundId));
            command.Parameters.Add(Bigint(Milliseconds(after)));
            if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1)
            {
                return true;
            }

            if (Refusals is { } told)
            {
                await using var state = dataSource.CreateCommand(RefusedTransitionState);
                var why = await RefusedTransitionAsync(state, lease, roundId, after, cancellationToken).ConfigureAwait(false);
                told(roundId, $"nobody seen, and the transition did not apply: {why}");
            }

            return false;
        }

        var players = seen.Select(p => p.PlayerId).ToList();
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, players, cancellationToken).ConfigureAwait(false);
        if (mains.Count != players.Count)
        {
            throw new InvalidOperationException(
                $"Round {roundId}: players without a main account: {string.Join(", ", players.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.RoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var round = roundId.ToString(CultureInfo.InvariantCulture);
        var key = IdempotencyKey.From($"tx:md5-{(settle ? "settle" : "void")}:{round}");
        var intent = $"taixiu md5 round {round} {(settle ? "settle" : "void")}";

        try
        {
            await ledger.PostWithinLockedAsync(
                    key,
                    settle ? TransactionKind.Settle : TransactionKind.VoidRefund,
                    new LedgerReference(LedgerReferenceKind.GameRound, roundId),
                    intent,
                    mains.Values.Append(escrow).Append(house).ToList(),
                    async (context, balances, ct) =>
                    {
                        await using (var command = context.CreateCommand(transition))
                        {
                            _rounds.AddLease(command, lease);
                            command.Parameters.Add(Bigint(roundId));
                            command.Parameters.Add(Bigint(Milliseconds(after)));
                            if (await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
                            {
                                if (Refusals is null)
                                {
                                    throw new TransitionRefusedException();
                                }

                                await using var state = context.CreateCommand(RefusedTransitionState);
                                throw new TransitionRefusedException(
                                    await RefusedTransitionAsync(state, lease, roundId, after, ct).ConfigureAwait(false));
                            }
                        }

                        // The transition holds the round row, frozen before it: no batch writes a position or moves the book any more.
                        IReadOnlyList<PositionRecord> positions;
                        await using (var command = context.CreateCommand(TaiXiuRoundStore.SelectPositions))
                        {
                            positions = await TaiXiuRoundStore.ReadPositionsAsync(command, roundId, ct).ConfigureAwait(false);
                        }

                        long reserve;
                        await using (var command = context.CreateCommand(
                            "SELECT c.reserve FROM game.taixiu_md5_round AS c WHERE c.round_id = $1 AND c.game_id = $2"))
                        {
                            command.Parameters.Add(Bigint(roundId));
                            command.Parameters.Add(Smallint(gameId));
                            reserve = await command.ExecuteScalarAsync(ct).ConfigureAwait(false) is long held
                                ? held
                                : throw new EscrowMismatchException(roundId, "the round has no commitment to read its reserve from");
                        }

                        return PayOutPostings(roundId, settle, positions, mains, escrow, house, reserve, balances);
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception refused) when (refused is TransitionRefusedException or LockListOutdatedException)
        {
            Refusals?.Invoke(roundId, refused.Message);
            return false;
        }
    }

    /// <summary>
    /// What a payout's transition asks of the round, condition by condition — read for <see cref="Refusals"/> alone: the same parameters,
    /// the same lease condition (<see cref="TaiXiuRoundStore.HeldBy"/>).
    /// </summary>
    private static readonly string RefusedTransitionState = $"""
        SELECT r.status, r.closed_at, clock_timestamp(),
               r.closed_at + $5 * interval '1 millisecond' <= clock_timestamp(),
               {TaiXiuRoundStore.HeldBy("r", "$1", "$2", "$3")},
               EXISTS (SELECT 1 FROM game.round_player AS p WHERE p.round_id = r.id)
          FROM game.round AS r
         WHERE r.id = $4
        """;

    private async Task<string> RefusedTransitionAsync(
        NpgsqlCommand state, TaiXiuLease lease, long roundId, TimeSpan after, CancellationToken cancellationToken)
    {
        _rounds.AddLease(state, lease);
        state.Parameters.Add(Bigint(roundId));
        state.Parameters.Add(Bigint(Milliseconds(after)));
        await using var reader = await state.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return "no such round";
        }

        // Every term of the transition is on the database's clock (closed_at, the lease's expiry, the round's times: all stamped with
        // clock_timestamp()); the host's clock is printed beside it all the same, for the skew a Docker VM keeps from its host (the
        // lead's M3b, 2026-12-14).
        var host = time.GetUtcNow();
        var closedAt = reader.IsDBNull(1) ? "null" : reader.GetFieldValue<DateTimeOffset>(1).ToString("O", CultureInfo.InvariantCulture);
        var clock = reader.GetFieldValue<DateTimeOffset>(2);
        var due = reader.IsDBNull(3) ? "null" : reader.GetBoolean(3) ? "true" : "false";
        var skew = (long)Math.Round((host - clock).TotalMilliseconds);
        return $"status {(RoundStatus)reader.GetInt16(0)}, closed_at {closedAt}, clock {clock.ToString("O", CultureInfo.InvariantCulture)}, "
            + $"host {host.ToString("O", CultureInfo.InvariantCulture)} ({skew.ToString(CultureInfo.InvariantCulture)} ms from clock), due {due}, "
            + $"lease held {(reader.GetBoolean(4) ? "true" : "false")}, positions {(reader.GetBoolean(5) ? "true" : "false")}";
    }

    /// <param name="positions">The round's positions as read inside the transaction, after its transition.</param>
    /// <param name="mains">The main accounts the transaction locked: those of the players seen before it began.</param>
    /// <param name="house">The house's capital: what the escrow holds that the players do not take goes back to it.</param>
    /// <param name="reserve">What the round's escrow holds above its stakes, as its last batch left it.</param>
    private static List<Posting> PayOutPostings(
        long roundId,
        bool settle,
        IReadOnlyList<PositionRecord> positions,
        IReadOnlyDictionary<long, AccountId> mains,
        AccountId escrow,
        AccountId house,
        long reserve,
        IReadOnlyDictionary<AccountId, long> balances)
    {
        long stakes = 0;
        long paid = 0;
        var postings = new List<Posting>(positions.Count + 2);
        foreach (var position in positions)
        {
            if (!mains.TryGetValue(position.PlayerId, out var main))
            {
                throw new LockListOutdatedException();
            }

            long credit;
            if (settle)
            {
                // A round the house takes whole stores no refund and no rake: anything else was not closed here.
                if (position is not { Refund: 0, Rake: 0, Payout: { } payout })
                {
                    throw new EscrowMismatchException(roundId, $"player {position.PlayerId} has no stored outcome of a house-banked round");
                }

                credit = payout;
            }
            else
            {
                credit = position.Stake;
            }

            stakes = checked(stakes + position.Stake);
            paid = checked(paid + credit);
            postings.Add(new Posting(main, credit));
        }

        // The brake (CLAUDE.md rule 16): the escrow holds every stake and the reserve — no more, no less — and pays no more than that.
        // Whatever it holds that the players do not take goes back to the house's capital: on a void, the reserve.
        var held = checked(stakes + reserve);
        if (balances[escrow] != held)
        {
            throw new EscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {stakes} staked and {reserve} reserved");
        }

        var toHouse = held - paid;
        if (toHouse < 0)
        {
            throw new EscrowMismatchException(roundId, $"the outcome pays {paid}, more than the {held} the escrow holds");
        }

        postings.Add(new Posting(escrow, -held));
        postings.Add(new Posting(house, toHouse));
        return postings;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Posts a batch of bets as ONE ledger transaction, as the family's does (<see cref="TaiXiuRoundStore.PostBetBatchAsync"/>: the round
    /// read FOR SHARE and taking bets on the database's clock, the logins live and their bettors' own, the same rows written), decided
    /// by <see cref="Md5BetAdmission"/> on what the transaction read under its locks — the players' main accounts and the round's escrow —
    /// with the round's book, locked in its commitment. What the batch adds to the reserve moves from the house's capital to the escrow in
    /// the same transaction (what it releases goes back): the capital is locked with the others, last of all (the singletons hold the
    /// highest ids, V002), whatever it holds — it decides nothing. Resend a batch whose outcome was not known with the SAME
    /// <see cref="BetBatch.Key"/>: what the first attempt applied is read back. A batch that takes nothing applies nothing, and its key
    /// stays unused.
    /// </summary>
    public async Task<BetBatchOutcome> PostBetBatchAsync(BetBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Bets.Count == 0)
        {
            throw new ArgumentException("A batch holds at least one bet.", nameof(batch));
        }

        var players = batch.Bets.Select(b => b.PlayerId).Distinct().ToList();
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, players, cancellationToken).ConfigureAwait(false);
        if (mains.Count != players.Count)
        {
            throw new InvalidOperationException($"Players without a main account: {string.Join(", ", players.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.RoundEscrow, batch.RoundId, cancellationToken).ConfigureAwait(false);
        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var playerOfAccount = mains.ToDictionary(m => m.Value, m => m.Key);
        var key = IdempotencyKey.From($"tx:md5-bet:{batch.RoundId.ToString(CultureInfo.InvariantCulture)}:{batch.Key}");
        var now = time.GetUtcNow();
        BetBatchOutcome? decided = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.GameRound, batch.RoundId),
                    BatchIntent(batch),
                    mains.Values.Append(escrow).Append(house).ToList(),
                    async (context, balances, ct) =>
                    {
                        // The work may run again (a deadlock retries the whole transaction): nothing of a run survives it.
                        decided = null;
                        var (postings, outcome) = await TakeBetsAsync(context, batch, now, escrow, house, playerOfAccount, balances, ct).ConfigureAwait(false);
                        decided = outcome;
                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            return result.Status == PostingStatus.Applied
                ? decided ?? throw new InvalidOperationException("An applied batch left no decisions.")
                : await _rounds.ReadAppliedBatchAsync(batch, cancellationToken).ConfigureAwait(false);
        }
        catch (NothingTakenException refused)
        {
            return refused.Outcome;
        }
    }

    private async Task<(IEnumerable<Posting> Postings, BetBatchOutcome Outcome)> TakeBetsAsync(
        LedgerTransactionContext context,
        BetBatch batch,
        DateTimeOffset now,
        AccountId escrow,
        AccountId house,
        Dictionary<AccountId, long> playerOfAccount,
        IReadOnlyDictionary<AccountId, long> balances,
        CancellationToken cancellationToken)
    {
        bool open;
        long minimumStake;
        await using (var round = context.CreateCommand(
            $"""
            SELECT r.status = {(short)RoundStatus.Open} AND clock_timestamp() < r.closes_at, r.min_stake
              FROM game.round AS r
             WHERE r.id = $1 AND r.game_id = $2
               FOR SHARE
            """))
        {
            round.Parameters.Add(Bigint(batch.RoundId));
            round.Parameters.Add(Smallint(gameId));
            await using var reader = await round.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Round {batch.RoundId} is not a round of game {gameId}.");
            }

            open = reader.GetBoolean(0);
            minimumStake = reader.GetInt64(1);
        }

        var live = new Dictionary<long, long>();
        await using (var logins = context.CreateCommand(
            $"""
            SELECT l.id, l.player_id
              FROM identity.login AS l
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE l.id = ANY($1) AND {LoginStateSql.IsLive("$2", "$3")}
            """))
        {
            logins.Parameters.Add(Bigints(batch.Bets.Select(b => b.LoginId).Distinct()));
            logins.Parameters.Add(Timestamp(now));
            logins.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
            await using var reader = await logins.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                live.Add(reader.GetInt64(0), reader.GetInt64(1));
            }
        }

        var sides = new Dictionary<long, Side>();
        var staked = new Dictionary<long, long>();
        await using (var positions = context.CreateCommand(
            "SELECT p.player_id, p.side, p.stake FROM game.round_player AS p WHERE p.round_id = $1 AND p.player_id = ANY($2)"))
        {
            positions.Parameters.Add(Bigint(batch.RoundId));
            positions.Parameters.Add(Bigints(batch.Bets.Select(b => b.PlayerId).Distinct()));
            await using var reader = await positions.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                sides[reader.GetInt64(0)] = (Side)reader.GetInt16(1);
                staked[reader.GetInt64(0)] = reader.GetInt64(2);
            }
        }

        // The round's book, locked with its commitment, and what the round has staked: the batches of one round are serialized by the
        // escrow's lock already; the row's lock keeps the book to whoever writes it next.
        Md5Book book;
        long reserve;
        Md5Limits caps;
        await using (var commitment = context.CreateCommand(
            """
            SELECT c.return_tai, c.return_xiu, c.reserve, c.bet_cap, c.round_cap,
                   (SELECT coalesce(sum(s.stake), 0)::bigint FROM game.round_side AS s WHERE s.round_id = c.round_id)
              FROM game.taixiu_md5_round AS c
             WHERE c.round_id = $1 AND c.game_id = $2
               FOR NO KEY UPDATE
            """))
        {
            commitment.Parameters.Add(Bigint(batch.RoundId));
            commitment.Parameters.Add(Smallint(gameId));
            await using var reader = await commitment.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Round {batch.RoundId} of game {gameId} has no commitment: it takes no bet.");
            }

            book = new Md5Book(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(5));
            reserve = reader.GetInt64(2);
            caps = new Md5Limits(reader.GetInt64(3), reader.GetInt64(4));
        }

        var playerBalances = balances
            .Where(b => b.Key != escrow && b.Key != house)
            .ToDictionary(b => playerOfAccount[b.Key], b => b.Value);
        var admission = Md5BetAdmission.Decide(
            batch.Bets, open, minimumStake, caps, live, sides, staked, playerBalances, book, reserve);
        var taken = admission.Decisions.Where(d => d.Accepted).ToList();
        var refused = admission.Decisions.Where(d => !d.Accepted).ToDictionary(d => d.Request.RequestId, d => d.Refusal);
        if (taken.Count == 0)
        {
            throw new NothingTakenException(new BetBatchOutcome(new Dictionary<Guid, BetReceipt>(), refused));
        }

        // Per player: side, stake and count of the bets taken — each at the amount it was taken at (an all-in's is the balance it found).
        var byPlayer = taken
            .GroupBy(d => d.Request.PlayerId)
            .Select(g => (Player: g.Key, Side: g.First().Request.Side, Stake: g.Sum(d => d.Amount), Count: g.Count(), New: !sides.ContainsKey(g.Key)))
            .ToList();

        var stakes = new Dictionary<long, long>();
        await using (var upsert = context.CreateCommand(
            """
            INSERT INTO game.round_player AS p (round_id, player_id, side, stake, bets)
            SELECT $1, v.player_id, v.side, v.stake, v.bets
              FROM unnest($2::bigint[], $3::smallint[], $4::bigint[], $5::integer[]) AS v(player_id, side, stake, bets)
            ON CONFLICT (round_id, player_id) DO UPDATE
               SET stake = p.stake + EXCLUDED.stake, bets = p.bets + EXCLUDED.bets
             WHERE p.side = EXCLUDED.side
            RETURNING p.player_id, p.stake
            """))
        {
            upsert.Parameters.Add(Bigint(batch.RoundId));
            upsert.Parameters.Add(Bigints(byPlayer.Select(p => p.Player)));
            upsert.Parameters.Add(Smallints(byPlayer.Select(p => (short)p.Side)));
            upsert.Parameters.Add(Bigints(byPlayer.Select(p => p.Stake)));
            upsert.Parameters.Add(Integers(byPlayer.Select(p => p.Count)));
            await using var reader = await upsert.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                stakes[reader.GetInt64(0)] = reader.GetInt64(1);
            }
        }

        if (stakes.Count != byPlayer.Count)
        {
            throw new InvalidOperationException($"Round {batch.RoundId}: {byPlayer.Count - stakes.Count} positions were not written.");
        }

        await using (var insert = context.CreateCommand(
            """
            INSERT INTO game.bet (request_id, round_id, player_id, login_id, side, amount)
            SELECT v.request_id, $1, v.player_id, v.login_id, v.side, v.amount
              FROM unnest($2::uuid[], $3::bigint[], $4::bigint[], $5::smallint[], $6::bigint[])
                   WITH ORDINALITY AS v(request_id, player_id, login_id, side, amount, arrival)
             ORDER BY v.arrival
            """))
        {
            insert.Parameters.Add(Bigint(batch.RoundId));
            insert.Parameters.Add(Uuids(taken.Select(d => d.Request.RequestId)));
            insert.Parameters.Add(Bigints(taken.Select(d => d.Request.PlayerId)));
            insert.Parameters.Add(Bigints(taken.Select(d => d.Request.LoginId)));
            insert.Parameters.Add(Smallints(taken.Select(d => (short)d.Request.Side)));
            insert.Parameters.Add(Bigints(taken.Select(d => d.Amount)));
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var totals = new Dictionary<Side, (long Stake, long Players)>();
        await using (var sideTotals = context.CreateCommand(
            """
            UPDATE game.round_side AS s
               SET stake = s.stake + v.stake, players = s.players + v.players
              FROM unnest($2::smallint[], $3::bigint[], $4::integer[]) AS v(side, stake, players)
             WHERE s.round_id = $1 AND s.side = v.side
            RETURNING s.side, s.stake, s.players
            """))
        {
            var bySide = byPlayer.GroupBy(p => p.Side).ToList();
            sideTotals.Parameters.Add(Bigint(batch.RoundId));
            sideTotals.Parameters.Add(Smallints(bySide.Select(g => (short)g.Key)));
            sideTotals.Parameters.Add(Bigints(bySide.Select(g => g.Sum(p => p.Stake))));
            sideTotals.Parameters.Add(Integers(bySide.Select(g => g.Count(p => p.New))));
            await using var reader = await sideTotals.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                totals[(Side)reader.GetInt16(0)] = (reader.GetInt64(1), reader.GetInt32(2));
            }
        }

        await using (var update = context.CreateCommand(
            "UPDATE game.taixiu_md5_round SET return_tai = $2, return_xiu = $3, reserve = $4 WHERE round_id = $1 AND game_id = $5"))
        {
            update.Parameters.Add(Bigint(batch.RoundId));
            update.Parameters.Add(Bigint(admission.Book.ReturnTai));
            update.Parameters.Add(Bigint(admission.Book.ReturnXiu));
            update.Parameters.Add(Bigint(admission.Reserve));
            update.Parameters.Add(Smallint(gameId));
            if (await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Round {batch.RoundId}: its book was not written.");
            }
        }

        var receipts = taken.ToDictionary(
            d => d.Request.RequestId,
            d => new BetReceipt(stakes[d.Request.PlayerId], totals[d.Request.Side].Stake, totals[d.Request.Side].Players));

        // The escrow takes the stakes and what the reserve grew by, out of the house's capital (a reserve that shrank gives it back). Its
        // balance stays the stakes and the reserve: max(S, max(R_tài, R_xỉu)), which no bet lowers.
        var released = checked(reserve - admission.Reserve);
        var staking = byPlayer.Sum(p => p.Stake);
        var mainOf = playerOfAccount.ToDictionary(p => p.Value, p => p.Key);
        var postings = byPlayer
            .Select(p => new Posting(mainOf[p.Player], -p.Stake))
            .Append(new Posting(escrow, checked(staking - released)))
            .Append(new Posting(house, released))
            .ToList();
        return (postings, new BetBatchOutcome(receipts, refused));
    }

    /// <summary>What the batch writes, all of it — the key is refused for any other content (IntentHash.OfWithinLocked).</summary>
    private static string BatchIntent(BetBatch batch)
    {
        var text = new StringBuilder("taixiu md5 bets round ").Append(batch.RoundId.ToString(CultureInfo.InvariantCulture));
        foreach (var bet in batch.Bets)
        {
            text.Append(CultureInfo.InvariantCulture, $"|{bet.RequestId:N}:{bet.LoginId}:{bet.PlayerId}:{(byte)bet.Side}:{bet.Amount}:{(bet.AllIn ? 1 : 0)}");
        }

        return text.ToString();
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Parameters
    // ---------------------------------------------------------------------------------------------------------------------

    private static int Milliseconds(TimeSpan span) => checked((int)span.TotalMilliseconds);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter Bigints(IEnumerable<long> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = values.ToArray() };

    private static NpgsqlParameter Integers(IEnumerable<int> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer, Value = values.ToArray() };

    private static NpgsqlParameter Smallints(IEnumerable<short> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = values.ToArray() };

    private static NpgsqlParameter Uuids(IEnumerable<Guid> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid, Value = values.ToArray() };

    /// <summary>A transition inside a ledger transaction did not apply: the work rolls everything back.</summary>
    private sealed class TransitionRefusedException(string? state = null)
        : Exception(state is null ? "The round transition did not apply." : $"The round transition did not apply: {state}.");

    /// <summary>The frozen round names an account its settlement or void did not lock: the work rolls everything back.</summary>
    private sealed class LockListOutdatedException() : Exception("The round changed after its accounts to lock were read.");

    /// <summary>Every bet of a batch was refused: the work rolls back, the ledger applies nothing.</summary>
    private sealed class NothingTakenException(BetBatchOutcome outcome) : Exception("Every bet of the batch was refused.")
    {
        public BetBatchOutcome Outcome { get; } = outcome;
    }
}
