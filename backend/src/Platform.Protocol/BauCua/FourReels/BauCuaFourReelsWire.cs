using System.Collections.Immutable;
using Platform.Protocol.Jackpot;
using Platform.Protocol.Tables;

namespace Platform.Protocol.BauCua.FourReels;

/// <summary>
/// Where the generation-B Bầu Cua (2012, FourReels; docs/cong/go88/HOP-DONG-BAU-CUA.md) travels and its command numbers, as the
/// Hitclub and Go88 clients spell them: the card socket, zone "Simms", JSON, one house room of 2012's range, named 14 by the client.
/// The room's frames carry no gid (§1). Client sources (Go88; Hitclub's are the same files, §18), under assets/: BCC =
/// subgames/baucua/scripts/T008/BauCuaController.ts, BM = scripts/T008/BauCuaMessage.ts, BRH =
/// subgames/baucua/scripts/T008/BauCuaRequestHandler.ts, ILH = scripts/T009/ItemLichSuHuBauCua.ts, MCH =
/// scripts/T642/MessageCardGameHandler.ts.
/// </summary>
public static class BauCuaFourReelsWire
{
    /// <summary>The client's gid, <c>GAME.BAU_CUA</c> (MCH:103): what its lobby rows and quick play name.</summary>
    public const long ClientGameId = 14;

    /// <summary>The canonical gid (docs/cong/README.md §5): its rounds' game_id and its rooms' range.</summary>
    public const long GameId = 2012;

    /// <summary>The one room every player is in (§2): <c>HouseRoomId.Of(2012, 0)</c>. The client reads nothing in it.</summary>
    public const long RoomId = 2_120_120_000;

    /// <summary>The seats the client draws (BCC:126, <c>maxPositionPlayer</c>): the room row's <c>Mu</c>.</summary>
    public const long Seats = 8;

    /// <summary>The room's stake (<c>202.b</c> and its lobby row's <c>b</c>, <c>mM</c>; §2, §4): the least stake.</summary>
    public const long Stake = 1_000;

    // BauCuaMessage (BM:1-17). The others the client reads (1402, 1403, 1405, 1406, 1410, 1411, 1412, 1416) are never sent (§1, §11).
    public const long SelfBet = 1400;
    public const long OthersBet = 1401;
    public const long StartGame = 1404;
    public const long FinishGame = 1407;
    public const long Rebet = 1409;
    public const long JackpotHistory = 1415;

    /// <summary>
    /// The chips the table offers (§14, L-B6): ten, 1K to 50M, as Sunwin's classic version offers (lead 2026-12-14), sent as
    /// <c>202.coins</c> — the client draws its chip buttons from them (BCC:428-463).
    /// </summary>
    public static readonly ImmutableArray<long> Chips =
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 50_000_000];

    /// <summary>
    /// The rounds <c>202.tr</c> carries at most (§4): the client's soi cầu popup draws the last one and the 30 before it
    /// (LSCBauCua.ts:35-86).
    /// </summary>
    public const int ResultsShown = 31;

    /// <summary>The pops 1415 lists at most, newest first (§10).</summary>
    public const int PopsShown = 50;

    /// <summary>The four cells of the mini slot (§9): <c>1407.jpl[0].jpMS</c> and <c>202.jSRs</c>.</summary>
    public const int Cells = 4;

    /// <summary>The time of a pop in 1415's <c>tfeg</c> (ILH:73), in Asia/Ho_Chi_Minh.</summary>
    public const string PopTimeFormat = "dd/MM/yyyy HH:mm:ss";

    /// <summary>
    /// 🔴 THE table of the animals (§3): the family's gate (its <c>Animal</c>, 0 Nai, 1 Bầu, 2 Gà, 3 Cá, 4 Cua, 5 Tôm) of each
    /// generation-B <c>eid</c> — the order of the buttons of the client's prefab: 0 Bầu, 1 Cua, 2 Tôm, 3 Cá, 4 Gà, 5 Nai. Every
    /// field that carries an animal, either way, goes through it (<see cref="EidOf"/>, <see cref="GateOf"/>); nothing else maps one.
    /// </summary>
    private static readonly ImmutableArray<int> GatesByEid = [1, 4, 5, 3, 2, 0];

    private static readonly ImmutableArray<int> EidsByGate = Inverse(GatesByEid);

    /// <summary>The generation-B <c>eid</c> of family gate <paramref name="gate"/> (0..5).</summary>
    public static int EidOf(int gate) =>
        gate is >= 0 and < 6 ? EidsByGate[gate] : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate (an animal) is 0 to 5.");

    /// <summary>The family gate of generation-B <paramref name="eid"/>, or null for one outside 0..5: a bet that is malformed.</summary>
    public static int? GateOf(long eid) => eid is >= 0 and < 6 ? GatesByEid[(int)eid] : null;

    private static ImmutableArray<int> Inverse(ImmutableArray<int> gatesByEid)
    {
        var eids = new int[gatesByEid.Length];
        for (var eid = 0; eid < gatesByEid.Length; eid++)
        {
            eids[gatesByEid[eid]] = eid;
        }

        return [.. eids];
    }
}

/// <summary>
/// <c>gS</c> of the room (BCC:470-472): 4, 5 or 6 the client counts the bets down from <c>rmT</c>; anything else, it waits for 1404.
/// </summary>
public enum BauCuaFourReelsPhase
{
    /// <summary>No bets now: the client waits for 1404.</summary>
    Waiting = 1,

    /// <summary>Taking bets: the client counts <c>rmT</c> down to the close.</summary>
    Betting = 4,
}

/// <summary>A player in the room as 202 lists it (BCC:473-491, 523-547): found by its uid, seated by gold.</summary>
/// <param name="Avatar">A frame of the client's atlas, "Avatar0" to "Avatar59".</param>
/// <param name="Bets">What it holds on each family gate this round, in all; empty between rounds.</param>
public sealed record BauCuaFourReelsPlayer(long PlayerId, string DisplayName, long Gold, string Avatar, IReadOnlyList<BauCuaStake> Bets);

/// <summary>Everything 202 carries for one socket that joins the room (§4).</summary>
/// <param name="RemainingMilliseconds">Of the bets, while <see cref="BauCuaFourReelsPhase.Betting"/>; 0 otherwise.</param>
/// <param name="People">Everyone in the room (<c>tTU</c>).</param>
/// <param name="GateTotals">Each family gate's total this round, by gate; all 0 between rounds.</param>
/// <param name="Results">The soi cầu, oldest first, at most <see cref="BauCuaFourReelsWire.ResultsShown"/>: rounds already finished.</param>
/// <param name="Cells">
/// <c>jSRs</c>: the four cells of the last round finished (1407 sent), family gates — only outside betting (§13); null, none.
/// </param>
/// <param name="Pot">The jackpot as told (<c>jpa</c>); null while the jackpot is off: not sent.</param>
/// <param name="Chat">The room's last lines (<c>cH</c>), oldest first.</param>
public sealed record BauCuaFourReelsTable(
    BauCuaFourReelsPhase Phase,
    long RemainingMilliseconds,
    IReadOnlyList<BauCuaFourReelsPlayer> Players,
    long People,
    IReadOnlyList<long> GateTotals,
    IReadOnlyList<BauCuaDice> Results,
    IReadOnlyList<int>? Cells,
    long? Pot,
    IReadOnlyList<TableChatLine> Chat);

/// <summary>A player whose bets 1401 tells (BCC:1235-1287): what it holds IN ALL on each gate it bet, and its gold after them.</summary>
public sealed record BauCuaFourReelsBettor(long PlayerId, long Gold, IReadOnlyList<BauCuaStake> Totals);

/// <summary>A player 1407 pays (BCC:888-898): its gold once the round is settled, and what the round gave it back, its stake included.</summary>
public readonly record struct BauCuaFourReelsPayee(long PlayerId, long Gold, long Returned);

/// <summary>
/// <c>1407.jpl[0]</c> (§9.1): the round's four cells (family gates), whether it popped, the pool after it (<c>jpa</c> = <c>jpi</c>),
/// and each share of a pop.
/// </summary>
public sealed record BauCuaFourReelsJackpot(IReadOnlyList<int> Cells, bool Popped, long Pot, IReadOnlyList<JackpotWinnerShown> Winners)
{
    /// <summary>The jackpot off (L-B5): the cells, no pop, 0, nobody.</summary>
    public static BauCuaFourReelsJackpot Off(IReadOnlyList<int> cells) => new(cells, false, 0, []);
}

/// <summary>One pop in 1415 (ILH:36-74): its round's number, the gate popped (a family gate), the amount, its local time, its shares.</summary>
public sealed record BauCuaFourReelsPop(long Gn, int Gate, long Amount, DateTime LocalTime, IReadOnlyList<BauCuaFourReelsShare> Shares);

/// <summary>A share of a pop as 1415 shows it: the name and what it won.</summary>
public readonly record struct BauCuaFourReelsShare(string DisplayName, long Won);
