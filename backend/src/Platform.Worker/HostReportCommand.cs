using Npgsql;
using Platform.Infrastructure.Maintenance;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll host-report</c>, ONE JSON object on stdin: what the VPS's nightly maintenance saw
/// (<see cref="HostReporting"/>, docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 14) written to report.host_check with the worker's own
/// configuration and database role — run in its container by deploy/scripts/maintenance.sh (docker exec -i), which never reaches the
/// database itself. Prints one JSON line on stdout — no log line, no credential — and exits 0 once the report is written, 4 when it is not
/// (no report on stdin, one it refuses, a statement the database refuses) or when no answer came, which leaves whether it was written not
/// known (said so on stderr).
/// </summary>
internal static class HostReportCommand
{
    public const string Name = "host-report";

    /// <summary>A night's report is one INSERT: a minute is room enough, even for a database slow to answer.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
            // No logging provider: stdout carries the answer alone.
            await using var services = new ServiceCollection()
                .AddLogging()
                .AddPlatformDatabase(configuration)
                .BuildServiceProvider();
            using var patience = new CancellationTokenSource(Patience);
            return await HostReporting.RunAsync(
                new HostCheckStore(services.GetRequiredService<NpgsqlDataSource>()), args[1..], Console.In, Console.Out, Console.Error, patience.Token);
        }
        catch (InvalidOperationException ex)
        {
            // No connection string: not a worker's container.
            await Console.Error.WriteLineAsync($"{Name} could not run: {ex.Message}");
            return HostReporting.CouldNotRun;
        }
    }
}
