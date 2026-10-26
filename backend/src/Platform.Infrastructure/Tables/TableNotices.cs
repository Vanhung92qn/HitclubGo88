namespace Platform.Infrastructure.Tables;

/// <summary>
/// The words of the card tables that the WORKER leaves players (its resolver of rounds in doubt, an operator's void): the
/// worker cannot see the game host's own words, so the sentences it needs are written here too, and a test of the game
/// host holds them equal to the table's (<c>TableWords</c>; docs/THIET-KE-P6.md §12, p and u).
/// </summary>
public static class TableNotices
{
    /// <summary>p — a round voided on a fault, ONLY once its refund has committed.</summary>
    public const string RoundRefunded = "Ván vừa rồi đã bị huỷ do sự cố máy chủ. Tiền của bạn đã được hoàn lại đầy đủ.";

    /// <summary>u — a round quarantined: never says "refunded".</summary>
    public const string RoundUnderReview = "Ván vừa rồi đang được kiểm tra. Khoản tiền giữ của ván (nếu còn) sẽ được xử lý sau khi kiểm tra xong.";

    /// <summary>
    /// A round of the TABLE STACK voided (docs/THIET-KE-VI-BAN.md §11 Q-E, the owner's words): no coin moved under it, so
    /// nothing is refunded — every seat keeps the chips it had at the deal. Whoever voids such a round, its seats read this
    /// (<see cref="ITableMoney.VoidAsync"/>).
    /// </summary>
    public const string RoundVoidedChipsKept = "Ván vừa rồi đã bị huỷ do sự cố máy chủ. Chip của bạn được giữ nguyên.";
}
