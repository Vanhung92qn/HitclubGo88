using System.Globalization;

namespace Platform.GameHost.Games.Bots;

/// <summary>
/// The set of games that run bots right now, for <see cref="BotPresence"/> — read from <c>Bots:ActiveGames</c> (a
/// comma-separated list of game ids, e.g. <c>100,407</c>). Every bot director must see the SAME set so the roaming split
/// partitions cleanly; a director always counts its own game in, so a value that omits it still lets that game keep its
/// bots (just not split against the missing one). Unset ⇒ just this game (the single-game no-op).
/// </summary>
internal static class BotGames
{
    public const string ActiveGamesKey = "Bots:ActiveGames";

    /// <summary>The ascending, distinct game ids that run bots, always including <paramref name="ownGameId"/>.</summary>
    public static IReadOnlyList<long> ActiveGames(IConfiguration configuration, long ownGameId)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var games = new SortedSet<long> { ownGameId };
        var text = configuration[ActiveGamesKey];
        if (!string.IsNullOrWhiteSpace(text))
        {
            foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                {
                    games.Add(id);
                }
                else
                {
                    throw new InvalidOperationException($"{ActiveGamesKey} must be a comma-separated list of game ids; got '{text}'.");
                }
            }
        }

        return [.. games];
    }

    /// <summary>
    /// The games that run bots, for a game that must not count itself in (owner, 2026-10-15: "a bot is in exactly one game at
    /// a time", Tài Xỉu included): set, <c>Bots:ActiveGames</c> must name <paramref name="ownGameId"/>, or this answers null —
    /// the game keeps its bots off and says so, never placing a bot the other games place elsewhere. Unset: just this game, a
    /// host of one game (development, tests). Ascending, distinct, as <see cref="BotPresence.CurrentGame"/> takes it.
    /// </summary>
    public static IReadOnlyList<long>? NamedActiveGames(IConfiguration configuration, long ownGameId)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration[ActiveGamesKey]))
        {
            return [ownGameId];
        }

        var games = ActiveGames(configuration, ownGameId);
        var named = configuration[ActiveGamesKey]!
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(part => long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id == ownGameId);
        return named ? games : null;
    }
}
