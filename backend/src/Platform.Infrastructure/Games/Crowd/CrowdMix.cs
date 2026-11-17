namespace Platform.Infrastructure.Games.Crowd;

/// <summary>
/// The crowd's hash: a murmur-style finalizer, well spread and process-stable (no randomised seed), so every host and both
/// colours during a switch draw the same names. Every crowd draw goes through it (<see cref="CrowdNames"/>, the big names,
/// a bot's session); never <c>HashCode.Combine</c>, never a hash of a string.
/// </summary>
public static class CrowdMix
{
    /// <summary>Mixes <paramref name="value"/>.</summary>
    public static ulong Mix(ulong value)
    {
        value ^= value >> 29;
        value *= 0xBF58476D1CE4E5B9UL;
        value ^= value >> 32;
        return value;
    }
}

/// <summary>
/// Tài Xỉu's big names (P7d; owner, 2026-10-16): a fixed 1% of the crowd's names, by id. A big name shows only in Tài Xỉu's big
/// entries — in no seat, among no guests, in no virtual top, never free — so each game's share is of the names left
/// (<see cref="CrowdUses"/>).
/// </summary>
public static class CrowdBigNames
{
    /// <summary>The big names, per mille of the crowd's names.</summary>
    public const int PerMille = 10;

    private const ulong BigSalt = 0x4249475F4E414D45UL;

    /// <summary>Whether <paramref name="identity"/> is one of the big names: a pure function of the id.</summary>
    public static bool IsBigName(long identity) => CrowdMix.Mix((ulong)identity ^ BigSalt) % 1_000 < PerMille;
}
