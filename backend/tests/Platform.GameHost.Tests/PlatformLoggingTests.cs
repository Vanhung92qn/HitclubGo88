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
}
