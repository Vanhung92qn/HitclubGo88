using System.Text.Json;
using Npgsql;

namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>
/// How many shared buffers a statement touches when it runs: <c>EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)</c> of the very SQL a store sends,
/// with its parameters. A planner's bad choice shows in buffers long before it shows in time on a small test database
/// (docs/THIET-KE-VONG-DOI-DU-LIEU.md §8: the look at the Blackjack rooms read 1.19 million buffers a time on production).
/// </summary>
internal static class PlanBuffers
{
    /// <summary>The statement's shared buffers, hit or read, over its whole plan (planning not counted).</summary>
    public static async Task<long> OfAsync(NpgsqlDataSource source, string sql, IReadOnlyList<NpgsqlParameter> parameters, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(parameters);
        await using var command = source.CreateCommand("EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) " + sql);
        foreach (var parameter in parameters)
        {
            command.Parameters.Add(parameter);
        }

        var json = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken), System.Globalization.CultureInfo.InvariantCulture)
                   ?? throw new InvalidOperationException("EXPLAIN returned no plan.");
        using var document = JsonDocument.Parse(json);
        var plan = document.RootElement[0].GetProperty("Plan");
        return plan.GetProperty("Shared Hit Blocks").GetInt64() + plan.GetProperty("Shared Read Blocks").GetInt64();
    }
}
