using System.Text.Json;
using System.Text.Json.Nodes;
using Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Md5;
using Platform.Protocol.TaiXiu.Md5;

namespace Platform.GameHost.Games.TaiXiu.Md5;

/// <summary>
/// What Tài Xỉu MD5's bet (2002, docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §2) reads and says beyond the family's
/// (<see cref="TaiXiuBetCommand"/>): its all-in flag <c>a</c>, and the words of the refusals only its rules have — the house's fund, and
/// the caps, named with the round's own as its commitment holds them (the lead's words, 2026-12-14).
/// </summary>
internal sealed class TaiXiuMd5Bets(ITaiXiuMd5Commitments commitments, DatabaseWork database)
{
    /// <summary>
    /// <c>a</c>: true when the player stakes all they hold (<c>b == gold</c>, TXM:618-622) — the server stakes the balance it reads under
    /// lock, cut to the caps (<see cref="BetRequest.AllIn"/>). Absent, not all-in. Anything but a boolean is a bet the client could not have
    /// sent. <c>sqe</c> (the squeeze mode) only paints the client's dice: not read.
    /// </summary>
    public static bool TryReadAllIn(JsonObject body, out bool allIn)
    {
        ArgumentNullException.ThrowIfNull(body);
        allIn = false;
        if (!body.TryGetPropertyValue("a", out var node) || node is null)
        {
            return true;
        }

        if (node is JsonValue value && value.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
        {
            allIn = value.GetValue<bool>();
            return true;
        }

        return false;
    }

    /// <summary>
    /// The words of a refusal of a bet in <paramref name="round"/>: for a cap, with the caps its commitment holds, read now — a refusal is
    /// rare, and the host's settings may have changed since the round opened. A read that fails answers the family's "busy": the player
    /// is told to try again, never a cap that may not be the round's.
    /// </summary>
    public async Task<string> RefusedAsync(BetRefusal refusal, RoundRecord round, ILogger logger, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (refusal is not (BetRefusal.AboveBetCap or BetRefusal.AboveRoundCap))
        {
            return refusal == BetRefusal.FundExhausted
                ? TaiXiuMessages.FundExhausted
                : TaiXiuMessages.For(refusal, round.Parameters.MinimumStake);
        }

        try
        {
            return await database.BoundedAsync(token => commitments.ReadLimitsAsync(round.Id, token), cancellationToken) is { } limits
                ? TaiXiuMessages.For(refusal, round.Parameters.MinimumStake, limits)
                : throw new InvalidOperationException($"Round {round.Id} refused a bet for its caps and has no commitment.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            TaiXiuLog.QueryFailed(logger, TaiXiuMd5Wire.Bet, ex);
            return TaiXiuMessages.Busy;
        }
    }
}
