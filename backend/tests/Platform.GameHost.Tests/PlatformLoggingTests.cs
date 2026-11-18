using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Hosting;

namespace Platform.GameHost.Tests;

/// <summary>
/// No credential reaches a log. A request's "Request starting …" line carries its whole URL, and two clients put a token in
/// one: the lobby its refresh token (GameHTTPNetwork.ts:353-354), the Sicbo socket its access token — renewed while its login
/// lives (?token=…&amp;ssid=…, game-network.ts:1213-1216). AddPlatformLogging keeps that category at Warning; lowering it
/// would write every token (production, 2026-10-13: no such line in 24 h of logs).
/// </summary>
public sealed class PlatformLoggingTests
{
    [Fact]
    public void A_requests_url_never_reaches_the_log()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.AddPlatformLogging();
        using var host = builder.Build();

        var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Microsoft.AspNetCore.Hosting.Diagnostics");

        Assert.False(logger.IsEnabled(LogLevel.Information));
        Assert.True(logger.IsEnabled(LogLevel.Warning));
    }

    /// <summary>
    /// And no configuration lowers it (the lead's review of C3b, 2026-11-12: the C5 live pages' agent ticket rides in their socket URLs'
    /// queries too, ?token=… and ?access_token=…): not the category's own level, not its parents', and not the Console provider's — a
    /// rule that names a provider beats every rule that names none, so a common <c>Logging:Console:LogLevel:Default</c> would otherwise
    /// let every request's URL through.
    /// </summary>
    /// <param name="key">The level set to Trace.</param>
    /// <param name="witness">A category the key lowers that carries no credential: proof the configuration was read (none for the category itself).</param>
    [Theory]
    [InlineData("Logging:LogLevel:Default", "Platform")]
    [InlineData("Logging:LogLevel:Microsoft.AspNetCore", "Microsoft.AspNetCore.Routing")]
    [InlineData("Logging:LogLevel:Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Hosting.Lifetime")]
    [InlineData("Logging:LogLevel:Microsoft.AspNetCore.Hosting.Diagnostics", null)]
    [InlineData("Logging:Console:LogLevel:Default", "Platform")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Hosting.Lifetime")]
    [InlineData("Logging:Console:LogLevel:Microsoft.AspNetCore.Hosting.Diagnostics", null)]
    public void No_configuration_lets_a_requests_url_reach_the_log(string key, string? witness)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [key] = "Trace" });
        builder.AddPlatformLogging();
        using var host = builder.Build();

        var factory = host.Services.GetRequiredService<ILoggerFactory>();

        Assert.False(factory.CreateLogger("Microsoft.AspNetCore.Hosting.Diagnostics").IsEnabled(LogLevel.Information));
        Assert.True(witness is null || factory.CreateLogger(witness).IsEnabled(LogLevel.Trace), $"{key} was not read: {witness} is not at Trace");
    }
}
