using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Retention;

/// <summary>
/// The worker's <c>data-retention --by &lt;name&gt; [--dry-run]</c> (docs/THIET-KE-VONG-DOI-DU-LIEU.md §6.1): one
/// <see cref="DataRetention"/> pass, its outcome in ONE JSON line on the output, what a person must read on the error stream. Exit codes
/// a script branches on: <see cref="Done"/>, <see cref="Failed"/>, <see cref="Busy"/>, <see cref="CouldNotRun"/>.
/// </summary>
public static class RetentionCommand
{
    public const string Name = "data-retention";

    /// <summary>Every table done (or, a dry run, counted).</summary>
    public const int Done = 0;

    /// <summary>A table (or more) failed — the others were done: what went stays gone; run it again to go on.</summary>
    public const int Failed = 1;

    /// <summary>Another pass runs: nothing was done.</summary>
    public const int Busy = 3;

    /// <summary>Arguments it refuses, or the database could not be asked to the end: batches committed before stay, whole.</summary>
    public const int CouldNotRun = 4;

    public const string Usage = $"usage: {Name} --by <name> [--dry-run]   (who asks: 1 to 100 characters, kept with the pass)";

    private static readonly JsonSerializerOptions Compact = new() { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async Task<int> RunAsync(DataRetention retention, string[] arguments, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(retention);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        if (!TryRead(arguments, out var by, out var dryRun))
        {
            await errors.WriteLineAsync(Usage).ConfigureAwait(false);
            return CouldNotRun;
        }

        RetentionSummary summary;
        try
        {
            summary = await retention.RunAsync(by, dryRun, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await errors.WriteLineAsync(
                $"{Name} could not run to its end: {DatabaseErrors.Describe(ex)}. Batches committed before it stay, whole; run it again to go on.")
                .ConfigureAwait(false);
            return CouldNotRun;
        }

        await output.WriteLineAsync(LineOf(summary, by).ToJsonString(Compact)).ConfigureAwait(false);
        switch (summary.Verdict)
        {
            case RetentionVerdict.Busy:
                await errors.WriteLineAsync($"{Name}: another pass is running; nothing was done").ConfigureAwait(false);
                return Busy;
            case RetentionVerdict.Failed:
                foreach (var failed in summary.Families.Where(f => f.Failed is not null))
                {
                    await errors.WriteLineAsync(
                        $"{Name}: {failed.Family} failed ({failed.Failed}) after {failed.Rows} rows; the other tables were done").ConfigureAwait(false);
                }

                return Failed;
            default:
                return Done;
        }
    }

    private static bool TryRead(string[] arguments, out string by, out bool dryRun)
    {
        by = string.Empty;
        dryRun = false;
        for (var i = 0; i < arguments.Length; i++)
        {
            switch (arguments[i])
            {
                case "--by" when i + 1 < arguments.Length:
                    by = arguments[++i].Trim();
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                default:
                    return false;
            }
        }

        return by.Length is >= 1 and <= 100;
    }

    private static JsonObject LineOf(RetentionSummary summary, string by)
    {
        var families = new JsonArray();
        foreach (var family in summary.Families)
        {
            families.Add(new JsonObject
            {
                ["family"] = family.Family,
                ["cutoff"] = family.Cutoff.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                ["rows"] = family.Rows,
                ["batches"] = family.Batches,
                ["failed"] = family.Failed,
            });
        }

        return new JsonObject
        {
            ["command"] = Name,
            ["by"] = by,
            ["dryRun"] = summary.DryRun,
            ["outcome"] = summary.Verdict switch
            {
                RetentionVerdict.Done => "done",
                RetentionVerdict.Busy => "busy",
                _ => "failed",
            },
            ["families"] = families,
            ["elapsedMs"] = (long)summary.Elapsed.TotalMilliseconds,
        };
    }
}
