using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live;

namespace Platform.GameHost.Games.Volta;

/// <summary>
/// What both Volta pages' REST and sockets share (docs/THIET-KE-VOLTA.md §B.5.6–§B.5.7): the session behind the page's Volta ticket — its
/// <c>token</c> header, else its <c>token</c> query —, read through the host's database door within the admission budget: Sunwin's agent
/// ticket, or the token of the page's wire (313's on a generation-B host, docs/cong/THIET-KE-VOLTA-DOI-B.md §5 W1–W2); and the query its player
/// page is sent on with (<see cref="ForwardedQuery"/>).
/// </summary>
internal static partial class VoltaPages
{
    /// <summary>The session behind the page's ticket: null for none or nobody. A ticket that could not be read is a 503 (thrown).</summary>
    public static Task<Session?> PlayerAsync(
        HttpContext http, LiveAgentTickets tickets, DatabaseGate gate, TimeProvider time, ILoggerFactory loggers) =>
        PlayerAsync(http, tickets.ResolveAsync, StatusCodes.Status503ServiceUnavailable, gate, time, loggers);

    /// <summary>
    /// The session behind the page's token as its wire reads one (<paramref name="read"/>): null for none or nobody. A token that could not be
    /// read is <paramref name="unreadStatus"/> (thrown: the server writes the exception's status).
    /// </summary>
    public static async Task<Session?> PlayerAsync(
        HttpContext http, VoltaTokenRead read, int unreadStatus, DatabaseGate gate, TimeProvider time, ILoggerFactory loggers)
    {
        var ticket = http.Request.Headers["token"].ToString();
        if (ticket.Length == 0)
        {
            ticket = http.Request.Query["token"].ToString();
        }

        var (wasRead, player) = await ResolveAsync(http, ticket, read, unreadStatus, gate, time, loggers);
        if (!wasRead)
        {
            throw new BadHttpRequestException("The ticket could not be read.", unreadStatus);
        }

        return player;
    }

    /// <summary>
    /// Who <paramref name="ticket"/> stands for, read through the host's database door within the admission budget: null for nobody. Read false
    /// when it could not be read (503 written for a socket; a REST call throws it).
    /// </summary>
    public static Task<(bool Read, Session? Player)> ResolveAsync(
        HttpContext http, string ticket, LiveAgentTickets tickets, DatabaseGate gate, TimeProvider time, ILoggerFactory loggers) =>
        ResolveAsync(http, ticket, tickets.ResolveAsync, StatusCodes.Status503ServiceUnavailable, gate, time, loggers);

    /// <summary>
    /// Who <paramref name="ticket"/> stands for as the page's wire reads a token (<paramref name="read"/>), through the host's database door within
    /// the admission budget: null for nobody. Read false when it could not be read (<paramref name="unreadStatus"/> written for a socket; a REST
    /// call throws it).
    /// </summary>
    public static async Task<(bool Read, Session? Player)> ResolveAsync(
        HttpContext http, string ticket, VoltaTokenRead read, int unreadStatus, DatabaseGate gate, TimeProvider time, ILoggerFactory loggers)
    {
        using var budget = new CancellationTokenSource(RealtimeEndpoints.AdmissionBudget, time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, budget.Token);
        try
        {
            return (true, ticket.Length == 0 ? null : await gate.RunAsync(t => read(ticket, t), bounded.Token));
        }
        catch (Exception ex) when (!http.RequestAborted.IsCancellationRequested)
        {
            Log.AdmissionFailed(loggers.CreateLogger(typeof(VoltaPages).FullName!), ex, http.Request.Path.Value, unreadStatus);
            http.Response.StatusCode = unreadStatus;
            return (false, null);
        }
    }

    /// <summary>
    /// The page's query as its iframe's 302 sends it on to the provider's player page (<c>/volta/player</c>): every parameter as the page wrote it,
    /// in its order, but its <c>token</c> — who the player is on this host is nothing the provider is told (docs/cong/THIET-KE-VOLTA-DOI-B.md §2,
    /// "Video"; step V1). A key is a token as the host reads one (<c>Request.Query</c>: unescaped, in any case); a query without one is sent as
    /// it came.
    /// </summary>
    public static string ForwardedQuery(QueryString query)
    {
        var text = query.Value ?? "";
        if (text.Length < 2)
        {
            return text;
        }

        var parts = text[1..].Split('&');
        var kept = parts.Where(part => !IsToken(part)).ToArray();
        if (kept.Length == parts.Length)
        {
            return text;
        }

        return kept.Length == 0 ? "" : "?" + string.Join('&', kept);
    }

    private static bool IsToken(string part)
    {
        var key = part.Split('=', 2)[0];
        return string.Equals(Uri.UnescapeDataString(key.Replace('+', ' ')), "token", StringComparison.OrdinalIgnoreCase);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta ({Path}): refused with {Status} — its ticket could not be read")]
        public static partial void AdmissionFailed(ILogger logger, Exception exception, string? path, int status);
    }
}

/// <summary>Who a page's token stands for, as its wire reads one: a live login, or null for nobody; it throws when it could not be read.</summary>
internal delegate Task<Session?> VoltaTokenRead(string token, CancellationToken cancellationToken);
