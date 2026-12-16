using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// What one run reads, held to what it read on main 8372e1f0, before the checks became sets a block hands in (the restructure's step B2),
/// and since then to the two checks of the sets' claims (ReferenceKindHasItsChecks, AccountKindHasItsChecks), the one change on purpose:
/// the checks in the order they began, every statement Npgsql sent in the order it sent them, and every check's name with what it is
/// about — the books, or the running of the games (<see cref="ReconciliationChecks.IsOperational"/>, which decides whether a compaction
/// may run). The snapshot (<see cref="ReconciliationSnapshot.Text"/>) was written by this test from the reconciler as it was: a set left
/// out, two sets or two steps swapped, a statement changed by a character, or a check moved between the books and the running of the
/// games turns it red. A change on purpose (a new check) rewrites it in the same commit: run with RECONCILIATION_SNAPSHOT_WRITE=1.
/// </summary>
public sealed partial class ReconciliationSnapshotTests(PostgresFixture fixture)
{
    private const string WriteVariable = "RECONCILIATION_SNAPSHOT_WRITE";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_run_reads_what_it_read_before_its_checks_became_sets()
    {
        var taken = await TakeAsync();

        if (Environment.GetEnvironmentVariable(WriteVariable) == "1")
        {
            await File.WriteAllTextAsync(SnapshotSourcePath(), SnapshotSource(taken), new UTF8Encoding(false), Ct);
            Assert.Fail($"The snapshot was written ({taken.Split('\n').Length} lines): run again without {WriteVariable}.");
        }

        var expected = ReconciliationSnapshot.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var actual = taken.Split('\n');
        // A snapshot that holds nothing proves nothing: it names the first and the last statement of a run, and its sections.
        Assert.True(expected.Length > 500, $"the snapshot holds {expected.Length} lines");
        Assert.Equal(3, expected.Count(line => line.StartsWith("## ", StringComparison.Ordinal)));
        Assert.Contains("6c20e5345ee8 SET TRANSACTION READ ONLY", expected);
        Assert.Contains("OutboxLagWithinThreshold", expected);
        var at = Enumerable.Range(0, Math.Min(expected.Length, actual.Length)).FirstOrDefault(i => expected[i] != actual[i], -1);
        if (at >= 0 || expected.Length != actual.Length)
        {
            at = at >= 0 ? at : Math.Min(expected.Length, actual.Length);
            Assert.Fail(
                $"A run no longer reads what its snapshot holds (main 8372e1f0, and the claims' two checks): line {at + 1} of {expected.Length} (now {actual.Length}).\n"
                + $"snapshot: {Line(expected, at)}\n"
                + $"now:      {Line(actual, at)}\n"
                + $"around it now:\n{string.Join('\n', actual.Skip(Math.Max(0, at - 3)).Take(8))}");
        }
    }

    /// <summary>One run on a new database: its timing lines, the statements its trace sent, and the checks' names.</summary>
    private async Task<string> TakeAsync()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var log = new RecordingLogger<LedgerReconciler>();
        var reconciler = new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions()), log);

        // The statements of this test's run alone: other tests run beside it, each in a trace of its own (or none).
        using var source = new ActivitySource(typeof(ReconciliationSnapshotTests).FullName!);
        var statements = new ConcurrentQueue<string>();
        var trace = default(ActivityTraceId);
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "Npgsql" || ReferenceEquals(s, source),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                // A statement carries its text; a physical connection's opening ("CONNECT <database>", whenever the pool opens one)
                // carries none, and is not the run's.
                if (activity.Source.Name == "Npgsql" && activity.TraceId == trace
                    && (activity.GetTagItem("db.query.text") ?? activity.GetTagItem("db.statement")) is string text)
                {
                    statements.Enqueue(text);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        using (var run = source.StartActivity("reconciliation") ?? throw new InvalidOperationException("the test's own activity was not started"))
        {
            trace = run.TraceId;
            await reconciler.RunAsync(Ct);
        }

        var checks = log.Records.Select(r => CheckLine().Match(r.Message)).Where(m => m.Success).Select(m => m.Groups["check"].Value).ToList();
        Assert.True(checks.Count > 180, $"the run timed {checks.Count} checks");
        Assert.True(statements.Count > 200, $"the run's trace holds {statements.Count} statements");

        var text = new StringBuilder();
        text.Append("## checks: the run's timing lines, in the order the checks began\n");
        foreach (var check in checks)
        {
            text.Append(check).Append('\n');
        }

        text.Append("## statements: what Npgsql sent, in order: SHA-256 of the text (12 hex), its first line\n");
        foreach (var statement in statements)
        {
            text.Append(Hash(statement)).Append(' ').Append(FirstLine(statement)).Append('\n');
        }

        text.Append("## names: every check, and whether it is about the running of the games (operational) or the books\n");
        // In ordinal order: the culture's would read differently on a host whose culture differs (or under invariant globalization).
        foreach (var (name, operational) in Names(reconciler).OrderBy(check => check.Name, StringComparer.Ordinal))
        {
            text.Append(name).Append(operational ? " operational" : " books").Append('\n');
        }

        return text.ToString().TrimEnd('\n');
    }

    /// <summary>Every check a run makes, with what it is about.</summary>
    private static IEnumerable<(string Name, bool Operational)> Names(LedgerReconciler reconciler) =>
        reconciler.Checks.Select(check => (check.ToString(), ReconciliationChecks.IsOperational(check)));

    private static string Hash(string statement) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(statement)))[..12];

    private static string FirstLine(string statement)
    {
        var line = statement.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return line.Length > 90 ? line[..90] : line;
    }

    private static string Line(string[] lines, int at) => at < lines.Length ? lines[at] : "(none)";

    private static string SnapshotSource(string taken) => string.Create(
        CultureInfo.InvariantCulture,
        $$"""""
        namespace Platform.Ledger.Tests.Reconciliation;

        /// <summary>
        /// What one reconciliation run read on a new database (<see cref="ReconciliationSnapshotTests"/>): written by that test, not by hand.
        /// </summary>
        internal static class ReconciliationSnapshot
        {
            public const string Text = """"
        {{taken}}
        """";
        }

        """"");

    private static string SnapshotSourcePath([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here) ?? throw new InvalidOperationException("no folder"), "ReconciliationSnapshot.cs");

    [GeneratedRegex(@"^Reconciliation timing: (?<check>\S+) took (?<ms>\d+) ms, (?<rows>\d+) rows$")]
    private static partial Regex CheckLine();
}
