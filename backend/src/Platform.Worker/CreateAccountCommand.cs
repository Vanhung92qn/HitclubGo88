using System.Globalization;
using System.Net;
using System.Text.Json;
using Platform.Core.Identity;
using Platform.Infrastructure.Cluster;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll create-account &lt;username&gt; &lt;password&gt; &lt;displayName&gt; &lt;grant&gt; [--owner-account]</c>: creates a
/// human player, its ledger accounts and a sign-up grant of &lt;grant&gt; coins — all in one transaction, through the same
/// path as a public sign-up (<see cref="IIdentityService.SignUpAsync"/>), so the coins are minted through the ledger, never
/// written by hand. It is how an operator provisions accounts while public sign-up is closed (the private sandbox). The
/// grant is layered over the environment for this run alone, so it does not depend on the deployed sign-up grant. Prints
/// one JSON line on stdout — no password, no token — and exits 0 on success, 1 when the player could not be created (a name
/// already taken, for example), 2 for arguments it refuses. While a game's jackpot is on (docs/THIET-KE-HU.md model A — LAB
/// ONLY) its strict gate's premise is that every kind-1 account is the owner's: an account is created then only with
/// <c>--owner-account</c> (<see cref="JackpotCommands.RefusesAnAccount"/>; lead 2026-10-18, choice (a)).
/// </summary>
internal static class CreateAccountCommand
{
    public const string Name = "create-account";

    public static async Task<int> RunAsync(string[] args)
    {
        var ownerAccount = args is [Name, _, _, _, _, "--owner-account"];
        if (args is not ([Name, _, _, _, _] or [Name, _, _, _, _, "--owner-account"])
            || args is not [_, var username, var password, var displayName, var grantText, ..]
            || !long.TryParse(grantText, NumberStyles.None, CultureInfo.InvariantCulture, out var grant)
            || grant is <= 0 or > IdentityOptions.MaxSignupGrant)
        {
            await Console.Error.WriteLineAsync($"usage: {Name} <username> <password> <displayName> <grant 1..{IdentityOptions.MaxSignupGrant}> [--owner-account]");
            return 2;
        }

        // The grant for this account, over the environment so IdentityOptions reads it for this run only.
        var configuration = new ConfigurationBuilder()
            .AddEnvironmentVariables()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IdentityOptions.SignupGrantKey] = grant.ToString(CultureInfo.InvariantCulture),
            })
            .Build();
        if (JackpotCommands.RefusesAnAccount(configuration, ownerAccount) is { } refused)
        {
            await Console.Error.WriteLineAsync($"{Name}: {refused}");
            return 2;
        }

        // No logging provider: stdout carries the answer alone.
        // The identity service needs a clock and the cluster bus (its sign-in/kick paths publish; sign-up does not). The
        // bus's hosted listener never starts in this one-shot provider, so it only ever sends (here, nothing).
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddPlatformDatabase(configuration)
            .AddPlatformLedger()
            .AddPlatformClusterBus()
            .AddPlatformIdentity(configuration)
            .BuildServiceProvider();

        var identity = services.GetRequiredService<IIdentityService>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var request = new SignupRequest(
            username,
            password,
            displayName,
            InviteCode: null,
            Client: new ClientInfo(DeviceId: null, PlatformId: null, Ip: IPAddress.Loopback, UserAgent: "worker create-account"));

        var result = await identity.SignUpAsync(request, timeout.Token);
        if (!result.Succeeded)
        {
            Write(new { ok = false, error = result.Error!.Failure.ToString(), message = result.Error!.Message });
            return 1;
        }

        var signedIn = result.Value!;
        Write(new { ok = true, playerId = signedIn.PlayerId, username = signedIn.Username, displayName = signedIn.DisplayName, grant, ownerAccount });
        return 0;
    }

    private static void Write(object answer) => Console.WriteLine(JsonSerializer.Serialize(answer));
}
