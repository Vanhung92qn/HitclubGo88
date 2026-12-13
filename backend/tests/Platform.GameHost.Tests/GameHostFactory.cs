using System.Diagnostics;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>
/// The real game host on an in-memory server, stopped as a deploy stops a colour (docs/THIET-KE-P4.md §4.7.1): its drain
/// (<see cref="SocketDrain"/>) runs the participants one after the other, and every game driver among them offers its
/// lease and waits for the next colour to take it. Here the next colour is <see cref="LeaseSuccessor"/>, on the host's own
/// database: it takes each offered lease as the next colour's driver would. Alone — the way a test host stopped before —
/// each driver waited out its whole wait for a successor (RoundDriver.HandOverWait, 3 s of the host's clock) before it
/// ended its round itself: sixteen drivers in a row, 50 s of every test's stop, 10 s short of the participants' share.
/// </summary>
/// <remarks>
/// <para>A host that runs on a fake clock names it (<see cref="StoppingClock"/>); its stop moves it: at the pace of real time
/// while the participants run — their share of the stop is counted on that clock and their work (a driver's queries) takes
/// real time, so a clock moved 100 times as fast spent the share in a second and cut the drivers after the first ones off
/// (<see cref="SocketDrain.Listed"/>: "a test moving a fake clock waits on it first") — then fast, through the sockets'
/// window and the disposal of the services.</para>
/// <para>The stop is bounded: one longer than <see cref="StopLimit"/> fails the test with what it was doing, and never
/// holds the runner (a clock nobody moves left it to the host's own 75 s).</para>
/// </remarks>
public abstract class GameHostFactory : WebApplicationFactory<Program>
{
    /// <summary>
    /// The longest a test host's stop may take: what a healthy one takes (a few seconds: a successor's poll per driver, then
    /// the sockets' window) several times over, and still below the participants' share (60 s), which ends a stuck drain on
    /// its own.
    /// </summary>
    public static readonly TimeSpan StopLimit = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan MoverStep = TimeSpan.FromMilliseconds(5);
    private static readonly TimeSpan FastStep = TimeSpan.FromMilliseconds(500);

    private (SocketDrain Drain, NpgsqlDataSource? Database)? _host;
    private int _disposed;

    /// <summary>The fake clock the host runs on, if it runs on one: moved while it stops.</summary>
    protected virtual FakeTimeProvider? StoppingClock => null;

    /// <summary>How long this host's stop may take (<see cref="StopLimit"/>; shorter in the test of the bound itself).</summary>
    protected virtual TimeSpan StopBound => StopLimit;

    /// <summary>Once: the host stopped, with a successor for its leases and its clock moved; bounded.</summary>
    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        GC.SuppressFinalize(this);
        if (_host is not var (drain, database))
        {
            // Never started: nothing to stop.
            HostStop = base.DisposeAsync().AsTask();
            await HostStop;
            return;
        }

        // A host may have stopped already, as its own run stops it (a test of IHostApplicationLifetime.StopApplication):
        // what is disposed then is the factory, and the drain was over long before.
        using var stopped = new CancellationTokenSource();
        var successor = LeaseSuccessor.RunAsync(database, drain.Listed, stopped.Token);
        var mover = StoppingClock is { } clock ? MoveClockAsync(clock, drain.Listed, stopped.Token) : Task.CompletedTask;
        try
        {
            var started = Stopwatch.GetTimestamp();
            HostStop = base.DisposeAsync().AsTask();
            if (await Task.WhenAny(HostStop, Task.Delay(StopBound, CancellationToken.None)) != HostStop)
            {
                var where = drain.Listed.IsCompleted
                    ? "its drain had told every socket to close"
                    : "its drain was still in a participant's turn (a driver waiting for a successor, or for a clock nobody moves)";
                throw new TimeoutException(
                    $"The test host did not stop within {StopBound.TotalSeconds:0} s: {where}. Its log names the participant (\"Drain participant …\").");
            }

            await HostStop;
            Elapsed = Stopwatch.GetElapsedTime(started);
        }
        finally
        {
            await stopped.CancelAsync();
            await mover;
            await successor;
        }
    }

    /// <summary>The stop itself, once begun: past the bound it goes on, and a test that saw it fail may see it end.</summary>
    public Task? HostStop { get; private set; }

    /// <summary>How long the stop took, once it is over.</summary>
    public TimeSpan? Elapsed { get; private set; }

    /// <summary>The host, with what its stop needs read from it while its services are there: a test may stop it itself.</summary>
    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        _host = (host.Services.GetRequiredService<SocketDrain>(), host.Services.GetService<NpgsqlDataSource>());
        return host;
    }

    private static async Task MoveClockAsync(FakeTimeProvider clock, Task listed, CancellationToken stopped)
    {
        var last = Stopwatch.GetTimestamp();
        try
        {
            while (true)
            {
                await Task.Delay(MoverStep, stopped);
                var now = Stopwatch.GetTimestamp();
                clock.Advance(listed.IsCompleted ? FastStep : Stopwatch.GetElapsedTime(last, now));
                last = now;
            }
        }
        catch (OperationCanceledException) when (stopped.IsCancellationRequested)
        {
            // The host stopped.
        }
    }
}

/// <summary>
/// The next colour of a deploy, as far as the leases go: while a test host stops, every lease its drivers offer is taken —
/// a new holder and epoch, as a driver's acquisition writes them (TaiXiuRoundStore.TryAcquireLeaseAsync) — and left
/// expired at once, so that any other host of the test may take it in turn. The stopping driver finds it taken at its next
/// turn and hands over, the way it does in production. Only through the participants' turn: the drivers are done once the
/// drain lists its sockets, and the host's database is disposed after. A host on no database of the fixture has no lease
/// to take.
/// </summary>
internal static class LeaseSuccessor
{
    public const string Holder = "test-successor";

    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(20);

    public static async Task RunAsync(NpgsqlDataSource? database, Task participantsDone, CancellationToken stopped)
    {
        if (database is null || new NpgsqlConnectionStringBuilder(database.ConnectionString).Database?.StartsWith("platform_test_", StringComparison.Ordinal) != true)
        {
            return;
        }

        try
        {
            while (!participantsDone.IsCompleted)
            {
                await using (var take = database.CreateCommand(
                    $"""
                    UPDATE game.lease AS l
                       SET holder_host = '{Holder}', holder_id = gen_random_uuid(), epoch = l.epoch + 1,
                           acquired_at = clock_timestamp(), expires_at = clock_timestamp(), offered = false
                     WHERE l.offered AND l.expires_at > clock_timestamp()
                    """))
                {
                    await take.ExecuteNonQueryAsync(stopped);
                }

                await Task.WhenAny(Task.Delay(Poll, stopped), participantsDone);
                stopped.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException) when (stopped.IsCancellationRequested)
        {
            // The host stopped.
        }
        catch (Exception) when (participantsDone.IsCompleted)
        {
            // A last take still on its way when the drivers were done: the host disposes its database after them, and no
            // driver is left to hand a lease over to.
        }
    }
}
