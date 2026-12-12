using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Tests;

/// <summary>
/// The portal of a database a host test never opens (its connection string names no server): the original portal's, which a host that
/// names none is (PortalGuard). In place of the reader on the host's pool.
/// </summary>
internal sealed class OriginalPortalStamp : IPortalStampReader
{
    public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(Portal.Original);
}
