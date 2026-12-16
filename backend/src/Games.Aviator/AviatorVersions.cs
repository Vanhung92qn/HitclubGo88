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
    /// <summary>Sunwin's Aviator, Sun Phung: feathers, meteorites, a damped curve, a jackpot (<see cref="SunPhungRules"/>).</summary>
    public const short SunPhungGameId = 506;

    /// <summary>The gen-B clients' plain plane (Go88, Hitclub; client gid 221): no feathers, a jackpot past ×1,000 (<see cref="ClassicRules"/>). 2000 + 506.</summary>
    public const short ClassicGameId = 2506;

    /// <summary>Every version's id, each once.</summary>
    public static ImmutableArray<short> All { get; } = [SunPhungGameId, ClassicGameId];

    /// <summary>The rules of a canonical game id; null for an id no version of Aviator has.</summary>
    public static AviatorVersion? Find(int gameId) => gameId switch
    {
        SunPhungGameId => SunPhungRules.Version,
        ClassicGameId => ClassicRules.Version,
        _ => null,
    };

    /// <summary>The rules of a canonical game id. An id no version has THROWS: no version is assumed.</summary>
    public static AviatorVersion Of(int gameId) =>
        Find(gameId) ?? throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Aviator has this game id.");
}
