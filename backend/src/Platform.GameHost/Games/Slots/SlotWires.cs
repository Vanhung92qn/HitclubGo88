using System.Text.Json.Nodes;
using Games.Slots;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Slots.Avenger;
using Platform.GameHost.Games.Slots.DragonBall;
using Platform.GameHost.Games.Slots.HaiTac;
using Platform.GameHost.Games.Slots.KimCuong.Classic;
using Platform.GameHost.Games.Slots.MiniPoker;
using Platform.GameHost.Games.Slots.ThanTai;
using Platform.GameHost.Games.Slots.ThuyCung;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots;

/// <summary>How one version tells a spin and a subscription: what its client reads, and no more.</summary>
internal interface ISlotWire
{
    /// <summary>The version this tells; its gid is the machine's.</summary>
    ISlotMachine Machine { get; }

    JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots);

    JsonArray Spun(SlotSpinTaken spin);

    /// <summary>1304 as this version's client reads it: a mini slot's rows name no gid (HOP-DONG-MINI-SLOT.md §2.3).</summary>
    JsonArray Jackpots(IReadOnlyList<SlotJackpotShown> jackpots) => SlotFrames.Jackpots(Machine.GameId, jackpots);
}

/// <summary>
/// A big slot on the wire (docs/HOP-DONG-SLOT-LON.md): its subscription tells the player's free spins and open X2 too, it
/// answers a trial spin, and a version with X2 tells a pick.
/// </summary>
internal interface IBigSlotWire : ISlotWire
{
    JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots, IReadOnlyList<SlotFreeSpinsLeft> freeSpins, SlotGamblePlaying? gambling);

    JsonArray Trial(SlotTrialSpin spin);

    JsonArray Picked(SlotGamblePicked picked);
}

/// <summary>
/// A spin of the trial stake (1307): read as a real one, but no money, no row and no X2 (docs/THIET-KE-SLOT-LON.md Q12); always a win
/// (§19, CT1). Its pop pays, on screen, the pool's seed; its free spins are the socket's (CT1b), <see cref="FreeSpinsLeft"/> after it.
/// </summary>
internal sealed record SlotTrialSpin(long Stake, IReadOnlyList<short> Symbols, IReadOnlyList<LineWin> Lines, long Won, long JackpotWon, PickBonusRound? Bonus, long BonusWon)
{
    public long Paid => Won + BonusWon + JackpotWon;

    /// <summary>The trial's free spins left at its stake once it is spun: 1307's fss.</summary>
    public int FreeSpinsLeft { get; init; }
}

/// <summary>The version of each gid the zone serves. Another version's wire joins here.</summary>
internal static class SlotWires
{
    public static IReadOnlyList<ISlotWire> All { get; } = [new MiniPokerWire(), new KimCuongClassicWire(), new DragonBallWire(), new ThanTaiWire(), new ThuyCungWire(), new AvengerWire(), new HaiTacWire()];

    public static ISlotWire? Of(long gameId) => All.FirstOrDefault(wire => wire.Machine.GameId == gameId);
}

/// <summary>What the versions with lines tell alike: <c>wls</c>, one entry a line paid.</summary>
internal static class LineWires
{
    public static JsonArray Spun(SlotSpinTaken spin) =>
        SlotFrames.LinesSpun(spin.GameId, spin.Paid, spin.Symbols, spin.Lines.Select(line => new SlotLineShown(line.Line, line.Jackpot)));
}

/// <summary>What the big slots tell alike: a spin with its lines' money, free spins, bonus round and X2.</summary>
internal static class BigSlotWires
{
    public static JsonArray Spun(ISlotMachine machine, SlotSpinTaken spin) => BigSlotFrames.Spun(
        SlotWire.Spin,
        spin.GameId,
        spin.Paid,
        spin.Symbols,
        Lines(spin.Lines, spin.JackpotWon),
        spin.FreeSpinsLeft,
        Bonus(machine, spin.Bonus, spin.BonusWon),
        machine.Gamble is not null && !spin.Jackpot && Gamble.CanGamble(spin.Paid, MoneyLimits.MaxAbsoluteAmount) ? spin.Paid : null);

    public static JsonArray Trial(ISlotMachine machine, SlotTrialSpin spin) => BigSlotFrames.Spun(
        BigSlotWire.Trial, machine.GameId, spin.Paid, spin.Symbols, Lines(spin.Lines, spin.JackpotWon), spin.FreeSpinsLeft, Bonus(machine, spin.Bonus, spin.BonusWon), null);

    public static JsonArray Subscribed(ISlotMachine machine, IReadOnlyList<SlotJackpotShown> jackpots, IReadOnlyList<SlotFreeSpinsLeft> freeSpins, SlotGamblePlaying? gambling) =>
        BigSlotFrames.Subscribed(
            machine.GameId,
            jackpots,
            machine.Lines,
            [.. freeSpins.Select(free => new BigSlotFreeSpinsShown(free.Stake, free.Left, free.Lines))],
            machine.Gamble is not null,
            gambling?.Credit);

    private static IEnumerable<BigSlotLineShown> Lines(IReadOnlyList<LineWin> lines, long jackpotWon) =>
        lines.Select(line => new BigSlotLineShown(line.Line, line.Jackpot, line.Jackpot ? jackpotWon : line.Amount));

    private static BigSlotBonusShown? Bonus(ISlotMachine machine, PickBonusRound? round, long won) =>
        round is null ? null : new BigSlotBonusShown(round.Multiplier, round.Items, (machine.Bonus ?? throw new InvalidOperationException($"Game {machine.GameId} told a bonus round it does not have.")).TableOf(round), won);
}
