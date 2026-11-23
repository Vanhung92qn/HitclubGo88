using System.Text.RegularExpressions;
using Platform.Api.Paygate;
using Platform.Infrastructure.MoneyAdjustments;

namespace Platform.Identity.Tests;

/// <summary>
/// Every word of the money requests the player reads — the cashier's popups and refusals, the histories' states, the credit mails — says
/// "tiền", never "xu", and never speaks of an approval ("duyệt") or of an admin (the owner, 2026-11-23: a request is sent, it is processing,
/// it is done). A request is named by its transaction code, never by its id. No database.
/// </summary>
public sealed partial class CashierWordsTests
{
    [Fact]
    public void Nothing_the_player_reads_says_xu_duyet_or_admin()
    {
        var words = new List<string> { CashierMessages.InvalidSlip, CashierMessages.UnknownBank, CashierMessages.OutcomeUnknown };
        foreach (var deposit in new[] { true, false })
        {
            words.Add(CashierMessages.Requested(deposit, 100_000, 5));
            words.AddRange(Enum.GetValues<MoneyRequestRefusal>().Select(why => CashierMessages.Refused(why, 3, deposit)));
            words.AddRange(Enum.GetValues<MoneyAdjustmentStatus>().Select(status => Cashier.LineOf(
                new MoneyRequestLine(5, deposit ? 100_000 : -100_000, status, null, DateTimeOffset.UnixEpoch, null, new MoneyRequestSlip(null, null, null)),
                deposit).StatusDescription));
        }

        foreach (var source in Enum.GetValues<MoneyAdjustmentSource>())
        {
            var (title, content) = MoneyAdjustmentStore.CreditMail(source, MoneyCode.Of(5), 100_000, 200_000);
            words.Add(title);
            words.Add(content);
        }

        // The check saw the words: every refusal and state of both directions, and the one a withdrawal's refusal reads.
        Assert.True(words.Count >= 3 + (2 * (1 + Enum.GetValues<MoneyRequestRefusal>().Length + Enum.GetValues<MoneyAdjustmentStatus>().Length)) + 4, $"{words.Count} words");
        Assert.Contains("Từ chối, đã hoàn tiền", words);
        foreach (var word in words)
        {
            Assert.DoesNotMatch(Coin(), word);
            Assert.DoesNotContain("duyệt", word, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("admin", word, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void A_request_is_named_by_its_code_never_its_id()
    {
        foreach (var deposit in new[] { true, false })
        {
            var popup = CashierMessages.Requested(deposit, 100_000, 5);
            Assert.Equal($"Đã gửi yêu cầu {(deposit ? "nạp" : "rút")} tiền 100.000đ thành công! Mã giao dịch: N2KMTB. Theo dõi trạng thái trong mục Lịch sử.", popup);
            Assert.DoesNotContain("#5", popup, StringComparison.Ordinal);
            var line = Cashier.LineOf(
                new MoneyRequestLine(5, deposit ? 100_000 : -100_000, MoneyAdjustmentStatus.AwaitingApproval, null, DateTimeOffset.UnixEpoch, null, new MoneyRequestSlip(null, null, null)),
                deposit);
            Assert.Equal("N2KMTB", line.TransactionCode);
        }

        Assert.Equal(
            ("Nạp tiền thành công", "Yêu cầu nạp 100.000đ của bạn đã thành công. Mã giao dịch: N2KMTB. Số dư hiện tại: 200.000đ. Chúc bạn chơi vui vẻ!"),
            MoneyAdjustmentStore.CreditMail(MoneyAdjustmentSource.PlayerRequest, MoneyCode.Of(5), 100_000, 200_000));
        Assert.Equal(
            ("Cộng tiền thành công", "Tài khoản của bạn vừa được cộng 100.000đ. Mã giao dịch: N2KMTB. Số dư hiện tại: 200.000đ. Chúc bạn chơi vui vẻ!"),
            MoneyAdjustmentStore.CreditMail(MoneyAdjustmentSource.AdminDirect, MoneyCode.Of(5), 100_000, 200_000));
    }

    // "xu" as a word of its own: not the start of "xuất", "xuống".
    [GeneratedRegex(@"(?<![\p{L}\p{N}])xu(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Coin();
}
