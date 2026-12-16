using System.Collections.Immutable;

namespace Platform.Protocol.BauCua.Classic;

/// <summary>
/// Where Bầu Cua Classic travels and its command numbers, as the client spells them (docs/HOP-DONG-BAU-CUA.md §9): its own
/// socket (BCWSURL), zone "Simms", one house room (docs/HOP-DONG-PHONG-NHA.md). The client reads every frame of that socket
/// as its own — no gid on the frames (GameNetworkBauCuaHandler.ts:39-47). Its round numbers are BauCua_Message
/// (BetGameDefine.ts:15-19); the room and lobby numbers it shares with the card tables are in <see cref="Tables.TableWire"/>.
/// </summary>
public static class BauCuaClassicWire
{
    /// <summary>GameID.BAU_CUA_FULL (Define.ts:362).</summary>
    public const long GameId = 12;

    /// <summary>
    /// The one room every player is in (owner, 2026-10-16: one shared table): a house room, 2.1e9 + gid × 10,000 + its index 0
    /// (docs/HOP-DONG-PHONG-NHA.md §2). QUICK_PLAY always answers it.
    /// </summary>
    public const long RoomId = 2_100_120_000;

    /// <summary>
    /// The server id of the game's own socket, ws_bc (the lead, 2026-10-16): the <c>sid</c> of its quick play's <c>ri</c> and
    /// the <c>id</c> get-bid gives <c>cardGameServer2</c> — none of the sids a card room or the lobby gives (0, the table
    /// slots), as the page's GamePlayManager looks a sid up among its servers (GamePlayManager.ts:106-122).
    /// </summary>
    public const long ServerId = 1012;

    /// <summary>The seats the client shows (prefab_baucua: <c>playerViews</c>, 8): the richest of the room sit there.</summary>
    public const long Seats = 8;

    // BauCua_Message (BetGameDefine.ts:15-19). REBET (1102) the client never sends: "đặt lại" and "x2" send one SELF_BET a gate.
    public const long StartGame = 1100;
    public const long SelfBet = 1101;
    public const long OthersBet = 1103;
    public const long FinishGame = 1104;

    // GLOBAL_MESSAGE (Define.ts:1162, 1187, 1190-1191) the room reads beyond the card tables' (TableWire).
    public const long MessageInGame = 7;
    public const long UpdateMoney = 205;
    public const long HiddenUserOnline = 1106;

    /// <summary>
    /// The chips the table offers (owner, 2026-10-16: ten, 1K to 50M): the prefab's ten buttons, each labelled with the value
    /// it is given (ChipPanel.ts:81-90, ChipItem.ts:55-65) — sent in INGAME_JOIN_TABLE_INFOS (<c>coins</c>). The same ten as
    /// the generation-B table's, whose they are (<see cref="FourReels.BauCuaFourReelsWire.Chips"/>).
    /// </summary>
    public static ImmutableArray<long> Chips => FourReels.BauCuaFourReelsWire.Chips;

    /// <summary>The results the soi cầu board shows (SoiCauPopup.ts:39, <c>max_item</c>): a join carries as many.</summary>
    public const int ResultsShown = 30;
}

/// <summary>
/// <c>gS</c> of the room (BauCuaFullScreenGameView.ts:491-502): 4, 5 or 6, the client counts the bets down from <c>rmT</c>;
/// anything else, it waits for START_GAME. The client tells 4, 5 and 6 apart in nothing: the server sends 4.
/// </summary>
public enum BauCuaClassicPhase
{
    /// <summary>No bets now: the client waits for START_GAME.</summary>
    Waiting = 1,

    /// <summary>Taking bets: the client counts <c>rmT</c> down to the close.</summary>
    Betting = 4,
}

/// <summary>
/// A player in the room as INGAME_JOIN_TABLE_INFOS lists it (BauCuaFullScreenGameView.ts:503-514, 612-622): the client seats
/// the richest by <see cref="Gold"/>, finds itself by its display name (updateViewPostions, :643) and a player by its uid —
/// the lobby's uid, the player id.
/// </summary>
/// <param name="Bets">What the player holds on each gate this round (setCurrentBetState, :731-762); empty between rounds.</param>
public sealed record BauCuaClassicPlayer(long PlayerId, string DisplayName, long Gold, string AvatarUrl, IReadOnlyList<BauCuaStake> Bets);

/// <summary>Everything INGAME_JOIN_TABLE_INFOS (202) carries for one socket that joins the room.</summary>
/// <param name="RemainingMilliseconds">Of the bets, while <see cref="BauCuaClassicPhase.Betting"/>; 0 otherwise.</param>
/// <param name="Results">
/// The newest results for the soi cầu, oldest first, at most <see cref="BauCuaClassicWire.ResultsShown"/>: the client
/// REPLACES its list with them on every join (setBangSoiCau, :596-610) — unlike Lộc Thú's, which appends.
/// </param>
/// <param name="Players">The players listed in the room, the joining one among them.</param>
/// <param name="HiddenPlayers">Players in the room not listed: the client adds them to the count it shows (<c>ruc</c>).</param>
public sealed record BauCuaClassicTable(
    BauCuaClassicPhase Phase,
    long RemainingMilliseconds,
    IReadOnlyList<BauCuaDice> Results,
    IReadOnlyList<BauCuaClassicPlayer> Players,
    long HiddenPlayers);

/// <summary>
/// A player whose bets OTHERS_BET tells (BauCuaFullScreenGameView.ts:1014-1039): what it holds IN ALL on each gate it bet —
/// the client flies the difference with what it has drawn — and its gold after them.
/// </summary>
public sealed record BauCuaClassicBettor(long PlayerId, string DisplayName, long Gold, IReadOnlyList<BauCuaStake> Totals);

/// <summary>A player FINISH_GAME pays: its gold once the round is settled, and what the round gave it back.</summary>
public readonly record struct BauCuaClassicPayee(string DisplayName, long Gold, long Returned);

/// <summary>A gate that won, and the players shown in the room who had bet on it: their chips fly back to them.</summary>
public sealed record BauCuaClassicWinningGate(int Gate, IReadOnlyList<long> PlayerIds);

/// <summary>A player's gold as INGAME_UPDATE_MONEY sets it on its seat (BauCuaFullScreenGameView.ts:380-386).</summary>
public readonly record struct BauCuaClassicGold(long PlayerId, long Gold);
