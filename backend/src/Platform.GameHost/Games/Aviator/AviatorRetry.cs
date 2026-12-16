using Platform.Core.Ledger;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.Aviator;

/// <summary>
/// A request whose money outcome may be unknown: the same request again, with the same key, finds out (CLAUDE.md rule 10). Every
/// version's bets and cash-outs ask through it.
/// </summary>
internal static class AviatorRetry
{
    /// <summary>Attempts after the first. A socket's work loop waits on them: few, and short.</summary>
    private const int Attempts = 2;

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(100);

    /// <summary>Null when the outcome is still not known after the attempts: the words say busy, nothing says it failed.</summary>
    public static async Task<T?> AskAsync<T>(Func<CancellationToken, Task<T>> ask, DatabaseWork database, CancellationToken cancellationToken)
        where T : class
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await database.BoundedAsync(ask, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                                       && attempt < Attempts
                                       && ex is LedgerOutcomeUnknownException or LedgerUnavailableException)
            {
                await Task.Delay(Pause, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                                       && (ex is LedgerOutcomeUnknownException or LedgerUnavailableException || DatabaseWork.IsTransient(ex)))
            {
                return null;
            }
        }
    }
}
