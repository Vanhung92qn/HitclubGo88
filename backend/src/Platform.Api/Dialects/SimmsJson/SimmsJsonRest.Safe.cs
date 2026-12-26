using Platform.Api.Paygate;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Lobby;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The generation-B safe (két sắt; chat 03 of the fourth round, docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.9): the popup's load and its two
/// moves, over the SAME <see cref="PlayerSafe"/> and the same ledger reference as Sunwin's paygate — one transfer of two entries, the
/// ledger's non-negative rule deciding every race (docs/HOP-DONG-TAI-KHOAN-SANH.md §1).
/// <list type="bullet">
/// <item>[H] T609/PopUpKetSat.ts:208-255 posts <c>{amount, type, otp_code, isverifydevicewithdraw, os, device, fg, browser}</c> to
/// <c>pay.urls.postSafeTransfer</c> and takes a move for done when <c>status</c> is "OK" AND <c>data[0]</c> is there; it then shows
/// <c>data[0].main_balance</c> and <c>data[0].extra_balance</c> as they come. Anything else: it toasts <c>message</c> — so every
/// refusal carries one and NO <c>data</c>.</item>
/// <item><c>amount</c> is a JSON number the client rounded (PKS:56, 73): whole, above 0, at most what the wire allows.</item>
/// <item>The withdrawal asks <c>pay.urls.postVerifyDeviceWithdraw</c> first once the player has a number (PKS:102-133): <c>code</c> 1
/// means "this device is known, no OTP", 0 means "send an OTP". Until the sandbox has a number to send one to (package 3) it is 1.</item>
/// <item><c>otp_code</c> is read by nobody yet: the popup only fills it when <c>OTPInfo.allow_withdraw_safe</c> is on, which no player
/// can turn on before the security tab is served (package 1b).</item>
/// </list>
/// </summary>
internal static partial class SimmsJsonRest
{
    public const string SafeTransferPath = "/api/pay/safe-transfer";
    public const string VerifyDeviceWithdrawPath = "/api/pay/verify-device-withdraw";

    /// <summary>[H] PKS:109: the device is known and the withdrawal needs no OTP. 0 would ask for one.</summary>
    private const int DeviceKnownCode = 1;

    private const string DepositKind = "DEPOSIT";
    private const string WithdrawKind = "WITHDRAW";

    private static async Task<object> SafeTransferAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        var session = await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct);
        if (session is null)
        {
            return Error(SessionEndedCode, IdentityMessages.SessionEnded);
        }

        // The body carries one thing that can be malformed on its own — the amount — so that is what an unreadable body says.
        if (await ReadJsonAsync<SafeTransferForm>(http, ct) is not { } form)
        {
            return Error(FailedCode, SafeMessages.InvalidAmount);
        }

        var move = form.Type switch
        {
            DepositKind => SafeMove.Deposit,
            WithdrawKind => SafeMove.Withdrawal,
            _ => (SafeMove?)null,
        };
        if (move is not { } way)
        {
            return Error(FailedCode, IdentityMessages.Unsupported);
        }

        if (form.Amount is not { } amount || amount < 1 || amount > MoneyLimits.MaxAbsoluteAmount)
        {
            return Error(FailedCode, SafeMessages.InvalidAmount);
        }

        var services = http.RequestServices;
        if (!services.GetRequiredService<PaygateEndpoints.MoveLimiter>().TryAcquire(session.PlayerId))
        {
            return Error(TooManyRequestsCode, IdentityMessages.TooManyRequests);
        }

        // Whose coins: the session's player, never anything the body says. One request, one move (PlayerSafe).
        var outcome = await services.GetRequiredService<PlayerSafe>().MoveAsync(session.PlayerId, way, amount, Guid.NewGuid(), ct);
        return outcome switch
        {
            SafeMoveOutcome.Moved moved => new SafeTransferReply(Ok, OkCode, "", [new SafeBalances(moved.Gold, moved.Safe)]),
            SafeMoveOutcome.ShortOfFunds => Error(FailedCode, way == SafeMove.Deposit ? SafeMessages.MainShort : SafeMessages.SafeShort),
            // Never "it failed" (CLAUDE.md rule 10): a second click is a second move, so the player is sent to read its balance.
            SafeMoveOutcome.Unknown => Error(FailedCode, SafeMessages.OutcomeUnknown),
            SafeMoveOutcome.Unavailable => Error(FailedCode, IdentityMessages.Busy),
            _ => throw new InvalidOperationException($"A safe move came to {outcome}, which no answer is written for."),
        };
    }

    /// <summary>
    /// [H] PKS:102-133, asked before a withdrawal once the player has a number: the body is <c>{fg}</c>, a fingerprint this server does
    /// not keep (§2.7). A live session is answered <see cref="DeviceKnownCode"/> — no OTP; an ended one gets a message, which the popup
    /// toasts (PKS:123-125), rather than a code it would read as "ask for an OTP".
    /// </summary>
    private static async Task<object> VerifyDeviceWithdrawAsync(HttpContext http, SimmsJsonSite site, IIdentityService identity, CancellationToken ct)
    {
        if (site.IsForeign(http))
        {
            return ForeignOrigin;
        }

        return await identity.AuthenticateSessionAsync(SessionOf(http) ?? "", ct) is null
            ? Error(SessionEndedCode, IdentityMessages.SessionEnded)
            : new StatusReply(Ok, DeviceKnownCode, "");
    }
}
