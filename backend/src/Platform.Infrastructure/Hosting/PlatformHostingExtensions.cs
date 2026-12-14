using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Platform.Core.Time;
using Platform.Infrastructure.Cluster;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Hosting;

/// <summary>Wiring shared by every host, so the hosts cannot drift apart.</summary>
public static class PlatformHostingExtensions
{
    private const string ReadyTag = "ready";

    /// <summary>Structured JSON logs with UTC timestamps.</summary>
    public static IHostApplicationBuilder AddPlatformLogging(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Logging.ClearProviders();
        builder.Logging.AddJsonConsole(options =>
        {
            options.UseUtcTimestamp = true;
            options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ ";
        });
        // "Request starting …" lines carry the full URL, query included — and the client sends its refresh token in a
        // query (GameHTTPNetwork.ts:353-354, ?command=refreshToken&refreshToken=…), the C5 live pages their agent ticket
        // (?token=…, ?access_token=…). Credentials never reach a log.
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
        // Again for the console: a rule that names a provider beats every rule that names none, so a configured
        // Logging:Console:LogLevel:Default would have let every URL through (PlatformLoggingTests). Added after the
        // configuration's rules, it is the last of its kind, and wins.
        builder.Logging.AddFilter<ConsoleLoggerProvider>("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
        return builder;
    }

    /// <summary>
    /// The client's address, as Caddy saw it. Only Caddy can reach the hosts (no published port, private network), and
    /// Caddy replaces any X-Forwarded-For a client sends, so its value is trusted from every peer.
    /// </summary>
    public static WebApplication UsePlatformForwardedHeaders(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            ForwardLimit = 1,
        };
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        app.UseForwardedHeaders(options);
        return app;
    }

    /// <summary>Logging, clock, business calendar, portal, database and health checks for a long-running host.</summary>
    public static IHostApplicationBuilder AddPlatformDefaults(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddPlatformLogging();
        builder.Services.AddSingleton(TimeProvider.System);

        // Parsed NOW: a portal's name that is no name stops the host before it opens a connection. The guard then checks the
        // database is this portal's before the host starts anything (PortalGuard, docs/cong/README.md §1).
        builder.Services.AddSingleton(Portal.From(builder.Configuration));
        builder.Services.AddSingleton<IPortalStampReader, DatabasePortalStampReader>();
        builder.Services.AddSingleton<PortalGuard>();
        builder.Services.AddHostedService(services => services.GetRequiredService<PortalGuard>());

        // What the ledger's balance publisher tells the lobbies, by the wire the portal's client speaks: a portal of no known wire stops
        // here, as its host would.
        var wire = WireDialects.From(builder.Configuration);
        builder.Services.AddSingleton(WireDialects.BalancePushOf(wire));

        // The games only some portals serve that this portal's hosts serve: the table the game host composes them from, so the admin
        // pages exactly what is served (PortalGames).
        builder.Services.AddSingleton(WireDialects.GamesOf(wire));

        // Resolved NOW, not lazily: a host without time zone data must die at startup,
        // not compute a wrong business day at the first daily reset.
        var timeZoneId = builder.Configuration["BusinessCalendar:TimeZoneId"] ?? BusinessCalendar.DefaultTimeZoneId;
        builder.Services.AddSingleton(BusinessCalendar.FromTimeZoneId(timeZoneId));

        builder.Services.AddPlatformDatabase(builder.Configuration);
        builder.Services.AddPlatformLedger();
        builder.Services.AddPlatformClusterBus();
        builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: [ReadyTag]);
        return builder;
    }

    /// <summary>
    /// <c>/health/live</c>: the process answers. <c>/health/ready</c>: it also reaches its dependencies.
    /// <c>/health/version</c>: the commit the running image was built from, so a deploy can be verified
    /// from outside instead of trusting the deploy tool's exit code.
    /// </summary>
    public static WebApplication MapPlatformHealth(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains(ReadyTag) });
        app.MapGet("/health/version", () => TypedResults.Ok(new RevisionInfo(Revision)));
        return app;
    }

    private static readonly string Revision = Environment.GetEnvironmentVariable("PLATFORM_REVISION") ?? "unknown";

    public sealed record RevisionInfo(string Revision);
}
