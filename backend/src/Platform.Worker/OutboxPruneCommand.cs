using System.Globalization;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll outbox-prune [hours]</c>: the delivered outbox messages older than the retention —
/// <c>OutboxPrune:Retention</c> (24 h), or <c>hours</c> (one at the least) — deleted now, in the worker's batches, as its
/// timer does every hour (<see cref="OutboxPruneService"/>); a person runs it once, from docs/VAN-HANH.md. Never a message
/// not yet delivered: the database's own function refuses it (V015). Prints how many it deleted; exits 0, 1 when the
/// database failed, 2 on a wrong argument.
/// </summary>
internal static class OutboxPruneCommand
{
    public const string Name = "outbox-prune";

    /// <summary>The batches of a first prune of a large table: minutes at most.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(30);

    public static async Task<int> RunAsync(string[] args)
    {
        TimeSpan? retention = null;
        if (args is [Name, var hours])
        {
            if (!int.TryParse(hours, NumberStyles.None, CultureInfo.InvariantCulture, out var whole) || whole < 1)
            {
                await Console.Error.WriteLineAsync($"usage: {Name} [hours: a whole number, one at the least]");
                return 2;
            }

            retention = TimeSpan.FromHours(whole);
        }
        else if (args is not [Name])
        {
            await Console.Error.WriteLineAsync($"usage: {Name} [hours]");
            return 2;
        }

        try
        {
            var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
            var options = new OutboxPruneOptions();
            configuration.GetSection(OutboxPruneOptions.SectionName).Bind(options);
            options.Retention = retention ?? options.Retention;
            options.Validate();
            await using var services = new ServiceCollection()
                .AddLogging()
                .AddPlatformDatabase(configuration)
                .AddSingleton<OutboxPruner>()
                .BuildServiceProvider();
            using var patience = new CancellationTokenSource(Patience);
            var deleted = await services.GetRequiredService<OutboxPruner>().PruneAsync(options.Retention, options.BatchSize, patience.Token);
            Console.WriteLine($"{Name}: deleted {deleted} delivered outbox message(s) older than {options.Retention}");
            return 0;
        }
        catch (InvalidOperationException ex)
        {
            // No connection string, or a setting out of range: not a worker's container.
            await Console.Error.WriteLineAsync($"{Name}: could not run: {ex.Message}");
            return 2;
        }
        catch (Exception ex) when (ex is Npgsql.NpgsqlException or OperationCanceledException)
        {
            await Console.Error.WriteLineAsync($"{Name}: the database did not prune: {ex.Message}");
            return 1;
        }
    }
}
