using Microsoft.Extensions.DependencyInjection;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// First-run setup: creates an admin from a password read on stdin and prints the <c>otpauth://</c> URI to add to an
/// authenticator (the ONLY time the TOTP secret is shown). Runs IN the already-running admin container, which connects as
/// backoffice_app and holds ADMIN_TOTP_KEY. On the VPS use <c>docker exec</c>, NOT <c>docker compose run</c> — the latter
/// renders the whole stack and fails on the other services' <c>${*_TAG:?}</c> guards:
/// <code>printf '&lt;password&gt;\n' | ssh varder4-deploy "docker exec -i platform-admin-1 dotnet Platform.Admin.dll --bootstrap-admin &lt;user&gt; '&lt;Name&gt;'" &gt; otpauth.txt</code>
/// The password is read from stdin (never an argument, so it is not in the process list); stdout is only the otpauth:// line.
/// </summary>
public static class AdminBootstrap
{
    public const string Argument = "--bootstrap-admin";

    public static bool IsRequested(string[] args) => args.Contains(Argument, StringComparer.Ordinal);

    public static async Task<int> RunAsync(IServiceProvider services, string[] args)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(args);

        var rest = args.Where(a => !string.Equals(a, Argument, StringComparison.Ordinal)).ToArray();
        if (rest.Length < 1)
        {
            await Console.Error.WriteLineAsync("Usage: --bootstrap-admin <username> [displayName]").ConfigureAwait(false);
            return 2;
        }

        var username = rest[0];
        var displayName = rest.Length > 1 ? rest[1] : rest[0];

        await Console.Error.WriteAsync($"Password for admin '{username}' (input is echoed; this is a one-off): ").ConfigureAwait(false);
        var password = (await Console.In.ReadLineAsync().ConfigureAwait(false))?.Trim();
        if (string.IsNullOrEmpty(password))
        {
            await Console.Error.WriteLineAsync("No password given; nothing created.").ConfigureAwait(false);
            return 2;
        }

        var auth = services.GetRequiredService<BackofficeAuth>();
        try
        {
            var uri = await auth.CreateAdminAsync(username, password, displayName, "superadmin", ip: null, CancellationToken.None).ConfigureAwait(false);
            await Console.Out.WriteLineAsync(uri).ConfigureAwait(false);
            await Console.Error.WriteLineAsync("Add the otpauth:// line above to your authenticator (shown once). Login needs its 6-digit code.").ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (ex is Npgsql.PostgresException or ArgumentException or InvalidOperationException)
        {
            await Console.Error.WriteLineAsync($"Could not create admin: {ex.Message}").ConfigureAwait(false);
            return 1;
        }
    }
}
