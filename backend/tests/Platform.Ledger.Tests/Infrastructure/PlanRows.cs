using System.Text.Json;
using Npgsql;

namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>
/// How many rows of one table a statement reads when it runs: <c>EXPLAIN (ANALYZE, FORMAT JSON)</c> of the very SQL a store
/// sends, with its parameters. Buffers alone cannot tell a probe a row from one pass over a small table; the rows a scan read
/// can (docs/THIET-KE-VONG-DOI-DU-LIEU.md §12, step 8c).
/// </summary>
internal static class PlanRows
{
    /// <summary>
    /// The rows the plan's scans of <paramref name="relation"/> read: the rows each gave and the rows it filtered away, times its
    /// loops (EXPLAIN shows both per loop).
    /// </summary>
    public static async Task<double> ReadOfAsync(
        NpgsqlDataSource source, string sql, IReadOnlyList<NpgsqlParameter> parameters, string relation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(parameters);
        await using var command = source.CreateCommand("EXPLAIN (ANALYZE, FORMAT JSON) " + sql);
        foreach (var parameter in parameters)
        {
            command.Parameters.Add(parameter);
        }

        var json = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken), System.Globalization.CultureInfo.InvariantCulture)
                   ?? throw new InvalidOperationException("EXPLAIN returned no plan.");
        using var document = JsonDocument.Parse(json);
        return Read(document.RootElement[0].GetProperty("Plan"), relation);
    }

    private static double Read(JsonElement node, string relation)
    {
        var rows = 0.0;
        if (node.TryGetProperty("Relation Name", out var name) && name.GetString() == relation)
        {
            rows += (node.GetProperty("Actual Rows").GetDouble() + Removed(node, "Rows Removed by Filter") + Removed(node, "Rows Removed by Index Recheck"))
                    * node.GetProperty("Actual Loops").GetDouble();
        }

        if (node.TryGetProperty("Plans", out var children))
        {
            foreach (var child in children.EnumerateArray())
            {
                rows += Read(child, relation);
            }
        }

        return rows;
    }

    private static double Removed(JsonElement node, string key) => node.TryGetProperty(key, out var removed) ? removed.GetDouble() : 0;
}
