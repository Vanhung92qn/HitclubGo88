using System.Text.Json;
using Npgsql;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Reporting;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll bot-report</c>: a read-only P&amp;L picture of the betting bots (<c>kind = 2</c>) for
/// reconciliation and a glance — how many bots, coins issued to them (grants + refills), coins they hold now, their net
/// loss into the house, their turnover, whether the books balance, and the biggest bettors — and of the crowd (P7c,
/// <c>kind = 3</c>) apart from them: its identities and each pool's money. Prints one indented JSON object on stdout and
/// exits 0; 2 when it could not run (not a worker's container) or for arguments it refuses. Moves no money.
/// </summary>
internal static class BotReportCommand
{
    public const string Name = "bot-report";

    private const int Top = 5;
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(3);
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static async Task<int> RunAsync(string[] args)
    {
        if (args is not [Name])
        {
            await Console.Error.WriteLineAsync($"usage: {Name}");
            return 2;
        }

        try
        {
            var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
            await using var services = new ServiceCollection()
                .AddLogging()
                .AddSingleton(TimeProvider.System)
                .AddPlatformDatabase(configuration)
                .BuildServiceProvider();

            using var patience = new CancellationTokenSource(Patience);
            var dataSource = services.GetRequiredService<NpgsqlDataSource>();
            var report = await BotReportQuery.RunAsync(dataSource, Top, patience.Token).ConfigureAwait(false);
            var crowd = await BotReportQuery.CrowdAsync(dataSource, patience.Token).ConfigureAwait(false);

            Console.WriteLine(JsonSerializer.Serialize(
                new
                {
                    bots = new { total = report.BotsTotal, withLogin = report.BotsWithLogin },
                    coins = new { issuedToBots = report.IssuedToBots, heldByBots = report.HeldByBots, netBotLoss = report.NetBotLoss },
                    turnover = report.Turnover,
                    booksBalanced = report.BooksBalanced,
                    topByTurnover = report.TopByTurnover.Select(row => new
                    {
                        row.Name,
                        row.Turnover,
                        row.Held,
                        row.NetLoss,
                    }),
                    crowd = new
                    {
                        identities = crowd.Identities,
                        coins = new { issuedToPools = crowd.IssuedToPools, heldByPools = crowd.HeldByPools, netPoolLoss = crowd.NetPoolLoss },
                        turnover = crowd.Turnover,
                        pools = crowd.Pools.Select(pool => new
                        {
                            game = pool.GameId,
                            pool.Side,
                            pool.PlayerId,
                            pool.Issued,
                            pool.Held,
                            pool.NetLoss,
                            pool.Turnover,
                        }),
                    },
                },
                Indented));
            return 0;
        }
        catch (InvalidOperationException ex)
        {
            // No connection string, or a database setting out of range: not a worker's container.
            await Console.Error.WriteLineAsync($"bot-report could not run: {ex.Message}").ConfigureAwait(false);
            return 2;
        }
    }
}
