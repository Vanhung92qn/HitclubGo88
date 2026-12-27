using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.MeoTaiLoc;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.MeoTaiLoc;

/// <summary>
/// Mèo Tài Lộc on the generation-B wire (docs/cong/go88/HOP-DONG-SLOT-LON.md §6). The version runs under its canonical id
/// (<see cref="SlotMachines.MeoTaiLocGid"/>, 605); its client names it 224 (GAME.MEOTAILOC, MessageCardGameHandler.ts:110 of both
/// portals) and keeps only the frames naming 224 (SlotCandyController.ts:408). It has no line, no X2 and no bonus round: its 1300
/// carries the jackpots itself, and a spin goes out as a tumble — every grid the client falls through, and what each tier paid.
/// </summary>
/// <remarks>
/// The spin's row says all of it: <see cref="MeoTaiLocMachine.Read"/> reads the grids, the tiers, the Scatters, the Jackpots and the
/// free spin's multiplier back out of <c>symbols</c> alone, so the wire, the history and the admin never disagree.
/// </remarks>
internal sealed class MeoTaiLocWire : IBigSlotWire
{
    /// <summary>The gid the generation-B clients know Mèo Tài Lộc by (GAME.MEOTAILOC; vgmn_224, MessageCardGameHandler.ts:110, 174).</summary>
    public const short ClientGid = 224;

    private readonly MeoTaiLocMachine _machine = (MeoTaiLocMachine)SlotMachines.Of(SlotMachines.MeoTaiLocGid)!;

    public ISlotMachine Machine => _machine;

    public short ClientGameId => ClientGid;

    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots) => Subscribed(jackpots, [], null);

    /// <summary>
    /// 1300: the jackpots of every stake IN THE VERSION'S OWN ORDER — the client's stake buttons are the rows of <c>Js</c> — and a row
    /// of free spins for every stake, none left saying 0. No X2 plays here, so nothing is told of one.
    /// </summary>
    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots, IReadOnlyList<SlotFreeSpinsLeft> freeSpins, SlotGamblePlaying? gambling)
    {
        ArgumentNullException.ThrowIfNull(jackpots);
        ArgumentNullException.ThrowIfNull(freeSpins);
        var rows = Machine.Stakes
            .Select(stake => new BigSlotFreeSpinsShown(stake, freeSpins.FirstOrDefault(free => free.Stake == stake)?.Left ?? 0, []))
            .ToArray();
        var ordered = Machine.Stakes
            .Select(stake => jackpots.FirstOrDefault(jackpot => jackpot.Stake == stake, new SlotJackpotShown(Machine.GameId, stake, 0)))
            .ToArray();
        return SimmsJsonMeoTaiLocFrames.Subscribed(ClientGid, ordered, rows);
    }

    public JsonArray Spun(SlotSpinTaken spin)
    {
        ArgumentNullException.ThrowIfNull(spin);
        return Frame(SlotWire.Spin, spin.Stake, spin.Symbols, spin.Paid, spin.JackpotWon, spin.FreeSpinsLeft, spin.FreeSpinsWon);
    }

    public JsonArray Trial(SlotTrialSpin spin)
    {
        ArgumentNullException.ThrowIfNull(spin);
        return Frame(BigSlotWire.Trial, spin.Stake, spin.Symbols, spin.Paid, spin.JackpotWon, spin.FreeSpinsLeft, spin.FreeSpinsWon);
    }

    /// <summary>This version has no X2 (<see cref="ISlotMachine.Gamble"/> is null), so no pick ever reaches it.</summary>
    public JsonArray Picked(SlotGamblePicked picked) =>
        throw new NotSupportedException($"Game {Machine.GameId} has no X2: its client sends no 1306 (HOP-DONG-SLOT-LON.md §6.2).");

    /// <summary>1304 as the mini slots tell it, under 224: one row a stake, <c>{J, aid, b}</c> (SlotCandyController.ts:564-566).</summary>
    public JsonArray Jackpots(IReadOnlyList<SlotJackpotShown> jackpots) => SlotFrames.Jackpots(ClientGid, jackpots);

    /// <summary>
    /// A spin as the client falls through it: the grids and the tiers laid out once, in the rules
    /// (<see cref="MeoTaiLocScreen.Of"/>), so the scene and both histories step through the same spin.
    /// </summary>
    private JsonArray Frame(long command, long stake, IReadOnlyList<short> symbols, long paid, long jackpotWon, int freeSpinsLeft, int freeSpinsWon)
    {
        var read = _machine.Read(symbols, stake);
        var shown = MeoTaiLocScreen.Of(symbols, read, jackpotWon);
        return SimmsJsonMeoTaiLocFrames.Spun(
            command,
            ClientGid,
            new SimmsJsonMeoTaiLocSpin(
                shown.Grids,
                [.. shown.Tiers.Select(tier => (IReadOnlyList<MeoTaiLocWinShown>)[.. tier.Select(win => new MeoTaiLocWinShown(win.Symbol, win.Count, win.Amount))])],
                paid,
                freeSpinsLeft,
                jackpotWon > 0,
                BigWin(paid, stake, jackpotWon > 0),
                freeSpinsWon > 0,
                read.Multiplier));
    }

    /// <summary>
    /// The big win screen, as every slot of this family draws it (<see cref="TrialDraw.BigWinStakes"/> stakes, HOP-DONG-SLOT-LON.md §4):
    /// a spin paying 100 stakes at the least that did not pop. The client passes it over while the free spins' screen plays.
    /// </summary>
    private static bool BigWin(long paid, long stake, bool popped) => !popped && paid >= TrialDraw.BigWinStakes * stake;
}
