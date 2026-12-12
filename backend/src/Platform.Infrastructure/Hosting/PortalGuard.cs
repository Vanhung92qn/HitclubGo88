using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Hosting;

/// <summary>Reads the database's portal (<see cref="PortalStamp"/>): the seam the hosts' tests without a database replace.</summary>
public interface IPortalStampReader
{
    /// <inheritdoc cref="PortalStamp.ReadAsync(NpgsqlDataSource, CancellationToken)"/>
    Task<string?> ReadAsync(CancellationToken cancellationToken);
}

/// <summary>The stamp, read on the host's own pool.</summary>
public sealed class DatabasePortalStampReader(NpgsqlDataSource dataSource) : IPortalStampReader
{
    public Task<string?> ReadAsync(CancellationToken cancellationToken) => PortalStamp.ReadAsync(dataSource, cancellationToken);
}

/// <summary>
/// Before a host starts anything — its server, its drivers, its loops — the database must be its portal's (<see cref="PortalStamp"/>); if it
/// is not, the host stops there and writes nothing. A lifecycle hook: the host runs every <see cref="IHostedLifecycleService.StartingAsync"/>
/// before any hosted service's StartAsync, Kestrel's included.
/// </summary>
/// <remarks>
/// The database may be on its way up — a machine that just booted starts every container at once. A failure worth trying again
/// (<see cref="DatabaseErrors.IsTransient"/>) is tried again every <see cref="Pause"/> for <see cref="Patience"/>; then the host stops, and its
/// container's restart policy tries again later. Anything else stops it at once.
/// </remarks>
public sealed partial class PortalGuard(Portal portal, IPortalStampReader stamps, TimeProvider time, ILogger<PortalGuard> logger)
    : IHostedLifecycleService
{
    /// <summary>How long a database that does not answer yet is waited for.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    /// <summary>Between two tries.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);

    /// <summary>The check, for whatever must run before it writes: the hosts at startup, the admin's bootstrap.</summary>
    /// <exception cref="PortalRefusedException">The database is not this process's portal's.</exception>
    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        while (true)
        {
            string? stamp;
            try
            {
                stamp = await stamps.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception failure) when (DatabaseErrors.IsTransient(failure) && time.GetElapsedTime(started) < Patience)
            {
                Log.NotYet(logger, DatabaseErrors.Describe(failure));
                await Task.Delay(Pause, time, cancellationToken).ConfigureAwait(false);
                continue;
            }
            catch (PortalRefusedException refused)
            {
                Log.Refused(logger, refused.Reason);
                throw;
            }

            var refusal = PortalStamp.RefusalOf(portal, stamp);
            if (refusal is not null)
            {
                Log.Refused(logger, refusal);
                throw new PortalRefusedException(refusal);
            }

            Log.Checked(logger, portal.Name);
            return;
        }
    }

    public Task StartingAsync(CancellationToken cancellationToken) => CheckAsync(cancellationToken);

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "The database is the portal {Portal}'s, as this process is")]
        public static partial void Checked(ILogger logger, string portal);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The database's portal could not be read yet; trying again: {Failure}")]
        public static partial void NotYet(ILogger logger, string failure);

        [LoggerMessage(Level = LogLevel.Critical, Message = "Refusing the database, so this process stops: {Reason}")]
        public static partial void Refused(ILogger logger, string reason);
    }
}
