using System.Globalization;

namespace Platform.GameHost.Tables;

/// <summary>
/// The words a player reads from the frame's core, as the owner approved them (docs/THIET-KE-P6.md §12, "Câu chữ người
/// chơi thấy"; docs/HOP-DONG-TIEN-LEN.md §12): each is named by what happened, with its letter in that table. The one
/// text the CLIENT compares — the refusal to leave in mid-game — is not here: it is <c>TableWire.CannotLeaveWhilePlaying</c>.
/// </summary>
/// <remarks>
/// A sentence says "refunded" only where a void has COMMITTED (CLAUDE.md rule 19): <see cref="RoundVoidedByFault"/>,
/// <see cref="RoundVoidedForUpgrade"/>, <see cref="ClosedByOperatorRefunded"/> and <see cref="RoundNotDealt"/> — and
/// nothing else here may. And a sentence about a ROUND is read by the seats of that round alone: a seat that only
/// watched reads that the table closed.
/// </remarks>
internal static class TableWords
{
    /// <summary>b — the game's switch is closed.</summary>
    public const string GameClosed = "Game đang tạm dừng để bảo trì. Vui lòng quay lại sau.";

    /// <summary>c — a stake or a table size the game does not serve.</summary>
    public const string StakeNotOpen = "Mức cược này chưa mở.";

    /// <summary>d — busy, too fast, or a command that made the server fail.</summary>
    public const string Busy = "Hệ thống đang bận, vui lòng thử lại.";

    /// <summary>e — the player has a seat at another table.</summary>
    public const string SeatedElsewhere = "Bạn đang ngồi ở một bàn khác.";

    /// <summary>g — the owner starts while nobody else is ready.</summary>
    public const string NobodyReady = "Chưa có người chơi nào sẵn sàng.";

    /// <summary>l — the balance does not cover the next round's hold.</summary>
    public const string CannotCoverNextRound = "Số dư không đủ cho ván tiếp theo ở mức cược này.";

    /// <summary>m — a seat somebody is behind did not say "ready" for a minute while somebody waited for it.</summary>
    public const string NotReady = "Bạn đã rời bàn vì chưa sẵn sàng.";

    /// <summary>
    /// aa — a seat at a waiting table whose page fell SILENT (its tab hidden: no ping) and stayed so: it is removed as a
    /// seat whose socket was lost is. Not m: the seat may well have said "ready" before it went.
    /// </summary>
    public const string Inactive = "Bạn đã rời bàn vì không hoạt động.";

    /// <summary>r — one seat sat alone at its table for a quarter of an hour: the table closes.</summary>
    public const string ClosedAlone = "Bàn đã đóng vì chưa có người chơi cùng.";

    /// <summary>s — the answer to "Báo quây": recorded, and nothing promised.</summary>
    public const string Reported = "Cảm ơn bạn. Thông tin đã được ghi nhận để kiểm tra.";

    /// <summary>n — the machine played every turn the seat had.</summary>
    public const string PlayedNoMove = "Bạn đã rời bàn vì không thao tác trong ván vừa rồi.";

    /// <summary>o — the table closes for an upgrade, no round lost.</summary>
    public const string Upgraded = "Máy chủ vừa được nâng cấp. Mời bạn chọn bàn để chơi tiếp.";

    /// <summary>p — a round was voided by a fault or a stop: ONLY once its refund has committed.</summary>
    public const string RoundVoidedByFault = "Ván vừa rồi đã bị huỷ do sự cố máy chủ. Tiền của bạn đã được hoàn lại đầy đủ.";

    /// <summary>q — a round was voided at the limit of an upgrade: ONLY once its refund has committed.</summary>
    public const string RoundVoidedForUpgrade = "Ván đã bị huỷ để nâng cấp máy chủ. Tiền của bạn đã được hoàn lại đầy đủ.";

    /// <summary>
    /// y — the table closed on a fault, for a seat no round's words are about: no round was running, or the seat only
    /// watched. It speaks of no result and of no money: nothing of this seat's was held.
    /// </summary>
    public const string ClosedByFault = "Bàn đã đóng do sự cố máy chủ. Mời bạn chọn bàn khác.";

    /// <summary>
    /// t, for the seats of a round that IS settled when its table closes on a fault: the result stands, and they may not
    /// have seen it.
    /// </summary>
    public const string ClosedByFaultResultStands = "Bàn đã đóng do sự cố máy chủ. Kết quả ván vừa rồi đã được ghi nhận. Mời bạn chọn bàn khác.";

    /// <summary>
    /// z — a round whose hold was taken and that was voided BEFORE ANY CARD, because somebody of it had lost their
    /// connection meanwhile: ONLY once its refund has committed. The notice of that void; the table itself waits on.
    /// </summary>
    /// <remarks>
    /// TRUE WHENEVER IT IS READ (review FM2-1). A notice is read at the player's next LOBBY login, and the table of this
    /// one lives on: a seat that plays on reads it after later rounds it really played, and may have lost. So it names
    /// no "round just now" and no "your money": it says that AN EARLIER round was never dealt, and that what was held
    /// FOR THAT ROUND went back — which is what the account's history shows, a hold and its return.
    /// </remarks>
    public const string RoundNotDealt = "Một ván trước đó chưa kịp chia bài đã được huỷ vì có người chơi mất kết nối. Khoản tiền giữ cho ván đó đã được hoàn lại đầy đủ.";

    /// <summary>
    /// u — the round could be neither settled nor voided, or nobody knows which: its holds stay where they are. TRUE
    /// WHICHEVER WAY IT ENDS (review FM2-6): "if any is left" — a round found settled after all, and a hold that was
    /// never applied, leave nothing held and are promised nothing; these are the seats' last words about that round.
    /// It never says "refunded": no void has committed when it is said.
    /// </summary>
    public const string RoundUnderReview = "Ván vừa rồi đang được kiểm tra. Khoản tiền giữ của ván (nếu còn) sẽ được xử lý sau khi kiểm tra xong.";

    /// <summary>
    /// v — the account has table money no round of an open table holds: a round IN DOUBT whose table closed (ended by
    /// the resolver within its grace: "try again") or, rarely, money a fault stranded ("if it lasts, support").
    /// </summary>
    public const string StrandedStack = "Tài khoản của bạn có một khoản tiền bàn đang được xử lý. Vui lòng thử lại sau ít phút; nếu vẫn chưa vào được bàn, hãy liên hệ hỗ trợ.";

    /// <summary>
    /// w — the table is gone. Only ever a NOTICE (docs/THIET-KE-P6.md §5.16, §12): what the sweep of a slot's earlier
    /// epochs leaves for a seat of a table it closed whose round it did not have to void — the seat held no money there.
    /// </summary>
    public const string TableGone = "Bàn đã đóng.";

    /// <summary>x, first sentence — an operator closed the table and no round was voided for it.</summary>
    public const string ClosedByOperator = "Bàn đã được đóng để bảo trì.";

    /// <summary>x — an operator closed the table under a round: ONLY once its refund has committed.</summary>
    public const string ClosedByOperatorRefunded = "Bàn đã được đóng để bảo trì. Tiền của bạn đã được hoàn lại đầy đủ.";

    /// <summary>
    /// The table stack (docs/THIET-KE-VI-BAN.md §11 Q-E, the owner's words): a round voided on a fault moved no coin — every
    /// seat keeps the chips it had at the deal. Equal to <c>TableNotices.RoundVoidedChipsKept</c>, the store's notice.
    /// </summary>
    public const string RoundVoidedChipsKept = "Ván vừa rồi đã bị huỷ do sự cố máy chủ. Chip của bạn được giữ nguyên.";

    /// <summary>The table stack: q's case — a round voided at the limit of an upgrade; nothing moved.</summary>
    public const string RoundVoidedForUpgradeChipsKept = "Ván đã bị huỷ để nâng cấp máy chủ. Chip của bạn được giữ nguyên.";

    /// <summary>The table stack: x's case — an operator closed the table under a round; nothing moved.</summary>
    public const string ClosedByOperatorChipsKept = "Bàn đã được đóng để bảo trì. Chip của bạn được giữ nguyên.";

    /// <summary>
    /// The table stack (docs/THIET-KE-VI-BAN.md §11 Q-D, the owner's words): a seat with fewer chips than the least dealt did not
    /// buy within its time at a waiting table (K3).
    /// </summary>
    public const string NotEnoughChips = "Bạn đã rời bàn vì không đủ chip cho ván tiếp theo.";

    /// <summary>A booking (cmd 315) of a table with no place left.</summary>
    public const string TableFull = "Bàn đã đủ người.";

    /// <summary>The table stack: a buy-in above what the main balance holds.</summary>
    public const string BuyInCannotCover = "Bạn không đủ tiền để mua chip.";

    /// <summary>The table stack: a first buy-in of a sitting below the least it buys (<c>mMBI</c>).</summary>
    public static string BuyInBelowLeast(long least) => $"Lần mua chip đầu tiên cần ít nhất {Coins(least)}.";

    /// <summary>The table stack: a buy-in that would take the seat's chips above the most it holds (<c>MMBI</c>) — refused whole (§1 C4).</summary>
    public static string BuyInAboveMost(long most) => $"Chip trên bàn không được vượt quá {Coins(most)}.";

    /// <summary>a — the balance is below what the table asks of a player who sits down.</summary>
    public static string NeedsAtLeast(long minimum, long stake) =>
        $"Bạn cần tối thiểu {Coins(minimum)} để vào bàn mức cược {Coins(stake)}.";

    /// <summary>A number of coins as the client's own labels group it: 100.000.</summary>
    private static string Coins(long amount) => amount.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.');
}
