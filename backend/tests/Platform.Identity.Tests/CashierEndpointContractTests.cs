using System.Net.Http.Json;
using System.Text.Json;
using Platform.Core.Ledger;
using Platform.Infrastructure.MoneyAdjustments;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The cashier's commands of services.paygate through the real API (docs/THIET-KE-NAP-RUT.md §4): fetchBankAccounts is exactly what
/// TopupPopup and CashoutPopup read; createTransactionSlip writes a player's deposit request (nothing moves) or withdrawal request (its
/// coins held at once) under the admin's rules, for the access token's player only; fetchTransactionSlipHistory answers each line with the
/// names the two history popups read; fetchDepositComplains has no complaint, but an items array.
/// </summary>
public sealed class CashierEndpointContractTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_bank_list_is_every_catalog_bank_the_player_may_pick_with_its_QR()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "cash00001");

        // Every bank of the catalog is listed (V478), in the admin's order then the catalog's: V477's one bank (Vietcombank, id 1) takes
        // deposits with its account and a VietQR; the rest take only withdrawals until the admin configures them.
        using (var listed = JsonDocument.Parse(await GetAsync(client, "/gw/paygate/?command=fetchBankAccounts", access)))
        {
            var items = listed.RootElement.GetProperty("data").GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(24, items.Count);

            var vietcombank = items[0];
            Assert.Equal((1, "Vietcombank", true), (
                vietcombank.GetProperty("id").GetInt32(), vietcombank.GetProperty("name").GetString(), vietcombank.GetProperty("supportWithdraw").GetBoolean()));
            var account = vietcombank.GetProperty("accounts").EnumerateArray().Single();
            Assert.Equal((1, "0000000000"), (account.GetProperty("id").GetInt32(), account.GetProperty("accountNumber").GetString()));
            // The QR is the account's VietQR, a base64 PNG (not empty, not the raw number).
            var qr = account.GetProperty("qrCodeImage").GetString()!;
            Assert.StartsWith("iVBORw0KGgo", qr, StringComparison.Ordinal);

            // A bank the admin never configured takes only withdrawals: listed, supportWithdraw, no account.
            var acb = items.Single(b => b.GetProperty("name").GetString() == "ACB");
            Assert.True(acb.GetProperty("supportWithdraw").GetBoolean());
            Assert.Empty(acb.GetProperty("accounts").EnumerateArray());
        }

        Assert.Equal("{\"status\":0,\"data\":{\"items\":[]}}", await GetAsync(client, "/gw/paygate/?command=fetchDepositComplains&limit=10&skip=0", access));

        // The admin configures Techcombank to take deposits; the deposit screen follows.
        await using (var set = api.Db.Admin.CreateCommand(
            "SELECT game.admin_set_money_request_bank('techcombank', true, true, 'NGUYEN VAN A', '0987654321', 'HCM', 'Nạp tiền vào tài khoản', 1::smallint, 'admin:owner')"))
        {
            await set.ExecuteNonQueryAsync(Ct);
        }

        using var again = JsonDocument.Parse(await GetAsync(client, "/gw/paygate/?command=fetchBankAccounts", access));
        var techcombank = again.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
            .Single(b => b.GetProperty("name").GetString() == "Techcombank");
        var techAccount = techcombank.GetProperty("accounts").EnumerateArray().Single();
        Assert.Equal(
            "NGUYEN VAN A|0987654321|HCM|Nạp tiền vào tài khoản",
            string.Join('|', techAccount.GetProperty("accountName").GetString(), techAccount.GetProperty("accountNumber").GetString(),
                techAccount.GetProperty("bankBranch").GetString(), techAccount.GetProperty("bankNote").GetString()));
        Assert.StartsWith("iVBORw0KGgo", techAccount.GetProperty("qrCodeImage").GetString()!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_deposit_slip_while_closed_is_refused_and_writes_nothing()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "cash00002");

        Assert.Equal(
            Refused("Chức năng nạp/rút đang tạm đóng."),
            await GetAsync(client, "/gw/paygate/?command=createTransactionSlip&bankAccountId=1&slipType=1&amount=20000&accountName=a&transactionCode=b&type=1", access));
        Assert.Equal(0L, await api.Db.ScalarAsync<long>("SELECT count(*) FROM game.admin_money_adjust"));
    }

    /// <summary>A deposit slip then a withdrawal slip, as the client sends them (NTP:258-259, NCV:208-209), and the two histories.</summary>
    [Fact]
    public async Task A_deposit_and_a_withdrawal_slip_are_requests_and_the_histories_show_them_as_the_client_reads()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "cash00003");
        await OpenAsync(api);
        var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        var deposited = Parse(await GetAsync(client,
            "/gw/paygate/?command=createTransactionSlip&bankAccountId=1&slipType=1&amount=20000&accountName=Nguy%E1%BB%85n%20A&transactionCode=ghi%20ch%C3%BA&type=1", access));
        var withdrawn = Parse(await GetAsync(client,
            "/gw/paygate/?command=createTransactionSlip&bankId=1&slipType=2&amount=60000&accountName=Nguy%E1%BB%85n%20A&accountNumber=0123456789", access));

        var depositId = await api.Db.ScalarAsync<long>("SELECT id FROM game.admin_money_adjust WHERE amount > 0");
        var withdrawalId = await api.Db.ScalarAsync<long>("SELECT id FROM game.admin_money_adjust WHERE amount < 0");
        // Named by the transaction code, never the id (the owner, 2026-11-23: "#1, #2" counts the requests); no word of an approval.
        Assert.Equal((0, $"Đã gửi yêu cầu nạp tiền 20.000đ thành công! Mã giao dịch: {MoneyCode.Of(depositId)}. Theo dõi trạng thái trong mục Lịch sử."), deposited);
        Assert.Equal((0, $"Đã gửi yêu cầu rút tiền 60.000đ thành công! Mã giao dịch: {MoneyCode.Of(withdrawalId)}. Theo dõi trạng thái trong mục Lịch sử."), withdrawn);
        // The withdrawal's coins are held at once; the deposit moved nothing.
        Assert.Equal(9_940_000L, await MainAsync(api, "cash00003"));
        Assert.Equal(60_000L, await api.Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = 91 AND owner_id = {withdrawalId}"));

        using var deposits = JsonDocument.Parse(await GetAsync(client, "/gw/paygate/?command=fetchTransactionSlipHistory&slipType=1&limit=10&skip=0", access));
        var line = Assert.Single(deposits.RootElement.GetProperty("data").GetProperty("items").EnumerateArray());
        Assert.Equal(
            $"20000|{MoneyCode.Of(depositId)}|Đang xử lý|1|1|Nguyễn A||1||0|0",
            string.Join('|',
                line.GetProperty("amount").GetInt64(), line.GetProperty("transactionCode").GetString(), line.GetProperty("statusDescription").GetString(),
                line.GetProperty("status").GetInt32(), line.GetProperty("bankReceive").GetProperty("bankId").GetInt32(),
                line.GetProperty("bankReceive").GetProperty("accountName").GetString(), line.GetProperty("bankReceive").GetProperty("accountNumber").GetString(),
                line.GetProperty("type").GetInt32(), line.GetProperty("notes").GetString(), line.GetProperty("cryptoAmount").GetInt64(), line.GetProperty("rate").GetInt64()));
        Assert.InRange(line.GetProperty("requestTime").GetInt64(), before - 60_000, before + 60_000);

        using var withdrawals = JsonDocument.Parse(await GetAsync(client, "/gw/paygate/?command=fetchTransactionSlipHistory&slipType=2&limit=100&skip=0", access));
        var held = Assert.Single(withdrawals.RootElement.GetProperty("data").GetProperty("items").EnumerateArray());
        Assert.Equal($"60000|Nguyễn A|0123456789|1|{MoneyCode.Of(withdrawalId)}", string.Join('|',
            held.GetProperty("amount").GetInt64(), held.GetProperty("bankReceive").GetProperty("accountName").GetString(),
            held.GetProperty("bankReceive").GetProperty("accountNumber").GetString(), held.GetProperty("status").GetInt32(),
            held.GetProperty("transactionCode").GetString()));
    }

    [Theory]
    [InlineData("slipType=3&amount=20000&bankAccountId=1", "Phiếu không hợp lệ.")]
    // Not a catalog bank (99): unknown.
    [InlineData("slipType=1&amount=20000&bankAccountId=99", "Vui lòng chọn ngân hàng.")]
    [InlineData("slipType=2&amount=60000&bankId=99", "Vui lòng chọn ngân hàng.")]
    // A catalog bank that takes only withdrawals (ACB, id 4): a deposit to it is refused by its being closed to deposits.
    [InlineData("slipType=1&amount=20000&bankAccountId=4", "Ngân hàng này đang tạm ngưng nhận nạp. Vui lòng chọn ngân hàng khác.")]
    [InlineData("slipType=1&amount=abc&bankAccountId=1", "Vui lòng nhập số tiền hợp lệ.")]
    [InlineData("slipType=1&amount=9999&bankAccountId=1", "Số tiền nạp tối thiểu là 10.000đ.")]
    [InlineData("slipType=2&amount=10000001&bankId=1", "Số dư không đủ.")]
    public async Task A_slip_the_rules_refuse_is_told_with_words_and_writes_nothing(string query, string message)
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "cash00004");
        await OpenAsync(api);

        Assert.Equal(Refused(message), await GetAsync(client, "/gw/paygate/?command=createTransactionSlip&" + query, access));

        Assert.Equal(0L, await api.Db.ScalarAsync<long>("SELECT count(*) FROM game.admin_money_adjust"));
        Assert.Equal(10_000_000L, await MainAsync(api, "cash00004"));
    }

    private static async Task OpenAsync(ApiOverDatabase api)
    {
        await using var open = api.Db.Admin.CreateCommand("UPDATE game.money_request_settings SET open = true");
        await open.ExecuteNonQueryAsync(Ct);
    }

    private static (int Status, string Message) Parse(string body)
    {
        using var reply = JsonDocument.Parse(body);
        return (reply.RootElement.GetProperty("status").GetInt32(), reply.RootElement.GetProperty("data").GetProperty("message").GetString()!);
    }

    private static string Refused(string message) => "{\"status\":1,\"data\":{\"message\":" + JsonSerializer.Serialize(message) + "}}";

    private static async Task<long> MainAsync(ApiOverDatabase api, string username) =>
        await api.Db.ScalarAsync<long>(
            $"SELECT a.balance FROM ledger.account AS a JOIN identity.player AS p ON p.id = a.owner_id WHERE a.kind = {(short)AccountKind.PlayerMain} AND p.username = '{username}'");

    private static async Task<string> SignUpAsync(HttpClient client, string username)
    {
        using var response = await client.PostAsJsonAsync("/id", new { command = "register", username, password = "secret123", displayName = username + "x" }, Ct);
        using var reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return reply.RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    private static async Task<string> GetAsync(HttpClient client, string path, string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Authorization", accessToken);
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }
}
