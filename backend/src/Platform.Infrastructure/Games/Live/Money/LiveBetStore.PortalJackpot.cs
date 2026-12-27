using System.Data;
using Npgsql;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>
/// The portal's own jackpot of one live game, on the shared jackpot (docs/THIET-KE-HU.md §13.10: 2305, 2306) — never the livestream jackpot of
/// §5.14 (<see cref="LiveJackpotStore"/>), which shares what a source popped. The host gives it: whether it runs, and what the game's virtual
/// table staked in a round.
/// </summary>
public interface ILivePortalJackpot
{
    /// <summary>The game whose jackpot this is.</summary>
    short GameId { get; }

    /// <summary>The jackpot runs on this host (<see cref="JackpotSwitch"/>): off, no round adds to it and no ask is decided.</summary>
    bool Runs { get; }

    /// <summary>
    /// What the virtual table staked in our <paramref name="round"/> and whom it named on each gate — a gate as the rules number it —,
    /// <see cref="JackpotClose.Nothing"/> when it shows nobody; null when this host cannot say (its names or settings are not read yet): the
    /// round then takes no part in the jackpot. Called inside a database transaction: in memory, quick, no I/O, no wait.
    /// </summary>
    JackpotClose? AtClose(LiveBetRoundRecord round);

    /// <summary>
    /// The players' shares of a pop of the table's source were paid after its round's result was told (<see cref="LiveBetStore.PaySourcePopsAsync"/>):
    /// the round showed no pop, so the table says it now. After the money: it must not throw, nor wait. A test double tells nobody.
    /// </summary>
    void PaidLate(LiveSourcePopPaid paid) { }
}

public sealed partial class LiveBetStore
{
    /// <summary>
    /// The portal's jackpot of a closed round whose Dealer result is in, before its settlement (docs/THIET-KE-HU.md §13.10), in two steps, both
    /// safe to run again:
    /// <list type="number">
    /// <item>One transaction, the round's row locked in it: the round adds to the pool once and its ask, if any, is decided
    /// (<see cref="JackpotStore.CloseRoundWithinAsync(NpgsqlConnection, NpgsqlTransaction, short, long, long, long, IReadOnlyDictionary{int, IReadOnlyList{JackpotStake}}, bool, JackpotClose, Func{int, IReadOnlyList{int}}, CancellationToken)"/>)
    /// over the players' stakes and the virtual table's. A pop that pays a player marks the round <c>jackpot_paid</c> (V389) in the same
    /// transaction: no freeze and no operator voids a round whose stakes were paid a pop. Skipped while the jackpot is off, when the rules
    /// cannot settle the round on that result (it is refunded), or when the host cannot say what its table showed.</item>
    /// <item>The players' shares paid from the house's capital, one ledger transfer keyed by the pop
    /// (<see cref="JackpotStore.PayWalletSharesAsync"/>) — whether this call decided the pop or an earlier one did, and with the jackpot
    /// switched off since: a pop decided is a pop paid.</item>
    /// </list>
    /// While the table shows its source's jackpot (<see cref="LiveSourceJackpotStore"/>) the portal's own rests: no round adds to it, no ask pops
    /// it; the source's own pops are shared by <see cref="ShareSourcePopAsync"/>.
    /// The caller settles the round only once this returned: what it throws is tried again next turn, the round waiting. Decided here and not
    /// at the close of the bets: a round may still be refunded until its result is in, and a refunded round pops nothing — its ask is cancelled
    /// by the next round's decision.
    /// </summary>
    /// <returns>What came of the round's ask, when this call decided it; null when there was none, or nothing to decide.</returns>
    public async Task<JackpotPop?> DecidePortalJackpotAsync(LiveLease lease, long roundId, ILivePortalJackpot jackpot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(jackpot);
        if (jackpot.GameId != lease.GameId)
        {
            throw new ArgumentException($"The jackpot of game {jackpot.GameId} decides no round of game {lease.GameId}.", nameof(jackpot));
        }

        var decided = jackpot.Runs ? await DecideWithinOneTransactionAsync(lease, roundId, jackpot, cancellationToken).ConfigureAwait(false) : null;
        await JackpotStore.PayWalletSharesAsync(dataSource, ledger, lease.GameId, roundId, cancellationToken, ofSource: false).ConfigureAwait(false);
        return decided;
    }

    private async Task<JackpotPop?> DecideWithinOneTransactionAsync(LiveLease lease, long roundId, ILivePortalJackpot jackpot, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        // The settlement's own conditions: closed, the Dealer's result recorded after our close, the lease held. The row stays locked: the
        // round is neither settled nor frozen until this commits.
        LiveBetRoundRecord round;
        string resultRaw;
        await using (var look = new NpgsqlCommand(
            $"""
            SELECT {RoundColumns}, l.result_raw
              FROM game.live_bet_round AS r
              JOIN game.live_round AS l ON l.game_id = r.game_id AND l.session_id = r.session_id
             WHERE r.id = $4 AND r.game_id = $3 AND r.status = {(short)LiveBetRoundStatus.Closed}
               AND l.phase = 2 AND l.result_recorded_at >= r.closes_at AND {HeldBy("$1", "$2", "$3")}
               FOR UPDATE OF r
            """,
            connection,
            transaction))
        {
            AddLease(look, lease);
            look.Parameters.Add(Bigint(roundId));
            await using var reader = await look.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            round = RoundOf(reader);
            resultRaw = reader.GetString(12);
        }

        // The table shows its source's jackpot (V812): the portal's own rests — nothing is added, and an ask still standing from before is cancelled.
        if (await LiveSourceJackpotStore.ReadPoolWithinAsync(connection, transaction, lease.GameId, cancellationToken).ConfigureAwait(false) is not null)
        {
            var cancelled = await JackpotStore.CancelAsksWithinAsync(
                connection, transaction, lease.GameId, roundId, "Bàn đang hiện hũ của HITCLUB — lệnh nổ bị huỷ.", cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return cancelled;
        }

        var (staked, wallets) = await ReadWalletStakesAsync(connection, transaction, roundId, cancellationToken).ConfigureAwait(false);

        // Only a round its rules settle on this result (CanSettleAsync): one they cannot is refunded, and a refunded round pops nothing.
        var stakes = wallets.SelectMany(gate => gate.Value.Select(stake => new LiveStake(stake.PlayerId, checked((short)gate.Key), stake.Amount)));
        if (catalog.RulesOf(lease.GameId) is not { } rules
            || LiveSettlement.TrySettle(rules, resultRaw, [.. stakes]) is null
            || ShownSafely(jackpot, round) is not { } shown)
        {
            return null;
        }

        var decided = await JackpotStore.CloseRoundWithinAsync(
            connection,
            transaction,
            lease.GameId,
            roundId,
            round.SessionId,
            staked,
            wallets,
            forced: false,
            shown,
            // The pop lays no result here — it is the Dealer's —: the history keeps the round's own, a digit an element ("456": 4, 5, 6).
            _ => ResultsOf(resultRaw),
            cancellationToken).ConfigureAwait(false);

        if (decided is { Status: JackpotPopStatus.Popped } && wallets.GetValueOrDefault(decided.Gate) is { Count: > 0 })
        {
            await MarkPaidAJackpotAsync(connection, transaction, roundId, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return decided;
    }

    /// <summary>Marks a closed round as one whose players a pop pays: no freeze and no operator voids it any more (V389).</summary>
    private static async Task MarkPaidAJackpotAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, CancellationToken cancellationToken)
    {
        await using var mark = new NpgsqlCommand(
            $"""
            UPDATE game.live_bet_round AS r SET jackpot_paid = true
             WHERE r.id = $1 AND r.status = {(short)LiveBetRoundStatus.Closed} AND NOT r.jackpot_paid
            """,
            connection,
            transaction);
        mark.Parameters.Add(Bigint(roundId));
        if (await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Live round {roundId}: popped, but not marked paid a jackpot.");
        }
    }

    /// <summary>The Dealer's result as a pop keeps it, a digit an element.</summary>
    private static int[] ResultsOf(string resultRaw) => [.. resultRaw.Select(digit => digit - '0')];

    /// <summary>What the host's table says of the round; a fault of it is "cannot say": it never holds the round's settlement up.</summary>
    private static JackpotClose? ShownSafely(ILivePortalJackpot jackpot, LiveBetRoundRecord round)
    {
        try
        {
            return jackpot.AtClose(round);
        }
#pragma warning disable CA1031 // As a lane's guests at the close (AskSafely): the players' money goes on without the jackpot.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    /// <summary>The players' stakes of a closed round: their sum, and each player's on each gate. Read after the round's row is locked.</summary>
    private static async Task<(long Staked, Dictionary<int, IReadOnlyList<JackpotStake>> ByGate)> ReadWalletStakesAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, CancellationToken cancellationToken)
    {
        await using var bets = new NpgsqlCommand(
            """
            SELECT b.gate, b.player_id, p.display_name, sum(b.amount)::bigint
              FROM game.live_bet AS b
              JOIN identity.player AS p ON p.id = b.player_id
             WHERE b.round_id = $1
             GROUP BY b.gate, b.player_id, p.display_name
             ORDER BY b.gate, b.player_id
            """,
            connection,
            transaction);
        bets.Parameters.Add(Bigint(roundId));
        long staked = 0;
        var byGate = new Dictionary<int, List<JackpotStake>>();
        await using (var reader = await bets.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var gate = (int)reader.GetInt16(0);
                if (!byGate.TryGetValue(gate, out var stakes))
                {
                    byGate[gate] = stakes = [];
                }

                var amount = reader.GetInt64(3);
                stakes.Add(new JackpotStake(reader.GetInt64(1), reader.GetString(2), amount, Wallet: true));
                staked = checked(staked + amount);
            }
        }

        return (staked, byGate.ToDictionary(gate => gate.Key, gate => (IReadOnlyList<JackpotStake>)gate.Value));
    }
}
