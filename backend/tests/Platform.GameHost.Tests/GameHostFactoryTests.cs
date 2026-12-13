using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Platform.GameHost.Tests.Rooms;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// The stop of a test host (<see cref="GameHostFactory"/>): on its database, every game driver hands its lease over and the
/// stop takes seconds, where alone each waited out its whole wait for a successor; a stop that does not end fails its test
/// within a bound, saying where it stood, where it held the runner for minutes.
/// </summary>
public sealed class GameHostFactoryTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_host_on_its_database_stops_with_every_lease_its_drivers_offered_taken_by_the_next_colour()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var host = new OnDatabase(db, TimeProvider.System);
        await using (host)
        {
            _ = host.Server;
            await WaitForLineAsync(host.Logs, "Tài Xỉu: this host (", "drives the rounds now");
            await WaitForLineAsync(host.Logs, "Lô Đề: this host (", "drives the draws now");
        }

        // The data seen: Tài Xỉu's driver was there, and handed over.
        Assert.Equal(1, host.Logs.Count(line => line == "Tài Xỉu: lease epoch 1 handed over to another host"));
        Assert.Equal(0, host.Logs.Count(line => line.Contains("nobody took lease epoch", StringComparison.Ordinal)));
        Assert.True(host.Elapsed < GameHostFactory.StopLimit, $"The stop took {host.Elapsed}.");
        Assert.True(await db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE holder_host = '{LeaseSuccessor.Holder}'") > 0);
    }

    [Fact]
    public async Task A_host_whose_drivers_wait_on_a_clock_nobody_moves_fails_its_test_within_the_bound_and_says_where_its_stop_stood()
    {
        // The host's stop as it hung (13/12): the drivers offer their leases, then wait for a successor on the host's
        // clock — a fake one, which nobody moves. The drain's share is counted on that clock too; only the host's own
        // limit (75 s of real time) would have ended it.
        await using var db = await fixture.CreateDatabaseAsync();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var host = new OnDatabase(db, clock, stopBound: TimeSpan.FromSeconds(3));
        try
        {
            _ = host.Server;
            await WaitForLineAsync(host.Logs, "Tài Xỉu: this host (", "drives the rounds now");

            var stop = await Assert.ThrowsAsync<TimeoutException>(() => host.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(20), Ct));
            Assert.Equal(
                "The test host did not stop within 3 s: its drain was still in a participant's turn (a driver waiting for a successor, " +
                "or for a clock nobody moves). Its log names the participant (\"Drain participant …\").",
                stop.Message);
        }
        finally
        {
            // The stop goes on: the clock moves until it is over, before the database is dropped under it. A test that
            // failed before the stop stops the host here.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var disposing = host.HostStop is null ? host.DisposeAsync().AsTask() : Task.CompletedTask;
            while (host.HostStop is not { IsCompleted: true })
            {
                clock.Advance(TimeSpan.FromMilliseconds(500));
                await Task.Delay(5, timeout.Token);
            }

            await Task.WhenAny(disposing);
        }
    }

    [Fact]
    public async Task A_host_on_a_fake_clock_counts_the_share_of_its_drain_participants_at_the_pace_of_their_real_work()
    {
        // A participant's work is queries, which take real time; its share of the stop (60 s) is counted on the host's
        // clock. Moved a hundred times as fast through the participants' turn, that clock spent the share in well under a
        // second, and the drivers after the first ones were cut off at their token (TableHostOnPostgresTests, a colour
        // switch: "Drain participant LoDeClassicDriver gave up at its token"). Here the last participant works 2 s.
        await using var db = await fixture.CreateDatabaseAsync();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var working = new RealWork(TimeSpan.FromSeconds(2));
        var host = new OnDatabase(db, clock, stoppingClock: clock, participant: working);
        await using (host)
        {
            _ = host.Server;
            await WaitForLineAsync(host.Logs, "Tài Xỉu: this host (", "drives the rounds now");
        }

        Assert.True(working.Finished, "The participant was cut off at its token: " + string.Join(" | ", host.Logs.AtLevel(LogLevel.Error)));
    }

    /// <summary>A drain participant whose work takes real time, as a driver's queries do.</summary>
    private sealed class RealWork(TimeSpan work) : Platform.GameHost.Realtime.IDrainParticipant
    {
        public bool Finished { get; private set; }

        public async Task DrainAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(work, cancellationToken);
            Finished = true;
        }
    }

    /// <summary>Waits, in real time, for a line of the host's that starts and goes on as given.</summary>
    private static async Task WaitForLineAsync(RoomLogs logs, string start, string then)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (logs.Count(line => line.StartsWith(start, StringComparison.Ordinal) && line.Contains(then, StringComparison.Ordinal)) == 0)
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    /// <summary>The real game host on a database of the fixture, with the clock given and its lines kept.</summary>
    /// <param name="stoppingClock">The fake clock its stop moves, if any (<see cref="GameHostFactory.StoppingClock"/>).</param>
    /// <param name="participant">A drain participant after the host's own.</param>
    private sealed class OnDatabase(
        TestDatabase db,
        TimeProvider time,
        TimeSpan? stopBound = null,
        FakeTimeProvider? stoppingClock = null,
        Platform.GameHost.Realtime.IDrainParticipant? participant = null) : GameHostFactory
    {
        public RoomLogs Logs { get; } = new();

        protected override TimeSpan StopBound => stopBound ?? base.StopBound;

        protected override FakeTimeProvider? StoppingClock => stoppingClock;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
            builder.ConfigureLogging(logging => logging.AddProvider(Logs));
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<TimeProvider>(time);
                if (participant is not null)
                {
                    services.AddSingleton(participant);
                }
            });
        }
    }
}
