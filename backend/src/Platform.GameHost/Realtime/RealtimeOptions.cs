using System.Globalization;

namespace Platform.GameHost.Realtime;

/// <summary>
/// Settings of the socket gateway, read once at startup: a host with an invalid value dies there, never at its first
/// socket. An absent key takes the production value.
/// </summary>
internal sealed class RealtimeOptions
{
    public const string OpeningsPerMinuteKey = "Realtime:OpeningsPerMinute";

    public const string OpeningsBurstKey = "Realtime:OpeningsBurst";

    public const string MetricsLogSecondsKey = "Realtime:MetricsLogSeconds";

    public const string SweepSecondsKey = "Realtime:SweepSeconds";

    public const string MaxSocketsKey = "Realtime:MaxSockets";

    /// <summary>
    /// Socket openings per client address (an IPv6 /64) and minute — the refill of the address's bucket of
    /// <see cref="DefaultOpeningsBurst"/> openings; past them an opening is refused with 429 before the admission query
    /// (review round 1: every opening with a well-formed handle cost a query, no account needed). Generous: many players
    /// share one address behind carrier-grade NAT, a client opens two sockets per page load, and a refused opening at page
    /// load interrupts that login: the client shows its login-error popup and the player retries by hand — its reconnect
    /// loop only starts after a login (client patch #1: GamePlayManager.lobbySocketLost, LobbyViewController.loginInterrupted).
    /// Raised only where every socket comes from one address on purpose: the load generator of the staging stack
    /// (deploy/compose.staging.yml).
    /// </summary>
    public const int DefaultOpeningsPerMinute = 120;

    /// <summary>The highest value accepted: the setting tunes the limit, it cannot switch it off.</summary>
    public const int MaxOpeningsPerMinute = 1_000_000;

    /// <summary>
    /// The openings an address may make at once: a reconnection wave — every socket of the address back within some 12 s
    /// of a drain (docs/THIET-KE-P4.md §4.7.1), a host's crash or a proxy's restart — for up to 500 players behind one
    /// address, two sockets each. A fixed 120 a minute cut the players past the 60th of an address off at every gamehost
    /// deploy, for a minute and more; the last of 300 for five (review P4.6 round 5).
    /// </summary>
    public const int DefaultOpeningsBurst = 1_000;

    /// <summary>The highest value accepted.</summary>
    public const int MaxOpeningsBurst = 1_000_000;

    /// <summary>
    /// One metrics line a minute (<see cref="RealtimeMetricsLog"/>): cheap, and until a collector exists (P7) the way the
    /// gateway's numbers leave the host. The staging stack asks for one every 5 s, for its load runs; 0 switches it off.
    /// </summary>
    public const int DefaultMetricsLogSeconds = 60;

    public const int MaxMetricsLogSeconds = 3600;

    /// <summary>
    /// The sweep (<see cref="LoginSweep"/>, docs/THIET-KE-P4.md §4.5.4): every 30 s each logged-in login is checked in the
    /// database, so an ended login reaches its sockets within this long even when every event of the bus was lost.
    /// </summary>
    public const int DefaultSweepSeconds = 30;

    public const int MaxSweepSeconds = 300;

    /// <summary>
    /// Sockets one host serves at most (<see cref="SocketCapacity"/>, docs/THIET-KE-P4.md §4.8): set from the load runs of
    /// P4.5 (§12.2) — what the host, and the proxy in front of it within its memory limit, were measured to carry, with
    /// room to spare.
    /// </summary>
    public const int DefaultMaxSockets = 25_000;

    /// <summary>The highest value accepted: the setting moves the cap, it cannot switch it off.</summary>
    public const int MaxMaxSockets = 1_000_000;

    private RealtimeOptions(int openingsPerMinute, int openingsBurst, TimeSpan? metricsLogInterval, TimeSpan sweepInterval, int maxSockets)
    {
        OpeningsPerMinute = openingsPerMinute;
        OpeningsBurst = openingsBurst;
        MetricsLogInterval = metricsLogInterval;
        SweepInterval = sweepInterval;
        MaxSockets = maxSockets;
    }

    public int OpeningsPerMinute { get; }

    public int OpeningsBurst { get; }

    /// <summary>Null: no metrics line.</summary>
    public TimeSpan? MetricsLogInterval { get; }

    public TimeSpan SweepInterval { get; }

    public int MaxSockets { get; }

    public static RealtimeOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var openings = WholeNumber(configuration, OpeningsPerMinuteKey, DefaultOpeningsPerMinute, 1, MaxOpeningsPerMinute);
        var burst = WholeNumber(configuration, OpeningsBurstKey, DefaultOpeningsBurst, 1, MaxOpeningsBurst);
        var metricsSeconds = WholeNumber(configuration, MetricsLogSecondsKey, DefaultMetricsLogSeconds, 0, MaxMetricsLogSeconds);
        var sweepSeconds = WholeNumber(configuration, SweepSecondsKey, DefaultSweepSeconds, 1, MaxSweepSeconds);
        var maxSockets = WholeNumber(configuration, MaxSocketsKey, DefaultMaxSockets, 1, MaxMaxSockets);
        return new RealtimeOptions(
            openings, burst, metricsSeconds == 0 ? null : TimeSpan.FromSeconds(metricsSeconds), TimeSpan.FromSeconds(sweepSeconds), maxSockets);
    }

    private static int WholeNumber(IConfiguration configuration, string key, int fallback, int min, int max)
    {
        var text = configuration[key];
        if (text is null)
        {
            return fallback;
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max
            ? value
            : throw new InvalidOperationException($"{key} must be a whole number between {min} and {max}; got '{text}'.");
    }
}
