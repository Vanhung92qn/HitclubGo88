using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live;

namespace Platform.GameHost.Games.Volta;

/// <summary>
/// What both Volta pages' REST and sockets share (docs/THIET-KE-VOLTA.md §B.5.6–§B.5.7): the session behind the page's Volta ticket — its
/// <c>token</c> header, else its <c>token</c> query —, read through the host's database door within the admission budget.
/// </summary>
internal static partial class VoltaPages
{
    /// <summary>The session behind the page's ticket: null for none or nobody. A ticket that could not be read is a 503 (thrown).</summary>
    public static async Task<Session?> PlayerAsync(
        HttpContext http, LiveAgentTickets tickets, DatabaseGate gate, TimeProvider time, ILoggerFactory loggers)
    {
        var ticket = http.Request.Headers["token"].ToString();
        if (ticket.Length == 0)
        {
            ticket = http.Request.Query["token"].ToString();
        }

        var (read, player) = await ResolveAsync(http, ticket, tickets, gate, time, loggers);
        if (!read)
        {
            throw new BadHttpRequestException("The ticket could not be read.", StatusCodes.Status503ServiceUnavailable);
        }

        return player;
    }

    /// <summary>
    /// Who <paramref name="ticket"/> stands for, read through the host's database door within the admission budget: null for nobody. Read false
    /// when it could not be read (503 written for a socket; a REST call throws it).
    /// </summary>
    public static async Task<(bool Read, Session? Player)> ResolveAsync(
        HttpContext http, string ticket, LiveAgentTickets tickets, DatabaseGate gate, TimeProvider time, ILoggerFactory loggers)
    {
        using var budget = new CancellationTokenSource(RealtimeEndpoints.AdmissionBudget, time);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, budget.Token);
        try
        {
            return (true, ticket.Length == 0 ? null : await gate.RunAsync(t => tickets.ResolveAsync(ticket, t), bounded.Token));
        }
        catch (Exception ex) when (!http.RequestAborted.IsCancellationRequested)
        {
            Log.AdmissionFailed(loggers.CreateLogger(typeof(VoltaPages).FullName!), ex, http.Request.Path.Value);
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return (false, null);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta ({Path}): refused with 503 — its ticket could not be read")]
        public static partial void AdmissionFailed(ILogger logger, Exception exception, string? path);
    }
}
