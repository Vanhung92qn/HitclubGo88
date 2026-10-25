using System.Globalization;
using Microsoft.Extensions.Configuration;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Games.Jackpot;

/// <summary>
/// Whether a game's jackpot runs — LAB ONLY (docs/THIET-KE-HU.md §8): its switch on (<c>Jackpot:Games:&lt;gid&gt;:Enabled</c>)
/// AND public sign-up explicitly closed (<see cref="IdentityOptions.RegistrationOpenKey"/> false — the very key and the very
/// compose line the api closes sign-up with, deploy/compose.yml's <c>&amp;app-env</c>). With sign-up open — or its setting
/// missing, which is open — anybody could play, and a pot that pays only the virtual table's names must then show nothing:
/// the jackpot is OFF (no meter, no pop). The game hosts, the api and the worker read it alike; a value that is not true or
/// false stops either. The premise of the strict gate (closed sign-up: every kind-1 account is the owner's) is kept by the
/// worker's create-account refusing while a jackpot is on (<see cref="On"/>).
/// </summary>
public static class JackpotSwitch
{
    /// <summary>The section of the games' jackpots: <c>Jackpot:Games:&lt;gid&gt;:Enabled</c>.</summary>
    public const string GamesKey = "Jackpot:Games";

    public static string EnabledKey(short gameId) => string.Create(CultureInfo.InvariantCulture, $"{GamesKey}:{gameId}:Enabled");

    /// <summary>Whether game <paramref name="gameId"/>'s switch is on — asked for, whether it may run or not (<see cref="Read"/>).</summary>
    public static bool Asked(IConfiguration configuration, short gameId)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return Flag(configuration, EnabledKey(gameId), missing: false);
    }

    /// <summary>Whether game <paramref name="gameId"/>'s jackpot runs, and why not when it does not: the words a host logs and a command answers.</summary>
    public static (bool On, string? Off) Read(IConfiguration configuration, short gameId)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var key = EnabledKey(gameId);
        if (!Flag(configuration, key, missing: false))
        {
            return (false, $"{key} is not true");
        }

        return IdentityOptions.RegistrationClosed(configuration)
            ? (true, null)
            : (false, $"public sign-up is open ({IdentityOptions.RegistrationOpenKey} is not false): a jackpot that pays only the virtual table's names is shown to nobody while anybody can play");
    }

    /// <summary>The games whose jackpot runs: every game named under <see cref="GamesKey"/> that <see cref="Read"/> says is on.</summary>
    public static IReadOnlyList<short> On(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var on = new List<short>();
        foreach (var game in configuration.GetSection(GamesKey).GetChildren())
        {
            if (!short.TryParse(game.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var gameId) || gameId <= 0)
            {
                throw new InvalidOperationException($"{GamesKey}:{game.Key} must be named by a game id.");
            }

            if (Read(configuration, gameId).On)
            {
                on.Add(gameId);
            }
        }

        on.Sort();
        return on;
    }

    private static bool Flag(IConfiguration configuration, string key, bool missing)
    {
        var text = configuration[key];
        if (string.IsNullOrEmpty(text))
        {
            return missing;
        }

        return bool.TryParse(text, out var value) ? value : throw new InvalidOperationException($"{key} must be true or false; got '{text}'.");
    }
}
