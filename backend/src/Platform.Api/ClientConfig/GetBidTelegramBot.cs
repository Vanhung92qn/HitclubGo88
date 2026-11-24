using Npgsql;
using Platform.Infrastructure.Identity;

namespace Platform.Api.ClientConfig;

/// <summary>
/// get-bid's <c>telegramBot</c>: the players' bot while phone verification is open here, else "". Every page boots through get-bid and the
/// bot's name is only an extra, so nothing about the bot makes get-bid fail or wait (CLAUDE.md rule 16: a broken brake closes the FEATURE —
/// "" leaves the activation popup as it was and getOTPCode refuses on its own — never the page). A gate that cannot read within
/// <see cref="Budget"/>, or that throws anything at all (the database down, a privilege a migration dropped), counts as closed; that is
/// logged at most once every <see cref="WarnEvery"/>, by the error's type and SQLSTATE alone.
/// </summary>
public sealed partial class GetBidTelegramBot(TelegramBotGate gate, TimeProvider time, ILogger<GetBidTelegramBot> logger)
{
    /// <summary>How long get-bid waits for <see cref="TelegramBotGate"/> when its 10 s copy is stale.</summary>
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(1);

    /// <summary>At most one warning line this often, however many boots read a broken gate.</summary>
    public static readonly TimeSpan WarnEvery = TimeSpan.FromMinutes(1);

    private long _warnedAtTicks = long.MinValue;

    /// <summary>The bot's username, or "". Throws only when <paramref name="aborted"/> fired: the page is gone and gets no answer.</summary>
    public async Task<string> NameAsync(CancellationToken aborted)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        budget.CancelAfter(Budget);
        try
        {
            return (await gate.OpenAsync(budget.Token).ConfigureAwait(false))?.Username ?? "";
        }
        catch (Exception ex) when (!aborted.IsCancellationRequested)
        {
            Warn(ex);
            return "";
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

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "get-bid could not read the players' Telegram bot ({ErrorType}, SQLSTATE {SqlState}): it says telegramBot \"\" (at most one line a minute)")]
        public static partial void Closed(ILogger logger, string errorType, string sqlState);
    }
}
