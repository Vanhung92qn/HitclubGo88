using System.Security.Cryptography;

namespace Platform.Core.Identity;

/// <summary>
/// Where <see cref="CaptchaPainter"/> takes the layout of an image from: the forms, sizes, places, angles, colours, lines and dots.
/// Production draws from <see cref="SecureCaptchaRandom"/>; a test gives a fixed sequence, so an image comes out the same pixel for pixel.
/// </summary>
public interface ICaptchaRandom
{
    /// <summary>A whole number in [0, <paramref name="maxExclusive"/>).</summary>
    int NextBelow(int maxExclusive);

    /// <summary>A number in [0, 1).</summary>
    double NextUnit();
}

/// <summary>The cryptographic generator: nothing in one image tells anything about the next.</summary>
public sealed class SecureCaptchaRandom : ICaptchaRandom
{
    private const int UnitSteps = 1 << 30;

    public int NextBelow(int maxExclusive) => RandomNumberGenerator.GetInt32(maxExclusive);

    public double NextUnit() => RandomNumberGenerator.GetInt32(UnitSteps) / (double)UnitSteps;
}
