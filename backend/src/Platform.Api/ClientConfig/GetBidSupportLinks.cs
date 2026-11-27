using Npgsql;
using Platform.Infrastructure.Lobby;

namespace Platform.Api.ClientConfig;

/// <summary>
/// get-bid's <c>liveChatUrl</c> and <c>vipLiveChatUrl</c>: the customer-care links the admin set (V531), kept <see cref="Fresh"/> so a boot reads
/// the database at most that often. Every page boots through get-bid and the links are only an extra, so nothing about them makes get-bid fail
/// or wait (CLAUDE.md rule 16: a broken brake closes the FEATURE — no link, the original's "" — never the page): a read that does not answer
/// within <see cref="Budget"/>, or that throws anything at all, counts as no link; that is logged at most once every <see cref="WarnEvery"/>, by
/// the error's type and SQLSTATE alone. A link set at the admin reaches a page at its next boot (BEConfigLoaderView.ts:316-317 reads them once).
/// </summary>
public sealed partial class GetBidSupportLinks(LobbyBannerStore store, TimeProvider time, ILogger<GetBidSupportLinks> logger)
{
    /// <summary>How long a read of the links is used before the next boot reads them again.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(10);

    /// <summary>How long get-bid waits for the database when its copy is stale.</summary>
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(1);

    /// <summary>At most one warning line this often, however many boots fail to read.</summary>
    public static readonly TimeSpan WarnEvery = TimeSpan.FromMinutes(1);

    private volatile Kept? _kept;
    private long _warnedAtTicks = long.MinValue;

    /// <summary>The links, or <see cref="SupportLinks.None"/>. Throws only when <paramref name="aborted"/> fired: the page is gone and gets no answer.</summary>
    public async Task<SupportLinks> LinksAsync(CancellationToken aborted)
    {
        var now = time.GetUtcNow();
        if (_kept is { } kept && now - kept.At < Fresh)
        {
            return kept.Links;
        }

        using var timeout = new CancellationTokenSource(Budget, time);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(aborted, timeout.Token);
        try
        {
            var links = await store.ReadSupportAsync(budget.Token).ConfigureAwait(false);
            _kept = new Kept(links, now);
            return links;
        }
        catch (Exception ex) when (!aborted.IsCancellationRequested)
        {
            Warn(ex);
            return SupportLinks.None;
        }
    }

    private void Warn(Exception error)
    {
        var now = time.GetUtcNow().UtcTicks;
        var last = Interlocked.Read(ref _warnedAtTicks);
        if (last != long.MinValue && now - last < WarnEvery.Ticks)
        {
            return;
        }

        // One request wins the minute: the others saw the same "last" and lose the exchange.
        if (Interlocked.CompareExchange(ref _warnedAtTicks, now, last) != last)
        {
            return;
        }

        // The type and SQLSTATE only: no message, no stack, nothing the error carries.
        Log.Closed(logger, error.GetType().Name, (error as NpgsqlException)?.SqlState ?? "-");
    }

    private sealed record Kept(SupportLinks Links, DateTimeOffset At);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "get-bid could not read the customer-care links ({ErrorType}, SQLSTATE {SqlState}): it says liveChatUrl \"\" (at most one line a minute)")]
        public static partial void Closed(ILogger logger, string errorType, string sqlState);
    }
}
