using Platform.Core.Time;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Retention;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll data-retention --by &lt;name&gt; [--dry-run]</c>: one data retention pass
/// (<see cref="RetentionCommand"/>, docs/THIET-KE-VONG-DOI-DU-LIEU.md §6.1) with the worker's own configuration and database role, run
/// once in its container (docker exec) by a person. Prints one JSON line on stdout — no log line, no credential — and exits 0 done (or
/// counted), 1 a table failed and stopped the pass, 3 another pass runs (nothing done), 4 could not run.
/// </summary>
internal static class DataRetentionCommand
{
    // Written out, as every command's Name is (tools/test_worker_commands.py reads it from here): the same word as RetentionCommand.Name,
    // which words the pass's own messages.
    public const string Name = "data-retention";

    /// <summary>A first pass on a table never pruned deletes weeks at once, a batch at a time: minutes, not hours.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromHours(2);

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
            var timeZoneId = configuration["BusinessCalendar:TimeZoneId"] ?? BusinessCalendar.DefaultTimeZoneId;
            // No logging provider: stdout carries the answer alone. Nothing here runs the hosted services registered beside.
            await using var services = new ServiceCollection()
                .AddLogging()
                .AddSingleton(TimeProvider.System)
                .AddSingleton(BusinessCalendar.FromTimeZoneId(timeZoneId))
                .AddPlatformDatabase(configuration)
                .AddDataRetention(configuration)
                .BuildServiceProvider();
            using var patience = new CancellationTokenSource(Patience);
            return await RetentionCommand.RunAsync(
                services.GetRequiredService<DataRetention>(), args[1..], Console.Out, Console.Error, patience.Token);
        }
        catch (InvalidOperationException ex)
        {
            // No connection string, no time zone data, a setting out of range: not a worker's container.
            await Console.Error.WriteLineAsync($"{Name} could not run: {ex.Message}");
            return RetentionCommand.CouldNotRun;
        }
    }
}
