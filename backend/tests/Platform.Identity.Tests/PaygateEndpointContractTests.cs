using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// services.paygate through the real API (docs/HOP-DONG-TAI-KHOAN-SANH.md §1): the safe's two commands answer exactly what
/// SafePopup.ts reads — data.message, data.newBalance, data.safe — with the client's own words when they refuse, for the
/// player of the access token only; every other command, GET or POST, is "not supported yet" with HTTP 200, never a 404.
/// </summary>
public sealed class PaygateEndpointContractTests(PostgresFixture fixture)
{
    private const string Deposited = "Gửi két thành công.";
    private const string Withdrawn = "Rút két thành công.";
    private const string InvalidAmount = "Vui lòng nhập số tiền hợp lệ.";
    private const string MainShort = "Vượt quá số tiền bạn có.";
    private const string SafeShort = "Vượt quá số tiền bạn có trong két.";
    private const string Busy = "Hệ thống đang bận, vui lòng thử lại.";
    private const string Unsupported = "Chức năng này chưa được hỗ trợ.";
    private const string OutcomeUnknown = "Giao dịch đang được xử lý. Vui lòng kiểm tra số dư trước khi thử lại.";
    private const string TooManyRequests = "Bạn thao tác quá nhiều, vui lòng thử lại sau ít phút.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_deposit_and_a_withdrawal_answer_the_message_and_both_balances_the_client_reads()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "safe00001");

        // Byte for byte: the JSON encoder writes what is not ASCII as \uXXXX (JSON.parse reads both).
        Assert.Equal(
            "{\"status\":0,\"data\":{\"message\":" + JsonSerializer.Serialize(Deposited) + ",\"newBalance\":9999000,\"safe\":1000}}",
            await GetAsync(client, "/gw/paygate/?command=cattienvaoket&money=1000", access));
        Assert.Equal(
            "{\"status\":0,\"data\":{\"message\":" + JsonSerializer.Serialize(Withdrawn) + ",\"newBalance\":9999400,\"safe\":600}}",
            await GetAsync(client, "/gw/paygate/?command=withdraw&money=400", access));
        Assert.Equal((9_999_400L, 600L), await BalancesAsync(api, "safe00001"));
    }

    /// <summary>
    /// Only what Math.round(+input).toString() writes (SafePopup.ts:59, 96) — and the withdrawal lets 0 and negatives through
    /// (:94-96). Everything else is refused with the client's own words before the ledger is asked.
    /// </summary>
    [Theory]
    [InlineData("cattienvaoket", "")]
    [InlineData("cattienvaoket", "&money=")]
    [InlineData("cattienvaoket", "&money=0")]
    [InlineData("withdraw", "&money=0")]
    [InlineData("withdraw", "&money=-5")]
    [InlineData("cattienvaoket", "&money=1.5")]
    [InlineData("cattienvaoket", "&money=1e%2B21")]
    [InlineData("cattienvaoket", "&money=abc")]
    [InlineData("cattienvaoket", "&money=01000")]
    [InlineData("cattienvaoket", "&money=%20100")]
    [InlineData("cattienvaoket", "&money=%2B100")]
    [InlineData("cattienvaoket", "&money=100&money=200")]
    [InlineData("cattienvaoket", "&money=9007199254740992")]
    [InlineData("cattienvaoket", "&money=99999999999999999999")]
    public async Task An_amount_the_client_never_writes_is_refused_with_its_own_words_and_moves_nothing(string command, string money)
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "safe00002");

        Assert.Equal(Refused(InvalidAmount), await GetAsync(client, $"/gw/paygate/?command={command}{money}", access));

        Assert.Equal(0L, await api.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.SafeTransfer}"));
        Assert.Equal((10_000_000L, 0L), await BalancesAsync(api, "safe00002"));
    }

    [Fact]
    public async Task More_than_the_account_holds_is_refused_with_the_clients_own_words_for_each_way()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "safe00003");

        Assert.Equal(Refused(MainShort), await GetAsync(client, "/gw/paygate/?command=cattienvaoket&money=10000001", access));
        Assert.Equal(Refused(SafeShort), await GetAsync(client, "/gw/paygate/?command=withdraw&money=1", access));

        Assert.Equal((10_000_000L, 0L), await BalancesAsync(api, "safe00003"));
    }

    /// <summary>The coins moved are the access token's player's, and nobody else's: the request names no player.</summary>
    [Fact]
    public async Task A_move_touches_the_access_tokens_player_alone()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        // The players signed up just before and just after the one who moves: ids next to its own.
        await SignUpAsync(client, "safe00004");
        var access = await SignUpAsync(client, "safe00005");
        await SignUpAsync(client, "safe00006");

        await GetAsync(client, "/gw/paygate/?command=cattienvaoket&money=2500", access);

        Assert.Equal((9_997_500L, 2_500L), await BalancesAsync(api, "safe00005"));
        Assert.Equal((10_000_000L, 0L), await BalancesAsync(api, "safe00004"));
        Assert.Equal((10_000_000L, 0L), await BalancesAsync(api, "safe00006"));
    }

    /// <summary>
    /// An unknown or expired token: status 500 — the client refreshes it and sends the same request again
    /// (GameHTTPNetwork.ts:123-127) — answered BEFORE anything moves, so the resend moves the coins once.
    /// </summary>
    [Fact]
    public async Task An_unknown_token_gets_status_500_and_moves_nothing()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        await SignUpAsync(client, "safe00007");

        Assert.StartsWith("""{"status":500,""", await GetAsync(client, "/gw/paygate/?command=cattienvaoket&money=1000", "at_" + new string('A', 43)), StringComparison.Ordinal);
        Assert.StartsWith("""{"status":500,""", await GetAsync(client, "/gw/paygate/?command=cattienvaoket&money=1000", null), StringComparison.Ordinal);

        Assert.Equal((10_000_000L, 0L), await BalancesAsync(api, "safe00007"));
    }

    /// <summary>
    /// Deposits, withdrawal slips, cards, the giftcode's POST (GiftCodeView.ts:114-133): "not supported yet", HTTP 200 —
    /// a 404 has an empty body, which the client takes in silence.
    /// </summary>
    [Fact]
    public async Task Every_other_command_get_or_post_is_not_supported_yet_never_a_404()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "safe00008");

        Assert.Equal(Refused(Unsupported), await GetAsync(client, "/gw/paygate/?command=initWithdrawalSlip&bankId=1&amount=1000", access));
        // getOTPCode type 1/2 is the phone verification now (PhoneEndpointContractTests); its other types are not served.
        Assert.Equal(Refused(Unsupported), await GetAsync(client, "/gw/paygate/?command=getOTPCode&type=6&username=safe00006", access));
        Assert.Equal(Refused(Unsupported), await GetAsync(client, "/gw/paygate/", access));

        using var request = new HttpRequestMessage(HttpMethod.Post, "/gw/paygate/")
        {
            Content = JsonContent.Create(new { command = "preUseGiftCodeWeb", code = "GIFT2026", hash = "x" }),
        };
        request.Headers.TryAddWithoutValidation("Authorization", access);
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Refused(Unsupported), await response.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>
    /// The ledger could not be used on any attempt: "busy", nothing moved. Or an attempt may have committed and none could
    /// tell: never "nothing moved" — the player is told to look at the balance before trying again. Both HTTP 200, status 1.
    /// </summary>
    [Theory]
    [InlineData(false, Busy)]
    [InlineData(true, OutcomeUnknown)]
    public async Task A_ledger_that_cannot_answer_is_told_as_busy_or_unknown_never_as_a_500(bool mayHaveCommitted, string message)
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var access = await SignUpAsync(api.CreateClient(), "safe00009");
        await using var failing = api.WithWebHostBuilder(web => web.ConfigureServices(services =>
            services.AddSingleton<ILedger>(new UnansweringLedger(mayHaveCommitted))));

        Assert.Equal(Refused(message), await GetAsync(failing.CreateClient(), "/gw/paygate/?command=cattienvaoket&money=1000", access));

        Assert.Equal((10_000_000L, 0L), await BalancesAsync(api, "safe00009"));
    }

    /// <summary>
    /// Thirty moves a minute per player (review of step 1, finding 2): the thirty-first is refused with the words the identity
    /// limiter uses, before the ledger is asked — each move is a ledger transaction that is never compacted.
    /// </summary>
    [Fact]
    public async Task Past_thirty_moves_a_minute_a_player_is_told_to_slow_down_and_nothing_moves()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        var client = api.CreateClient();
        var access = await SignUpAsync(client, "safe00010");

        for (var move = 1; move <= 30; move++)
        {
            Assert.StartsWith("""{"status":0,""", await GetAsync(client, "/gw/paygate/?command=cattienvaoket&money=1", access), StringComparison.Ordinal);
        }

        Assert.Equal(Refused(TooManyRequests), await GetAsync(client, "/gw/paygate/?command=withdraw&money=1", access));

        Assert.Equal((9_999_970L, 30L), await BalancesAsync(api, "safe00010"));
    }

    private static string Refused(string message) => "{\"status\":1,\"data\":{\"message\":" + JsonSerializer.Serialize(message) + "}}";

    private static async Task<(long Gold, long Safe)> BalancesAsync(ApiOverDatabase api, string username)
    {
        var playerId = await api.Db.ScalarAsync<long>($"SELECT id FROM identity.player WHERE username = '{username}'");
        var balances = Assert.Single(await api.Db.Ledger.ReadPlayerBalancesAsync([playerId], Ct));
        return (balances.Gold, balances.Safe);
    }

    private static async Task<string> SignUpAsync(HttpClient client, string username)
    {
        using var response = await client.PostAsJsonAsync("/id", new { command = "register", username, password = "secret123", displayName = username + "x" }, Ct);
        using var reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return reply.RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    private static async Task<string> GetAsync(HttpClient client, string path, string? accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (accessToken is not null)
        {
            // Raw, no "Bearer": GameHTTPNetwork.ts:154.
            request.Headers.TryAddWithoutValidation("Authorization", accessToken);
        }

        using var response = await client.SendAsync(request, Ct);
        // HTTP 200 whatever the outcome: on any other code the client shows a generic error, or nothing.
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    /// <summary>A ledger whose every posting ends without an answer: unavailable (nothing applied), or unknown.</summary>
    private sealed class UnansweringLedger(bool mayHaveCommitted) : ILedger
    {
        public Task<PostingResult> PostAsync(LedgerCommand command, CancellationToken cancellationToken) =>
            throw (mayHaveCommitted
                ? new LedgerOutcomeUnknownException(command.Key, new IOException("Injected: the COMMIT got no answer."))
                : (Exception)new LedgerUnavailableException(command.Key, new TimeoutException("Injected: the database is out of reach.")));

        public Task<PostingResult> PostComputedAsync(
            IdempotencyKey key,
            TransactionKind kind,
            LedgerReference? reference,
            string intent,
            IReadOnlyCollection<AccountId> accountsToLock,
            Func<IReadOnlyDictionary<AccountId, long>, IEnumerable<Posting>> compute,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException("The safe posts fixed transfers only.");
    }
}
