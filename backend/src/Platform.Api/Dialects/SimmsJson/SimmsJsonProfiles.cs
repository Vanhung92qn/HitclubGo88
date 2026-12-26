using Npgsql;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Lobby;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// The profiles the pages load (<see cref="SimmsJsonProfile"/>), dressed as the admin set the lobby (V830): built for the look last read, and
/// again when it changes. A page reads its profile once, as it loads, so a change reaches a player at their next load. The look is an extra
/// and the profile is what a page starts from, so nothing about it makes a profile fail or wait: a read is used <see cref="Fresh"/>, waited
/// for <see cref="Budget"/> at most, and one that fails leaves the look last read — the default before the first —, logged at most once every
/// <see cref="WarnEvery"/> by the error's type and SQLSTATE alone.
/// </summary>
internal sealed partial class SimmsJsonProfiles(SimmsJsonSite site, LobbyLookStore store, TimeProvider time, ILogger<SimmsJsonProfiles> logger)
{
    /// <summary>How long a read of the look is used before the next page reads it again.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(5);

    /// <summary>How long a page waits for the database when the look is stale.</summary>
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(1);

    /// <summary>At most one warning line this often, however many pages fail to read the look.</summary>
    public static readonly TimeSpan WarnEvery = TimeSpan.FromMinutes(1);

    private volatile Built _built = Built.Of(site.Origin, LobbyLook.Default, DateTimeOffset.MinValue);
    private long _warnedAtTicks = long.MinValue;

    /// <summary>The profile at <paramref name="path"/>, one of <see cref="SimmsJsonProfile.Paths"/>. Throws only when <paramref name="aborted"/> fired: the page is gone.</summary>
    public async Task<byte[]> ReadAsync(string path, CancellationToken aborted)
    {
        var built = _built;
        var now = time.GetUtcNow();
        if (now - built.At >= Fresh)
        {
            // Stamped whether the read answered or not: a database out of reach delays one page in Fresh, not every one.
            var look = await LookAsync(built.Look, aborted).ConfigureAwait(false);
            _built = built = look == built.Look ? built with { At = now } : Built.Of(site.Origin, look, now);
        }

        return built.Profiles[path];
    }

    // The look now; the one last read when the database does not answer.
    private async Task<LobbyLook> LookAsync(LobbyLook last, CancellationToken aborted)
    {
        using var timeout = new CancellationTokenSource(Budget, time);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(aborted, timeout.Token);
        try
        {
            return await store.ReadAsync(budget.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (!aborted.IsCancellationRequested)
        {
            Warn(ex);
            return last;
        }
    }

    private void Warn(Exception error)
    {
        var now = time.GetUtcNow().UtcTicks;
        var last = Interlocked.Read(ref _warnedAtTicks);
        if (last != long.MinValue && now - last < WarnEvery.Ticks)
        {
            return;
        }

        // One page wins the minute: the others saw the same "last" and lose the exchange.
        if (Interlocked.CompareExchange(ref _warnedAtTicks, now, last) == last)
        {
            // The type and SQLSTATE only: nothing the error carries.
            LookLog.Unread(logger, error.GetType().Name, (error as NpgsqlException)?.SqlState ?? "-");
        }
    }

    /// <summary>The profiles of one look, by path; <see cref="At"/>: when the look was last read, or tried.</summary>
    private sealed record Built(LobbyLook Look, IReadOnlyDictionary<string, byte[]> Profiles, DateTimeOffset At)
    {
        public static Built Of(PublicOrigin origin, LobbyLook look, DateTimeOffset at) =>
            new(look, SimmsJsonProfile.Paths.ToDictionary(path => path, path => SimmsJsonProfile.Build(origin, path, look), StringComparer.Ordinal), at);
    }

    private static partial class LookLog
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "The lobby's season and links could not be read ({ErrorType}, SQLSTATE {SqlState}): the profile keeps the ones last read (at most one line a minute)")]
        public static partial void Unread(ILogger logger, string errorType, string sqlState);
    }
}
