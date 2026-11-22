using System.Net.Http.Json;
using System.Text.Json;
using Platform.Core.Ledger;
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
    public async Task The_bank_list_is_the_configured_bank_with_every_array_the_cashier_reads()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "cash00001");

        // The bank the deposit screen shows comes from game.money_request_settings (V477), seeded with Vietcombank; the display name is the
        // catalog's, and the client loads its icon from the name's lower case.
        Assert.Equal(
            "{\"status\":0,\"data\":{\"items\":[{\"id\":1,\"name\":\"Vietcombank\",\"url\":\"\",\"supportWithdraw\":true,\"accounts\":[{\"id\":1,\"accountName\":"
            + JsonSerializer.Serialize("CHU TAI KHOAN") + ",\"bankBranch\":\"\",\"accountNumber\":\"0000000000\",\"qrCodeImage\":\"\",\"bankNote\":"
            + JsonSerializer.Serialize("Nhập số xu muốn nạp. Ô người gửi và ghi chú điền gì cũng được. Admin duyệt xong, xu vào ví.")
            + "}],\"suggestedTransCode\":[]}],\"depositTypes\":[{\"id\":1,\"description\":" + JsonSerializer.Serialize("Nạp xu")
            + "}],\"digitalWallets\":[],\"telcos\":[],\"needVerifyBankAccount\":false}}",
            await GetAsync(client, "/gw/paygate/?command=fetchBankAccounts", access));
        Assert.Equal("{\"status\":0,\"data\":{\"items\":[]}}", await GetAsync(client, "/gw/paygate/?command=fetchDepositComplains&limit=10&skip=0", access));

        // The admin changes the bank; the deposit screen follows (no "xu ảo" label, the owner's rule).
        await using (var set = api.Db.Admin.CreateCommand(
            "UPDATE game.money_request_settings SET bank_key = 'techcombank', account_name = 'NGUYEN VAN A', account_number = '0987654321', bank_branch = 'HCM', bank_note = 'Nạp xu vào ví'"))
        {
            await set.ExecuteNonQueryAsync(Ct);
        }

        using var again = JsonDocument.Parse(await GetAsync(client, "/gw/paygate/?command=fetchBankAccounts", access));
        var bank = again.RootElement.GetProperty("data").GetProperty("items").EnumerateArray().Single();
        var account = bank.GetProperty("accounts").EnumerateArray().Single();
        Assert.Equal(
            "Techcombank|NGUYEN VAN A|0987654321|HCM|Nạp xu vào ví",
            string.Join('|', bank.GetProperty("name").GetString(), account.GetProperty("accountName").GetString(),
                account.GetProperty("accountNumber").GetString(), account.GetProperty("bankBranch").GetString(), account.GetProperty("bankNote").GetString()));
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
        Assert.Equal((0, $"Đã gửi yêu cầu nạp 20.000 xu (#{depositId}). Admin duyệt xong, xu sẽ vào ví."), deposited);
        Assert.Equal((0, $"Đã gửi yêu cầu rút 60.000 xu (#{withdrawalId}). Số xu đã được tạm giữ, chờ admin duyệt."), withdrawn);
        // The withdrawal's coins are held at once; the deposit moved nothing.
        Assert.Equal(9_940_000L, await MainAsync(api, "cash00003"));
        Assert.Equal(60_000L, await api.Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = 91 AND owner_id = {withdrawalId}"));

        using var deposits = JsonDocument.Parse(await GetAsync(client, "/gw/paygate/?command=fetchTransactionSlipHistory&slipType=1&limit=10&skip=0", access));
        var line = Assert.Single(deposits.RootElement.GetProperty("data").GetProperty("items").EnumerateArray());
        Assert.Equal(
            $"20000|#{depositId}|Đang xử lý|1|1|Nguyễn A||1||0|0",
            string.Join('|',
                line.GetProperty("amount").GetInt64(), line.GetProperty("transactionCode").GetString(), line.GetProperty("statusDescription").GetString(),
                line.GetProperty("status").GetInt32(), line.GetProperty("bankReceive").GetProperty("bankId").GetInt32(),
                line.GetProperty("bankReceive").GetProperty("accountName").GetString(), line.GetProperty("bankReceive").GetProperty("accountNumber").GetString(),
                line.GetProperty("type").GetInt32(), line.GetProperty("notes").GetString(), line.GetProperty("cryptoAmount").GetInt64(), line.GetProperty("rate").GetInt64()));
        Assert.InRange(line.GetProperty("requestTime").GetInt64(), before - 60_000, before + 60_000);

        using var withdrawals = JsonDocument.Parse(await GetAsync(client, "/gw/paygate/?command=fetchTransactionSlipHistory&slipType=2&limit=100&skip=0", access));
        var held = Assert.Single(withdrawals.RootElement.GetProperty("data").GetProperty("items").EnumerateArray());
        Assert.Equal("60000|Nguyễn A|0123456789|1", string.Join('|',
            held.GetProperty("amount").GetInt64(), held.GetProperty("bankReceive").GetProperty("accountName").GetString(),
            held.GetProperty("bankReceive").GetProperty("accountNumber").GetString(), held.GetProperty("status").GetInt32()));
    }

    [Theory]
    [InlineData("slipType=3&amount=20000&bankAccountId=1", "Phiếu không hợp lệ.")]
    [InlineData("slipType=1&amount=20000&bankAccountId=2", "Vui lòng chọn ngân hàng.")]
    [InlineData("slipType=2&amount=60000&bankId=7", "Vui lòng chọn ngân hàng.")]
    [InlineData("slipType=1&amount=abc&bankAccountId=1", "Vui lòng nhập số tiền hợp lệ.")]
    [InlineData("slipType=1&amount=9999&bankAccountId=1", "Số xu nạp tối thiểu là 10.000.")]
    [InlineData("slipType=2&amount=10000001&bankId=1", "Số dư không đủ")]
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
