using Games.BauCua.Bonus;

namespace Games.BauCua.Tests.Bonus;

/// <summary>
/// The two tables the contract proposes (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §2): fixtures of these tests ONLY, to prove the
/// machinery pays what the contract computes. Neither is the version's table: the owner chooses one (A16), and until then the
/// version has none (BauCuaBonusOptions).
/// </summary>
internal static class BonusFixtures
{
    /// <summary>Table A: one cell a round.</summary>
    public static BonusTable ProposalA { get; } = new(1,
    [
        new(1, 2, 150),
        new(2, 4, 200), new(2, 5, 200), new(2, 8, 100), new(2, 10, 40),
        new(3, 30, 100), new(3, 50, 100), new(3, 100, 60), new(3, 200, 50),
    ]);

    /// <summary>Table B: two cells a round, on different animals.</summary>
    public static BonusTable ProposalB { get; } = new(2,
    [
        new(1, 2, 100),
        new(2, 3, 400), new(2, 4, 100), new(2, 5, 50), new(2, 8, 20),
        new(3, 10, 100), new(3, 20, 100), new(3, 50, 80), new(3, 100, 50),
    ]);

    public static IEnumerable<Dice> AllRolls() => PaytableTests.AllRolls();
}

/// <summary>A source that returns its script, in order; running past its end is a test bug.</summary>
internal sealed class ScriptedRandom(params int[] values) : IRandomSource
{
    private int _next;

    public int Calls => _next;

    public int NextBelow(int exclusiveMax)
    {
        var value = values[_next++];
        Assert.InRange(value, 0, exclusiveMax - 1);
        return value;
    }
}

/// <summary>
/// Every sequence a draw can ask for, each once (an odometer): run the draw, then <see cref="Advance"/> to the next sequence, until it
/// says there is none. Each sequence is exactly as likely as any other under a uniform source, so what the draws return, counted over
/// the sequences, IS their distribution. The draw must ask the same ranges for the same answers so far — a draw does.
/// </summary>
internal sealed class EverySequence : IRandomSource
{
    private readonly List<(int Value, int Max)> _path = [];
    private int _at;

    public int NextBelow(int exclusiveMax)
    {
        if (_at == _path.Count)
        {
            _path.Add((0, exclusiveMax));
        }

        Assert.Equal(_path[_at].Max, exclusiveMax);
        return _path[_at++].Value;
    }

    /// <summary>Moves to the next sequence; false once every one was run.</summary>
    public bool Advance()
    {
        Assert.Equal(_path.Count, _at);
        _at = 0;
        for (var i = _path.Count - 1; i >= 0; i--)
        {
            var (value, max) = _path[i];
            if (value + 1 < max)
            {
                _path[i] = (value + 1, max);
                return true;
            }

            _path.RemoveAt(i);
        }

        return false;
    }
}
