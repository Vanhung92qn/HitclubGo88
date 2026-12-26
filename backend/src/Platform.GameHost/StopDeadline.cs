using Platform.GameHost.Realtime;

namespace Platform.GameHost;

/// <summary>
/// The process ends within a limit of its stop, whatever still runs. <see cref="HostOptions.ShutdownTimeout"/> bounds only what the services'
/// StopAsync awaits: not a cancellation that keeps the stopping thread busy, nor the disposals after it — either keeps the process alive, its
/// games standing still. Docker starts a container again once its process has ENDED, never because it is unhealthy: go88's host ran out
/// of memory on 2026-12-23, was told to stop, and stood so for 52 minutes. A deploy hides the same: Docker kills at 90 s.
/// Ending here is what Docker's kill already is to the rounds: the drain is over by then, and the next start goes on from the rows.
/// </summary>
/// <remarks>
/// A thread of its own, made before the stop: a host out of memory may have none to give a timer, a task or a new thread.
/// </remarks>
internal sealed class StopDeadline : IDisposable
{
    /// <summary>Past the host's own limit, short of Compose's stop_grace_period (90 s).</summary>
    public static readonly TimeSpan Limit = SocketDrain.ShutdownTimeout + TimeSpan.FromSeconds(10);

    private readonly ManualResetEvent _stopping = new(false);
    private readonly ManualResetEvent _ended = new(false);
    private readonly CancellationTokenRegistration _told;
    private readonly Thread _watch;

    /// <param name="limit">How long the stop may take.</param>
    /// <param name="end">Ends the process: <see cref="EndProcess"/>, but for a test.</param>
    /// <param name="stopping">The host is told to stop: the limit runs from here.</param>
    public StopDeadline(TimeSpan limit, Action end, CancellationToken stopping)
    {
        ArgumentNullException.ThrowIfNull(end);

        _watch = new Thread(() =>
        {
            if (WaitHandle.WaitAny([_stopping, _ended]) == 0 && !_ended.WaitOne(limit))
            {
                end();
            }
        })
        {
            IsBackground = true,
            Name = "stop deadline",
        };
        _watch.Start();
        _told = stopping.UnsafeRegister(static state => ((ManualResetEvent)state!).Set(), _stopping);
    }

    /// <summary>Ends the process at once, with a line on its error stream and an exit code that is not 0.</summary>
    public static void EndProcess() => Environment.FailFast(
        "The game host was told to stop and is still running past its limit: the process is ended, for the container to start again.");

    /// <summary>The host has ended: nothing is left to watch.</summary>
    public void Dispose()
    {
        _told.Dispose();
        _ended.Set();
        _watch.Join();
        _stopping.Dispose();
        _ended.Dispose();
    }
}
