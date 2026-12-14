namespace Games.Aviator;

/// <summary>
/// The seed a round is opened with (game.aviator_round.script_seed, V200): the family draws it, a version reads its sky from it
/// (Sun Phung: <see cref="SunPhung.SunPhungFlightScript.Of(long, bool)"/>).
/// </summary>
public static class RoundSeed
{
    /// <summary>A seed for a new round, from <paramref name="source"/>.</summary>
    public static long Draw(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return ((long)source.NextBelow(int.MaxValue) << 31) | (uint)source.NextBelow(int.MaxValue);
    }
}
