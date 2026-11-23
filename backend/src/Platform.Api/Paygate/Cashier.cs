using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Primitives;
using Platform.Api.Lobby;
using Platform.Core.Identity;
using Platform.Infrastructure.MoneyAdjustments;

namespace Platform.Api.Paygate;

// The client's own cashier screens — the lobby's Nạp (TopupPopup) and Rút (CashoutPopup) — answered for the players' money requests
// (docs/THIET-KE-NAP-RUT.md §4): one bank of the sandbox, its deposit slip (tab "Ngân hàng tạo phiếu"), its withdrawal slip, and both
// histories. Every name is the client's, declared explicitly and cited. Abbreviations, under Client/assets/lobby/_restored_scripts/:
//   TP  = r007/TopupPopup.ts            CP  = r005/CashoutPopup.ts
//   NTP = r006/NganHangTaoPhieuTopupView.ts   NCV = r004/NganHangCashoutView.ts
//   NNH = r006/NapNganHangHistoryPopup.ts     RNH = r004/RutNganHangHistoryPopup.ts
//   NNI = r006/NapNganHangHistoryItemView.ts  RNI = r004/RutNganHangHistoryItemView.ts

/// <summary>The cashier's commands of services.paygate (<see cref="PaygateEndpoints"/>).</summary>
internal static class Cashier
{
    /// <summary>The one deposit type (TP:415-423, NNH:311-315: a history line's type names it).</summary>
    public const int DepositType = 1;

    /// <summary>The one longest text kept of what the player typed (V476's ck_admin_money_adjust_slip).</summary>
    public const int MaxSlipLength = 100;

    /// <summary>
    /// fetchBankAccounts (TP:336-342, CP:537-543): EVERY bank of the catalog (docs/THIET-KE-NAP-RUT.md §8; the owner, 2026-11-23: many
    /// banks, the player picks any), in the admin's order, with the arrays the two callbacks read without a null check:
    /// <list type="bullet">
    /// <item>a bank taking deposits carries its one account — id = the bank's id — with its VietQR (<see cref="VietQr.Base64"/>): the deposit
    ///   screen lists every account (TP:378-412, NTP:290-321) and shows the chosen one's number and QR (NTP:404-428);</item>
    /// <item>a bank taking withdrawals says supportWithdraw: the withdrawal screen lists those (TP:372, NCV:272-283);</item>
    /// <item>every bank is listed even when it takes neither: the histories name a line's bank by its id among ALL of them (NNI:166-177,
    ///   RNI:142-147).</item>
    /// </list>
    /// A name's lower case is its icon (TP:365, CP:610) and every icon of a list must load or the list never shows (NTP:299-321,
    /// NCV:277-283): the catalog's banks are exactly the shipped icons (deploy/caddy/rs/static).
    /// </summary>
    public static async Task<object> BankAccountsAsync(MoneyRequestStore requests, CancellationToken cancellationToken)
    {
        var banks = MoneyRequestBanks.Effective(await requests.ReadBanksAsync(cancellationToken).ConfigureAwait(false));
        var items = banks.Select(entry =>
        {
            var (bank, config) = (entry.Bank, entry.Config);
            CashierBankAccount[] accounts = config.DepositOpen && MoneyRequestBanks.IsDepositAccount(config.AccountName, config.AccountNumber)
                ?
                [
                    // Not empty both (TP:399, CP:644): an account with no name and no number is "under maintenance"; V478's CHECKs keep both set.
                    new CashierBankAccount(
                        bank.Id,
                        AccountName: config.AccountName,
                        BankBranch: config.BankBranch,
                        AccountNumber: config.AccountNumber,
                        QrCodeImage: VietQr.Base64(bank.Bin, config.AccountNumber),
                        BankNote: config.BankNote),
                ]
                : [];
            return new CashierBank(bank.Id, bank.Name, Url: "", SupportWithdraw: config.WithdrawOpen, Accounts: accounts, SuggestedTransCode: []);
        });
        return new LobbyEndpoints.Reply<BankAccountsData>(0, new BankAccountsData(
            Items: [.. items],
            DepositTypes: [new CashierDepositType(DepositType, "Nạp tiền")],
            DigitalWallets: [],
            Telcos: [],
            NeedVerifyBankAccount: false));
    }

    /// <summary>fetchDepositComplains (NNH:218-272): no complaint, ever — but items present, or the history asks for 0 lines (NNH:270).</summary>
    public static object Complaints() => new LobbyEndpoints.Reply<SlipItems>(0, new SlipItems([]));

    /// <summary>
    /// createTransactionSlip: slipType 1, a deposit request (NTP:258-276 — bankAccountId, amount, accountName = the sender, transactionCode =
    /// the note); slipType 2, a withdrawal request (NCV:208-212 — bankId, amount, accountName, accountNumber). Status 0 and data.message: a
    /// popup, then the history (NTP:263-268, NCV:228-241); anything else but 500: data.message as a toast (NTP:273-274, NCV:242-244).
    /// </summary>
    public static async Task<object> CreateSlipAsync(HttpContext http, Session session, MoneyRequestStore requests, PaygateEndpoints.MoveLimiter limiter)
    {
        var query = http.Request.Query;
        var deposit = query["slipType"].ToString() switch
        {
            "1" => true,
            "2" => false,
            _ => (bool?)null,
        };
        if (deposit is not { } isDeposit)
        {
            return Refusal(CashierMessages.InvalidSlip);
        }

        if (PaygateEndpoints.ParseAmount(query["amount"]) is not { } amount || amount > MoneyAdjustmentStore.MostAmount)
        {
            return Refusal(SafeMessages.InvalidAmount);
        }

        // The bank chosen: a deposit names its account (NTP:244-246, 259 — the account's id is its bank's), a withdrawal its bank (NCV:208).
        // Off the catalog: refused here; open for this direction or not: the store decides, in the request's transaction.
        var chosenId = Number(query[isDeposit ? "bankAccountId" : "bankId"], 0);
        if (chosenId <= 0 || BankCatalog.OfId(chosenId) is not { } bank)
        {
            return Refusal(CashierMessages.UnknownBank);
        }

        if (!limiter.TryAcquire(session.PlayerId))
        {
            return Refusal(IdentityMessages.TooManyRequests);
        }

        // Whose coins: the access token's player, and nothing the request says.
        var slip = isDeposit
            ? new MoneyRequestSlip(Kept(query["accountName"]), null, Kept(query["transactionCode"]))
            : new MoneyRequestSlip(Kept(query["accountName"]), Kept(query["accountNumber"]), null);
        var outcome = await requests.RequestAsync(session.PlayerId, isDeposit ? amount : -amount, slip, bank.Key, http.RequestAborted);
        return outcome switch
        {
            MoneyRequestOutcome.Requested requested => new LobbyEndpoints.Reply<LobbyEndpoints.MessageData>(
                0, new LobbyEndpoints.MessageData(CashierMessages.Requested(isDeposit, amount, requested.Id))),
            MoneyRequestOutcome.Refused refused => Refusal(CashierMessages.Refused(refused.Why, refused.Bound, isDeposit)),
            MoneyRequestOutcome.Unknown => Refusal(CashierMessages.OutcomeUnknown),
            MoneyRequestOutcome.Unavailable => Refusal(IdentityMessages.Busy),
            _ => throw new InvalidOperationException($"A money request came to {outcome}, which no answer is written for."),
        };
    }

    /// <summary>
    /// fetchTransactionSlipHistory: slipType 1 the deposit requests (NNH:277-339), 2 the withdrawal requests (RNH:176-229), newest first;
    /// limit and skip as the client pages them (NNH:278: up to 10; RNH:177: 100, of which it shows five).
    /// </summary>
    public static async Task<object> HistoryAsync(HttpContext http, Session session, MoneyRequestStore requests)
    {
        var query = http.Request.Query;
        var deposits = query["slipType"].ToString() switch
        {
            "1" => true,
            "2" => false,
            _ => (bool?)null,
        };
        if (deposits is not { } isDeposits)
        {
            return Refusal(CashierMessages.InvalidSlip);
        }

        var limit = Math.Clamp(Number(query["limit"], 10), 0, 100);
        var skip = Math.Max(Number(query["skip"], 0), 0);
        if (limit == 0)
        {
            return new LobbyEndpoints.Reply<SlipItems>(0, new SlipItems([]));
        }

        var lines = await requests.ReadHistoryAsync(session.PlayerId, isDeposits, limit, skip, http.RequestAborted);
        return new LobbyEndpoints.Reply<SlipItems>(0, new SlipItems([.. lines.Select(line => LineOf(line, isDeposits))]));
    }

    /// <summary>One line: its state's words (statusDescription) and colour (status 1 waiting, 2 done, 3 refused: NNI:185-192, RNI:158-168).</summary>
    internal static SlipLine LineOf(MoneyRequestLine line, bool deposit)
    {
        var (status, words) = line.Status switch
        {
            MoneyAdjustmentStatus.Done => (2, "Thành công"),
            MoneyAdjustmentStatus.Refused => (3, deposit ? "Từ chối" : "Từ chối, đã hoàn tiền"),
            // Awaiting the admin, decided and on its way, or stuck for an operator: not finished, in the client's own words. The
            // withdrawal history opened after a slip asks again every 1.5 s until a line reads "Đang xử lý" and only then shows
            // (RNH:255-298): any other words for a waiting request leave it asking for ever, the popup never shown.
            _ => (1, "Đang xử lý"),
        };
        return new SlipLine(
            RequestTime: line.CreatedAt.ToUnixTimeMilliseconds(),
            Amount: Math.Abs(line.Amount),
            // The order's code, not its id: "#1, #2, #3" would count the orders (the owner, 2026-11-23; MoneyCode).
            TransactionCode: MoneyCode.Of(line.Id),
            StatusDescription: words,
            Status: status,
            // The bank the request chose, by its id among every listed bank (NNI:166-177, RNI:142-147 name it); 0 names none.
            BankReceive: new SlipBank(BankCatalog.Of(line.BankKey)?.Id ?? 0, line.Slip.Name ?? "", line.Slip.Number ?? ""),
            Type: DepositType,
            // A refusal says why (the detail button shows when notes is not empty: NNI:178, RNI:169).
            Notes: line.Status == MoneyAdjustmentStatus.Refused ? line.Note ?? "" : "",
            CryptoAmount: 0,
            Rate: 0);
    }

    // What the player typed, as kept: trimmed, at most MaxSlipLength characters, nothing when empty.
    private static string? Kept(StringValues values)
    {
        var text = values.ToString().Trim();
        return text.Length == 0 ? null : text.Length > MaxSlipLength ? text[..MaxSlipLength] : text;
    }

    private static int Number(StringValues values, int fallback) =>
        int.TryParse(values.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : fallback;

    /// <summary>Status 1: the client toasts data.message (500 would mean "refresh the token").</summary>
    private static LobbyEndpoints.Reply<LobbyEndpoints.MessageData> Refusal(string message) => new(1, new LobbyEndpoints.MessageData(message));

    internal sealed record BankAccountsData(
        // TP:352, CP:597: iterated without a null check.
        [property: JsonPropertyName("items")] IReadOnlyList<CashierBank> Items,
        // TP:415, CP:660: iterated without a null check.
        [property: JsonPropertyName("depositTypes")] IReadOnlyList<CashierDepositType> DepositTypes,
        // TP:532, CP:741: iterated without a null check.
        [property: JsonPropertyName("digitalWallets")] IReadOnlyList<object> DigitalWallets,
        // TP:645, CP:855: iterated without a null check; empty hides the card tab of Nạp (TP:696).
        [property: JsonPropertyName("telcos")] IReadOnlyList<object> Telcos,
        // TP:671: true opens a verification popup before a deposit slip (NTP:253-256).
        [property: JsonPropertyName("needVerifyBankAccount")] bool NeedVerifyBankAccount);

    internal sealed record CashierBank(
        // TP:358, CP:603: the bank's id.
        [property: JsonPropertyName("id")] int Id,
        // TP:354, CP:599: its name — and its icon's (TP:365, CP:610).
        [property: JsonPropertyName("name")] string Name,
        // TP:359, CP:604: read, then replaced by the icon's URL.
        [property: JsonPropertyName("url")] string Url,
        // TP:367, CP:612: listed among the banks a withdrawal may go to.
        [property: JsonPropertyName("supportWithdraw")] bool SupportWithdraw,
        // TP:378, CP:623: iterated without a null check.
        [property: JsonPropertyName("accounts")] IReadOnlyList<CashierBankAccount> Accounts,
        // TP:401, CP:646: iterated without a null check.
        [property: JsonPropertyName("suggestedTransCode")] IReadOnlyList<object> SuggestedTransCode);

    internal sealed record CashierBankAccount(
        // TP:381, CP:626.
        [property: JsonPropertyName("id")] int Id,
        // TP:380, CP:625: the account's holder, shown on the slip.
        [property: JsonPropertyName("accountName")] string AccountName,
        // TP:382, CP:627.
        [property: JsonPropertyName("bankBranch")] string BankBranch,
        // TP:383, CP:628.
        [property: JsonPropertyName("accountNumber")] string AccountNumber,
        // TP:384: empty hides the QR (NTP:352-366).
        [property: JsonPropertyName("qrCodeImage")] string QrCodeImage,
        // TP:386-388: the slip's note, as a string (NTP:422 replaces in it).
        [property: JsonPropertyName("bankNote")] string BankNote);

    internal sealed record CashierDepositType(
        // TP:418.
        [property: JsonPropertyName("id")] int Id,
        // TP:417.
        [property: JsonPropertyName("description")] string Description);

    internal sealed record SlipItems([property: JsonPropertyName("items")] IReadOnlyList<SlipLine> Items);

    internal sealed record SlipLine(
        // NNH:291, RNH:191: milliseconds (StringUtils.formatUnixTime is new Date(t)).
        [property: JsonPropertyName("requestTime")] long RequestTime,
        // NNH:294, RNH:194.
        [property: JsonPropertyName("amount")] long Amount,
        // NNH:295: the deposit history's "Chi tiết GD"; the withdrawal history's since client patch #62 (RNH:209 wrote "N/A" before it).
        [property: JsonPropertyName("transactionCode")] string TransactionCode,
        // NNH:296, RNH:196: the state's words.
        [property: JsonPropertyName("statusDescription")] string StatusDescription,
        // NNH:297, RNH:197: the state's colour.
        [property: JsonPropertyName("status")] int Status,
        // NNH:298-300, RNH:198-201: bankId names the bank; accountNumber is read with .length (RNI:139): a string.
        [property: JsonPropertyName("bankReceive")] SlipBank BankReceive,
        // NNH:301-316: a deposit type's id.
        [property: JsonPropertyName("type")] int Type,
        // NNH:317, RNH:202: not empty shows the detail button (NNI:178, RNI:169).
        [property: JsonPropertyName("notes")] string Notes,
        // RNH:195: formatted with toFixed (StringUtils.formatNumberWithDecimal): a number.
        [property: JsonPropertyName("cryptoAmount")] long CryptoAmount,
        // RNH:203.
        [property: JsonPropertyName("rate")] long Rate);

    internal sealed record SlipBank(
        [property: JsonPropertyName("bankId")] int BankId,
        [property: JsonPropertyName("accountName")] string AccountName,
        [property: JsonPropertyName("accountNumber")] string AccountNumber);
}

/// <summary>What the cashier says.</summary>
internal static class CashierMessages
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    public const string InvalidSlip = "Phiếu không hợp lệ.";

    public const string UnknownBank = "Vui lòng chọn ngân hàng.";

    /// <summary>The request may have been written: the history says.</summary>
    public const string OutcomeUnknown = "Yêu cầu đang được xử lý. Vui lòng xem lịch sử trước khi gửi lại.";

    // The player reads "tiền", not "xu" (the owner, 2026-11-23: familiar, even though the coins are virtual); amounts carry "đ". Nothing
    // the player reads speaks of an approval ("duyệt") or of an admin: a request is sent, then it is processing, then it is done.
    public static string Money(long amount) => amount.ToString("#,0", Vietnamese) + "đ";

    /// <summary>The popup once a request is written: its amount and its code — the client opens the history after it (NTP:263-268, NCV:228-241).</summary>
    public static string Requested(bool deposit, long amount, long id) =>
        $"Đã gửi yêu cầu {(deposit ? "nạp" : "rút")} tiền {Money(amount)} thành công! Mã giao dịch: {MoneyCode.Of(id)}. Theo dõi trạng thái trong mục Lịch sử.";

    public static string Refused(MoneyRequestRefusal why, long bound, bool deposit) => why switch
    {
        MoneyRequestRefusal.Closed => "Chức năng nạp/rút đang tạm đóng.",
        MoneyRequestRefusal.NotAPerson or MoneyRequestRefusal.NoWallet => "Tài khoản này không nạp/rút được.",
        MoneyRequestRefusal.BelowLeast => $"Số tiền {(deposit ? "nạp" : "rút")} tối thiểu là {Money(bound)}.",
        MoneyRequestRefusal.AboveMost => $"Số tiền {(deposit ? "nạp" : "rút")} tối đa là {Money(bound)}.",
        MoneyRequestRefusal.TooManyAwaiting => $"Bạn đang có {bound} yêu cầu {(deposit ? "nạp" : "rút")} đang xử lý. Vui lòng đợi các yêu cầu này hoàn tất.",
        MoneyRequestRefusal.ShortOfFunds => "Số dư không đủ.",
        MoneyRequestRefusal.BankClosed => $"Ngân hàng này đang tạm ngưng nhận {(deposit ? "nạp" : "rút")}. Vui lòng chọn ngân hàng khác.",
        _ => throw new ArgumentOutOfRangeException(nameof(why), why, "Unknown refusal."),
    };
}
