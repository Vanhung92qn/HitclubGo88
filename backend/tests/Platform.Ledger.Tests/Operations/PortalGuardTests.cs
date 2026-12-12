using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Persistence;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// The hosts' guard (docs/cong/KE-HOACH-HITCLUB-GO88.md §5 step 1.1): a host whose portal is not the database's stops before it starts anything;
/// a database on its way up is waited for <see cref="PortalGuard.Patience"/>, on a clock the test holds. The stamp read on real PostgreSQL, and a
/// whole host refused on it, are PortalStampTests and Platform.GameHost.Tests' PortalGuardHostTests.
/// </summary>
public sealed class PortalGuardTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_host_of_the_databases_portal_starts()
    {
        var stamps = new Stamps(() => "hitclub");

        await Guard("hitclub", stamps, new FakeTimeProvider()).StartingAsync(Ct);

        Assert.Equal(1, stamps.Reads);
    }

    [Theory]
    [InlineData("hitclub", "sunwin")]
    [InlineData(null, "hitclub")]
    [InlineData(null, null)]
    public async Task A_host_of_another_portal_or_on_a_database_that_says_none_stops(string? portal, string? stamp)
    {
        var stamps = new Stamps(() => stamp);

        await Assert.ThrowsAsync<PortalRefusedException>(() => Guard(portal, stamps, new FakeTimeProvider()).StartingAsync(Ct));

        Assert.Equal(1, stamps.Reads);
    }

    [Fact]
    public async Task A_database_without_a_stamp_or_a_failure_not_worth_trying_again_stops_it_at_once()
    {
        var unmigrated = new Stamps(() => throw new PortalRefusedException("the database has no portal"));
        var broken = new Stamps(() => throw new InvalidOperationException("not a database failure"));

        await Assert.ThrowsAsync<PortalRefusedException>(() => Guard(null, unmigrated, new FakeTimeProvider()).StartingAsync(Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Guard(null, broken, new FakeTimeProvider()).StartingAsync(Ct));

        Assert.Equal(1, unmigrated.Reads);
        Assert.Equal(1, broken.Reads);
    }

    [Fact]
    public async Task A_database_on_its_way_up_is_waited_for_then_checked()
    {
        var time = new FakeTimeProvider();
        var stamps = new Stamps(Unavailable, Unavailable, Unavailable, () => "sunwin");

        await RunAsync(Guard(null, stamps, time), time);

        Assert.Equal(4, stamps.Reads);
    }

    [Fact]
    public async Task A_database_that_does_not_answer_within_the_patience_stops_the_host()
    {
        var time = new FakeTimeProvider();
        var started = time.GetUtcNow();
        var stamps = new Stamps(Unavailable);

        await Assert.ThrowsAsync<TimeoutException>(() => RunAsync(Guard(null, stamps, time), time));

        Assert.True(time.GetUtcNow() - started >= PortalGuard.Patience);
        Assert.True(stamps.Reads > 2);
    }

    private static string? Unavailable() => throw new TimeoutException("the database does not answer yet");

    private static PortalGuard Guard(string? portal, IPortalStampReader stamps, TimeProvider time) =>
        new(Portal.Parse(portal), stamps, time, NullLogger<PortalGuard>.Instance);

    /// <summary>The guard's check, the clock moved a pause at a time until it ends.</summary>
    private static async Task RunAsync(PortalGuard guard, FakeTimeProvider time)
    {
        var check = guard.StartingAsync(Ct);
        while (!check.IsCompleted)
        {
            time.Advance(PortalGuard.Pause);
            await Task.Delay(1, Ct);
        }

        await check;
    }

    /// <summary>A stamp reader that answers in turn, the last answer again and again.</summary>
    private sealed class Stamps(params Func<string?>[] answers) : IPortalStampReader
    {
        private int _reads;

        public int Reads => Volatile.Read(ref _reads);

        public Task<string?> ReadAsync(CancellationToken cancellationToken)
        {
            var read = Interlocked.Increment(ref _reads) - 1;
            return Task.FromResult(answers[Math.Min(read, answers.Length - 1)]());
        }
    }
}
