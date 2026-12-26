using System.Text.Json;
using Games.Slots;
using Platform.Infrastructure.Games.Slots;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B big slots' histories (docs/cong/go88/HOP-DONG-SLOT-LON.md §3.12, §4; THIET-KE-SLOT-LON.md step 4): Thần Tài, 204 to
/// its client and 2204 here, and Tây Du Ký, 218 to its client and 606 here. A bet history is asked with <c>game_id=vgs_&lt;gid&gt;</c>
/// (T075/SlotLSCView.ts:57-75) and a jackpot history with <c>game_id=&lt;gid&gt;</c> (T074/SlotLSHView.ts:34-49), on the paths every
/// generation-B game shares. Both read the same rows, each by its own scene's view.
/// <list type="bullet">
/// <item>No money is stored line by line: each line's pay and the pop's line are read again from the spin's symbols and lines with the
/// machine's own table, against the pop it paid — as SlotSpinStore reads a spin again (the lead, 2026-12-15: no column, no migration).</item>
/// <item>A reading that does not come out as the spin was paid (its lines, its money, its pop) is not shown: the row goes without
/// <c>wls</c>, and a pop's <c>jpWL</c> is empty. The client copes with both (T750/LSCView_ThanTai.ts:91, 101-105).</item>
/// <item>A pop whose spin P7b took kept no lines (game.slot_pop_kept): its line is read across all of the machine's lines, the first
/// that pops as a spin playing them all would have it.</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>Thần Tài's bet history, by the name its client asks with: GAMEID.THAN_TAI (T642/MessageCardGameHandler.ts:160; T749/PopUpSettingThanTai.ts:56-71).</summary>
    private const string ThanTaiHistory = "vgs_204";

    /// <summary>Thần Tài's jackpot history, by the number its client asks with: GAME.THAN_TAI (T642/MessageCardGameHandler.ts:95; T749/PopUpSettingThanTai.ts:72-87).</summary>
    private const int ThanTaiPops = 204;

    /// <summary>Tây Du Ký's bet history, by the name its client asks with: GAMEID.TAYDUKY (T642/MessageCardGameHandler.ts:142; T681/AVGPopUpSetting.ts:48-58).</summary>
    private const string TayDuKyHistory = "vgs_218";

    /// <summary>Tây Du Ký's jackpot history, by the number its client asks with: GAME.TAYDUKY (T642/MessageCardGameHandler.ts:97; T681/AVGPopUpSetting.ts:59-70).</summary>
    private const int TayDuKyPops = 218;

    private static async Task<BetHistoryReply> BigSlotBetsAsync(SlotHistoryStore store, long playerId, short gameId, int skip, int take, CancellationToken ct)
    {
        var machine = SlotMachines.Of(gameId) ?? throw new InvalidOperationException($"No machine runs the game {gameId}.");
        var (items, count) = await store.ReadBigHistoryAsync(playerId, gameId, take, skip, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. items.Select(spin =>
        {
            // What left the wallet (nothing for a free spin), and what the spin paid in all: its lines, its bonus round, its pop.
            var net = spin.Paid - spin.TotalBet;
            var yourBet = JsonSerializer.Serialize(BigSlotYourBetOf(machine, spin), Json);
            return new BetHistoryRow(new BetHistorySource(spin.SpinId, spin.At.ToUnixTimeMilliseconds(), spin.TotalBet, net, yourBet, TicketOf(net)), null);
        })], count);
    }

    private static async Task<JackpotHistoryReply> BigSlotPopsAsync(SlotHistoryStore store, short gameId, int asked, int skip, int take, CancellationToken ct)
    {
        var machine = SlotMachines.Of(gameId) ?? throw new InvalidOperationException($"No machine runs the game {gameId}.");
        var (items, count) = await store.ReadShownBigPopLinesAsync(gameId, take, skip, ct);
        return new JackpotHistoryReply(Ok, OkCode, "", [.. items.Select(pop => new JackpotHistoryRow(
            pop.At.ToUnixTimeMilliseconds(),
            new JackpotHistoryContent(
                pop.DisplayName,
                pop.Stake,
                pop.JackpotWon,
                asked,
                pop.SpinId,
                machine.HistorySymbols(pop.Symbols),
                PopLinesOf(machine, pop.Symbols, pop.Stake, pop.Lines, pop.JackpotWon),
                pop.FreeSpin == true ? true : null)))], count);
    }

    /// <summary>
    /// A big slot spin's <c>game_your_bet</c>: its lines read again with the machine's own table, against the pop it paid; shown only when the
    /// reading pays as the spin was paid — the same lines in the same order, their money its <c>won</c>, a pop's line where it popped.
    /// </summary>
    internal static BigSlotYourBet BigSlotYourBetOf(ISlotMachine machine, SlotBigPlayedSpin spin)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(spin);
        var read = machine.Evaluate(spin.Symbols, spin.Stake, [.. spin.Lines.Select(line => (int)line)]).AgainstPool(spin.JackpotWon).Lines;
        var pops = read.Where(line => line.Jackpot).ToList();
        var asPaid = read.Select(line => (short)line.Line).SequenceEqual(spin.PaidLines)
            && read.Where(line => !line.Jackpot).Sum(line => line.Amount) == spin.Won
            && pops.Count == (spin.JackpotWon > 0 ? 1 : 0);
        return new BigSlotYourBet(
            machine.HistorySymbols(spin.Symbols),
            spin.Lines,
            spin.PaidLines,
            asPaid ? [.. read.Select(line => line.Jackpot ? spin.JackpotWon : line.Amount)] : null,
            spin.JackpotWon > 0 ? (asPaid ? [pops[0].Line] : []) : null,
            spin.BonusWon > 0 ? spin.BonusWon : null,
            spin.FreeSpinsWon > 0 ? true : null,
            spin.FreeSpin ? true : null);
    }

    /// <summary>
    /// A pop's line: read again from its symbols and the lines played, against what it paid. <paramref name="lines"/> null — a pop P7b kept
    /// without them —, across every line of the machine.
    /// </summary>
    internal static IReadOnlyList<int> PopLinesOf(ISlotMachine machine, IReadOnlyList<short> symbols, long stake, IReadOnlyList<short>? lines, long jackpotWon)
    {
        ArgumentNullException.ThrowIfNull(machine);
        IReadOnlyList<int> played = lines is null ? [.. Enumerable.Range(0, machine.Lines.Count)] : [.. lines.Select(line => (int)line)];
        return [.. machine.Evaluate(symbols, stake, played).AgainstPool(jackpotWon).Lines.Where(line => line.Jackpot).Select(line => line.Line)];
    }
}
