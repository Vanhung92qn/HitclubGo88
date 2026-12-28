using System.Globalization;
using System.Text.Json;
using Npgsql;
using Platform.Infrastructure.Reconciliation;

namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>
/// A statement's plan as it ran, under the settings a run of the reconciliation plans with: <c>EXPLAIN (ANALYZE, BUFFERS, FORMAT
/// JSON)</c> in a transaction that sets them first (SET LOCAL, as the reconciler does) and is rolled back. What the plan tests of the
/// reconciliation read from it: buffers, the rows each table's scans read, how often a node ran, which index read which table
/// (docs/THIET-KE-VONG-DOI-DU-LIEU.md §13).
/// </summary>
internal sealed class ExplainedPlan
{
    /// <summary>
    /// The reconciler's own (<see cref="LedgerReconciler.WorkMem"/>, <see cref="LedgerReconciler.Jit"/>,
    /// <see cref="LedgerReconciler.ParallelWorkers"/>), then production's planner costs
    /// as deploy/compose.yml gives its postgres (<c>random_page_cost=1.1</c>; <c>effective_cache_size=4GB</c>) — the test cluster keeps
    /// PostgreSQL's defaults (4; 4GB), and a plan is chosen by them. Set here, for this transaction alone: the cluster is everybody's.
    /// </summary>
    public static readonly string ReconcilerSettings = string.Create(
        CultureInfo.InvariantCulture,
        $"SET LOCAL work_mem = '{LedgerReconciler.WorkMem}'; SET LOCAL jit = {LedgerReconciler.Jit}; SET LOCAL max_parallel_workers_per_gather = {LedgerReconciler.ParallelWorkers}; SET LOCAL random_page_cost = 1.1; SET LOCAL effective_cache_size = '4GB'");

    private readonly List<Node> _nodes;

    private ExplainedPlan(long buffers, List<Node> nodes)
    {
        Buffers = buffers;
        _nodes = nodes;
    }

    /// <summary>The statement's shared buffers, hit or read, over its whole plan (planning not counted).</summary>
    public long Buffers { get; }

    /// <summary>The statement run under <see cref="ReconcilerSettings"/>, its parameters bound: its plan, rows and buffers as it ran.</summary>
    public static async Task<ExplainedPlan> OfAsync(
        NpgsqlDataSource source, string sql, IReadOnlyList<NpgsqlParameter> parameters, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(parameters);
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var settings = new NpgsqlCommand(ReconcilerSettings, connection, transaction))
        {
            await settings.ExecuteNonQueryAsync(cancellationToken);
        }

        string json;
        await using (var command = new NpgsqlCommand("EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) " + sql, connection, transaction))
        {
            foreach (var parameter in parameters)
            {
                command.Parameters.Add(parameter.Clone());
            }

            json = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture)
                   ?? throw new InvalidOperationException("EXPLAIN returned no plan.");
        }

        await transaction.RollbackAsync(cancellationToken);
        using var document = JsonDocument.Parse(json);
        var plan = document.RootElement[0].GetProperty("Plan");
        var nodes = new List<Node>();
        Walk(plan, nodes);
        return new ExplainedPlan(plan.GetProperty("Shared Hit Blocks").GetInt64() + plan.GetProperty("Shared Read Blocks").GetInt64(), nodes);
    }

    /// <summary>The rows the plan's scans of <paramref name="relation"/> read: the rows each gave and the rows it filtered away, times its loops.</summary>
    public double RowsRead(string relation) =>
        _nodes.Where(node => node.Relation == relation).Sum(node => (node.Rows + node.Removed) * node.Loops);

    /// <summary>How many times the scans of <paramref name="relation"/> by <paramref name="index"/> ran, all together (0: none did).</summary>
    public double ScansBy(string relation, string index) =>
        _nodes.Where(node => node.Relation == relation && node.Index == index).Sum(node => node.Loops);

    /// <summary>The most times any node of these types ran (0: there is none).</summary>
    public double MostLoops(params string[] nodeTypes) =>
        _nodes.Where(node => nodeTypes.Contains(node.Type, StringComparer.Ordinal)).Select(node => node.Loops).DefaultIfEmpty(0).Max();

    /// <summary>Every scan of a table, as "relation by index" or "relation by node type": what a failing assertion says it saw.</summary>
    public string Scans => string.Join(", ", _nodes.Where(node => node.Relation is not null).Select(node => $"{node.Relation} by {node.Index ?? node.Type}").Distinct());

    private static void Walk(JsonElement element, List<Node> nodes)
    {
        nodes.Add(new Node(
            element.GetProperty("Node Type").GetString()!,
            element.TryGetProperty("Relation Name", out var relation) ? relation.GetString() : null,
            element.TryGetProperty("Index Name", out var index) ? index.GetString() : null,
            element.GetProperty("Actual Rows").GetDouble(),
            Number(element, "Rows Removed by Filter") + Number(element, "Rows Removed by Index Recheck"),
            element.GetProperty("Actual Loops").GetDouble()));
        if (element.TryGetProperty("Plans", out var children))
        {
            foreach (var child in children.EnumerateArray())
            {
                Walk(child, nodes);
            }
        }
    }

    private static double Number(JsonElement element, string key) => element.TryGetProperty(key, out var value) ? value.GetDouble() : 0;

    private sealed record Node(string Type, string? Relation, string? Index, double Rows, double Removed, double Loops);
}
