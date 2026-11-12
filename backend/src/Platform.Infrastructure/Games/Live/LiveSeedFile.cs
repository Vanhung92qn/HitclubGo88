using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// The worker's live seed (docs/THIET-KE-LIVE.md §4.1, the owner's Q1 = A): the SAME <c>seed.json</c> the live monitor's relogin
/// rewrites every 15 minutes, read through a read-only mount — one login keeps every consumer fresh; a second relogin of the same
/// one-session account would kick the first. It is the <see cref="IFeedSeedSource"/> of the Sunwin feeds (305 and 306 share one
/// account-scoped auth frame; the generation bumps when the frame or a socket URL changes, so a running feed reconnects in place
/// on the fresh token) and the <see cref="IAccessTokenSource"/> the C5 feeds mint their agent tokens from.
/// <para>
/// Fail-closed and named (<see cref="LiveSeedState"/>): before the first good read nothing is served — the feeds do not connect —
/// and the state says why (<see cref="LiveSeedState.Missing"/>, <see cref="LiveSeedState.Invalid"/>). After that a bad or missing
/// file keeps the last good seed (the relogin promotes the file atomically; never blank a running feed on one bad read), and a
/// file older than <see cref="StaleAfter"/> is <see cref="LiveSeedState.Stale"/>: still served — the casino feeds outlive an old
/// token by hours — but said loudly, because a relogin that dies does so silently (2026-11-11). Nothing secret is ever logged:
/// the frame and the URLs carry the account's tokens.
/// </para>
/// </summary>
public sealed partial class LiveSeedFile : IFeedSeedSource, IAccessTokenSource
{
    /// <summary>The seed file's name in <see cref="LiveOptions.SeedDirectory"/>.</summary>
    public const string FileName = "seed.json";

    /// <summary>Tài Xỉu Live and Xóc Đĩa Live: the two games the account-scoped frame drives.</summary>
    public const int TaiXiuGameId = 305;

    /// <inheritdoc cref="TaiXiuGameId"/>
    public const int XocDiaGameId = 306;

    /// <summary>A file not rewritten for this long is stale: the relogin (every 15 minutes) has missed three rounds.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(45);

    private readonly string _path;
    private readonly TimeProvider _time;
    private readonly ILogger<LiveSeedFile> _logger;
    private readonly object _gate = new();
    private Snapshot _snapshot = Snapshot.Empty;
    private LiveSeedState _state = LiveSeedState.Missing;

    public LiveSeedFile(string seedDirectory, TimeProvider time, ILogger<LiveSeedFile> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seedDirectory);
        _path = Path.Combine(seedDirectory, FileName);
        _time = time;
        _logger = logger;
    }

    /// <summary>The full path read.</summary>
    public string FilePath => _path;

    /// <summary>What the last read found (see the type).</summary>
    public LiveSeedState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <summary>The generation of the seed served: 0 before the first good read, then one more for each change.</summary>
    public long Generation
    {
        get
        {
            lock (_gate)
            {
                return _snapshot.Generation;
            }
        }
    }

    /// <inheritdoc />
    public string? AccessToken
    {
        get
        {
            lock (_gate)
            {
                return _snapshot.AccessToken;
            }
        }
    }

    /// <inheritdoc />
    public FeedSeed? Current(int gameId)
    {
        lock (_gate)
        {
            return gameId switch
            {
                TaiXiuGameId => _snapshot.TaiXiu,
                XocDiaGameId => _snapshot.XocDia,
                _ => null,
            };
        }
    }

    /// <summary>
    /// Reads the file again. A good read that differs from the seed served bumps the generation; a bad, partial or missing file
    /// keeps the last good seed. Returns the state found.
    /// </summary>
    public LiveSeedState Reload()
    {
        LiveSeedState found;
        Parsed? parsed = null;
        DateTimeOffset written = default;
        try
        {
            if (!File.Exists(_path))
            {
                found = LiveSeedState.Missing;
            }
            else
            {
                written = new DateTimeOffset(File.GetLastWriteTimeUtc(_path), TimeSpan.Zero);
                parsed = Parse(File.ReadAllText(_path));
                found = parsed is null ? LiveSeedState.Invalid : LiveSeedState.Fresh;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            found = LiveSeedState.Invalid;
        }

        lock (_gate)
        {
            if (parsed is { } seed)
            {
                if (_time.GetUtcNow() - written > StaleAfter)
                {
                    found = LiveSeedState.Stale;
                }

                var old = _snapshot;
                var changed = seed.AuthFrame != old.RawFrame || seed.TxUrl != old.RawTx || seed.XdUrl != old.RawXd
                    || seed.AccessToken != old.AccessToken;
                if (changed)
                {
                    var generation = old.Generation + 1;
                    _snapshot = new Snapshot(
                        seed.AccessToken,
                        new FeedSeed(seed.AuthFrame, seed.TxUrl, generation),
                        new FeedSeed(seed.AuthFrame, seed.XdUrl, generation),
                        seed.AuthFrame, seed.TxUrl, seed.XdUrl, generation);
                    Log.Loaded(_logger, generation);
                }
            }

            if (found != _state)
            {
                Log.StateChanged(_logger, _path, _state, found, _snapshot.Generation);
                _state = found;
            }

            return found;
        }
    }

    /// <summary>The seed in the file, or null when it is not the relogin's whole, well-formed seed.</summary>
    internal static Parsed? Parse(string text)
    {
        var file = JsonSerializer.Deserialize<SeedFile>(text);
        if (file is null || string.IsNullOrWhiteSpace(file.AccessToken) || string.IsNullOrWhiteSpace(file.AuthFrame)
            || !IsLoginFrame(file.AuthFrame) || !IsSocketUrl(file.TxUrl))
        {
            return null;
        }

        var xdUrl = string.IsNullOrWhiteSpace(file.XdUrl) ? file.TxUrl! : file.XdUrl;
        return IsSocketUrl(xdUrl) ? new Parsed(file.AccessToken, file.AuthFrame, file.TxUrl!, xdUrl) : null;
    }

    // The Livestream zone's login frame: [1, "Livestream", …] — what the client sends first (TaiXiuLiveStreamNetwordHandler.ts:95-104).
    private static bool IsLoginFrame(string frame)
    {
        try
        {
            using var document = JsonDocument.Parse(frame);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Array && root.GetArrayLength() >= 5
                && root[0].ValueKind == JsonValueKind.Number && root[0].GetInt32() == 1
                && root[1].ValueKind == JsonValueKind.String && root[1].GetString() == "Livestream";
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            return false;
        }
    }

    // A full socket URL carrying the account's token on its query, as the relogin writes it.
    private static bool IsSocketUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "wss" or "ws"
        && uri.Query.Contains("token=", StringComparison.Ordinal);

    internal sealed record Parsed(string AccessToken, string AuthFrame, string TxUrl, string XdUrl);

    private sealed record Snapshot(string? AccessToken, FeedSeed? TaiXiu, FeedSeed? XocDia, string RawFrame, string RawTx, string RawXd, long Generation)
    {
        public static Snapshot Empty { get; } = new(null, null, null, "", "", "", 0);
    }

    private sealed record SeedFile(
        [property: JsonPropertyName("accessToken")] string? AccessToken,
        [property: JsonPropertyName("authFrame")] string? AuthFrame,
        [property: JsonPropertyName("txUrl")] string? TxUrl,
        [property: JsonPropertyName("xdUrl")] string? XdUrl);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Live seed: loaded (generation {Generation})")]
        public static partial void Loaded(ILogger logger, long generation);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live seed: {Path} went from {From} to {To} (serving generation {Generation})")]
        public static partial void StateChanged(ILogger logger, string path, LiveSeedState from, LiveSeedState to, long generation);
    }
}

/// <summary>What the last read of the live seed found (docs/THIET-KE-LIVE.md §4.1).</summary>
public enum LiveSeedState
{
    /// <summary>No seed file at the path.</summary>
    Missing,

    /// <summary>A file that is not the relogin's whole, well-formed seed (a partial write, a broken relogin).</summary>
    Invalid,

    /// <summary>A good seed, rewritten recently.</summary>
    Fresh,

    /// <summary>A good seed the relogin has not rewritten for <see cref="LiveSeedFile.StaleAfter"/>: served, said loudly.</summary>
    Stale,
}

/// <summary>
/// Re-reads the live seed every 8 seconds (the monitor's cadence), and says — once a minute while nothing is served, once every
/// ten minutes while the seed is stale — why the feeds wait or run on an old token.
/// </summary>
public sealed partial class LiveSeedReloader(LiveSeedFile seed, TimeProvider time, ILogger<LiveSeedReloader> logger) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan NothingServedReminder = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan StaleReminder = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var lastReminder = DateTimeOffset.MinValue;
        using var timer = new PeriodicTimer(Every, time);
        do
        {
            var state = seed.Reload();
            var now = time.GetUtcNow();
            var nothingServed = seed.Generation == 0;
            var due = nothingServed ? NothingServedReminder : state == LiveSeedState.Stale ? StaleReminder : (TimeSpan?)null;
            if (due is { } every && now - lastReminder >= every)
            {
                Log.Reminder(logger, seed.FilePath, state, nothingServed);
                lastReminder = now;
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Live seed: {Path} is {State}; feeds waiting for a first seed: {NothingServed}")]
        public static partial void Reminder(ILogger logger, string path, LiveSeedState state, bool nothingServed);
    }
}
