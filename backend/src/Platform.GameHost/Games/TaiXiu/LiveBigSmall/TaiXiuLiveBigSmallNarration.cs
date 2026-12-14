using System.Globalization;
using Games.TaiXiu;
using Games.TaiXiu.LiveBigSmall;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.TaiXiu.LiveBigSmall;

namespace Platform.GameHost.Games.TaiXiu.LiveBigSmall;

/// <summary>
/// What Tài Xỉu Live's gen-B frames are made of, from what the core's table read says (docs/cong/go88/HOP-DONG-LIVE.md §2.2): pure, no I/O,
/// the clock passed in — the narrator and the commands call these, and the tests do without a host.
/// </summary>
internal static class TaiXiuLiveBigSmallNarration
{
    /// <summary>The two gates in the order the page reads them (Tài, Xỉu), as the rules number them.</summary>
    private static readonly short[] Gates = [(short)Side.Tai, (short)Side.Xiu];

    /// <summary>Our round laid on the newest Dealer round, when the newest of ours is that one.</summary>
    public static LiveBetRoundRecord? RoundOf(LiveTableRead table) =>
        table is { Round: { } round, Dealer: { } dealer } && round.SessionId == dealer.SessionId ? round : null;

    /// <summary>Whether a player can bet on the newest Dealer round now: ours is laid on it, open, before its close.</summary>
    public static bool TakesBets(LiveTableRead table, DateTimeOffset now) =>
        RoundOf(table) is { Status: LiveBetRoundStatus.Open } round && round.ClosesAt > now;

    /// <summary>
    /// Whole milliseconds left until <paramref name="until"/>, never below 0. The page counts the Dealer's close down (<c>rmT</c>,
    /// <c>rmTSed</c>) and stops taking bets 5 s before its 0 (timeNgungCuocTXLive, G T099/TXLiveController.ts:97, 443): our close comes
    /// the money's margin before the Dealer's, so the page stops before ours.
    /// </summary>
    public static long MillisecondsUntil(DateTimeOffset until, DateTimeOffset now) => until <= now ? 0 : (long)(until - now).TotalMilliseconds;

    /// <summary>The newest Dealer round's betting window (<c>tFB</c>): as the upstream said it, else our round's on its close, else 0.</summary>
    public static long WindowOf(LiveTableRead table)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (table.Dealer is { OpensAt: { } opens, ClosesAt: { } closes } && closes > opens)
        {
            return (long)(closes - opens).TotalMilliseconds;
        }

        return RoundOf(table) is { } round && round.DealerClosesAt > round.OpensAt ? (long)(round.DealerClosesAt - round.OpensAt).TotalMilliseconds : 0;
    }

    /// <summary>
    /// Both gates of ours on the newest Dealer round, with <paramref name="own"/>'s stakes — zeros where no round of ours is laid on it. A
    /// gate's total and bettors are never below the player's own: the table is read every 500 ms, the player's own after its COMMIT.
    /// </summary>
    public static IReadOnlyList<TaiXiuLiveBigSmallGate> GatesOf(LiveTableRead table, IReadOnlyDictionary<short, long> own)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(own);
        var ours = RoundOf(table) is not null;
        return [.. Gates.Select(gate => GateOf(gate, ours ? table.Totals.GetValueOrDefault(gate) : 0, ours ? table.PlayersByGate.GetValueOrDefault(gate) : 0, own.GetValueOrDefault(gate)))];
    }

    /// <summary>What a player holds, the gates held only (15002's <c>bs</c>), with the gates' totals as <paramref name="table"/> read them.</summary>
    public static IReadOnlyList<TaiXiuLiveBigSmallGate> HeldOf(IReadOnlyDictionary<short, long> stakes, LiveTableRead? table)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        var ours = table is not null && RoundOf(table) is not null;
        return
        [
            .. Gates.Where(gate => stakes.GetValueOrDefault(gate) > 0)
                .Select(gate => GateOf(gate, ours ? table!.Totals.GetValueOrDefault(gate) : 0, ours ? table!.PlayersByGate.GetValueOrDefault(gate) : 0, stakes[gate])),
        ];
    }

    /// <summary>A gate's <c>eid</c> on the wire: the rules number the gates as the page does (1 Tài, 2 Xỉu).</summary>
    public static long EidOf(short gate) => gate;

    /// <summary>The gate a page's <c>eid</c> names, or null for one it cannot send.</summary>
    public static short? GateOf(long eid) => eid is TaiXiuLiveBigSmallWire.Tai or TaiXiuLiveBigSmallWire.Xiu ? (short)eid : null;

    /// <summary>A result the rules read, as dice with its round; null for one they do not.</summary>
    public static TaiXiuLiveBigSmallDice? DiceOf(string? resultRaw, long sessionId) =>
        TaiXiuLiveBigSmallRules.TryReadDice(resultRaw) is { } dice ? new TaiXiuLiveBigSmallDice(dice.First, dice.Second, dice.Third, sessionId) : null;

    /// <summary>The Dealer's results as the road (<c>htr</c>): OLDEST first, those the rules read, but the round whose result is not told yet.</summary>
    public static IReadOnlyList<TaiXiuLiveBigSmallDice> History(IReadOnlyList<LiveResult> newestFirst, long untoldSession)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        return
        [
            .. newestFirst
                .Where(result => result.SessionId != untoldSession)
                .Select(result => DiceOf(result.ResultRaw, result.SessionId))
                .OfType<TaiXiuLiveBigSmallDice>()
                .Reverse(),
        ];
    }

    /// <summary>
    /// The table a 15000 shows, as the narrator has told it (<paramref name="resultTold"/>: the newest Dealer round's result was told), with
    /// what the zone's own player holds and got back there (<paramref name="standing"/>, read now) and the room's newest lines.
    /// </summary>
    public static TaiXiuLiveBigSmallTable TableOf(
        LiveTableView view,
        bool resultTold,
        LivePlayerStanding? standing,
        IReadOnlyList<LivestreamChatLine> chat,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(chat);
        var table = view.Table;
        var dealer = table.Dealer;
        var round = RoundOf(table);
        var result = resultTold && dealer is not null ? DiceOf(dealer.ResultRaw, dealer.SessionId) : null;
        var phase = result is not null ? 3 : !resultTold && TakesBets(table, now) ? 2 : 1;
        var history = History(view.Results, resultTold || dealer is null ? 0 : dealer.SessionId);
        if (result is not null && (history.Count == 0 || history[^1].SessionId != result.SessionId))
        {
            // With d1 the page takes the road's last for the round shown (T095/TXController.ts:833-834): it is that round, read or not yet.
            history = [.. history.Where(dice => dice.SessionId != result.SessionId), result];
        }

        var own = standing?.Stakes ?? new Dictionary<short, long>();
        return new TaiXiuLiveBigSmallTable(
            SessionId: dealer?.SessionId ?? 0,
            Phase: phase,
            RemainingMilliseconds: phase == 2 ? MillisecondsUntil(round!.DealerClosesAt, now) : 0,
            BettingMilliseconds: WindowOf(table),
            History: history,
            Gates: GatesOf(table, own),
            Result: result,
            Won: result is not null && round is { Status: LiveBetRoundStatus.Settled } ? standing?.Returned ?? 0 : 0,
            DealerName: dealer?.DealerName ?? "",
            Chat: [.. chat.Select(line => ChatLineOf(line, stamp: null))]);
    }

    /// <summary>A line of the room as the page shows it: the writer's name, its words made safe (<see cref="ShownChat"/>).</summary>
    public static TaiXiuLiveBigSmallChatLine ChatLineOf(LivestreamChatLine line, long? stamp)
    {
        ArgumentNullException.ThrowIfNull(line);
        return new TaiXiuLiveBigSmallChatLine(line.SenderName, ShownChat(line.Text ?? ""), stamp, TaiXiuLiveBigSmallWire.PlayerLine);
    }

    /// <summary>
    /// A line's words as the room is told them: "txl" written <c>TXL</c>, nothing else changed. 🔴 The page reads a line with "txl" in it as
    /// its own random dice, "[txl] a,b,c", and splits it with no check (T101/TXLiveChatController.ts:111-115, 286-287): a line with "txl" and
    /// no space after it throws in every page that shows it, and the chat box it was drawing into stays broken.
    /// </summary>
    public static string ShownChat(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace("txl", "TXL", StringComparison.Ordinal);
    }

    private static TaiXiuLiveBigSmallGate GateOf(short gate, long total, long bettors, long own) =>
        new(EidOf(gate), own, own > 0 ? Math.Max(bettors, 1) : bettors, Math.Max(total, own));
}

/// <summary>
/// What Tài Xỉu Live's gen-B version says to its players: cmd 1 refusals (docs/cong/go88/HOP-DONG-LIVE.md §7) and the red lines of its chat.
/// The page shows the words of every code but the silent ones (3001, 3010: T589/MiniGameNode.ts:951-953).
/// </summary>
internal static class TaiXiuLiveBigSmallWords
{
    public const string BettingClosed = "Đã hết thời gian đặt cược.";

    /// <summary>The page's own words for it (T095/TXController.ts:608), the ones MGN:947 turns "Lỗi khi thực hiện số dư" into.</summary>
    public const string NotEnoughMoney = "Bạn không đủ số dư";

    public const string LeastBet = "Mức cược tối thiểu là 1.000.";

    public const string OneSide = "Mỗi phiên chỉ được đặt Tài hoặc Xỉu.";

    public const string SessionEnded = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";

    public const string TooFast = "Thao tác quá nhanh, vui lòng thử lại.";

    public const string Busy = "Hệ thống đang bận, vui lòng thử lại.";

    /// <summary>The game's switch closed: the page's own maintenance words (G T099/TXLiveController.ts:1394).</summary>
    public const string Maintenance = "Tài xỉu livestream đang bảo trì, vui lòng quay lại sau.";

    /// <summary>Chat lines too fast: as Tài Xỉu Live's on Sunwin, a red line in the writer's chat box only.</summary>
    public const string ChatSpam = "Bạn không thể spam chat";

    /// <summary>A round of ours refunded: the family's (i), told in a popup to each of its bettors.</summary>
    public static string Voided(long sessionId) =>
        string.Create(CultureInfo.InvariantCulture, $"Phiên #{sessionId} đã bị huỷ do sự cố. Tiền cược đã được hoàn lại.");

    /// <summary>The code and words of a refusal of the core's admission.</summary>
    public static (long Code, string Words) For(LiveBetRefusal refusal) => refusal switch
    {
        LiveBetRefusal.RoundClosed => (TaiXiuLiveBigSmallWire.BettingClosed, BettingClosed),
        // No ceiling but the balance and the JavaScript-safe most: a limit passed is a balance not covered.
        LiveBetRefusal.InsufficientFunds or LiveBetRefusal.OverGateLimit or LiveBetRefusal.OverRoundLimit => (TaiXiuLiveBigSmallWire.NotEnoughMoney, NotEnoughMoney),
        LiveBetRefusal.BelowLeast or LiveBetRefusal.NotAUnit => (TaiXiuLiveBigSmallWire.Refused, LeastBet),
        LiveBetRefusal.ExclusiveGate => (TaiXiuLiveBigSmallWire.Refused, OneSide),
        LiveBetRefusal.SessionEnded => (TaiXiuLiveBigSmallWire.Refused, SessionEnded),
        // A right client cannot send these: silent, as a late chip.
        _ => (TaiXiuLiveBigSmallWire.BettingClosed, ""),
    };
}
