using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tables;

// A table of the TABLE STACK (docs/THIET-KE-VI-BAN.md §8 K1–K3; Liêng): a seat's chips are bought into its player's table
// stack (699) and stay there across rounds; a seat is dealt in with the game's least chips to be dealt at least (a stake;
// Poker two); a seat short of that at a waiting table keeps its place a while — its page opens the top-up by itself — and
// then leaves, its sitting's end cashing its chips out (the store's EndSeatAsync, from the registry writer).
internal sealed partial class TableActor
{
    /// <summary>
    /// The seat may be dealt in, by its money as the table last learnt it: always at a table that holds per round (the hold
    /// decides, under its lock); with the least chips to be dealt (<see cref="TableEntry.LeastDealt"/>) at one of the table
    /// stack (the deal decides again, under the stacks' locks).
    /// </summary>
    private bool Dealable(Seat seat) => _buyIn is not { } buyIn || seat.Chips >= buyIn.LeastDealt(_stake);

    /// <summary>
    /// A buy-in (699, K1): ONE ledger transaction (<see cref="ITableMoney.BuyInAsync"/>) under the sitting's next number,
    /// awaited in this turn and sent again unchanged while its outcome is not known. The seat's chips are told to the whole
    /// table only after its COMMIT, as it wrote them (CLAUDE.md rule 19).
    /// </summary>
    /// <remarks>
    /// While a round is played, a seat of it — or any seat that has chips — buys nothing: its page sends the command by
    /// itself at a snapshot of a round on (probe L7), and its sender is told the chips it has, with no word (§11 Q-C). A
    /// seat with NO chips that only watches buys: no round holds it (the store looks again, under the lock of its stack).
    /// </remarks>
    private async ValueTask OnBuyInAsync(Seat seat, JsonObject body, CancellationToken stop)
    {
        var rules = _buyIn ?? throw new InvalidOperationException("A buy-in at a table that holds per round.");
        if (!FrameValues.TryInteger(body["m"], out var amount) || amount <= 0 || amount > MostHold)
        {
            _metrics.BuyIn("dropped: no amount");
            _audience.Tell(seat.Place, TableFrames.Error(TableWords.Busy));
            return;
        }

        if (_stage == Stage.Playing && (seat.Dealt || seat.Chips > 0))
        {
            _metrics.BuyIn("echoed: a round on");
            _audience.Tell(seat.Place, TableFrames.BoughtIn(seat.PlayerId, seat.Chips));
            return;
        }

        var least = rules.LeastBuyIn(_stake);
        var most = rules.MostBuyIn(_stake);
        var request = new BuyInRequest(_host, TableId, _game.GameId, seat.RowId, seat.Place, seat.PlayerId, seat.BuyIns, amount, least, most);
        var (outcome, _) = await UntilKnownAsync("buy-in", 0, () => _money.BuyInAsync(request, stop), stop);

        // A known answer SPENDS the number, whichever it is: a refusal is remembered under it (the contract's words).
        seat.BuyIns++;
        switch (outcome)
        {
            case MoneyOutcome<BoughtIn, BuyInRefusal>.Applied applied:
                seat.Chips = applied.Value.Chips;
                seat.Shown = Posted(seat.Shown, applied.Value.Balance);
                if (Dealable(seat))
                {
                    seat.ShortSince = null;
                }

                _metrics.BuyIn("applied");
                _audience.TellAll(TableFrames.BoughtIn(seat.PlayerId, seat.Chips));
                if (seat.InviteOwed)
                {
                    seat.InviteOwed = false;
                    if (_stage == Stage.Waiting && !seat.Ready)
                    {
                        Invite(seat);
                    }
                }

                return;
            case MoneyOutcome<BoughtIn, BuyInRefusal>.Refused { Why: BuyInRefusal.InRound }:
                // A round holds the player's chips after all — the store's look, under the lock: as above, no word.
                _metrics.BuyIn("echoed: in a round");
                _audience.Tell(seat.Place, TableFrames.BoughtIn(seat.PlayerId, seat.Chips));
                return;
            case MoneyOutcome<BoughtIn, BuyInRefusal>.Refused refused:
                _metrics.BuyIn($"refused: {refused.Why}");
                _audience.Tell(seat.Place, TableFrames.Error(BuyInWords(refused.Why, least, most)));
                return;
            case MoneyOutcome<BoughtIn, BuyInRefusal>.Invalid invalid:
                // Nothing was written: a fault somewhere, told as one; the table goes on.
                _metrics.BuyIn("invalid");
                SayMoneyFault(0, "buy-in", "invalid", invalid.Detail);
                _audience.Tell(seat.Place, TableFrames.Error(TableWords.Busy));
                return;
            case MoneyOutcome<BoughtIn, BuyInRefusal>.Conflict conflict:
                // The number of THIS sitting holds another buy-in: what the seat shows may be wrong until the next deal
                // reads its chips under the lock — and the next number is the seat's next buy-in.
                _metrics.BuyIn("conflict");
                SayMoneyFault(0, "buy-in", "conflict", $"ledger transaction {conflict.AppliedTransactionId}");
                _audience.Tell(seat.Place, TableFrames.Error(TableWords.Busy));
                return;
            default:
                throw new InvalidOperationException($"A buy-in answered {outcome.GetType().Name}.");
        }
    }

    /// <summary>
    /// The buy-in a seat's JoinRoom carried (<see cref="TableCommands.BuyInAtJoin"/>; docs/cong/go88/THIET-KE-BAN-CHOI.md §8, B2b): the
    /// socket hands it right after the join, and it is bought as the seat's own 699 (<see cref="OnBuyInAsync"/>) — its sitting's next
    /// number, one transaction, the same words, the same rule in mid-round — when it is the FIRST of the sitting. A seat that bought
    /// already, or has chips, joined again (the same frame twice, a join back): it buys nothing and reads its chips, as a 699 does in a
    /// round. A refusal sits the seat with no chips, its page told why; the short rule takes it from there (<see cref="ApplyShortRule"/>).
    /// </summary>
    /// <remarks>
    /// A seat buys more with its 699, never with a join: the generation-B page tops up from the table's own button
    /// (LiengController.ts:1264-1268, 285-303; PokerController.ts:1338-1342; XiToController.ts:1458-1465), and joins with chips only
    /// from a booking, before it sits (BaseScene.ts:393-416) — docs/cong/go88/HOP-DONG-BAN-CHOI.md §2.5.
    /// </remarks>
    private async ValueTask OnBuyInAtJoinAsync(Seat seat, JsonObject body, CancellationToken stop)
    {
        if (_buyIn is null)
        {
            // A table that holds per round: the join's {m} means nothing at it.
            _metrics.BuyIn("dropped: a join's at a table that holds per round");
            return;
        }

        if (seat.BuyIns > 0 || seat.Chips > 0)
        {
            _metrics.BuyIn("echoed: joined again");
            _audience.Tell(seat.Place, TableFrames.BoughtIn(seat.PlayerId, seat.Chips));
            return;
        }

        await OnBuyInAsync(seat, body, stop);
    }

    /// <summary>What a seat reads of a buy-in that was refused.</summary>
    private static string BuyInWords(BuyInRefusal why, long least, long most) => why switch
    {
        BuyInRefusal.GameClosed => TableWords.GameClosed,
        BuyInRefusal.BelowLeast => TableWords.BuyInBelowLeast(least),
        BuyInRefusal.AboveMost => TableWords.BuyInAboveMost(most),
        BuyInRefusal.CannotCover => TableWords.BuyInCannotCover,
        _ => TableWords.Busy,
    };

    /// <summary>
    /// K3, the rule of a SHORT seat at a waiting table of the table stack — fewer chips than the least dealt: it keeps its place
    /// <see cref="TablePolicy.ShortSeatKept"/> from the moment the table found it so, for its page's top-up; then it
    /// leaves with its words (§11 Q-D), and its sitting's end cashes its chips out. A buy-in that makes it whole ends the count.
    /// </summary>
    /// <returns>True when the seat was removed.</returns>
    private bool ApplyShortRule(Seat seat, long now)
    {
        if (Dealable(seat))
        {
            seat.ShortSince = null;
            return false;
        }

        if (seat.ShortSince is not { } since)
        {
            seat.ShortSince = now;
            return false;
        }

        if (Since(since, now) < _policy.ShortSeatKept)
        {
            return false;
        }

        _metrics.Policy("seat short of chips");
        RemoveSeat(seat, TableWords.NotEnoughChips);
        return true;
    }

    /// <summary>
    /// A seat's row as the GAME draws it in its own snapshot (<see cref="ITableGame.Snapshot"/>): what 200 tells everybody
    /// of a seat that sat down — a page of the family BaseBettingGame reads the same fields in both (Liêng's <c>As</c>,
    /// <c>rM</c>). A game that draws the plain row (Tiến Lên) gives the 200 it always had, byte for byte.
    /// </summary>
    private JsonObject GameRow(Seat seat)
    {
        var phase = _stage is Stage.Waiting or Stage.Showing ? TablePhase.Waiting : TablePhase.Playing;
        var snapshot = _game.Snapshot(Plain(phase) with { Players = [Row(seat)] });
        if (snapshot.Count == 2 && snapshot[1] is JsonObject body && body["ps"] is JsonArray { Count: 1 } rows && rows[0] is JsonObject row)
        {
            return row;
        }

        throw new InvalidOperationException($"Game {_game.GameId} drew a snapshot of one seat without that seat's row.");
    }
}
