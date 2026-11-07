using Games.XiDach;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Games.XiDach;

/// <summary>
/// The admin's levers on the dealer's cards (docs/THIET-KE-XI-HOANG-GIA.md §18, the owner's Q22), read inside the deal's and the plan's own
/// transactions once the table's row is locked: a table's set result at its next deal with a main stake (the dealer's two first cards),
/// then at that round's plan (the cards it draws); without one, auto-lose at the plan. Only while public sign-up is closed (the lab gate,
/// docs/TINH-NANG-CHO-PHEP.md). Every lever runs after a savepoint: a statement the database refuses, or a set result the rules refuse,
/// rolls back to it and the dealer's cards are the fair draw's — a failing brake fails closed (CLAUDE.md rule 16); a set result not taken
/// stays pending for the table's next deal. No money moves at a lever: the round is then laid, settled and reconciled like any other.
/// </summary>
public sealed partial class XiDachRoundStore
{
    /// <summary>The levers' choices and the auto-lose roll: money is decided, so the operating system's generator (CLAUDE.md rule 15).</summary>
    private static readonly CryptoRandomSource LeverRandom = new();

    private static readonly Action<ILogger, long, string, Exception?> LeversRefused = LoggerMessage.Define<long, string>(
        LogLevel.Error, default, "Xi Dach: the levers of round {RoundId} were refused at the {Step}: the dealer's cards are the fair draw's, a set result not taken left pending");

    /// <summary>What a deal or a plan rolls back to when a lever is refused.</summary>
    private const string LeverSavepoint = "xidach_levers";

    /// <summary>Why a set result's dealer could not be dealt: told on the admin's page.</summary>
    private const string NoFirstTwo = "Bộ bài không còn hai lá cho kết cục này — hai lá đầu nhà cái chia ngẫu nhiên.";

    /// <summary>Why a set result applied at the deal was not played at the plan: public sign-up opened in between (the lab gate closed).</summary>
    private const string LeversTurnedOff = "Đăng ký đã mở trước lượt nhà cái: cần gạt tắt — nhà cái rút ngẫu nhiên.";

    /// <summary>The lab gate: the levers act only while public sign-up is closed, and never without a configuration (tests).</summary>
    private bool LeversOn => configuration is not null && IdentityOptions.RegistrationClosed(configuration);

    private ILogger Logger => logger ?? NullLogger.Instance;

    /// <summary>A set result read for a deal or a plan: its row and what it asks.</summary>
    private sealed record SetResult(long Id, DealerTarget Target, bool? Reached);

    /// <summary>
    /// What the levers did at a deal: the set result it took (none: no lever), the dealer's two cards it chose (none: the deck lacked
    /// them, the fair two are dealt), and — decided there — whether the dealer ends as set, and why not.
    /// </summary>
    private sealed record DealLever(long? OrderId, IReadOnlyList<Card>? Dealer, bool? Reached, string? Reason)
    {
        public static readonly DealLever None = new(null, null, null, null);
    }

    /// <summary>What the levers did at a plan: the set result it played (none: auto-lose or no lever), the dealer's turn it chose (none: the fair one), whether the set result was reached, why not.</summary>
    private sealed record PlanLever(long? OrderId, DealerPlan? Plan, bool? Reached, string? Reason)
    {
        public static readonly PlanLever None = new(null, null, null, null);
    }

    private static async Task SavepointAsync(Sql sql, CancellationToken cancellationToken)
    {
        await using var save = sql($"SAVEPOINT {LeverSavepoint}");
        await save.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task RollbackToSavepointAsync(Sql sql, CancellationToken cancellationToken)
    {
        await using var rollback = sql($"ROLLBACK TO SAVEPOINT {LeverSavepoint}");
        await rollback.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The deal's lever: the table's pending set result — taken FOR UPDATE SKIP LOCKED, so the deal never waits on an admin cancelling it
    /// right now (that set result is then the next deal's to take, or gone) — and the dealer's two cards it asks, chosen among the cards the
    /// players' were not (<see cref="DealerLevers.FirstTwo"/>). A set result the rules refuse throws (<see cref="DealerTarget.Of"/>).
    /// <paramref name="handsOpen"/> false — every hand dealt is a natural: the dealer gets no turn, so a target it would have to draw to is
    /// left pending for the table's next deal rather than spent on a round that cannot show it (the review of 2026-11-06, F2).
    /// </summary>
    private static async Task<DealLever> DealLeverAsync(Sql sql, long tableId, IReadOnlyCollection<Card> players, bool handsOpen, CancellationToken cancellationToken)
    {
        await using var read = sql(
            """
            SELECT o.id, o.kind, o.points, o.pair FROM game.xidach_result_override AS o
             WHERE o.table_id = $1 AND o.status = 1
               FOR UPDATE SKIP LOCKED
            """);
        read.Parameters.Add(Bigint(tableId));
        var order = await ReadSetResultAsync(read, cancellationToken).ConfigureAwait(false);
        if (order is null)
        {
            return DealLever.None;
        }

        var dealer = DealerLevers.FirstTwo(order.Target, players, LeverRandom, handsOpen);
        if (dealer is null && !handsOpen && !order.Target.IsNatural)
        {
            return DealLever.None;
        }

        return dealer is null
            ? new DealLever(order.Id, null, false, NoFirstTwo)
            : new DealLever(order.Id, dealer, order.Target.IsNatural ? true : null, null);
    }

    /// <summary>The set result the deal took, stamped applied to the round — with its outcome when the deal decided it. Exactly one row.</summary>
    private static async Task StampDealAsync(Sql sql, DealLever lever, long roundId, CancellationToken cancellationToken)
    {
        await using var stamp = sql(
            """
            UPDATE game.xidach_result_override
               SET status = 2, round_id = $2, applied_at = clock_timestamp(), reached = $3, reason = $4
             WHERE id = $1 AND status = 1
            """);
        stamp.Parameters.Add(Bigint(lever.OrderId!.Value));
        stamp.Parameters.Add(Bigint(roundId));
        stamp.Parameters.Add(BooleanOrNull(lever.Reached));
        stamp.Parameters.Add(TextOrNull(lever.Reason));
        if (await stamp.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Xi Dach round {roundId}: the set result {lever.OrderId} it took is no longer pending.");
        }
    }

    /// <summary>
    /// The plan's lever, from the dealer's two first cards (no natural) against the hands as they stand now. The set result the deal applied
    /// to this round owns it, reached or not: when the deal left it open, the dealer draws to its target (<see cref="DealerLevers.DrawsFor"/>),
    /// or — no draw can make it — fairly, and it is not reached. Without one, auto-lose: the game's dial (game.result_control) rolled once,
    /// and on a strike the draws that leave the house the most (<see cref="AutoLose.Draws"/>) — when the dealer draws at all.
    /// <paramref name="levers"/> false — public sign-up opened since the deal: nothing is steered, and a set result the deal applied is
    /// written not reached with the reason, so that none is left without its outcome (the review of 2026-11-06, F3).
    /// </summary>
    private static async Task<PlanLever> PlanLeverAsync(
        Sql sql, short gameId, XiDachRoundRow round, IReadOnlyList<XiDachHandRow> hands, IReadOnlyList<Card> firstTwo, bool levers, CancellationToken cancellationToken)
    {
        var open = XiDachRoundRow.PlannedHands(hands);
        IReadOnlyCollection<Card> outCards = [.. hands.SelectMany(h => h.Cards), .. firstTwo];
        SetResult? order;
        await using (var read = sql(
            """
            SELECT o.id, o.kind, o.points, o.pair, o.reached FROM game.xidach_result_override AS o
             WHERE o.round_id = $1 AND o.status = 2
               FOR UPDATE
            """))
        {
            read.Parameters.Add(Bigint(round.Id));
            order = await ReadSetResultAsync(read, cancellationToken).ConfigureAwait(false);
        }

        if (order is not null)
        {
            if (order.Reached is not null)
            {
                return PlanLever.None;
            }

            if (!levers)
            {
                return new PlanLever(order.Id, null, false, LeversTurnedOff);
            }

            var draws = DealerLevers.DrawsFor(order.Target, firstTwo, open, outCards, LeverRandom);
            return draws is null
                ? new PlanLever(order.Id, null, false, MissedReason(order.Target, open))
                : new PlanLever(order.Id, DealerTurns.Lay(firstTwo, open, draws), true, null);
        }

        // Auto-lose weighs a player's money: a round only guests played (§19, Q25) has none, and its dealer draws fairly.
        if (!levers || open.Count == 0 || round.Positions.Count == 0)
        {
            return PlanLever.None;
        }

        int percent;
        await using (var control = sql("SELECT coalesce((SELECT auto_lose_percent FROM game.result_control WHERE game_id = $1), 0)"))
        {
            control.Parameters.Add(Smallint(gameId));
            // coalesce(smallint, 0) comes back as int4 (the literal 0 is int4), so unbox it as int, not short.
            percent = (int)(await control.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        if (percent <= 0 || !AutoLose.Strikes(percent, LeverRandom.NextBelow(100)))
        {
            return PlanLever.None;
        }

        var (stakes, guests, dealerPairs, crosses) = BetsOf(round, hands);
        var forced = AutoLose.Draws(firstTwo, open, stakes, guests, dealerPairs, crosses, outCards, LeverRandom);

        // A dealer that draws nothing whatever comes had no card to choose: nothing was steered.
        return forced.Count == 0 ? PlanLever.None : new PlanLever(null, DealerTurns.Lay(firstTwo, open, forced), null, null);
    }

    /// <summary>
    /// A set result the plan's levers could not play — the database refused their writes, and they rolled back — written not reached with
    /// <paramref name="reason"/>, in a savepoint of its own: refused too, it is left as it was and the plan still commits (the review of
    /// 2026-11-06, F3).
    /// </summary>
    private async Task MarkMissedAsync(Sql sql, long orderId, long roundId, string reason, CancellationToken cancellationToken)
    {
        await SavepointAsync(sql, cancellationToken).ConfigureAwait(false);
        try
        {
            await using var stamp = sql("UPDATE game.xidach_result_override SET reached = false, reason = $2 WHERE id = $1 AND status = 2 AND reached IS NULL");
            stamp.Parameters.Add(Bigint(orderId));
            stamp.Parameters.Add(Text(reason));
            await stamp.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException refused)
        {
            await RollbackToSavepointAsync(sql, cancellationToken).ConfigureAwait(false);
            LeversRefused(Logger, roundId, "plan's mark of its set result", refused);
        }
    }

    /// <summary>The set result the plan played, stamped with whether the dealer ended as set (and why not). Exactly one row.</summary>
    private static async Task StampPlanAsync(Sql sql, PlanLever lever, CancellationToken cancellationToken)
    {
        await using var stamp = sql("UPDATE game.xidach_result_override SET reached = $2, reason = $3 WHERE id = $1 AND status = 2 AND reached IS NULL");
        stamp.Parameters.Add(Bigint(lever.OrderId!.Value));
        stamp.Parameters.Add(Boolean(lever.Reached!.Value));
        stamp.Parameters.Add(TextOrNull(lever.Reason));
        if (await stamp.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Xi Dach set result {lever.OrderId}: its outcome is written already.");
        }
    }

    private static async Task<SetResult?> ReadSetResultAsync(NpgsqlCommand read, CancellationToken cancellationToken)
    {
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var target = DealerTarget.Of((HandKind)reader.GetInt16(1), reader.IsDBNull(2) ? null : reader.GetInt16(2), reader.GetBoolean(3));
        var reached = reader.FieldCount > 4 && !reader.IsDBNull(4) ? reader.GetBoolean(4) : (bool?)null;
        return new SetResult(reader.GetInt64(0), target, reached);
    }

    /// <summary>Why a set result was not reached at the plan: told on the admin's page.</summary>
    private static string MissedReason(DealerTarget target, IReadOnlyList<OpenHand> open) =>
        open.Count == 0
            ? "Mọi tụ đã xong lúc chia: nhà cái không rút, không tới được kết cục này."
            : target is { Kind: HandKind.Point, Points: <= DealerPlan.DrawsOnAtMost } && open.Any(h => h.CardCount == 2)
                ? $"Còn tụ 2 lá: nhà cái tới {DealerPlan.DrawsOnAtMost} điểm vẫn phải rút tiếp, không dừng ở {target.Points} — nhà cái rút ngẫu nhiên."
                : "Không cách rút nào trong các lá còn lại đưa nhà cái tới kết cục này — nhà cái rút ngẫu nhiên.";

    /// <summary>
    /// Every player's hand with its stakes (its dealer count the plan's to fix), the guests' hands — no money of their own (§19) —, the dealer
    /// pair bets and the cross bets: what auto-lose weighs.
    /// </summary>
    private static (IReadOnlyList<HandBets> Hands, IReadOnlyList<GuestHand> Guests, IReadOnlyList<DealerPairBet> DealerPairs, IReadOnlyList<CrossBet> Crosses) BetsOf(
        XiDachRoundRow round, IReadOnlyList<XiDachHandRow> hands) =>
        (
            [.. hands.Where(h => !round.IsGuest(h.Key)).Select(h => new HandBets(
                h.Key,
                h.Cards,
                2,
                round.MainOn(h.Key),
                round.Bets.Where(b => b.PlayerId == h.Key.PlayerId && b.HandNo == h.Key.HandNo && b.Gate == BetGate.PlayerPair).Select(b => b.Total).DefaultIfEmpty(0).Max()))],
            [.. hands.Where(h => round.IsGuest(h.Key)).Select(h => new GuestHand(h.Key.PlayerId, h.Cards, 2))],
            [.. round.Bets.Where(b => b.Gate == BetGate.DealerPair).Select(b => new DealerPairBet(b.PlayerId, b.Total))],
            [.. round.Bets.Where(b => b.Gate == BetGate.Cross).Select(b => new CrossBet(b.PlayerId, b.TargetId!.Value, b.Total))]);

    private static NpgsqlParameter BooleanOrNull(bool? value) =>
        new() { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Boolean, Value = value is { } known ? known : DBNull.Value };

    private static NpgsqlParameter TextOrNull(string? value) =>
        new() { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text, Value = value is null ? DBNull.Value : value };
}
