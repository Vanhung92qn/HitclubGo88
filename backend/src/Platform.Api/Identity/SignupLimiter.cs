using System.Threading.RateLimiting;

namespace Platform.Api.Identity;

/// <summary>
/// Sign-ups per client address — farming accounts — on top of the per-address request limit. One per API, whichever wire it speaks: the
/// Sunwin client's <c>/id</c> register and the generation-B clients' <c>/api/user/register</c>.
/// </summary>
internal sealed class SignupLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(address =>
        RateLimitPartition.GetFixedWindowLimiter(
            address,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromHours(1), QueueLimit = 0 }));

    public ValueTask<RateLimitLease> AcquireAsync(string address, CancellationToken ct) => _limiter.AcquireAsync(address, 1, ct);

    public void Dispose() => _limiter.Dispose();
}
