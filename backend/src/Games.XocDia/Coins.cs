using System.Security.Cryptography;

namespace Games.XocDia;

/// <summary>
/// A coin's face. Xóc Đĩa shakes four coins in a covered plate, each with one red face and one white face
/// (the rules image: "4 con vị đồng nhất có 2 mặt ... 1 mặt đỏ và 1 mặt trắng", assets/xocdia/data/sprites/tut/lc_xd.png).
/// </summary>
public enum CoinFace
{
    Red = 0,
    White = 1,
}

/// <summary>
/// The four coins of one round. What the client shows and every gate reads is <see cref="WhiteCount"/> — the client's
/// <c>rt</c>, 0 to 4: XocDiaTuLinhGameView.ts:2459-2514 (<c>showResult</c>) colours <c>rt</c> coins white and <c>4 − rt</c>
/// red; the same at xocdia's XocDiaFullScreenGameView.ts:1466-1485. The four faces are the <c>dice</c> object the server
/// sends (<c>d1..d4</c>); the commitment is over them.
/// </summary>
public readonly record struct Coins
{
    public Coins(CoinFace first, CoinFace second, CoinFace third, CoinFace fourth)
    {
        First = Valid(first, nameof(first));
        Second = Valid(second, nameof(second));
        Third = Valid(third, nameof(third));
        Fourth = Valid(fourth, nameof(fourth));
    }

    public CoinFace First { get; }

    public CoinFace Second { get; }

    public CoinFace Third { get; }

    public CoinFace Fourth { get; }

    /// <summary>How many of the four coins show white: the client's <c>rt</c>, 0 to 4.</summary>
    public int WhiteCount =>
        (First == CoinFace.White ? 1 : 0)
        + (Second == CoinFace.White ? 1 : 0)
        + (Third == CoinFace.White ? 1 : 0)
        + (Fourth == CoinFace.White ? 1 : 0);

    /// <summary>Four faces from <paramref name="source"/>, in order; each coin is red or white with equal chance.</summary>
    public static Coins Roll(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new Coins(Face(source), Face(source), Face(source), Face(source));
    }

    private static CoinFace Face(IRandomSource source) => (CoinFace)source.NextBelow(2);

    private static CoinFace Valid(CoinFace face, string name) =>
        face is CoinFace.Red or CoinFace.White ? face : throw new ArgumentOutOfRangeException(name, face, "A coin shows red or white.");
}

/// <summary>Where every random choice of a round comes from: injected, so the rules hold no randomness of their own and tests
/// can script the draws.</summary>
public interface IRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by
/// rejection, so every value is exactly equally likely — no modulo bias. There is no path for anybody to choose a result.
/// </summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}
