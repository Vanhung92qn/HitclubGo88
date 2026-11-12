namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// How long a live feed waits on a connection for a frame of its game before giving the connection up as muted
/// (docs/THIET-KE-LIVE.md §4.7), and how that wait grows. An upstream can keep a socket open and keep sending it other frames with
/// none of the game — Sunwin feeds only the newest socket of a token; a C5 table did it after a reconnect —, and from inside the
/// socket that looks exactly like a table its upstream has paused. So the first limit is longer than a whole round of any of the
/// nine games, and it doubles for each connection in a row given up with no round flowing on it, up to <see cref="MostLimit"/>:
/// a long pause costs a few reconnects, not one every few minutes (each C5 reconnect costs a get-token, which the upstream
/// rate-limits). It is back to the first limit as soon as a round flows. Pure: a feed keeps one per game, per process.
/// </summary>
/// <param name="Streak">The connections in a row given up as muted with no round flowing on them.</param>
internal readonly record struct GameSilence(int Streak)
{
    /// <summary>
    /// The first limit: Tài Xỉu Live's rounds come every ~148 s, a 1955 and its 1956 ~90 s apart; the C5 tables' every 57–72 s,
    /// and a Baccarat shuffle is longer (the live monitor, 2026-11-12).
    /// </summary>
    public static readonly TimeSpan FirstLimit = TimeSpan.FromSeconds(180);

    /// <summary>The longest the limit grows to.</summary>
    public static readonly TimeSpan MostLimit = TimeSpan.FromMinutes(15);

    /// <summary>How long the next connection waits for a frame of its game.</summary>
    public TimeSpan Limit => TimeSpan.FromTicks(Math.Min(FirstLimit.Ticks << Math.Min(Streak, 8), MostLimit.Ticks));

    /// <summary>
    /// What a connection that has ended leaves the next one: a round that flowed on it ends the streak; giving it up as muted
    /// adds one to what is left.
    /// </summary>
    public GameSilence After(bool roundsFlowed, bool gaveUpAsMuted) =>
        new((gaveUpAsMuted ? 1 : 0) + (roundsFlowed ? 0 : Math.Min(Streak, 16)));
}
