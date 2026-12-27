using System.Globalization;
using Platform.Core.Live;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.Live;

namespace Platform.GameHost.Games.Live.GenerationB;

/// <summary>
/// One game of the generation-B Live socket (docs/cong/go88/HOP-DONG-LIVE.md; docs/cong/THIET-KE-LIVE-DOI-B.md §4 L4c): what its version
/// alone says — its gid, its frames and commands, its <c>eid</c>s and the rules' gates they name, how its result is spelled, its words. The
/// narrator, watcher and commands are the same for every such game (<see cref="LiveGenerationBNarrator{TGame}"/>), one of each per game.
/// </summary>
/// <remarks>
/// 🔴 Served only where the gen-B wire is (<see cref="LiveGenerationBHosting"/>, from the dialect's services), never through
/// <see cref="LiveGameCatalog"/> as an <c>IDualGame</c> — unlike what HUONG-DAN-VIET-GAME-LIVE.md §2.2 says of a live game: the Dual gateway is
/// Sunwin's table of zone requests alone (ZoneCommands.ForSunwin), so a Dual game would be served to Sunwin's pages and never to these. The lead
/// of the portals' decision, 2026-12-14: a later lane must not "fix" it back.
/// </remarks>
internal interface ILiveGenerationBGame
{
    /// <summary>The platform's gid of the version, the one its rules, switch, rounds and chat room carry.</summary>
    short GameId { get; }

    /// <summary>The name its budgets and log lines carry (<c>taixiu-live-genb</c>).</summary>
    string Name { get; }

    /// <summary>Its frames and command numbers.</summary>
    ILiveGenerationBWire Wire { get; }

    /// <summary>The rules' gates, in the order the frames list them (<c>bs</c>).</summary>
    IReadOnlyList<short> Gates { get; }

    /// <summary>The <c>eid</c> the page names a rules' gate by.</summary>
    long EidOf(short gate);

    /// <summary>The rules' gate a page's <c>eid</c> names, or null for one it cannot send.</summary>
    short? GateOf(long eid);

    /// <summary>A result the rules read, as the wire spells it, with its round; null for one they do not.</summary>
    LiveGenerationBResult? ResultOf(string? resultRaw, long sessionId);

    /// <summary>The page's own words for the game under maintenance, said with a bet refused while the switch is closed.</summary>
    string MaintenanceWords { get; }

    /// <summary>A chat line's words as the room is told them.</summary>
    string ShownChat(string text);

    /// <summary>The code and words of a refusal of the core's admission.</summary>
    (long Code, string Words) Refusal(LiveBetRefusal refusal);

    /// <summary>How the guests of its virtual table bet and talk (<see cref="LiveGenerationBGuests{TGame}"/>): display only.</summary>
    LiveGenerationBGuestHabits Guests { get; }
}

/// <summary>
/// What both games say to their players: cmd 1 refusals (docs/cong/go88/HOP-DONG-LIVE.md §7) and the red lines of their chat. The pages show
/// the words of every code but the silent ones (3001, 3010: T589/MiniGameNode.ts:951-953).
/// </summary>
internal static class LiveGenerationBWords
{
    public const string BettingClosed = "Đã hết thời gian đặt cược.";

    /// <summary>The pages' own words for it (T095/TXController.ts:608; T774/XDLiveController.ts:887), the ones MGN:947 turns "Lỗi khi thực hiện số dư" into.</summary>
    public const string NotEnoughMoney = "Bạn không đủ số dư";

    public const string LeastBet = "Mức cược tối thiểu là 1.000.";

    public const string SessionEnded = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";

    public const string TooFast = "Thao tác quá nhanh, vui lòng thử lại.";

    public const string Busy = "Hệ thống đang bận, vui lòng thử lại.";

    /// <summary>Chat lines too fast: as the live games' on Sunwin, a red line in the writer's chat box only.</summary>
    public const string ChatSpam = "Bạn không thể spam chat";

    /// <summary>A round of ours refunded: the family's (i), told in a popup to each of its bettors.</summary>
    public static string Voided(long sessionId) =>
        string.Create(CultureInfo.InvariantCulture, $"Phiên #{sessionId} đã bị huỷ do sự cố. Tiền cược đã được hoàn lại.");

    /// <summary>
    /// A player's share of the table's jackpot paid after its round's result was told, the pop not known then: the room's own chat line.
    /// </summary>
    public static string PaidLate(long sessionId, string gate, string player, long won) =>
        string.Create(CultureInfo.InvariantCulture, $"Nổ hũ phiên #{sessionId} cửa {gate}: {player} nhận {TaiXiuBigWins.Amount(won)}");

    /// <summary>
    /// The code and words of a refusal of the core's admission: <paramref name="fundsCode"/> for a balance or a limit not covered — no ceiling
    /// but the balance and the JavaScript-safe most, so a limit passed is a balance not covered —; <paramref name="exclusiveWords"/> for a
    /// gate held beside its opposite, where the rules forbid it.
    /// </summary>
    public static (long Code, string Words) For(LiveBetRefusal refusal, long fundsCode, string? exclusiveWords) => refusal switch
    {
        LiveBetRefusal.RoundClosed => (LiveGenerationBWire.BettingClosed, BettingClosed),
        LiveBetRefusal.InsufficientFunds or LiveBetRefusal.OverGateLimit or LiveBetRefusal.OverRoundLimit => (fundsCode, NotEnoughMoney),
        LiveBetRefusal.BelowLeast or LiveBetRefusal.NotAUnit => (LiveGenerationBWire.Refused, LeastBet),
        LiveBetRefusal.ExclusiveGate when exclusiveWords is not null => (LiveGenerationBWire.Refused, exclusiveWords),
        LiveBetRefusal.SessionEnded => (LiveGenerationBWire.Refused, SessionEnded),
        // A right client cannot send these: silent, as a late chip.
        _ => (LiveGenerationBWire.BettingClosed, ""),
    };
}
