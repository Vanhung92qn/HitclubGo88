using System.Collections.Immutable;
using Games.Aviator.Classic;
using Games.Aviator.SunPhung;

namespace Games.Aviator;

/// <summary>
/// The versions of Aviator by canonical game id (docs/cong/README.md §5) — the ONE place a game id picks the rules a round is played
/// under. The host's options of a version ask here, so that no round is opened under one version and flown under another's curve.
/// </summary>
public static class AviatorVersions
{
    /// <summary>Every version, each once: its canonical id and its rules, both its own. A version is one line here, and its folder.</summary>
    private static readonly ImmutableArray<(short GameId, AviatorVersion Version)> Versions =
    [
        (SunPhungRules.GameId, SunPhungRules.Version),
        (ClassicRules.GameId, ClassicRules.Version),
    ];

    /// <summary>Every version's id, each once.</summary>
    public static ImmutableArray<short> All { get; } = [.. Versions.Select(version => version.GameId)];

    /// <summary>The rules of a canonical game id; null for an id no version of Aviator has.</summary>
    public static AviatorVersion? Find(int gameId)
    {
        foreach (var version in Versions)
        {
            if (version.GameId == gameId)
            {
                return version.Version;
            }
        }

        return null;
    }

    /// <summary>The rules of a canonical game id. An id no version has THROWS: no version is assumed.</summary>
    public static AviatorVersion Of(int gameId) =>
        Find(gameId) ?? throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Aviator has this game id.");
}
