namespace Games.Aviator.Tests;

/// <summary>
/// The caps the tests name where a constant is needed: Sun Phung's curve's, ×100, and Classic's, the family's ceiling, ×2,000. Pinned to the
/// versions' own (<see cref="CapsTests"/>).
/// </summary>
internal static class Caps
{
    public const int SunPhung = 10_000;

    public const int Classic = RateCurve.Ceiling;
}
