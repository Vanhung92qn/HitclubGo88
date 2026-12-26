using System.Text.Json.Nodes;
using Games.Slots;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.TayDuKy;

/// <summary>
/// Tây Du Ký on the generation-B wire (docs/cong/go88/HOP-DONG-SLOT-LON.md §4). The version runs under its canonical id
/// (<see cref="SlotMachines.TayDuKyGid"/>, 606); its client names it 218 (GAME.TAYDUKY) and keeps only the frames naming 218 or the money
/// refresh (AVGController.ts:374-375 of Go88, T683 the same on Hitclub). Where it differs from Thần Tài's wire, the client says so:
/// <list type="bullet">
/// <item>its 1300 must carry <c>Js</c>, three rows: the scene hands them straight to its room picker, which reads <c>[0].J</c>,
/// <c>[1].J</c> and <c>[2].J</c> unchecked (AVGController.ts:379, AVGChooseRooms.ts:36-44), and its jackpot label waits for three
/// (:552). It reads 1304 too, so the zone's push keeps them fresh.</item>
/// <item>its spin must carry <c>b</c>, the line stake: the scene picks which of its three free-spin rows to count down by comparing it
/// to 100 and 1,000 (:407).</item>
/// <item>no X2: its scene holds no such component (SlotTayDuKy.fire), so nothing is ever told in <c>lss</c> or <c>lsp</c>, and 1306
/// and 1309 are not answered (the machine has no <see cref="ISlotMachine.Gamble"/>).</item>
/// <item>no 1310: the scene has no case for it. A pop's screen counts up to the jackpot the client last knew for the stake (:672-684),
/// so the sum told there is the pool as its last 1300 or 1304 gave it; the money of the pop is in <c>mX</c>, exact.</item>
/// </list>
/// </summary>
internal sealed class TayDuKyWire : IBigSlotWire
{
    /// <summary>The gid the generation-B client knows Tây Du Ký by (GAME.TAYDUKY; the lobby tile vgs_218).</summary>
    public const short ClientGid = 218;

    public ISlotMachine Machine { get; } = SlotMachines.Of(SlotMachines.TayDuKyGid)!;

    public short ClientGameId => ClientGid;

    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots) => Subscribed(jackpots, [], null);

    /// <summary>
    /// 1300: the three jackpots in <c>Js</c>, a row of free spins for every stake of the version in its order, none left saying 0, and
    /// <c>lss</c> empty — an array all the same, for the scene indexes it without checking the array itself (AVGController.ts:407).
    /// </summary>
    public JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots, IReadOnlyList<SlotFreeSpinsLeft> freeSpins, SlotGamblePlaying? gambling)
    {
        ArgumentNullException.ThrowIfNull(freeSpins);
        var rows = Machine.Stakes
            .Select(stake => freeSpins.FirstOrDefault(free => free.Stake == stake) is { } free
                ? new BigSlotFreeSpinsShown(stake, free.Left, free.Lines)
                : new BigSlotFreeSpinsShown(stake, 0, []))
            .ToArray();

        // gambling is never told: this version has no X2, and an lss row would light a button whose controller is null in the scene.
        return SimmsJsonBigSlotFrames.Subscribed(ClientGid, rows, gambling: null, jackpots);
    }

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
                Gamble: null,
                spin.SpinId)
            {
                Stake = spin.Stake,
            });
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
                SpinId: null)
            {
                // The trial counts its own free spins on the socket, and the scene skips that row for a trial (AVGController.ts:407).
                Stake = spin.Stake,
            });
    }

    /// <summary>Never asked for: the version has no X2, so 1306 is not answered at all (SlotGambleCommand reads the machine's gamble).</summary>
    public JsonArray Picked(SlotGamblePicked picked) =>
        throw new NotSupportedException($"Game {Machine.GameId} has no X2: no pick is ever told.");

    /// <summary>
    /// The big win screen, as the other big slots draw it: a spin paying <see cref="TrialDraw.BigWinStakes"/> line stakes at the least,
    /// the bonus round's pay with them, that did not pop.
    /// </summary>
    private static bool BigWin(long paid, long stake, bool popped) => !popped && paid >= TrialDraw.BigWinStakes * stake;

    /// <summary>
    /// The round of gifts as this scene reads it: <c>items</c> the three gifts it opens, <c>stg</c> each gift's id with what it holds in
    /// line stakes, <c>rate</c> and <c>m</c> its total. The scene prints a gift as <c>b2 × b</c> (AVGMinigameController.ts:58-70) and its
    /// board as <c>m</c>, so the version's round never doubles and the two agree. No item means the round's end here: the scene closes it
    /// on the third gift opened (:84-89), and every round holds exactly three.
    /// </summary>
    private BigSlotBonusShown? Bonus(PickBonusRound? round, long won)
    {
        if (round is null)
        {
            return null;
        }

        var bonus = Machine.Bonus ?? throw new InvalidOperationException($"Game {Machine.GameId} told a bonus round it does not have.");
        return new BigSlotBonusShown(round.Multiplier, round.Items, bonus.TableOf(round), won);
    }
}
