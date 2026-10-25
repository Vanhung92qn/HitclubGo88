using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>The real API (Program.cs) on an in-memory server, connected to a fresh database as the runtime role.</summary>
internal sealed class ApiOverDatabase(TestDatabase db, CapturedLogs? logs) : WebApplicationFactory<Program>
{
    public TestDatabase Db { get; } = db;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
        builder.UseSetting("Platform:PublicOrigin", "https://lab.example");
        builder.UseSetting("Identity:SignupGrant", "10000000");
        if (logs is not null)
        {
            // Added after Program.cs configured logging, so its filters apply to this provider too — at every level.
            builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs));
            builder.ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Trace));
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await Db.DisposeAsync();
    }
}
