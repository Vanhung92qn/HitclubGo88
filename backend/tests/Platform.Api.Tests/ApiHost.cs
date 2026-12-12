using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Platform.Api.ClientConfig;
using Platform.Infrastructure.Hosting;

namespace Platform.Api.Tests;

/// <summary>
/// The real API (Program.cs) on an in-memory server. The public boot routes never touch PostgreSQL, so the connection
/// string only has to exist (the pool is created lazily); nothing here may call /health/ready.
/// </summary>
internal static class ApiHost
{
    /// <summary>A reserved test domain (RFC 2606): no request can ever leave for it.</summary>
    public const string Origin = "https://lab.example";

    /// <param name="tableSlot">The value of <c>Tables:Slot</c> (<see cref="TableServers.SlotKey"/>); null leaves it unset.</param>
    /// <param name="tableServers">The value of <c>Tables:Servers</c> (<see cref="TableServers.ServersKey"/>); null leaves it unset.</param>
    /// <param name="portal">The portal the API runs for (<see cref="Portal.ConfigurationKey"/>), its database stamped the same; the original's when null.</param>
    public static WebApplicationFactory<Program> Create(
        string? publicOrigin = Origin, string? tableSlot = null, string? tableServers = null, string? portal = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseSetting("ConnectionStrings:Platform", "Host=unused.invalid;Database=unused;Username=unused");
            web.UseSetting("Identity:SignupGrant", "10000000");
            if (portal is not null)
            {
                web.UseSetting(Portal.ConfigurationKey, portal);
            }

            web.ConfigureServices(services => services.AddSingleton<IPortalStampReader>(
                portal is null ? new OriginalPortalStamp() : new NamedPortalStamp(portal)));
            if (publicOrigin is not null)
            {
                web.UseSetting(PublicOrigin.ConfigurationKey, publicOrigin);
            }

            if (tableSlot is not null)
            {
                web.UseSetting(TableServers.SlotKey, tableSlot);
            }

            if (tableServers is not null)
            {
                web.UseSetting(TableServers.ServersKey, tableServers);
            }
        });
}
