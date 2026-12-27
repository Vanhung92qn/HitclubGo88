using System.Collections.Immutable;

namespace Platform.Protocol.BauCua.Mini;

/// <summary>
/// Bầu Cua Mini's names on the cc30 wire — the generation-B Ktek bundle <c>ktmn_5998</c>
/// (docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md), each as the client spells it. Client sources are cited as the contract cites them,
/// under <c>assets/scripts/</c>: CFG = T357/Config5998.js, GS = T362/gameState5998.js, DIR = T357/Director5998.js,
/// MAIN = T357/BauCuaMain5998.js, BTN = T358/UserBetBtnLayerController5998.js, HIS = T360/HistoryPopupController5998.js,
/// STA = T360/StaticPopupController5998.js, JPH = T360/HistoryJackpot5998.js, TOP = T360/TopPopupController5998.js,
/// GN = T240/game-network.js.
/// <para>
/// A mini game, not a table game: no table list, no seat, one round everybody watches. Its frames travel the cc30 socket the
/// Ktek bundles share with Xì Dách 7994 (KHAO-SAT-KTEK.md §2) — every frame of the round on the presence channel, every frame
/// of one player on the socket's own. Money on this wire is whole coins: nothing in the bundle scales it (unlike Sicbo 3998).
/// </para>
/// </summary>
public static class BauCuaMiniWire
{
    /// <summary>CFG:7, every request names it and every message of the game carries it as its <c>sid</c>.</summary>
    public const string ServiceId = "5998";

    /// <summary>The canonical gid (docs/cong/README.md §5): its rounds' <c>game_id</c>, its switch and its lease.</summary>
    public const short GameId = 4012;

    /// <summary>The lobby tile, and what the history calls sent as <c>gameId</c> (HIS:138, STA:36) and <c>serviceId</c> (JPH:74).</summary>
    public const string LobbyGameId = "ktmn_" + ServiceId;

    /// <summary>The one channel of the round (GS <c>onLeaveInit</c>): the client subscribes to it once it is in the game.</summary>
    public const string Channel = "presence-" + ServiceId;

    /// <summary>The top winners popup's call, under API_URL (TOP:30-42).</summary>
    public const string TopWinnersPath = "action/" + ServiceId + "/getTopWinnersInfo";

    // Requests the game's own (GS:813-822, 866-877; the framework's are Cc30Wire.JoinGame and Cc30Wire.SendChat).
    /// <summary>"Cược X2": doubles what the player holds on every gate of the round. No body but the round's number (GS:866-877).</summary>
    public const string BetX2 = "client-bettingX2-request";

    // Messages. GN:246-249 maps the short names jgr/sud/erp to these; the game is told the long ones.
    public const string JoinGameResult = "client-join-game-result";
    public const string StateUpdated = "state-updated";
    public const string Error = "error-pushed";
    public const string ChatMessage = "chat-message";
    public const string ChatHistory = "chat-history";

    // The round's phases, cs (GS, the map at the end of the file). A string, unlike Sicbo 3998's number.
    /// <summary>The dish is shaken, bets closed.</summary>
    public const string PhaseStart = "sg";

    /// <summary>Bets are taken until <c>nt</c>.</summary>
    public const string PhaseBetting = "bt";

    /// <summary>Bets closed, the result not shown yet.</summary>
    public const string PhaseEndBetting = "ebt";

    /// <summary>The dish is open: <c>dr</c> is the three dice.</summary>
    public const string PhaseShowResult = "sr";

    /// <summary>Paid; the next round opens at <c>nt</c>.</summary>
    public const string PhaseFinish = "f";

    // Error codes the bundle reads (MAIN:585-606). Every other code is dropped silently, so the game sends none.
    /// <summary>"Không đủ tiền cược".</summary>
    public const string NotEnoughMoney = "0001";

    /// <summary>Under the least stake.</summary>
    public const string UnderLeastStake = "0002";

    /// <summary>Over the most a round takes.</summary>
    public const string OverMostStake = "0003";

    /// <summary>"Đặt cược thất bại": the bet did not go in — the round closed under it, or its gate was refused.</summary>
    public const string BetFailed = "0031";

    /// <summary>Maintenance: the client shows its maintenance board and takes no more bets.</summary>
    public const string ServerMaintain = "0099";

    /// <summary>The jackpot the lobby tile and the game both draw (GS <c>_emitJackpotUpdate</c>, MAIN <c>updateJackPot</c>).</summary>
    public const string JackpotKey = ServiceId + "-JP-DAILOC";

    /// <summary>
    /// The second key the bundle floors on its way in (GS <c>_emitJackpotUpdate</c>). No surface of either client shows a number
    /// for it, so this game keeps no second pool (the lead, 2026-12-27): it is told as 0, never left out — a missing key would
    /// not break the client, and a wrong number would.
    /// </summary>
    public const string SecondJackpotKey = ServiceId + "-JP-DAICAT";

    /// <summary>
    /// The chips the client draws, sent as the table frame's <c>rob</c> (MAIN:274): ten, 1K to 50M, as CFG:20-25 holds them —
    /// the server's list wins, so this is the one place they live.
    /// </summary>
    public static readonly ImmutableArray<long> Chips =
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 50_000_000];

    /// <summary>The least a request may put on one gate (CFG:13 <c>BETTING_VALUE.min</c>).</summary>
    public const long LeastStake = 1_000;

    /// <summary>The most one player may hold over the whole round (CFG:12 <c>BETTING_VALUE.max</c>): the client refuses past it too.</summary>
    public const long MostPerRound = 1_000_000_000;

    /// <summary>How many gates: the six animals.</summary>
    public const int Gates = 6;

    /// <summary>The rounds <c>history/getLastResult</c> gives back (STA:37).</summary>
    public const int ResultsShown = 10;

    /// <summary>The pops <c>jackpothistory/rng</c> gives back a page (JPH:70-77).</summary>
    public const int PopsPerPage = 6;

    /// <summary>The names <c>action/5998/getTopWinnersInfo</c> gives back (TOP:33).</summary>
    public const int WinnersShown = 10;

    /// <summary>
    /// The largest lucky number a round may draw: the client pads it to six digits (RNGBaseUtil:214-222), so a seventh would
    /// be drawn unpadded and a ticket would read as a different number on the screen than in the ledger. The column's own
    /// bound (V910_baucua_mini.sql) is this number.
    /// </summary>
    public const int MostLuckyNumber = 999_999;

    /// <summary>What <c>jackpothistory/rng</c> calls this game's one pool (JPH:145-152 names it "Đại Lộc").</summary>
    public const string PopType = "DAILOC";

    /// <summary>
    /// The one gate an operator's ask stands on (docs/THIET-KE-HU.md §4; the lead, 2026-12-27): a pop here is shared by each
    /// player's TOTAL stake in the round, not by an animal, so the ask names gate 0 — as every Aviator version's does.
    /// </summary>
    public const int JackpotGate = 0;

    /// <summary>The chat line the client takes, in characters (ChatPopupController5998 <c>_validateContent</c>).</summary>
    public const int ChatLineLength = 40;

    /// <summary>The chat lines the client keeps (ChatPopupController5998: 100 kept, the last 20 drawn).</summary>
    public const int ChatLinesKept = 100;
}
