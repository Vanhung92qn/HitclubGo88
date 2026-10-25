using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using Platform.Core.Identity;

namespace Platform.LoadGen;

/// <summary>
/// Creates players through <see cref="IIdentityService.SignUpAsync"/> — the code the api runs: identity rows, ledger
/// accounts and the sign-up grant in one transaction — but in process, so the per-address sign-up limit of the HTTP
/// endpoint does not apply. Names carry a random run tag, so seeding twice into one database never collides. The
/// password is random and thrown away: the credentials the sign-up returns are all a socket needs, and nobody can sign
/// in to these accounts, should they ever land in the wrong database.
/// </summary>
internal sealed class Seeder(IIdentityService identity)
{
    private const string Letters = "abcdefghijklmnopqrstuvwxyz";
    private const string Digits = "0123456789";

    private static readonly ClientInfo LoadGeneratorClient = new("loadgen", PlatformId: 4, IPAddress.Loopback, "Platform.LoadGen");

    public async Task<IReadOnlyList<PlayerCredentials>> SeedAsync(int players, int concurrency, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(players, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(concurrency, 1);

        // Usernames: "lg" + tag + 7 digits = 12 characters; display names "ld" + tag + 7 digits (IdentityRules: 6-20, 6-15).
        var tag = RandomNumberGenerator.GetString(Letters + Digits, 3);
        var password = RandomNumberGenerator.GetString(Letters, 12) + RandomNumberGenerator.GetString(Digits, 4);
        var seeded = new PlayerCredentials[players];
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = concurrency, CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(Enumerable.Range(0, players), parallel, async (index, token) =>
        {
            var number = (index + 1).ToString("D7", CultureInfo.InvariantCulture);
            var request = new SignupRequest("lg" + tag + number, password, "ld" + tag + number, null, LoadGeneratorClient);
            var result = await identity.SignUpAsync(request, token);
            var signedIn = result.Value
                ?? throw new InvalidOperationException($"Sign-up of player {index + 1} failed: {result.Error?.Message}");
            seeded[index] = new PlayerCredentials(signedIn.Username, signedIn.PlayerId, signedIn.Tokens.WsToken, signedIn.Tokens.Signature);
        });
        return seeded;
    }
}
