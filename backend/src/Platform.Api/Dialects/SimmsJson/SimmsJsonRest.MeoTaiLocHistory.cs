using System.Text.Json;
using Games.Slots;
using Games.Slots.MeoTaiLoc;
using Platform.Infrastructure.Games.Slots;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// Mèo Tài Lộc's histories (docs/cong/go88/HOP-DONG-SLOT-LON.md §6.7): 224 to its client and 605 here. Its bet history is asked with
/// <c>game_id=vgmn_224</c> (T073/TableCellLSC_Slot.ts:53-107) and its jackpot history with <c>game_id=224</c>
/// (T074/TableCellLSH.ts:52-75), on the paths every generation-B game shares. Both cells step through the tumble, not a grid: the row
/// carries <c>respinSymbols</c> and <c>rwls</c> where every other slot carries <c>symbols</c> and <c>paylines</c>, and the cell only
/// takes that branch when it also reads the game as 224.
/// <list type="bullet">
/// <item>Nothing of the tumble is stored: the grids, the tiers, the Scatters, the Jackpots and the free spin's multiplier are read
/// again out of the spin's <c>symbols</c> with the machine's own table (<see cref="MeoTaiLocScreen.Of"/>) — the same reading the
/// scene was sent, so the detail popup shows the spin the player watched.</item>
/// <item>A free spin's row says <c>game_stake = 0</c> (the store's own CASE), which is how the cell knows to read <c>MG.rate</c> and
/// to print <c>game_winlost</c> alone (TableCellLSC_Slot.ts:99-107).</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    /// <summary>Mèo Tài Lộc's bet history, by the name its client asks with: GAMEID.MEOTAILOC (T643/MessageCardGameHandler.ts:174; Go88 :176).</summary>
    private const string MeoTaiLocHistory = "vgmn_224";

    /// <summary>Mèo Tài Lộc's jackpot history, by the number its client asks with: GAME.MEOTAILOC (T643/MessageCardGameHandler.ts:110).</summary>
    private const int MeoTaiLocPops = 224;

    /// <summary>The one "line" a spin of this game plays: the client sends <c>ls:[0]</c> and bets the stake on all thirty cells.</summary>
    private static readonly short[] MeoTaiLocBetLines = [0];

    private static async Task<BetHistoryReply> MeoTaiLocBetsAsync(SlotHistoryStore store, long playerId, int skip, int take, CancellationToken ct)
    {
        var machine = MeoTaiLoc();
        var (items, count) = await store.ReadBigHistoryAsync(playerId, SlotMachines.MeoTaiLocGid, take, skip, ct);
        return new BetHistoryReply(Ok, OkCode, "", [.. items.Select(spin =>
        {
            // What left the wallet (nothing for a free spin, whose total bet the store reads as 0), and what the spin paid in all.
            var net = spin.Paid - spin.TotalBet;
            var yourBet = JsonSerializer.Serialize(MeoTaiLocYourBetOf(machine, spin), Json);
            return new BetHistoryRow(new BetHistorySource(spin.SpinId, spin.At.ToUnixTimeMilliseconds(), spin.TotalBet, net, yourBet, TicketOf(net)), null);
        })], count);
    }

    private static async Task<JackpotHistoryReply> MeoTaiLocPopsAsync(SlotHistoryStore store, int asked, int skip, int take, CancellationToken ct)
    {
        var machine = MeoTaiLoc();
        var (items, count) = await store.ReadShownBigPopLinesAsync(SlotMachines.MeoTaiLocGid, take, skip, ct);
        return new JackpotHistoryReply(Ok, OkCode, "", [.. items.Select(pop =>
        {
            var shown = MeoTaiLocScreen.Of(pop.Symbols, machine.Read(pop.Symbols, pop.Stake), pop.JackpotWon);
            return new JackpotHistoryRow(
                pop.At.ToUnixTimeMilliseconds(),
                new JackpotHistoryContent(
                    pop.DisplayName,
                    pop.Stake,
                    pop.JackpotWon,
                    asked,
                    pop.SpinId,
                    // The cell reads respinSymbols and rwls for this game, and symbols for every other (TableCellLSH.ts:59-70).
                    Symbols: null,
                    JackpotLines: null,
                    FreeSpin: pop.FreeSpin == true ? true : null,
                    RespinSymbols: shown.Grids,
                    Tiers: MeoTaiLocTiersOf(shown)));
        })], count);
    }

    /// <summary>
    /// A spin's <c>game_your_bet</c>: the tumble laid out as the scene had it, and the row's own figures beside it. <c>betlines</c> and
    /// <c>paylines</c> are read before the cell takes this game's branch (TableCellLSC_Slot.ts:55-62), so both are sent even though
    /// only the tumble is drawn; <c>wls</c> goes empty when the reading does not come out as the spin was paid, as the big slots' does.
    /// </summary>
    internal static MeoTaiLocYourBet MeoTaiLocYourBetOf(MeoTaiLocMachine machine, SlotBigPlayedSpin spin)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(spin);
        var read = machine.Read(spin.Symbols, spin.Stake);
        var shown = MeoTaiLocScreen.Of(spin.Symbols, read, spin.JackpotWon);
        var paid = machine.Evaluate(spin.Symbols, spin.Stake, [.. spin.Lines.Select(line => (int)line)]).AgainstPool(spin.JackpotWon).Lines;
        var asPaid = paid.Select(line => (short)line.Line).SequenceEqual(spin.PaidLines)
            && paid.Where(line => !line.Jackpot).Sum(line => line.Amount) == spin.Won;
        return new MeoTaiLocYourBet(
            shown.Grids,
            MeoTaiLocTiersOf(shown),
            spin.Lines.Count > 0 ? spin.Lines : MeoTaiLocBetLines,
            spin.PaidLines,
            asPaid ? [.. paid.Select(line => line.Jackpot ? spin.JackpotWon : line.Amount)] : [],
            // The cell reads MG.rate only on a free spin's row, and a free spin is always paid at one of the multipliers.
            spin.FreeSpin ? new MeoTaiLocRateShown(read.Multiplier) : null,
            spin.JackpotWon > 0 ? [MeoTaiLocGrid.Jackpot] : null,
            spin.FreeSpinsWon > 0 ? true : null,
            spin.FreeSpin ? true : null);
    }

    private static IReadOnlyList<IReadOnlyList<MeoTaiLocTierWin>> MeoTaiLocTiersOf(MeoTaiLocShown shown) =>
        [.. shown.Tiers.Select(tier => (IReadOnlyList<MeoTaiLocTierWin>)[.. tier.Select(win => new MeoTaiLocTierWin(win.Symbol, win.Amount, win.Count))])];

    private static MeoTaiLocMachine MeoTaiLoc() =>
        SlotMachines.Of(SlotMachines.MeoTaiLocGid) as MeoTaiLocMachine
        ?? throw new InvalidOperationException($"No machine runs the game {SlotMachines.MeoTaiLocGid}.");
}
