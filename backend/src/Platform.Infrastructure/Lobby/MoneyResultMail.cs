using System.Globalization;

namespace Platform.Infrastructure.Lobby;

/// <summary>Which mail a player's finished deposit or withdrawal request gets (game.lobby_money_mail.kind, V484).</summary>
public enum MoneyResultKind : short
{
    /// <summary>A withdrawal done: its held coins left for good.</summary>
    WithdrawalDone = 1,

    /// <summary>A withdrawal the admin refused: its held coins went back to the main wallet in that same ledger transaction.</summary>
    WithdrawalRefused = 2,

    /// <summary>A deposit the admin refused: nothing moved.</summary>
    DepositRefused = 3,

    /// <summary>A request the admin accepted that could not be carried out: its note is an operator's, never shown.</summary>
    NotCarriedOut = 4,
}

/// <summary>
/// The words of a finished request's mail (News &amp; Mail lane, Phase 3; V484), in the Nạp/Rút lane's own manner
/// (MoneyAdjustmentStore.CreditMail): amounts as "#,0" in vi-VN with "đ", the transaction code of <c>MoneyCode</c> — never the id —, "tiền"
/// and never "xu", and no word of an approval ("duyệt"). A deposit done gets none here: the Nạp/Rút lane mails it with its coins.
/// </summary>
/// <remarks>
/// "Số tiền đã được hoàn lại" is true of every withdrawal the admin refused, never assumed: such a request reaches status 3 only through
/// MoneyAdjustmentStore.SettleHoldAsync(giveBack: true), which returns the hold and answers the request in ONE ledger transaction
/// (MoneyAdjustmentStore.cs:322-347); the admin's decision sends every withdrawal to the worker (V476: status 1 when amount &lt; 0), and the
/// reconciliation check MoneyRequestHoldHoldsItsRequest holds a refused withdrawal's hold at 0.
/// </remarks>
public static class MoneyResultMail
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>
    /// The mail a finished player request gets — or null for none (a deposit done, a request not finished). <paramref name="status"/> is
    /// game.admin_money_adjust.status (2 done, 3 refused), <paramref name="decision"/> its admin decision (1 accepted, 2 refused).
    /// </summary>
    public static MoneyResultKind? KindOf(long amount, short status, short? decision) => status switch
    {
        2 when amount < 0 => MoneyResultKind.WithdrawalDone,
        3 when decision == 2 => amount < 0 ? MoneyResultKind.WithdrawalRefused : MoneyResultKind.DepositRefused,
        3 => MoneyResultKind.NotCarriedOut,
        _ => null,
    };

    /// <summary>
    /// The title and words of the mail. <paramref name="note"/> is the admin's reason (shown for a refusal only); <paramref name="balanceAfter"/>
    /// the main wallet as the withdrawal's own ledger transaction read it (shown for a withdrawal done).
    /// </summary>
    public static (string Title, string Content) Of(MoneyResultKind kind, string code, long amount, string? note, long? balanceAfter)
    {
        ArgumentNullException.ThrowIfNull(code);
        var money = Money(amount);
        var why = Reason(note);
        return kind switch
        {
            MoneyResultKind.WithdrawalDone => (
                "Rút tiền thành công",
                $"Yêu cầu rút {money}đ của bạn đã thành công. Mã giao dịch: {code}." +
                (balanceAfter is { } balance ? $" Số dư sau giao dịch: {Money(balance)}đ." : string.Empty) + " Chúc bạn chơi vui vẻ!"),
            MoneyResultKind.WithdrawalRefused => (
                "Yêu cầu rút tiền bị từ chối",
                $"Yêu cầu rút {money}đ của bạn bị từ chối. Mã giao dịch: {code}.{why} Số tiền đã được hoàn lại vào tài khoản của bạn."),
            MoneyResultKind.DepositRefused => (
                "Yêu cầu nạp tiền bị từ chối",
                $"Yêu cầu nạp {money}đ của bạn bị từ chối. Mã giao dịch: {code}.{why}"),
            MoneyResultKind.NotCarriedOut => (
                amount < 0 ? "Yêu cầu rút tiền chưa thực hiện được" : "Yêu cầu nạp tiền chưa thực hiện được",
                $"Yêu cầu {(amount < 0 ? "rút" : "nạp")} {money}đ của bạn chưa thực hiện được. Mã giao dịch: {code}. Vui lòng gửi lại yêu cầu."),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown result."),
        };
    }

    private static string Money(long amount) => Math.Abs(amount).ToString("#,0", Vietnamese);

    // " Lý do: <the admin's words>." — or nothing, when the admin wrote none worth showing.
    private static string Reason(string? note)
    {
        var words = note?.Trim().TrimEnd('.', '!', ' ');
        return string.IsNullOrEmpty(words) ? string.Empty : $" Lý do: {words}.";
    }
}
