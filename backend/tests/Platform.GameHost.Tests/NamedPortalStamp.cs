using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Tests;

/// <summary>
/// The stamp of a database a host test never opens, naming the portal the test runs its host for (Platform:Portal): the host starts as
/// that portal's (PortalGuard). In place of the reader on the host's pool.
/// </summary>
internal sealed class NamedPortalStamp(string portal) : IPortalStampReader
{
    public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(portal);
}
