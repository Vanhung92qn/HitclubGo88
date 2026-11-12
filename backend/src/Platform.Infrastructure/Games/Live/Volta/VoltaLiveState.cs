namespace Platform.Infrastructure.Games.Live.Volta;

/// <summary>
/// The Volta tile's current match, shared between the feed provider (which writes it from the live REST feed) and the video
/// broker (which reads it to build the player-page URL on demand). The video is NOT stored/relayed: the broker hands the
/// viewer the provider's OWN player page (<c>iuvtr.sb21.net/?link=&lt;m3u8&gt;&amp;skip=&lt;elapsed&gt;</c>), which plays the clip in
/// the provider's own context — exactly as the Volta client does, and exactly how the other operators' video tiles work.
/// One immutable snapshot swapped atomically, so readers never see a half-written match.
/// </summary>
public sealed class VoltaLiveState
{
    private volatile VoltaLiveMatchView? _current;

    /// <summary>The current (most recent live) match, or null before the first one is seen.</summary>
    public VoltaLiveMatchView? Current => _current;

    /// <summary>Replace the current match (called by the feed provider each live poll).</summary>
    public void Set(VoltaLiveMatchView match) => _current = match;
}

/// <summary>A snapshot of the current Volta match for the tile and the video: teams, the clip m3u8, when it started, and the
/// provider's player-page base to wrap it with.</summary>
public sealed record VoltaLiveMatchView(
    long EventId, string Home, string Away, string VideoUrl, DateTimeOffset StartAt, string VideoJsBase);
