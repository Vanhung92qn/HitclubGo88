using System.Globalization;
using Games.LoDe;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Games.LoDe;

/// <summary>
/// A ticket order's sale as every Lô Đề version's REST makes it (302, 303, 2303): asked again under its own request id until its
/// outcome is known (<see cref="SellAsync"/>), and the words a ticket the rules refuse is answered with (<see cref="TicketWords"/>).
/// </summary>
internal static partial class LoDeSales
{
    /// <summary>
    /// How long one order may take to be known: its attempts under ONE request id (the sale's ledger key), each within the
    /// database door's budget. Past it the outcome is said to be unknown — never retried under a new id (CLAUDE.md rule 10).
    /// </summary>
    internal static readonly TimeSpan Budget = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan RetryPause = TimeSpan.FromMilliseconds(250);

    /// <summary>The words of a ticket of a kind the catalog does not sell, or whose return is out of range.</summary>
    internal const string NotSoldWords = "Loại cược không hợp lệ!";

    /// <summary>
    /// The sale of <paramref name="order"/>, asked under ITS request id until its outcome is known: a COMMIT without an answer,
    /// a database gone, a budget out — none says whether the ticket was sold, so the same order goes again (its key finds what
    /// an attempt applied) and never under a new id (CLAUDE.md rule 10). Once <paramref name="budget"/> is out, ONE last attempt
    /// is made on its own — bounded by the database door alone — and says what the earlier ones did. Not the client's to
    /// cancel: a sale begun is seen to its end, the page there or not. Null — "not known", never "not sold" — when that last
    /// attempt cannot tell either, or when an attempt fails in a way the ledger's contract names no outcome for (any fault but
    /// the named ones, CLAUDE.md §3.3): answered "try again", the player would buy a second ticket while the first may stand
    /// (review of step 3, LOW 1). <paramref name="sell"/> is one sale of the order it is handed; every attempt is handed this one.
    /// </summary>
    internal static async Task<LoDeSale?> SellAsync(
        Func<LoDeTicketOrder, CancellationToken, Task<LoDeSale>> sell, LoDeTicketOrder order, TimeSpan budget, TimeProvider time, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(sell);
        ArgumentNullException.ThrowIfNull(order);
        using var left = new CancellationTokenSource(budget, time);
        while (true)
        {
            // The budget's token, while it lasts; the last attempt's own, after (review of step 3, LOW 4: on the spent token it
            // never reached the database).
            var last = left.IsCancellationRequested;
            try
            {
                return await sell(order, last ? CancellationToken.None : left.Token);
            }
            catch (Exception ex) when (ex is LedgerOutcomeUnknownException or LedgerUnavailableException || DatabaseWork.IsTransient(ex))
            {
                if (last)
                {
                    Log.SaleUnknown(logger, order.RequestId, order.PlayerId, order.DrawId, DatabaseWork.Describe(ex));
                    return null;
                }

                Log.SaleAskedAgain(logger, order.RequestId, DatabaseWork.Describe(ex));
            }
            catch (Exception ex)
            {
                Log.SaleFaulted(logger, ex, order.RequestId, order.PlayerId, order.DrawId);
                return null;
            }

            try
            {
                await Task.Delay(RetryPause, time, left.Token);
            }
            catch (OperationCanceledException)
            {
                // The budget ran out in the pause: the last attempt follows.
            }
        }
    }

    /// <summary>
    /// The words a ticket the rules refuse is answered with, in every version: Lô Đề Nhanh's client's own for a ticket it would
    /// refuse itself (LDSTNumberEditBox.ts:114, 116; SC:158, 805, 822).
    /// </summary>
    internal static string TicketWords(TicketRefusal? refusal, int count) => refusal switch
    {
        TicketRefusal.NoNumbers => "Vui lòng chọn số!",
        TicketRefusal.WrongCount => $"Bạn cần chọn {count.ToString(CultureInfo.InvariantCulture)} số!",
        TicketRefusal.TooManyNumbers => $"Bạn chỉ được chọn tối đa {count.ToString(CultureInfo.InvariantCulture)} số!",
        TicketRefusal.UnitBelowMinimum => "Tiền cược tối thiểu cho 1 con là 1,000",
        TicketRefusal.TotalAboveMaximum => "Tổng cược tối đa là 900,000,000",
        TicketRefusal.TotalMismatch => "Tổng tiền cược không khớp, vui lòng đặt lại!",
        TicketRefusal.NotOffered or TicketRefusal.ReturnOutOfRange => NotSoldWords,
        _ => "Số đã chọn không hợp lệ!",
    };

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề Nhanh: the sale of request {RequestId} is asked again under the same id: {Reason}")]
        public static partial void SaleAskedAgain(ILogger logger, Guid requestId, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề Nhanh: the sale of request {RequestId} (player {PlayerId}, draw {DrawId}) is still unknown after its budget: {Reason}; the ticket exists in game.lode_ticket with that request id or nothing was sold")]
        public static partial void SaleUnknown(ILogger logger, Guid requestId, long playerId, long drawId, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề Nhanh: the sale of request {RequestId} (player {PlayerId}, draw {DrawId}) failed in a way that tells nothing of its outcome; answered as not known: the ticket exists in game.lode_ticket with that request id or nothing was sold")]
        public static partial void SaleFaulted(ILogger logger, Exception exception, Guid requestId, long playerId, long drawId);
    }
}
