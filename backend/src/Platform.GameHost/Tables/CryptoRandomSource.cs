using System.Security.Cryptography;

namespace Platform.GameHost.Tables;

/// <summary>
/// The one source of chance that serves players: the operating system's cryptographic generator (CLAUDE.md rule 15).
/// It has no seed, no state and no parameter — nothing through which a person, an operator or a test could choose a deal.
/// </summary>
internal sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveUpperBound) => RandomNumberGenerator.GetInt32(exclusiveUpperBound);
}
