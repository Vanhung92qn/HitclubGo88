using System.Globalization;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Primitives;
using Platform.Api.Lobby;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Giftcodes;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.MoneyAdjustments;

namespace Platform.Api.Paygate;

/// <summary>
/// services.paygate of get-bid (ClientConfigEndpoints): <c>GET /gw/paygate/?command=…</c> and <c>POST /gw/paygate/</c> with a
/// JSON body. Served: the phone verification (<see cref="PhoneCommands"/>: getOTPCode, activePhone, deactivePhone); the safe of the profile popup — cattienvaoket moves coins into it, withdraw takes them back
/// (SafePopup.ts:55-127, GameConfigManager.ts:619-621, 650-654) — and the cashier's money requests (<see cref="Cashier"/>,
/// docs/THIET-KE-NAP-RUT.md §4): fetchBankAccounts, createTransactionSlip, fetchTransactionSlipHistory, fetchDepositComplains; and by
/// POST the giftcode (<see cref="GiftcodeCommand"/>, docs/THIET-KE-GIFTCODE.md §3). Every other command the client sends here — cards,
/// crypto, e-wallets — is answered "not supported yet" (status 1), which the client's callbacks pass by. Each call carries the raw access token (GameHTTPNetwork.ts:154, 261), like
/// every call of a logged-in lobby (<see cref="LobbyEndpoints.AuthenticatedAsync"/>). Contract: docs/HOP-DONG-TAI-KHOAN-SANH.md §1.
/// </summary>
public static class PaygateEndpoints
{
    /// <summary>services.paygate; the client appends "?command=…" (GameConfigManager.ts:619-621, 650-654).</summary>
    public const string Path = "/gw/paygate/";

    /// <summary>
    /// The safe moves a player may ask for in a minute: far above a person's pace — the popup closes on every move and asks
    /// for a confirmation — and far below a script's. Every move is a ledger transaction that is never compacted.
    /// </summary>
    public const int MovesPerMinute = 30;

    public static WebApplicationBuilder AddPaygateEndpoints(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddSingleton<PlayerSafe>();
        builder.Services.AddSingleton<MoneyRequestStore>();
        builder.Services.AddSingleton<GiftcodeStore>();
        builder.Services.AddSingleton<MoveLimiter>();
        // The phone verification over the players' Telegram bot (docs/THIET-KE-XAC-MINH-SDT.md): getOTPCode, activePhone, deactivePhone.
        builder.Services.AddPhoneVerification(builder.Configuration);
        builder.Services.AddSingleton<PhoneCommands>();
        return builder;
    }

    public static WebApplication MapPaygateEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var identity = app.Services.GetRequiredService<IIdentityService>();
        var safe = app.Services.GetRequiredService<PlayerSafe>();
        var requests = app.Services.GetRequiredService<MoneyRequestStore>();
        var limiter = app.Services.GetRequiredService<MoveLimiter>();
        var phone = app.Services.GetRequiredService<PhoneCommands>();
        var giftcodes = app.Services.GetRequiredService<GiftcodeStore>();
        var calendar = app.Services.GetRequiredService<BusinessCalendar>();
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(PaygateEndpoints));

        // The answers are built outside the route handlers, as in LobbyEndpoints (ASP0016).
        app.MapGet(Path, (HttpContext http) => LobbyEndpoints.AuthenticatedAsync(http, identity, logger, GetAnswer(http, safe, requests, limiter, phone)));

        // By POST, the giftcode only (a JSON body only: GiftcodeCommand). Any other command a POST names is "not supported".
        app.MapPost(Path, (HttpContext http) => LobbyEndpoints.AuthenticatedAsync(http, identity, logger, GiftcodeCommand.Answer(http, giftcodes, calendar, limiter)));

        return app;
    }

    /// <summary>
    /// The amount exactly as the client writes it — Math.round(+input).toString() (SafePopup.ts:59, 96): one value of digits
    /// only, the first not 0, within the JavaScript-safe range. Anything else is refused before the ledger is asked: a sign,
    /// a decimal point, an exponent, spaces, a second value. The client's withdrawal lets 0 and negative amounts through
    /// (SafePopup.ts:94-96, its deposit does not: :58).
    /// </summary>
    internal static long? ParseAmount(StringValues values)
    {
        if (values.Count != 1 || values[0] is not { Length: >= 1 and <= 16 } text || text[0] is < '1' or > '9')
        {
            return null;
        }

        foreach (var digit in text)
        {
            if (digit is < '0' or > '9')
            {
                return null;
            }
        }

        var amount = long.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
        return amount <= MoneyLimits.MaxAbsoluteAmount ? amount : null;
    }

    private static Func<Session, Task<object>> GetAnswer(
        HttpContext http, PlayerSafe safe, MoneyRequestStore requests, MoveLimiter limiter, PhoneCommands phone) =>
        session => GetAsync(http, session, safe, requests, limiter, phone);

    private static Task<object> GetAsync(
        HttpContext http, Session session, PlayerSafe safe, MoneyRequestStore requests, MoveLimiter limiter, PhoneCommands phone) =>
        http.Request.Query["command"].ToString() switch
        {
            "cattienvaoket" => MoveAsync(http, session, safe, limiter, SafeMove.Deposit),
            "withdraw" => MoveAsync(http, session, safe, limiter, SafeMove.Withdrawal),
            "fetchBankAccounts" => Cashier.BankAccountsAsync(requests, http.RequestAborted),
            "createTransactionSlip" => Cashier.CreateSlipAsync(http, session, requests, limiter),
            "fetchTransactionSlipHistory" => Cashier.HistoryAsync(http, session, requests),
            "fetchDepositComplains" => Task.FromResult(Cashier.Complaints()),
            "getOTPCode" => phone.GetOtpCodeAsync(http, session),
            "activePhone" => phone.ActivateAsync(http, session),
            "deactivePhone" => phone.DeactivateAsync(http, session),
            _ => Unsupported(session),
        };

    private static Task<object> Unsupported(Session session) =>
        Task.FromResult<object>(Refusal(IdentityMessages.Unsupported));

    private static async Task<object> MoveAsync(HttpContext http, Session session, PlayerSafe safe, MoveLimiter limiter, SafeMove move)
    {
        if (ParseAmount(http.Request.Query["money"]) is not { } amount)
        {
            return Refusal(SafeMessages.InvalidAmount);
        }

        if (!limiter.TryAcquire(session.PlayerId))
        {
            return Refusal(IdentityMessages.TooManyRequests);
        }

        // Whose coins: the access token's player, and nothing the request says. One request, one move (PlayerSafe).
        var outcome = await safe.MoveAsync(session.PlayerId, move, amount, Guid.NewGuid(), http.RequestAborted);
        return outcome switch
        {
            SafeMoveOutcome.Moved moved => new LobbyEndpoints.Reply<MovedData>(
                0, new MovedData(move == SafeMove.Deposit ? SafeMessages.Deposited : SafeMessages.Withdrawn, moved.Gold, moved.Safe)),
            SafeMoveOutcome.ShortOfFunds => Refusal(move == SafeMove.Deposit ? SafeMessages.MainShort : SafeMessages.SafeShort),
            SafeMoveOutcome.Unknown => Refusal(SafeMessages.OutcomeUnknown),
            SafeMoveOutcome.Unavailable => Refusal(IdentityMessages.Busy),
            _ => throw new InvalidOperationException($"A safe move came to {outcome}, which no answer is written for."),
        };
    }

    /// <summary>Status 1: SafePopup.ts:79-82, 116-119 show data.message as a toast (500 would mean "refresh the token").</summary>
    private static LobbyEndpoints.Reply<LobbyEndpoints.MessageData> Refusal(string message) => new(1, new LobbyEndpoints.MessageData(message));

    /// <summary>SafePopup.ts:70-78, 107-115: data.message (a toast), data.newBalance (main) and data.safe, shown as they come.</summary>
    private sealed record MovedData(
        [property: JsonPropertyName("message")] string Message,
        [property: JsonPropertyName("newBalance")] long NewBalance,
        [property: JsonPropertyName("safe")] long Safe);

    /// <summary>
    /// <see cref="MovesPerMinute"/> moves per player and minute (review of step 1): a script alternating 1-coin moves would
    /// otherwise grow the ledger at will, and keep the pool's connections queued on the player's two account rows.
    /// </summary>
    internal sealed class MoveLimiter : IDisposable
    {
        private readonly PartitionedRateLimiter<long> _limiter = PartitionedRateLimiter.Create<long, long>(playerId =>
            RateLimitPartition.GetFixedWindowLimiter(
                playerId,
                _ => new FixedWindowRateLimiterOptions { PermitLimit = MovesPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

        public bool TryAcquire(long playerId)
        {
            using var lease = _limiter.AttemptAcquire(playerId);
            return lease.IsAcquired;
        }

        public void Dispose() => _limiter.Dispose();
    }
}

/// <summary>What the safe says. The client's own words wherever the client has them.</summary>
internal static class SafeMessages
{
    /// <summary>SafePopup.ts:58, 126: an amount it cannot read.</summary>
    public const string InvalidAmount = "Vui lòng nhập số tiền hợp lệ.";

    /// <summary>SafePopup.ts:58: more than the main balance.</summary>
    public const string MainShort = "Vượt quá số tiền bạn có.";

    /// <summary>SafePopup.ts:95: more than the safe holds.</summary>
    public const string SafeShort = "Vượt quá số tiền bạn có trong két.";

    public const string Deposited = "Gửi két thành công.";

    public const string Withdrawn = "Rút két thành công.";

    /// <summary>The move may have been applied: the balances the lobby is pushed tell, and a second click is a second move.</summary>
    public const string OutcomeUnknown = "Giao dịch đang được xử lý. Vui lòng kiểm tra số dư trước khi thử lại.";
}
