namespace Platform.Architecture.Tests;

/// <summary>
/// The public origin is written in three places that must agree, or the client fails silently: the api's
/// <c>Platform__PublicOrigin</c> (get-bid builds every <c>wss://host/ws/…</c> URL from it), the Caddy site address
/// (certificate and routes), and the CSP <c>connect-src</c> (the browser refuses a WebSocket host it does not list).
/// The Caddyfile takes both of its from <c>PLATFORM_SITE_HOST</c>, so each stack — production (deploy/compose.yml) and
/// staging (deploy/compose.staging.yml, an overlay of it) — sets the host twice, and the two must agree.
/// </summary>
public sealed class DeployConsistencyTests
{
    private const string OriginKey = "Platform__PublicOrigin:";
    private const string SiteHostKey = "PLATFORM_SITE_HOST:";

    [Theory]
    [InlineData("deploy/compose.yml", "varder4.online")]
    [InlineData("deploy/compose.staging.yml", "staging.platform.internal")]
    public void Each_stack_gives_its_api_and_its_caddy_the_same_public_host(string composeFile, string expectedHost)
    {
        var compose = ReadLines(composeFile);

        var origin = Assert.Single(compose, l => l.StartsWith(OriginKey, StringComparison.Ordinal))[OriginKey.Length..].Trim().Trim('"');
        var siteHost = Assert.Single(compose, l => l.StartsWith(SiteHostKey, StringComparison.Ordinal))[SiteHostKey.Length..].Trim().Trim('"');

        Assert.Equal(expectedHost, new Uri(origin, UriKind.Absolute).Authority);
        Assert.Equal(expectedHost, siteHost);
    }

    [Fact]
    public void The_caddy_site_address_and_the_csp_wss_host_both_come_from_the_site_host()
    {
        var caddyfile = ReadLines("deploy/caddy/Caddyfile");

        Assert.Contains("{$PLATFORM_SITE_HOST} {", caddyfile);
        // The admin site (admin.{$PLATFORM_SITE_HOST}) carries its own CSP with no wss connect-src; this invariant is
        // about the player site's WebSocket host, so match the one CSP that lists a wss origin.
        var csp = Assert.Single(
            caddyfile,
            l => l.StartsWith("Content-Security-Policy ", StringComparison.Ordinal)
                && l.Contains("connect-src 'self' wss://", StringComparison.Ordinal));
        Assert.Contains(" connect-src 'self' wss://{$PLATFORM_SITE_HOST};", csp, StringComparison.Ordinal);
        // No host written out in the configuration itself: the stack decides it, in one place.
        Assert.DoesNotContain(caddyfile, l => !l.StartsWith('#') && l.Contains("varder4", StringComparison.Ordinal));
    }

    [Fact]
    public void Slow_statements_are_logged_without_their_bind_parameters()
    {
        // log_min_duration_statement logs a slow statement with every bind parameter by default: a sign-up INSERT that
        // waits on a racing one would write a password hash and an IP into the PostgreSQL log (review round 3).
        var compose = ReadLines("deploy/compose.yml");

        Assert.Contains("- log_min_duration_statement=500", compose);
        Assert.Contains("- log_parameter_max_length=0", compose);
    }

    [Fact]
    public void The_worker_opens_the_seeds_Sunwin_sockets_only_when_the_VPS_says_so()
    {
        // The upstream feeds only the newest socket of a token and mutes the others while they stay open (prod, 2026-11-12):
        // ONE process holds the seed's Sunwin sockets (docs/THIET-KE-LIVE.md §4.7), so the worker's are off unless the VPS
        // .env turns them on — once the live monitor no longer opens its own. Exactly one such line, defaulting to off.
        var compose = ReadLines("deploy/compose.yml");

        var sunwin = Assert.Single(compose, l => l.StartsWith("Live__Sunwin__Enabled:", StringComparison.Ordinal));
        Assert.Equal("Live__Sunwin__Enabled: \"${LIVE_SUNWIN_ENABLED:-false}\"", sunwin);
    }

    [Fact]
    public void No_deployed_process_is_ever_allowed_fake_live_rounds()
    {
        // A fake Dealer round beside real ones would be taken for the newest (docs/THIET-KE-LIVE.md §6.5): LiveFakeFeed.Refusal lets one be
        // written only where Live:Fake:Allowed is set, and no compose file, nor the .env template, ever sets it.
        foreach (var file in new[] { "deploy/compose.yml", "deploy/.env.example" })
        {
            var lines = ReadLines(file);
            Assert.NotEmpty(lines);
            Assert.DoesNotContain(lines, l => l.Contains("Live__Fake", StringComparison.OrdinalIgnoreCase) || l.Contains("LIVE_FAKE", StringComparison.OrdinalIgnoreCase));
        }
    }

    private static List<string> ReadLines(string relativePath) =>
        [.. File.ReadAllLines(Path.Combine(RepositoryLayout.RepositoryRoot, relativePath)).Select(l => l.Trim())];
}
