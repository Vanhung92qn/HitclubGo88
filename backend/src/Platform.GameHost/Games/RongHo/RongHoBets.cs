using System.Text.Json.Nodes;
using Games.RongHo;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.RongHo;

namespace Platform.GameHost.Games.RongHo;

/// <summary>
/// What Rồng Hổ's bets need, whichever request brings them (SELF_BET and BET_MULTI on the Dual socket): reading a stake,
/// placing a request, the gold to answer with.
/// </summary>
internal static class RongHoBets
{
    /// <summary>A gate (1..7) and a positive amount within the JavaScript-safe range, under the names the request uses.</summary>
    public static bool TryReadStake(JsonObject body, string gateName, string amountName, out BetStake stake)
    {
        stake = default;
        if (!FrameValues.TryInteger(body[gateName], out var gate) || !Gates.IsValid((int)Math.Clamp(gate, 0, Gates.Count + 1))
            || !FrameValues.TryInteger(body[amountName], out var amount) || amount is < 1 or > MoneyLimits.MaxAbsoluteAmount)
        {
            return false;
        }

        stake = new BetStake((int)gate, amount);
        return true;
    }

    /// <summary>
    /// The request on the round taking bets, its index the host's own (<see cref="RongHoBetWriter.NewIndex"/>), answered once
    /// its batch's fate is known. A round not taking bets, by this host's sight, is refused at once.
    /// </summary>
    public static async Task<Placed> PlaceAsync(
        Session session, RongHoRoundView rounds, RongHoBetWriter writer, IReadOnlyList<BetStake> stakes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (rounds.BettingRound() is not { } round)
        {
            return new Placed(null, null, RongHoMessages.BettingClosed);
        }

        var placement = await writer.PlaceAsync(round.Id, new BetRequest(Guid.NewGuid(), session.LoginId, session.PlayerId, RongHoBetWriter.NewIndex(), stakes))
            .WaitAsync(cancellationToken);
        // No answer: busy — the queue full, or nothing of the batch applied — or not known here: the bet may be in the round,
        // paid or refunded with it then; the player is told only what is sure (E8-h).
        return new Placed(round, placement.Answer, RongHoMessages.Busy);
    }

    /// <summary>
    /// The player's gold to answer a bet taken with: as its batch read it under its lock (after the COMMIT), or — an answer
    /// read after its round, not posted — as the ledger has it now.
    /// </summary>
    public static async Task<long> GoldAsync(RongHoBetAnswer answer, long playerId, BalanceReader balances, CancellationToken cancellationToken) =>
        answer.Balance ?? (await balances.AskAsync(playerId, cancellationToken)).Gold;

    /// <param name="Round">The round the request went to; null when refused before it was placed.</param>
    /// <param name="Answer">Its batch's answer; null for none (busy, or not known here).</param>
    /// <param name="Message">What the player is told without an answer.</param>
    public readonly record struct Placed(RongHoRoundRecord? Round, RongHoBetAnswer? Answer, string Message);
}
