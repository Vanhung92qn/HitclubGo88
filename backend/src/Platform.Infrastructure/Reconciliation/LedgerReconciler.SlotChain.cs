using System.Globalization;
using Games.Slots;
using Npgsql;
using NpgsqlTypes;
using static Platform.Infrastructure.Reconciliation.LedgerReconciler;

namespace Platform.Infrastructure.Reconciliation;

// A big slot whose free spins play a chain of their own (Hải Tặc, docs/THIET-KE-SLOT-LON.md HT7-HT9): each free spin is drawn from the state
// its chain was in - the reels its Wilds had stuck, its multiplier - and leaves the next state on its own row (V226). The checks of
// LedgerReconciler.Slots.cs follow the count of free spins from spin to spin; this one follows the state, and reads each spin again by the
// version's own rules, as Keno's rounds are settled again from their balls.
public sealed partial class SlotsReconciliation
{
    /// <summary>How far back a chain's free spins are read again: as Keno's rounds, what one run reads stays small.</summary>
    private static readonly TimeSpan SlotChainWindow = TimeSpan.FromDays(2);

    /// <summary>
    /// <see cref="ReconciliationCheck.SlotChainPlaysAsItsStateSays"/>: every free spin of a chain within the window is read again from the state the
    /// spin before it left (its link, <c>free_spins_from</c>: a free spin's own row, or the multiplier the paid spin's symbols awarded and no reel
    /// stuck) - its grid is one that state can show, it was paid at the state's multiplier, it left the reels the rules stick, and its lines paid
    /// what the chain's own table says. Every player's free spins that wait keep the state the spin that last changed them left. A link or a
    /// last spin the compaction took is not judged; a row the rules cannot read is a violation, never the end of the run. A chain's free
    /// spin takes no lever (HT15): one that says it was forced or lost to the auto-lose, or that an operator's order names as applied, is
    /// a violation too - the order belonged to the player's next paid spin.
    /// </summary>
    /// <returns>The free spins it judged: the rows of its line in the run's timing.</returns>
    private static async Task<int> CollectSlotChainsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ICollection<ReconciliationViolation> violations,
        CancellationToken cancellationToken)
    {
        short[] games = [.. SlotMachines.All.Where(machine => machine.Chain is not null).Select(machine => machine.GameId)];
        if (games.Length == 0)
        {
            return 0;
        }

        var broken = new List<(long Subject, string Detail)>();
        var spins = 0;
        await using (var command = new NpgsqlCommand(
            """
            SELECT s.id, s.game_id, s.stake, s.lines, s.symbols, s.won, s.paid_lines, s.sticky_reels, s.multiplier,
                   p.free_spin, p.stake, p.lines, p.symbols, p.sticky_reels, p.multiplier, s.outcome_from
              FROM game.slot_spin AS s
              JOIN game.slot_spin AS p ON p.id = s.free_spins_from
             WHERE s.game_id = ANY ($1) AND s.free_spin AND s.created_at > now() - $2 * interval '1 millisecond'
             ORDER BY s.id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = games });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)SlotChainWindow.TotalMilliseconds });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                spins++;
                var id = reader.GetInt64(0);
                var machine = SlotMachines.Of(reader.GetInt16(1))!;
                var chain = machine.Chain!;
                var stake = reader.GetInt64(2);
                var lines = ChainLines(reader.GetFieldValue<short[]>(3));
                var symbols = reader.GetFieldValue<short[]>(4);
                string? detail;
                try
                {
                    var beforeStake = reader.GetInt64(10);
                    var beforeLines = ChainLines(reader.GetFieldValue<short[]>(11));
                    var beforeSymbols = reader.GetFieldValue<short[]>(12);
                    var source = reader.GetInt16(15);
                    detail = !ChainReadable(machine, stake, lines, symbols) || !ChainReadable(machine, beforeStake, beforeLines, beforeSymbols)
                        ? ChainSaid($"free spin {id} cannot be read again: its stake, lines or grid, or those of the spin before it, are none of game {machine.GameId}")
                        : source != (short)OutcomeSource.Drawn
                            ? ChainSaid($"free spin {id} of a chain says it came from source {source}: a chain's free spins take no lever")
                            : ChainCheckedFrom(id, machine, chain, reader.GetBoolean(9), beforeStake, beforeLines, beforeSymbols, reader.GetInt16(13), reader.GetInt16(14), symbols, stake, lines, reader.GetInt64(5), reader.GetFieldValue<short[]>(6), reader.GetInt16(7), reader.GetInt16(8));
                }
                catch (Exception unreadable) when (unreadable is ArgumentException or IndexOutOfRangeException or InvalidOperationException or OverflowException)
                {
                    detail = ChainSaid($"free spin {id} cannot be read again from what it stores: {unreadable.Message}");
                }

                if (detail is not null)
                {
                    broken.Add((id, detail));
                }
            }
        }

        await using (var command = new NpgsqlCommand(
            """
            SELECT f.player_id, f.game_id, f.stake, f.sticky_reels, f.multiplier, s.id, s.free_spin, s.stake, s.lines, s.symbols, s.sticky_reels, s.multiplier
              FROM game.slot_free_spin AS f
              JOIN game.slot_spin AS s ON s.id = f.last_spin_id
             WHERE f.game_id = ANY ($1) AND f.remaining > 0
             ORDER BY f.player_id, f.game_id, f.stake
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = games });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var player = reader.GetInt64(0);
                var kept = new ChainState(reader.GetInt16(3), reader.GetInt16(4));
                string? detail;
                try
                {
                    var machine = SlotMachines.Of(reader.GetInt16(1))!;
                    var lastStake = reader.GetInt64(7);
                    var lastLines = ChainLines(reader.GetFieldValue<short[]>(8));
                    var lastSymbols = reader.GetFieldValue<short[]>(9);
                    if (!reader.GetBoolean(6) && !ChainReadable(machine, lastStake, lastLines, lastSymbols))
                    {
                        detail = ChainSaid($"the free spins of player {player} at game {machine.GameId} cannot be read again: their last spin {reader.GetInt64(5)} is none of the game's");
                    }
                    else
                    {
                        var left = reader.GetBoolean(6)
                            ? new ChainState(reader.GetInt16(10), reader.GetInt16(11))
                            : ChainState.Opened(machine.Evaluate(lastSymbols, lastStake, lastLines).FreeSpinMultiplier);
                        detail = kept == left
                            ? null
                            : ChainSaid($"player {player} keeps {ChainWords(kept)} at game {reader.GetInt16(1)}, stake {reader.GetInt64(2)}; the spin that last changed it ({reader.GetInt64(5)}) left {ChainWords(left)}");
                    }
                }
                catch (Exception unreadable) when (unreadable is ArgumentException or IndexOutOfRangeException or InvalidOperationException or OverflowException)
                {
                    detail = ChainSaid($"the free spins of player {player} at game {reader.GetInt16(1)} cannot be read again from their last spin {reader.GetInt64(5)}: {unreadable.Message}");
                }

                if (detail is not null)
                {
                    broken.Add((player, detail));
                }
            }
        }

        // An operator's order applied to a chain's free spin: it was the player's next paid spin's (HT15). A spin compacted is not judged.
        await using (var command = new NpgsqlCommand(
            """
            SELECT s.id, f.id
              FROM game.slot_force AS f
              JOIN game.slot_spin AS s ON s.id = f.applied_spin_id
             WHERE s.game_id = ANY ($1) AND s.free_spin
             ORDER BY s.id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = games });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                broken.Add((reader.GetInt64(0), ChainSaid($"order {reader.GetInt64(1)} was applied to free spin {reader.GetInt64(0)} of a chain: it was the player's next paid spin's")));
            }
        }

        var listed = 0;
        foreach (var (subject, detail) in broken)
        {
            if (listed == MaxListedPerCheck)
            {
                violations.Add(new ReconciliationViolation(
                    ReconciliationCheck.SlotChainPlaysAsItsStateSays,
                    null,
                    ChainSaid($"{broken.Count - listed} more violations of {ReconciliationCheck.SlotChainPlaysAsItsStateSays} are not listed")));
                break;
            }

            violations.Add(new ReconciliationViolation(ReconciliationCheck.SlotChainPlaysAsItsStateSays, subject, detail));
            listed++;
        }

        return spins;
    }

    /// <summary>
    /// A free spin judged from the state the spin before it left: that free spin's own columns, or the multiplier the paid spin's symbols
    /// awarded and no reel stuck.
    /// </summary>
    private static string? ChainCheckedFrom(
        long id, ISlotMachine machine, IFreeSpinChain chain, bool fromFree, long beforeStake, int[] beforeLines, short[] beforeSymbols, short fromStuck, short fromMultiplier,
        short[] symbols, long stake, int[] lines, long won, short[] paidLines, short stuck, short multiplier)
    {
        var state = fromFree
            ? new ChainState(fromStuck, fromMultiplier)
            : ChainState.Opened(machine.Evaluate(beforeSymbols, beforeStake, beforeLines).FreeSpinMultiplier);
        return !chain.AcceptsFree(symbols, state)
            ? ChainSaid($"free spin {id}: its grid is not one its chain can show from {ChainWords(state)}")
            : ChainJudged(id, chain, state, symbols, stake, lines, won, paidLines, stuck, multiplier);
    }

    /// <summary>Whether a row's stake, lines and grid are ones the game has, so its rules can read them at all.</summary>
    private static bool ChainReadable(ISlotMachine machine, long stake, int[] lines, short[] symbols) =>
        machine.TotalBet(stake, lines) is not null && symbols.Length == LineGrid.Rows * machine.Lines[0].Count;

    /// <summary>What a free spin read again from its state should have been, against what its row says; null when the two agree.</summary>
    private static string? ChainJudged(
        long id, IFreeSpinChain chain, ChainState state, short[] symbols, long stake, int[] lines, long won, short[] paidLines, short stuck, short multiplier)
    {
        var paid = chain.EvaluateFree(symbols, stake, lines, state.Multiplier);
        var after = chain.After(state, symbols);
        if (multiplier != state.Multiplier || stuck != after.StickyReels)
        {
            return ChainSaid($"free spin {id} found {ChainWords(state)} and left {ChainWords(after)}, its row says stuck {stuck} at ×{multiplier}");
        }

        return won == paid.Won && paidLines.Select(line => (int)line).SequenceEqual(paid.Lines.Select(line => line.Line))
            ? null
            : ChainSaid($"free spin {id}: its lines paid {won} on {paidLines.Length} lines, its chain's table says {paid.Won} on {paid.Lines.Count}");
    }

    private static int[] ChainLines(short[] lines) => [.. lines.Select(line => (int)line)];

    private static string ChainWords(ChainState state) => ChainSaid($"stuck {state.StickyReels} at ×{state.Multiplier}");

    private static string ChainSaid(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
