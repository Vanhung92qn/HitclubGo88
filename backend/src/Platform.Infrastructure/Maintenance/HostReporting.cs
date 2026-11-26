using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Maintenance;

/// <summary>
/// The worker's <c>host-report</c> (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 14): reads ONE JSON object — what
/// deploy/scripts/maintenance.sh saw on the host — from its stdin, writes it to report.host_check (<see cref="HostCheckStore"/>), and says
/// in ONE JSON line what was written and what it warns of (<see cref="MaintenanceVerdict.OfHost"/>). An alert is words, not an exit code:
/// the page "Bảo trì" is where it is seen. Exits <see cref="Recorded"/> or <see cref="CouldNotRun"/>.
/// </summary>
public static class HostReporting
{
    public const string Name = "host-report";

    /// <summary>The report is written: its one line says the row.</summary>
    public const int Recorded = 0;

    /// <summary>Arguments it takes none of, nothing (or not a report) on stdin, a row the database refused — nothing written — or an answer
    /// that never came, which leaves whether it was written not known (said so).</summary>
    public const int CouldNotRun = 4;

    public const string Usage = $"usage: {Name}   (no arguments: one JSON object on stdin, as deploy/scripts/maintenance.sh writes it — docker exec -i)";

    private static readonly JsonSerializerOptions Compact = new() { WriteIndented = false };

    public static async Task<int> RunAsync(
        HostCheckStore store, string[] arguments, TextReader input, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        if (arguments.Length != 0)
        {
            await errors.WriteLineAsync(Usage).ConfigureAwait(false);
            return CouldNotRun;
        }

        var buffer = new char[HostReports.MostCharacters + 1];
        var read = await input.ReadBlockAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (read > HostReports.MostCharacters)
        {
            await errors.WriteLineAsync($"{Name}: refused, nothing written: more than {HostReports.MostCharacters} characters on stdin, not a night's report")
                .ConfigureAwait(false);
            return CouldNotRun;
        }

        if (HostReports.Read(new string(buffer, 0, read), out var refusal) is not { } report)
        {
            await errors.WriteLineAsync($"{Name}: refused, nothing written: {refusal}").ConfigureAwait(false);
            return CouldNotRun;
        }

        HostCheck check;
        try
        {
            check = await store.RecordAsync(report, cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex)
        {
            // The statement itself was refused: autocommit, nothing of it stays.
            await errors.WriteLineAsync($"{Name}: refused by the database, nothing written: {DatabaseErrors.Describe(ex)}").ConfigureAwait(false);
            return CouldNotRun;
        }
        catch (Exception ex)
        {
            // No answer: the INSERT may have been sent and committed before the connection, the time or the cancellation ran out. Said as
            // not known (CLAUDE.md §3.2, rule 10); the next night writes its own row, whatever became of this one.
            await errors.WriteLineAsync($"{Name}: could not tell whether the report was written: {DatabaseErrors.Describe(ex)}").ConfigureAwait(false);
            return CouldNotRun;
        }

        await output.WriteLineAsync(LineOf(check, report, MaintenanceVerdict.OfHost(report.Disk, report.Docker, report.ContainersListed)).ToJsonString(Compact))
            .ConfigureAwait(false);
        return Recorded;
    }

    private static JsonObject LineOf(HostCheck check, HostReport report, IReadOnlyList<MaintenanceAlert> alerts)
    {
        var alertNodes = new JsonArray();
        foreach (var alert in alerts)
        {
            alertNodes.Add(new JsonObject
            {
                ["level"] = alert.Level == AlertLevel.Urgent ? "urgent" : "warning",
                ["kind"] = alert.Kind,
                ["percent"] = alert.Percent is { } percent ? Math.Round(percent, 1) : null,
                ["words"] = alert.Words,
            });
        }

        return new JsonObject
        {
            ["command"] = Name,
            ["id"] = check.Id,
            ["checked_at"] = check.CheckedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            ["db_bytes"] = check.DbBytes,
            ["dry_run"] = report.DryRun,
            ["removed"] = new JsonArray([.. report.Removed.Select(name => (JsonNode?)JsonValue.Create(name))]),
            ["unmeasured"] = new JsonArray([.. report.Unmeasured.Select(group => (JsonNode?)JsonValue.Create(group))]),
            ["alerts"] = alertNodes,
        };
    }
}
