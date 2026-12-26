using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.ThanTai;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.ThanTai.WildPops;

/// <summary>
/// Thần Tài WildPops on the generation-B wire (docs/cong/go88/HOP-DONG-SLOT-LON.md §3). The version runs under its canonical id
/// (<see cref="SlotMachines.ThanTaiWildPopsGid"/>, 2204); its client names it 204 (GAME.THAN_TAI, MessageCardGameHandler.ts:95) and keeps
/// only the frames naming 204 (ThanTaiController.ts:387). It draws its lines from its own table, which the machine numbers its lines by:
/// a line's id goes out as it is. Its 1300 tells free spins for every stake and the X2 that plays, and is followed at once by the
/// jackpots, which the client reads from 1304 alone; its spin tells the screens to show — pop, big win, free spins — and its bonus
/// round ends on the item <c>−1</c> where the machine draws the lamp.
/// </summary>
internal sealed class ThanTaiWildPopsWire : IBigSlotWire
{
    /// <summary>The gid the generation-B client knows Thần Tài by (GAME.THAN_TAI; vgs_204, MessageCardGameHandler.ts:95, 160).</summary>
    public const short ClientGid = 204;

    /// <summary>
    /// The item that ends the bonus round on this client: <c>0 == ++c</c> (T750/MinigameController.ts:84-85), so −1. The machine's lamp is
    /// item 0 (<see cref="ThanTaiGrid.LuckyCatTreasure"/>), which the client would show as a prize of nothing and go on.
    /// </summary>
    public const short RoundEnd = -1;

    public ISlotMachine Machine { get; } = SlotMachines.Of(SlotMachines.ThanTaiWildPopsGid)!;

    public short ClientGameId => ClientGid;

    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots) => Subscribed(jackpots, [], null);

    /// <summary>1300: a row of free spins for every stake of the version, in its order, none left saying 0; the gamble that plays.</summary>
    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots, IReadOnlyList<SlotFreeSpinsLeft> freeSpins, SlotGamblePlaying? gambling)
    {
        ArgumentNullException.ThrowIfNull(freeSpins);
        var rows = Machine.Stakes
            .Select(stake => freeSpins.FirstOrDefault(free => free.Stake == stake) is { } free
                ? new BigSlotFreeSpinsShown(stake, free.Left, free.Lines)
                : new BigSlotFreeSpinsShown(stake, 0, []))
            .ToArray();
        // No Js: this client reads its jackpots from 1304 alone (ThanTaiController.ts:411-413), which follows at once.
        return SimmsJsonBigSlotFrames.Subscribed(ClientGid, rows, gambling?.Credit, jackpots: null);
    }

    /// <summary>
    /// 1300, then 1304: the client reads the jackpots from 1304 alone (ThanTaiController.ts:411-413, 606-608), and its stake button and
    /// jackpot label wait for them (:564, :611). The zone is pushed 1304 only when a pool moves, so 1300 is followed by them at once.
    /// </summary>
    public IReadOnlyList<JsonArray> SubscribedFrames(IReadOnlyList<SlotJackpotShown> jackpots, IReadOnlyList<SlotFreeSpinsLeft> freeSpins, SlotGamblePlaying? gambling) =>
        [Subscribed(jackpots, freeSpins, gambling), Jackpots(jackpots)];

    /// <summary>
    /// A pop: 1310 with the pool it took, then its 1302. The client counts its pop's screen up to the last 1310 it was told
    /// (ThanTaiController.ts:447-448, 619) and opens that screen when the reels stop (:729-741): a 1310 after the 1302 would show 0, or
    /// the previous pop's sum. Any other spin: its 1302 alone.
    /// </summary>
    public IReadOnlyList<JsonArray> SpunFrames(SlotSpinTaken spin)
    {
        ArgumentNullException.ThrowIfNull(spin);
        return spin.Jackpot ? [SimmsJsonBigSlotFrames.Popped(ClientGid, spin.JackpotWon), Spun(spin)] : [Spun(spin)];
    }

    /// <summary>
    /// 1309 answered under 204, whatever became of the stop: its X2 screen closes only on it, its stop locked till then
    /// (ThanTaiController.ts:441-446; X2Controller.ts:127-162).
    /// </summary>
    public JsonArray? Stopped() => SimmsJsonBigSlotFrames.Stopped(ClientGid);

    public JsonArray Spun(SlotSpinTaken spin)
    {
        ArgumentNullException.ThrowIfNull(spin);
        return SimmsJsonBigSlotFrames.Spun(
            SlotWire.Spin,
            ClientGid,
            new SimmsJsonBigSlotSpin(
                spin.Paid,
                spin.Symbols,
                [.. spin.Lines.Select(line => line.Line)],
                spin.FreeSpinsLeft,
                spin.Jackpot,
                BigWin(spin.Paid, spin.Stake, spin.Jackpot),
                spin.FreeSpinsWon > 0,
                Bonus(spin.Bonus, spin.BonusWon),
                Gambled(spin),
                spin.SpinId));
    }

    public JsonArray Trial(SlotTrialSpin spin)
    {
        ArgumentNullException.ThrowIfNull(spin);
        var popped = spin.JackpotWon > 0;
        return SimmsJsonBigSlotFrames.Spun(
            BigSlotWire.Trial,
            ClientGid,
            new SimmsJsonBigSlotSpin(
                spin.Paid,
                spin.Symbols,
                [.. spin.Lines.Select(line => line.Line)],
                spin.FreeSpinsLeft,
                popped,
                BigWin(spin.Paid, spin.Stake, popped),
                spin.FreeSpinsWon > 0,
                Bonus(spin.Bonus, spin.BonusWon),
                Gamble: null,
                SpinId: null));
    }

    /// <summary>1306 as Sunwin's, under 204: <c>iid</c> 0 a win (compared strictly, X2Controller.ts:90), <c>crd</c> the credit it left.</summary>
    public JsonArray Picked(SlotGamblePicked picked)
    {
        ArgumentNullException.ThrowIfNull(picked);
        return BigSlotFrames.Picked(ClientGid, picked.Won, picked.Credit);
    }

    /// <summary>1304 as the mini slots tell it, under 204: three rows by stake, <c>{J, aid, b}</c> (ThanTaiController.ts:606-625).</summary>
    public JsonArray Jackpots(IReadOnlyList<SlotJackpotShown> jackpots) => SlotFrames.Jackpots(ClientGid, jackpots);

    /// <summary>
    /// The big win screen, as Sunwin's client draws it of the same game (slot_thantai ASFullScreenGameView.ts:536,
    /// <c>!wonJackpot &amp;&amp; mX ≥ 100 × bet</c>), so the two portals and Sunwin show it alike: a spin paying
    /// <see cref="TrialDraw.BigWinStakes"/> line stakes at the least, the bonus round's pay with them, that did not pop.
    /// </summary>
    private static bool BigWin(long paid, long stake, bool popped) => !popped && paid >= TrialDraw.BigWinStakes * stake;

    /// <summary>
    /// What X2 may gamble after a spin (<c>lsp</c>): its whole pay, unless the spin popped or the pay cannot be doubled.
    /// </summary>
    private long? Gambled(SlotSpinTaken spin) =>
        Machine.Gamble is not null && !spin.Jackpot && Gamble.CanGamble(spin.Paid, MoneyLimits.MaxAbsoluteAmount) ? spin.Paid : null;

    private BigSlotBonusShown? Bonus(PickBonusRound? round, long won)
    {
        if (round is null)
        {
            return null;
        }

        var lamp = ThanTaiGrid.LuckyCatTreasure.Lamp;
        var bonus = Machine.Bonus ?? throw new InvalidOperationException($"Game {Machine.GameId} told a bonus round it does not have.");
        return new BigSlotBonusShown(
            round.Multiplier,
            [.. round.Items.Select(item => item == lamp ? RoundEnd : item)],
            [.. bonus.TableOf(round).Select(entry => entry.Item == lamp ? (RoundEnd, entry.Prize) : entry)],
            won);
    }
}
