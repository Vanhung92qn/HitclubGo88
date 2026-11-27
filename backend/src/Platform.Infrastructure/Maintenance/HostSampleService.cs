using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Platform.Infrastructure.Maintenance;

/// <summary>Configuration section <c>HostSample</c> (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15).</summary>
public sealed class HostSampleOptions
{
    public const string SectionName = "HostSample";

    /// <summary>Where deploy/scripts/host-sample.py leaves its files: the directory deploy/compose.yml mounts read-only into the worker. One
    /// that does not exist — a workstation, a test host, a stack without the mount — is said once and left alone.</summary>
    public string Directory { get; set; } = "/host-sample";

    /// <summary>How often the directory is read: the script writes a file a minute.</summary>
    public TimeSpan PollEvery { get; set; } = TimeSpan.FromSeconds(15);

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Directory))
        {
            throw new InvalidOperationException($"{SectionName}:{nameof(Directory)} is a directory.");
        }

        if (PollEvery < TimeSpan.FromSeconds(1) || PollEvery > TimeSpan.FromMinutes(5))
        {
            throw new InvalidOperationException($"{SectionName}:{nameof(PollEvery)} must be between a second and five minutes (was {PollEvery}).");
        }
    }
}

/// <summary>What one pass over the directory did: samples written, ones already there, ones refused (never to be tried again), and whether
/// the pass stopped on the database (the rest tried again on the next one).</summary>
public sealed record HostSamplePass(int Written, int AlreadyThere, int Refused, bool Stopped);

/// <summary>
/// The worker's reader of the machine's samples (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15): every <see cref="HostSampleOptions.PollEvery"/>, the
/// sample files of <see cref="HostSampleOptions.Directory"/> it has not dealt with yet, oldest first, each read strictly
/// (<see cref="HostSamples.Read"/>) and written through <see cref="HostSampleStore"/>.
/// <list type="bullet">
/// <item>A file that is not a sample — its content refused, or its name and its instant apart — is skipped, said once, never written: no 0
///   stands for what could not be read.</item>
/// <item>A sample the database refuses (out of the last seven days, a CHECK) is the same: said once, never tried again.</item>
/// <item>A database that does not answer stops the pass: those files are tried again on the next one — the instant is the key, so a sample
///   written before an answer was lost is not written twice.</item>
/// <item>The files the script has dropped (older than an hour) are forgotten here too: what it keeps of them is bounded by the directory.</item>
/// </list>
/// No transaction of money is touched: a statement of its own a sample.
/// </summary>
public sealed partial class HostSampleService(
    HostSampleStore store,
    IOptions<HostSampleOptions> options,
    TimeProvider timeProvider,
    ILogger<HostSampleService> logger) : BackgroundService
{
    // The files dealt with — written, there already, or refused — by their names: not read again while the script keeps them.
    private readonly HashSet<string> _done = new(StringComparer.Ordinal);

    // The files that could not be read (not refused: tried again every pass), said once each.
    private readonly HashSet<string> _unreadable = new(StringComparer.Ordinal);
    private bool _saidMissing;
    private bool _saidUnlisted;
    private bool _saidNotWritten;

    public async Task<HostSamplePass> PassAsync(CancellationToken cancellationToken)
    {
        var directory = options.Value.Directory;
        if (!Directory.Exists(directory))
        {
            if (!_saidMissing)
            {
                Log.Missing(logger, directory);
                _saidMissing = true;
            }

            return new HostSamplePass(0, 0, 0, Stopped: false);
        }

        _saidMissing = false;
        List<string> names;
        try
        {
            names = [.. Directory.EnumerateFiles(directory)
                .Select(Path.GetFileName)
                .OfType<string>()
                .Where(name => HostSamples.InstantOf(name) is not null)
                .Order(StringComparer.Ordinal)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!_saidUnlisted)
            {
                Log.Unlisted(logger, directory, ex);
                _saidUnlisted = true;
            }

            return new HostSamplePass(0, 0, 0, Stopped: true);
        }

        _saidUnlisted = false;
        _done.IntersectWith(names);
        _unreadable.IntersectWith(names);
        int written = 0, already = 0, refused = 0;
        foreach (var name in names)
        {
            if (_done.Contains(name))
            {
                continue;
            }

            var (sample, gone) = await ReadAsync(directory, name, cancellationToken).ConfigureAwait(false);
            if (gone || _unreadable.Contains(name))
            {
                // Dropped since it was listed; or not readable now (a permission, a lock): tried again on the next pass, never refused.
                continue;
            }

            if (sample is null)
            {
                _done.Add(name);
                refused++;
                continue;
            }

            try
            {
                if (await store.RecordAsync(sample, cancellationToken).ConfigureAwait(false))
                {
                    written++;
                }
                else
                {
                    already++;
                }

                _done.Add(name);
                _saidNotWritten = false;
            }
            catch (PostgresException ex) when (ex.SqlState.StartsWith("22", StringComparison.Ordinal) || ex.SqlState.StartsWith("23", StringComparison.Ordinal))
            {
                // A data exception or a constraint: the same file would be refused the same way every time.
                Log.DatabaseRefused(logger, name, ex.SqlState, ex.MessageText);
                _done.Add(name);
                refused++;
            }
            catch (Exception ex) when ((ex is NpgsqlException or TimeoutException) && !cancellationToken.IsCancellationRequested)
            {
                // No answer: whether it was written is not known — the next pass sends the same sample again, its instant the key. Said
                // once until a sample is written again.
                if (!_saidNotWritten)
                {
                    Log.NotWritten(logger, name, ex);
                    _saidNotWritten = true;
                }

                return new HostSamplePass(written, already, refused, Stopped: true);
            }
        }

        if (written > 0)
        {
            Log.Wrote(logger, written);
        }

        return new HostSamplePass(written, already, refused, Stopped: false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        try
        {
            settings.Validate();
        }
        catch (InvalidOperationException ex)
        {
            // Settings of the page's samples never stop the worker (its outbox, its compaction): this loop alone stays idle, said.
            Log.Misconfigured(logger, ex);
            return;
        }

        Log.Reading(logger, settings.Directory, settings.PollEvery);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PassAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.PassFailed(logger, ex);
            }

            try
            {
                await Task.Delay(settings.PollEvery, timeProvider, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    /// <summary>The sample in the file, or null when it is not one (said); <c>Gone</c> when the script dropped the file since it was listed.</summary>
    private async Task<(HostSample? Sample, bool Gone)> ReadAsync(string directory, string name, CancellationToken cancellationToken)
    {
        var path = Path.Combine(directory, name);
        string text;
        try
        {
            // Bytes are at least characters: a file larger than that is no sample, and is not read whole.
            if (new FileInfo(path).Length > HostSamples.MostCharacters)
            {
                Log.Refused(logger, name, $"more than {HostSamples.MostCharacters} bytes: not a sample");
                return (null, false);
            }

            text = await File.ReadAllTextAsync(path, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            // Dropped by the script since it was listed: nothing to say.
            return (null, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_unreadable.Add(name))
            {
                Log.Unreadable(logger, name, ex);
            }

            return (null, false);
        }

        _unreadable.Remove(name);

        var sample = HostSamples.Read(text, out var refusal);
        if (sample is null)
        {
            // A refusal may quote what it refused: a line of the log, not the file.
            var words = refusal ?? "not a sample";
            Log.Refused(logger, name, words.Length > 300 ? words[..300] + "…" : words);
            return (null, false);
        }

        if (sample.TakenAt != HostSamples.InstantOf(name))
        {
            Log.Refused(logger, name, $"its name and its instant disagree ({sample.TakenAt.ToUnixTimeMilliseconds()})");
            return (null, false);
        }

        return (sample, false);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Host samples: reading {Directory} every {PollEvery}")]
        public static partial void Reading(ILogger logger, string directory, TimeSpan pollEvery);

        [LoggerMessage(Level = LogLevel.Information, Message = "Host samples: {Directory} does not exist (no mount here): nothing to read until it does")]
        public static partial void Missing(ILogger logger, string directory);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Host samples: {Directory} could not be listed; tried again on the next pass")]
        public static partial void Unlisted(ILogger logger, string directory, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Host samples: {File} could not be read; tried again on each pass, said once")]
        public static partial void Unreadable(ILogger logger, string file, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Host samples: {File} refused, nothing written: {Refusal}")]
        public static partial void Refused(ILogger logger, string file, string refusal);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Host samples: the database refused {File} ({SqlState}), nothing written: {Words}")]
        public static partial void DatabaseRefused(ILogger logger, string file, string sqlState, string words);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Host samples: {File} got no answer from the database; the pass stops, the next one sends it again")]
        public static partial void NotWritten(ILogger logger, string file, Exception exception);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Host samples: {Written} written")]
        public static partial void Wrote(ILogger logger, int written);

        [LoggerMessage(Level = LogLevel.Error, Message = "Host samples: a pass failed; the next one tries again")]
        public static partial void PassFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Host samples: the settings are wrong; no sample is read (the rest of the worker runs on)")]
        public static partial void Misconfigured(ILogger logger, Exception exception);
    }
}

public static class HostSamplingServiceCollectionExtensions
{
    /// <summary>
    /// Registers the reader of the machine's samples (settings from the <c>HostSample</c> section). Requires <c>AddPlatformDatabase</c> and a
    /// <see cref="TimeProvider"/>. Where its directory is not there, it says so once and idles.
    /// </summary>
    public static IServiceCollection AddHostSampling(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<HostSampleOptions>().Bind(configuration.GetSection(HostSampleOptions.SectionName));
        services.AddSingleton<HostSampleStore>();
        services.AddHostedService<HostSampleService>();
        return services;
    }
}
