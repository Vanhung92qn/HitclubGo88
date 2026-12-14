using Platform.Core.Ledger;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.Live.C5;

/// <summary>
/// The player's main balance for a C5 page that reads it beyond its seat's frames (<see cref="C5Extras.Balance"/>, step C4 of
/// docs/cong/THIET-KE-C5-DOI-B.md): its 100's, and the 102 after a round the player had money on ended.
/// </summary>
internal static class C5Balance
{
    /// <summary>
    /// The player's main balance as the ledger has it now, in one bounded read: null when it could not be read — the failure handed to
    /// <paramref name="failed"/> (the seat's throttled warning, naming its game and the player) — never a 0 or an old one (CLAUDE.md rule 20).
    /// </summary>
    public static async Task<long?> ReadAsync(
        DatabaseWork database, ILedgerAccounts ledger, long playerId, Action<Exception> failed, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(failed);
        try
        {
            var balances = await database.BoundedAsync(token => ledger.ReadPlayerBalancesAsync([playerId], token), stop);
            foreach (var balance in balances)
            {
                if (balance.PlayerId == playerId)
                {
                    return balance.Gold;
                }
            }

            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            failed(ex);
            return null;
        }
    }

    /// <summary>
    /// After the result (104) of a round the player had money on, to a page that reads its balance from us (<see cref="C5Extras.Balance"/>):
    /// 102 with the balance read now. The caller tells it only once the round's settlement or refund has committed — its seat shows a result
    /// only then. A read that failed tells nothing (<see cref="ReadAsync"/>); the next bet's 102, or the page's next 100, tells it.
    /// </summary>
    public static async Task TellAfterRoundAsync(
        C5LiveSocket socket, DatabaseWork database, ILedgerAccounts ledger, Action<Exception> failed, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(socket);
        if (socket.Extras.Balance && await ReadAsync(database, ledger, socket.PlayerId, failed, stop) is { } balance)
        {
            socket.TellBalance(balance);
        }
    }
}
