namespace Platform.GameHost.Games.Bots;

/// <summary>
/// Which game a bot is "in" right now (P7, the shared bot layer). A bot is not tied to one game: like a person it plays one
/// for a while, then moves to another. This is a PURE, stateless function of (botId, clock, the games that run bots), so
/// every game's director computes the same split with no coordination and no database — a bot the function places in Tài
/// Xỉu is, at that instant, not in Sicbo. Roaming also spreads load: 800 bots over two games is ~400 a game at once, each
/// lively, each lighter.
/// <para>
/// With ONE game that runs bots, every bot is in it (a single-game world is unchanged). With two or more, a bot holds one
/// game for a SESSION (~<see cref="SessionMinutes"/> min) then may switch — its sequence drawn from a stable hash, steady
/// within a session, varied across them; session boundaries are staggered per bot, so games do not swap their whole crowd
/// at one instant. The games list MUST be the same, and the same order, for every caller (ascending, distinct): a director
/// passes it sorted.
/// </para>
/// </summary>
internal static class BotPresence
{
    /// <summary>How long a bot stays in one game before it may roam — a human-length session, not a per-round flip.</summary>
    public const int SessionMinutes = 20;

    /// <summary>
    /// The game this bot is in at <paramref name="now"/>, drawn from <paramref name="gamesWithBots"/> (ascending, distinct),
    /// or null when none run bots. With a single game, always that game.
    /// </summary>
    public static long? CurrentGame(long botId, DateTimeOffset now, IReadOnlyList<long> gamesWithBots)
    {
        ArgumentNullException.ThrowIfNull(gamesWithBots);
        if (gamesWithBots.Count == 0)
        {
            return null;
        }

        if (gamesWithBots.Count == 1)
        {
            return gamesWithBots[0];
        }

        var sessionSeconds = SessionMinutes * 60L;
        // Stagger each bot's session boundaries, so the whole population does not re-roll at the same 20-minute tick.
        var offset = (long)(Mix((ulong)botId) % (ulong)sessionSeconds);
        var window = (now.ToUnixTimeSeconds() + offset) / sessionSeconds;
        // The bot's game for this session window: steady within it, varied across windows.
        var pick = Mix(((ulong)botId * 0x9E3779B97F4A7C15UL) ^ ((ulong)window * 0xC2B2AE3D27D4EB4FUL));
        return gamesWithBots[(int)(pick % (ulong)gamesWithBots.Count)];
    }

    /// <summary>The ids of <paramref name="roster"/> that are in <paramref name="gameId"/> at <paramref name="now"/>.</summary>
    public static List<long> InGame(IReadOnlyList<long> roster, long gameId, DateTimeOffset now, IReadOnlyList<long> gamesWithBots)
    {
        ArgumentNullException.ThrowIfNull(roster);
        var mine = new List<long>(roster.Count);
        foreach (var botId in roster)
        {
            if (CurrentGame(botId, now, gamesWithBots) == gameId)
            {
                mine.Add(botId);
            }
        }

        return mine;
    }

    /// <summary>A murmur-style finalizer: a well-spread, process-stable hash (no randomised seed); the crowd's draws use it too.</summary>
    internal static ulong Mix(ulong value)
    {
        value ^= value >> 29;
        value *= 0xBF58476D1CE4E5B9UL;
        value ^= value >> 32;
        return value;
    }
}
