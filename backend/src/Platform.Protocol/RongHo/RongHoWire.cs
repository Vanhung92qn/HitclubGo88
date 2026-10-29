using System.Collections.Immutable;

namespace Platform.Protocol.RongHo;

/// <summary>
/// Where Rồng Hổ travels and its command numbers, as the client spells them (docs/HOP-DONG-RONG-HO.md). Its own socket
/// speaks the Dual gateway's protocol — zone "ShakeDisk", plugin <see cref="Plugin"/>, JSON (RongHoNetworkHandler.ts:75-199)
/// — so it is served on /ws/dual. It reads <c>[5, {cmd, …}]</c> and never looks at the gid every Dual frame carries.
/// Client sources under Client/assets/rongho/_restored_scripts/r000/: RD = RongHoDefine.ts, VC = RHViewController.ts.
/// </summary>
public static class RongHoWire
{
    /// <summary>GameID.RONGHO (Client/assets/base/_restored_scripts/r000/Define.ts:427).</summary>
    public const long GameId = 507;

    /// <summary>The one plugin of every request (RongHoNetworkHandler.ts:148, 214).</summary>
    public const string Plugin = "DragonTigerPlugin";

    // RH_Message (RD:226-242). 902/903/905/906/909-912 are the dealer-for-hire of the shared struct: never sent nor read.
    public const long SelfBet = 900;
    public const long OthersBet = 901;
    public const long StartGame = 904;
    public const long FinishGame = 907;
    public const long PayMoney = 908;

    /// <summary>RH_Message.FETCH_CHAT_HISTORY (RD:239): the client asks it on joining and on coming back (VC:516, 278).</summary>
    public const long FetchChatHistory = 1969;

    /// <summary>GLOBAL_MESSAGE.REFRESH_MONEY (RD:196): <c>As</c> sets the player's gold (VC:412-425, 448-458).</summary>
    public const long RefreshMoney = 310;

    /// <summary>GLOBAL_MESSAGE.MAINTAIN (RD:217): the client shows its maintenance screen and reconnects every 6 s until a
    /// START_GAME comes (RongHoNetworkHandler.ts:129; RHMaintain.ts:30-63).</summary>
    public const long Maintain = 369;

    /// <summary>
    /// The chips the table offers (owner Q2, 2026-10-28): the client's eleven chip buttons, in order (the scene's placeholders
    /// 1K … 50M); the client fills its buttons from <c>coins</c> and hides the rest (RongHoChipPanel.ts:93-102).
    /// </summary>
    public static readonly ImmutableArray<long> Chips =
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000, 50_000_000];
}

/// <summary>
/// <c>gS</c> of a table's state (VC:548): 4, 5 or 6 with time left, the client counts the bets down from <c>rmT</c>; anything
/// else, it waits for START_GAME and lays the last round's cards and gems out. The server sends 5 or 1 — never 4: on a 4 the
/// client lists the players first and starts counting 1.5 s later, and that start (<c>continue</c>, VC:1196-1206) empties its
/// list of players (VC:1219); left empty, it drops the seats and asks the table again at every arrival or leave (VC:615).
/// </summary>
public enum RongHoTablePhase
{
    /// <summary>No bets now: the client waits, the last round's cards on the table.</summary>
    Waiting = 1,

    /// <summary>Taking bets: the client counts <c>rmT</c> down at once, then lists the players.</summary>
    Betting = 5,
}

/// <summary>One gate (eid 1..7: Rồng, Hổ, Hòa, Rồng Đen, Hổ Đen, Rồng Đỏ, Hổ Đỏ) and an amount on it.</summary>
public readonly record struct RongHoStake(int Gate, long Amount);

/// <summary>
/// The two cards of a round as the client reads them (<c>dra</c>, <c>tig</c>): each a rank letter of "a23456789tjqk" then a
/// suit letter of "scdh" (VC:1597-1605). Built by the game from its cards; checked here for shape.
/// </summary>
public readonly record struct RongHoCards(string Dragon, string Tiger);

/// <summary>
/// The five gems of the slot machine (<c>dice.d1..d5</c>, SlotGems), each 1..5 — black, red, purple, gold, green; the client
/// shows no gem for anything else (RHJackpot_SlotMachineItemView.ts:25-30).
/// </summary>
public readonly record struct RongHoSlotGems(int First, int Second, int Third, int Fourth, int Fifth);

/// <summary>A round as the table shows it once revealed: its cards, its result code (1/2/3) and the slot machine's gems.</summary>
public readonly record struct RongHoShownCoup(RongHoCards Cards, int ResultCode, RongHoSlotGems Gems);

/// <summary>
/// A player at the table as INGAME_JOIN_TABLE_INFOS lists it (VC:584-602, 670-680): the client seats the six richest by
/// <see cref="Gold"/>, finds itself by its display name (VC:1094, 1129) and a player by its uid — the lobby's uid, the
/// player id.
/// </summary>
/// <param name="Bets">What the player holds on each gate this round; empty between rounds.</param>
public sealed record RongHoPlayer(long PlayerId, string DisplayName, long Gold, string AvatarUrl, IReadOnlyList<RongHoStake> Bets);

/// <summary>Everything INGAME_JOIN_TABLE_INFOS (202) carries for one socket that joins the table.</summary>
/// <param name="RemainingMilliseconds">Of the bets, while <see cref="RongHoTablePhase.Betting"/>; 0 otherwise.</param>
/// <param name="RoundNumber">The round on the table (<c>sid</c>): the client lets "đặt lại" back on when it changes (VC:606-607).</param>
/// <param name="LastCoup">
/// The round last revealed — its cards and gems are laid out when not betting (VC:553-582, read unchecked). Required while
/// <see cref="RongHoTablePhase.Waiting"/>; sent too while betting when there is one.
/// </param>
/// <param name="Results">
/// Result codes for the soi cầu, oldest first. While betting the client APPENDS them to its list; while waiting it clears
/// the list first (VC:1037-1040, 1208-1209) — the narrator decides which the socket needs.
/// </param>
/// <param name="Players">The players shown at the table, the joining one among them.</param>
/// <param name="HiddenPlayers">Players at the table not listed: the client adds them to the count it shows (ruc).</param>
public sealed record RongHoTable(
    RongHoTablePhase Phase,
    long RemainingMilliseconds,
    long RoundNumber,
    RongHoShownCoup? LastCoup,
    IReadOnlyList<int> Results,
    IReadOnlyList<RongHoPlayer> Players,
    long HiddenPlayers);

/// <summary>A player whose bets OTHERS_BET tells: the chips it put down since the last telling, and its gold after them.</summary>
public sealed record RongHoPlayerBets(long PlayerId, string DisplayName, long Gold, IReadOnlyList<RongHoStake> Added);

/// <summary>A player PAY_MONEY pays: its gold once the round is settled, and what the round gave it back.</summary>
public readonly record struct RongHoPayee(string DisplayName, long Gold, long Returned);

/// <summary>A gate the round paid (won, or refunded on a tie), and the players shown who had bet on it: their chips fly back.</summary>
public sealed record RongHoPaidGate(int Gate, IReadOnlyList<long> PlayerIds);

/// <summary>One settled round of a player's bet history (GET_BET_HISTORY).</summary>
/// <param name="Net">What the round gave back less what the player staked: negative for a loss.</param>
/// <param name="WinningGates">The gates the round won, ascending (<c>rs</c> "1,4"; a tie "3").</param>
public sealed record RongHoHistoryItem(long RoundNumber, long BetAtUnixMilliseconds, IReadOnlyList<RongHoStake> Stakes, long Net, IReadOnlyList<int> WinningGates);

/// <summary>
/// One pop of the jackpot as FETCH_JP_HISTORY shows it (RongHoJackpotHistoryView.ts:154-183): when, the pool that popped, the
/// gate it popped on (<c>blacks</c>), the gems the round laid (<c>results</c>; the client paints all five with the first) and
/// its largest shares.
/// </summary>
public sealed record RongHoJackpotPopShown(DateTimeOffset At, long Amount, int Gate, IReadOnlyList<int> Results, IReadOnlyList<RongHoJackpotWinnerShown> Winners);

/// <summary>A name a pop was shared to, as the history shows it: its share and its stake on the popped gate.</summary>
public readonly record struct RongHoJackpotWinnerShown(string DisplayName, long Won, long Stake);

/// <summary>One line of the top winners (FETCH_TOP): rank from 1, display name, amount.</summary>
public readonly record struct RongHoRank(int Rank, string DisplayName, long Amount);

/// <summary>One line of the table's chat as FETCH_CHAT_HISTORY returns it: who wrote it and what.</summary>
public readonly record struct RongHoChatLine(string DisplayName, string Line);
