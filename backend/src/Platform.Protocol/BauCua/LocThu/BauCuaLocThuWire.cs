using System.Collections.Immutable;

namespace Platform.Protocol.BauCua.LocThu;

/// <summary>
/// Where Bầu Cua Lộc Thú travels and its command numbers, as the client spells them (docs/HOP-DONG-BAU-CUA.md,
/// docs/HOP-DONG-DUAL.md): on the Dual socket, zone "ShakeDisk", plugin <see cref="Plugin"/>; it reads <c>[5, {cmd, gid,
/// …}]</c> and drops a frame whose gid is not <see cref="GameId"/> (BauCuaNetworkHandler.ts:62-67). Its own numbers are
/// BauCua_Message (GameBCStruct.ts:14-28); the requests it shares with the other Dual game are in DualWire.
/// </summary>
public static class BauCuaLocThuWire
{
    /// <summary>GameID.BAU_CUA_NEW (Define.ts:363).</summary>
    public const long GameId = 16;

    public const string Plugin = "BauCuaPlugin";

    // BauCua_Message (GameBCStruct.ts:15-27). 902-912 but these are the dealer-for-hire of the shared Xóc Đĩa struct: the
    // client never sends nor reads them for Bầu Cua.
    public const long SelfBet = 900;
    public const long OthersBet = 901;
    public const long StartGame = 904;
    public const long FinishGame = 907;
    public const long PayMoney = 908;

    /// <summary>REFRESH_MONEY (Define.ts:1172): read as an in-game message, its <c>As</c> sets the player's gold (BauCuaController.ts:863-873).</summary>
    public const long RefreshMoney = 310;

    /// <summary>
    /// The chips the table offers (owner Q5), the client's own list (BauCuaController.ts:275): it takes the server's
    /// <c>coins</c> only when they are at least as many (setValueForCoinBtns, :1503-1506).
    /// </summary>
    public static readonly ImmutableArray<long> Chips =
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000, 50_000_000, 100_000_000, 500_000_000];
}

/// <summary>
/// <c>gS</c> of a table's state (BauCuaController.ts:587-600): 4, 5 or 6 with time left, the client counts the bets down
/// from <c>rmT</c>; anything else, it waits for START_GAME and shows the last result. The client tells 4, 5 and 6 apart in
/// nothing: the server sends 4.
/// </summary>
public enum BauCuaLocThuTablePhase
{
    /// <summary>No bets now: the client waits, the last result on the table.</summary>
    Waiting = 1,

    /// <summary>Taking bets: the client counts <c>rmT</c> down to the close.</summary>
    Betting = 4,
}

/// <summary>
/// The two reels of the Lộc Thú slot machine (prefab_baucua: two <c>colums</c>), each an animal (0..5) — drawn apart from the
/// dice, as the live table's are (docs/THIET-KE-BAU-CUA.md §11): they decorate, and say nothing of the result.
/// </summary>
public readonly record struct BauCuaLocThuReels(int First, int Second);

/// <summary>A name a pop was shared to, as a game's jackpot history shows it: its name, what it won, what it had on the gate.</summary>
public readonly record struct BauCuaJackpotWinnerShown(string DisplayName, long Won, long Stake);

/// <summary>A pop as a game's jackpot history shows it: when, the pool that popped, the result laid, and its winners.</summary>
public sealed record BauCuaJackpotPopShown(DateTimeOffset At, long Amount, IReadOnlyList<int> Results, IReadOnlyList<BauCuaJackpotWinnerShown> Winners);

/// <summary>
/// A player at the table as INGAME_JOIN_TABLE_INFOS lists it (BauCuaController.ts:601-612, 1271-1297): the client seats the
/// richest by <see cref="Gold"/>, finds itself by its display name (updateViewPostions, :1179) and a player by its uid —
/// the lobby's uid, the player id (ServerFrames.UserInfo).
/// </summary>
/// <param name="Bets">What the player holds on each gate this round; empty between rounds.</param>
public sealed record BauCuaLocThuPlayer(long PlayerId, string DisplayName, long Gold, string AvatarUrl, IReadOnlyList<BauCuaStake> Bets);

/// <summary>Everything INGAME_JOIN_TABLE_INFOS (202) carries for one socket that joins the table.</summary>
/// <param name="RemainingMilliseconds">Of the bets, while <see cref="BauCuaLocThuTablePhase.Betting"/>; 0 otherwise.</param>
/// <param name="LastReels">
/// The slot machine's reels of the round last shown (<c>dices</c>: the client stops its slot machine on them when it joins
/// out of betting, BauCuaController.ts:592, 620-624); null before the game's first result.
/// </param>
/// <param name="Results">
/// Results for the soi cầu, oldest first — those the socket was not given yet: the client APPENDS them to its list and
/// never clears it (BauCuaController.ts:1135-1148), and every 1950 it sends brings a 202.
/// </param>
/// <param name="Players">The players shown at the table, the joining one among them.</param>
/// <param name="HiddenPlayers">Players at the table not listed: the client adds them to the count it shows (ruc).</param>
public sealed record BauCuaLocThuTable(
    BauCuaLocThuTablePhase Phase,
    long RemainingMilliseconds,
    BauCuaLocThuReels? LastReels,
    IReadOnlyList<BauCuaDice> Results,
    IReadOnlyList<BauCuaLocThuPlayer> Players,
    long HiddenPlayers);

/// <summary>A player whose bets OTHERS_BET tells: the chips it put down since the last telling, and its gold after them.</summary>
public sealed record BauCuaLocThuPlayerBets(long PlayerId, string DisplayName, long Gold, IReadOnlyList<BauCuaStake> Added);

/// <summary>A player PAY_MONEY pays: its gold once the round is settled, and what the round gave it back.</summary>
public readonly record struct BauCuaLocThuPayee(string DisplayName, long Gold, long Returned);

/// <summary>A gate that won, and the players shown at the table who had bet on it: their chips fly back to them.</summary>
public sealed record BauCuaLocThuWinningGate(int Gate, IReadOnlyList<long> PlayerIds);

/// <summary>One settled round of a player's bet history (GET_BET_HISTORY).</summary>
/// <param name="Net">What the round gave back less what the player staked: negative for a loss.</param>
public sealed record BauCuaLocThuHistoryItem(long Gn, long BetAtUnixMilliseconds, IReadOnlyList<BauCuaStake> Stakes, long Net, BauCuaDice Result);

/// <summary>One line of the top winners (FETCH_TOP): rank from 1, display name, amount.</summary>
public readonly record struct BauCuaLocThuRank(int Rank, string DisplayName, long Amount);
