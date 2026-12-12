namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// The admin panel's step-up (B6, docs/THIET-KE-VONG-DOI-DU-LIEU.md §19): what a dangerous write needs past its session — a TOTP code given
/// at most <see cref="Lifetime"/> before (<see cref="BackofficeAuth.StepUpAsync"/>). The code consumes the admin's TOTP step as a login
/// does, so a code works once. The writes that need it: a game's switch, a bot's token, the operations alerts' settings, a money
/// adjustment or a request's approval of <see cref="LargeAmount"/> or more, and the deposit and withdrawal settings and banks.
/// </summary>
public static class StepUp
{
    /// <summary>How long a step-up holds, from the code: the plan the owner approved (B6, 11/12).</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// From this many coins, either way, a money adjustment or a request's approval is a dangerous write. Above every admin adjustment
    /// production has had (1–56 million, 12/12) and below the deposit request's most (500 million): a usual credit asks no code.
    /// </summary>
    public const long LargeAmount = 100_000_000;

    /// <summary>Whether <paramref name="amount"/> (coins in &gt; 0, coins out &lt; 0) is large enough to need a step-up.</summary>
    public static bool IsLarge(long amount) => amount >= LargeAmount || amount <= -LargeAmount;
}
