using System.Security.Cryptography;

namespace Games.TaiXiu;

/// <summary>Three dice, each 1 to 6. An invalid face cannot exist.</summary>
public readonly record struct Dice
{
    public Dice(int first, int second, int third)
    {
        First = Face(first, nameof(first));
        Second = Face(second, nameof(second));
        Third = Face(third, nameof(third));
    }

    public int First { get; }

    public int Second { get; }

    public int Third { get; }

    public int Total => First + Second + Third;

    /// <summary>
    /// Tài when the total is above 10, Xỉu otherwise — no rule for triples (TaiXiuGameView.ts:599, 603: the client shows
    /// exactly this, and its rules image names no other).
    /// </summary>
    public Side Winner => Total > 10 ? Side.Tai : Side.Xiu;

    /// <summary>Three faces from <paramref name="source"/>, in order.</summary>
    public static Dice Roll(IDieSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new Dice(source.NextFace(), source.NextFace(), source.NextFace());
    }

    /// <summary>
    /// A roll from <paramref name="source"/> whose <see cref="Winner"/> is <paramref name="side"/> — rolling again until
    /// one lands there (admin "auto thua", docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2). Both sides are reachable (Tài: totals
    /// 11–18, Xỉu: 3–10), so a uniform crypto source lands on either in ~2 rolls on average; the dice within a side are
    /// still that source's, so the forced side shows a natural, unpredictable total.
    /// </summary>
    public static Dice RollOn(IDieSource source, Side side)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!Enum.IsDefined(side))
        {
            throw new ArgumentOutOfRangeException(nameof(side), side, "Unknown side.");
        }

        while (true)
        {
            var dice = Roll(source);
            if (dice.Winner == side)
            {
                return dice;
            }
        }
    }

    private static int Face(int value, string name) =>
        value is >= 1 and <= 6 ? value : throw new ArgumentOutOfRangeException(name, value, "A die shows 1 to 6.");
}

/// <summary>Where faces come from: injected, so the rules hold no randomness of their own and tests can fix the faces.</summary>
public interface IDieSource
{
    /// <summary>A face, 1 to 6.</summary>
    int NextFace();
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by
/// rejection, so every face has exactly 1/6 — unlike <c>byte % 6</c>, which gave the old system's Xỉu 50.65%. It takes no
/// argument that could choose a result: nobody, player or administrator, can force one.
/// </summary>
public sealed class CryptoDieSource : IDieSource
{
    public int NextFace() => RandomNumberGenerator.GetInt32(1, 7);
}
