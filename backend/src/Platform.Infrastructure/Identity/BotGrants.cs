using System.Security.Cryptography;

namespace Platform.Infrastructure.Identity;

/// <summary>
/// The starting wallets of the card-game bots' reserve (docs/THIET-KE-BOT-GAME-BAI.md §4.4): spread evenly on a log scale
/// between two sums, so that no table shows three bots holding the same round number. Money is decided here, so the draw
/// comes from the operating system's cryptographic generator (CLAUDE.md rule 15).
/// </summary>
public static class BotGrants
{
    /// <summary>Grants are whole thousands, as the wallet of a player of thousand-coin stakes is.</summary>
    public const long Step = 1_000;

    // A uniform draw of 30 bits: fine enough that two bots of a reserve of thousands rarely share a grant.
    private const int Resolution = 1 << 30;

    /// <summary>
    /// One grant between <paramref name="least"/> and <paramref name="most"/>, both included: log-uniform, rounded down to a
    /// whole <see cref="Step"/>, and never outside the two.
    /// </summary>
    public static long Spread(long least, long most)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(least);
        ArgumentOutOfRangeException.ThrowIfLessThan(most, least);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(most, IdentityOptions.MaxSignupGrant);

        // How far from least to most on a log scale. A double only shapes the draw: the grant is a whole number of coins,
        // held to both bounds below.
        var fraction = RandomNumberGenerator.GetInt32(Resolution) / (double)Resolution;
        var drawn = (long)Math.Floor(least * Math.Pow((double)most / least, fraction));
        return Math.Clamp(drawn - (drawn % Step), least, most);
    }
}
