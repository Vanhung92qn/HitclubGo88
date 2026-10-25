using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Platform.Infrastructure.Identity;

/// <summary>
/// Keeps the logins of the WHOLE bot reserve alive (docs/THIET-KE-BOT-CHUNG.md §2.1, logins): every <see cref="Interval"/>,
/// every bot (kind 2) with a login not revoked has it kept in use and alive (<see cref="BotLogins.KeepAsync"/>, V018) — the
/// bots at rest and those of a game that is off as much as those playing. A bot never signs in again, so a login nobody keeps
/// ends within 30 days, and every bet of its bot is refused from then on. It runs in ONE process, the worker
/// (<see cref="IdentityServiceCollectionExtensions.AddBotLoginKeeping"/>), whichever games are on: Tài Xỉu's bot director
/// used to keep them, for its roster, on every game host — and not at all once its bots were off.
/// <para>
/// A pass that fails is logged and made again at the next tick. Passes are idempotent (a login's times only move forward), so
/// a pass made twice, or by an operator meanwhile, is harmless. The crowd pools' logins are their director's to keep.
/// </para>
/// </summary>
public sealed partial class BotLoginKeeper(NpgsqlDataSource dataSource, TimeProvider time, ILogger<BotLoginKeeper> logger) : BackgroundService
{
    /// <summary>How often the reserve's logins are kept: far inside the 7-day idle limit and the 30-day lifetime.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            try
            {
                var kept = await KeepAsync(stoppingToken).ConfigureAwait(false);
                Log.Kept(logger, kept);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // No money moves here, and a login kept 30 days ahead outlives many failed passes: reported, made again.
                Log.KeepFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    /// <summary>
    /// One pass: every bot with a login not revoked — as Tài Xỉu's roster reads them — has its logins kept in use and alive
    /// from now. Returns how many logins were kept.
    /// </summary>
    public async Task<int> KeepAsync(CancellationToken cancellationToken)
    {
        var bots = new List<long>();
        await using (var command = dataSource.CreateCommand(
            """
            SELECT DISTINCT p.id
              FROM identity.player AS p
              JOIN identity.login AS l ON l.player_id = p.id AND l.revoked_at IS NULL
             WHERE p.kind = 2
             ORDER BY p.id
            """))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bots.Add(reader.GetInt64(0));
            }
        }

        return await BotLogins.KeepAsync(dataSource, bots, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Bot logins: kept {Count} login(s) of the bot reserve in use and alive")]
        public static partial void Kept(ILogger logger, int count);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Bot logins: could not keep the bot reserve's logins; trying again at the next tick")]
        public static partial void KeepFailed(ILogger logger, Exception exception);
    }
}
