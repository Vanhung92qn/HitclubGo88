namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// Configuration section <c>Live</c>: where this server takes the live games' rounds from. A server of this line never reads an operator
/// itself — no feed, no seed, no proxy, no video broker: its rounds, video tickets and Volta rows come from a relay's source
/// (<see cref="LiveMode.Relay"/>, docs/THIET-KE-NGUON-LIVE-CHUNG.md §11), or from nowhere (<see cref="LiveMode.Off"/>, the default).
/// </summary>
public sealed class LiveOptions
{
    public const string SectionName = "Live";

    /// <summary>Where this worker takes the live games' rounds from: a relay's source, or nowhere (unset).</summary>
    public LiveMode? Mode { get; set; }

    /// <summary>The relay's source this receiving server reads (<see cref="LiveMode.Relay"/> only).</summary>
    public RelayOptions Relay { get; set; } = new();

    /// <summary>The livestream page whose board gives the rounds of 2305 and 2306, whatever <see cref="Mode"/> is; empty: off.</summary>
    public LiveBoardOptions Board { get; set; } = new();

    /// <summary>The mode in force: <see cref="Mode"/>, else <see cref="LiveMode.Off"/>.</summary>
    public LiveMode EffectiveMode => Mode ?? LiveMode.Off;

    public void Validate()
    {
        Board.Validate();
        // The relay's settings under another mode: a configuration mixed up, refused before anything runs.
        if (EffectiveMode == LiveMode.Relay)
        {
            Relay.Validate();
        }
        else if (Relay.IsSet)
        {
            throw new InvalidOperationException(
                $"{SectionName}:Relay:Url or {SectionName}:Relay:Key is set but {SectionName}:Mode is {EffectiveMode}: set {SectionName}:Mode to Relay, or remove them.");
        }
    }
}

/// <summary>
/// The livestream page a worker reads the rounds of Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 from (<c>Live:Board</c>,
/// <see cref="Board.LiveBoardClient"/>): a page anyone may open, no key.
/// </summary>
public sealed class LiveBoardOptions
{
    /// <summary>The page's origin, e.g. <c>https://livestream.example</c>; empty: the board is not read and 2305, 2306 open no round.</summary>
    public string Url { get; set; } = "";

    /// <summary>Whether the board is read.</summary>
    public bool IsSet => !string.IsNullOrWhiteSpace(Url);

    public void Validate()
    {
        if (IsSet && !RelayOptions.IsOrigin(Url))
        {
            throw new InvalidOperationException(
                $"{LiveOptions.SectionName}:Board:Url must be the livestream page's https origin, with no query (was '{Url}').");
        }
    }
}

/// <summary>
/// Where a worker takes the live games' rounds from (<see cref="LiveOptions.Mode"/>). Any other value fails the binding: the worker stops at
/// its start.
/// </summary>
public enum LiveMode
{
    /// <summary>Nowhere: no relay.</summary>
    Off,

    /// <summary>From a relay's source server: this server receives (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11).</summary>
    Relay,
}

/// <summary>
/// The relay's source a receiving server reads (<c>Live:Relay</c>): its endpoint's address and this server's key, both from the server's own
/// .env (<c>LIVE_RELAY_URL</c>, <c>LIVE_RELAY_KEY</c>) — never the repository, never a log.
/// </summary>
public sealed class RelayOptions
{
    /// <summary>The source's origin, e.g. <c>https://varder4.online</c>: the endpoint is its <c>/gw/live-relay/v1/changes</c>.</summary>
    public string Url { get; set; } = "";

    /// <summary>This server's key, given once by the source's <c>live-relay-key add</c>.</summary>
    public string Key { get; set; } = "";

    /// <summary>Whether either is set.</summary>
    public bool IsSet => !string.IsNullOrWhiteSpace(Url) || !string.IsNullOrWhiteSpace(Key);

    public void Validate()
    {
        // https only (the key rides each call), but for the machine's own address (a test, a source on the same host).
        if (!IsOrigin(Url))
        {
            throw new InvalidOperationException(
                $"{LiveOptions.SectionName}:Relay:Url must be the source's https origin, with no query (was '{Url}').");
        }

        if (string.IsNullOrWhiteSpace(Key) || Key.Length > 64)
        {
            throw new InvalidOperationException($"{LiveOptions.SectionName}:Relay:Key must be the key the source gave this server (live-relay-key add).");
        }
    }

    /// <summary>Whether <paramref name="url"/> is an https origin — or http on the machine's own address — with no query, fragment or user.</summary>
    internal static bool IsOrigin(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var origin)
        && (origin.Scheme == Uri.UriSchemeHttps || (origin.Scheme == Uri.UriSchemeHttp && origin.IsLoopback))
        && string.IsNullOrEmpty(origin.Query) && string.IsNullOrEmpty(origin.Fragment) && string.IsNullOrEmpty(origin.UserInfo);
}
