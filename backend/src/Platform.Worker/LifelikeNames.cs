using Platform.Core.Identity;
using Platform.Infrastructure.Identity;

namespace Platform.Worker;

/// <summary>
/// A machine player provisioned under names that read like a real player's (<see cref="BotNames"/>) — a bot (create-bots), a
/// crowd identity (create-crowd) or a crowd pool (create-crowd-pools). A taken name is changed the way a person changes theirs.
/// </summary>
internal static class LifelikeNames
{
    private const int NameAttempts = 20;

    /// <summary>Provisions one player through <paramref name="provision"/>; the last outcome when every name tried was taken.</summary>
    public static async Task<IdentityResult<long>> ProvisionAsync(
        Func<string, string, CancellationToken, Task<IdentityResult<long>>> provision, Random random, CancellationToken cancellationToken)
    {
        var (username, display) = BotNames.NewPair(random);
        var attempt = 0;
        while (true)
        {
            var outcome = await provision(username, display, cancellationToken).ConfigureAwait(false);
            if (outcome.Succeeded || ++attempt == NameAttempts)
            {
                return outcome;
            }

            // A taken name is changed the way a person changes theirs: a digit, the last letter twice, "vn"…
            if (outcome.Error!.Failure == IdentityFailure.UsernameTaken)
            {
                username = BotNames.AfterTaken(username, BotNames.UsernameMaxLength, random) ?? BotNames.NewUsername(display, random);
            }
            else if (outcome.Error.Failure == IdentityFailure.DisplayNameTaken)
            {
                display = BotNames.AfterTaken(display, BotNames.DisplayNameMaxLength, random) ?? BotNames.NewDisplayName(random);
            }
            else
            {
                return outcome;
            }

            if (username == display)
            {
                username = BotNames.NewUsername(display, random);
            }
        }
    }
}
