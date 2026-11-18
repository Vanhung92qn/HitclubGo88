using System.Globalization;

namespace Games.Volta;

/// <summary>
/// A Volta match's result as the round mirror stores it (<c>game.live_round.result_raw</c>; docs/HOP-DONG-VOLTA.md §13.3): the home team's
/// name, the away team's, and the goals of each, joined by tabs — <c>Napoli\tTottenham\t0\t1</c>. The feed writes it from the provider's
/// <c>won</c> (1 Home ⇒ <c>1\t0</c>, 2 Away ⇒ <c>0\t1</c>): the provider's game is one golden goal, so a result is always 1–0 or 0–1.
/// Anything else is not a result of this game — read as nothing, so the round is refunded and never paid on a guess.
/// </summary>
public sealed record VoltaResult
{
    /// <summary>What separates the four parts.</summary>
    public const char Separator = '\t';

    private VoltaResult(string home, string away, VoltaGate winner)
    {
        Home = home;
        Away = away;
        Winner = winner;
    }

    /// <summary>The home team's name, as the provider gave it.</summary>
    public string Home { get; }

    /// <summary>The away team's name, as the provider gave it.</summary>
    public string Away { get; }

    /// <summary>The team that scored the golden goal.</summary>
    public VoltaGate Winner { get; }

    /// <summary>The home team's goals: 1 when it won, 0 when it lost.</summary>
    public int HomeGoals => Winner == VoltaGate.Home ? 1 : 0;

    /// <summary>The away team's goals.</summary>
    public int AwayGoals => Winner == VoltaGate.Away ? 1 : 0;

    /// <summary>The result as the mirror stores it.</summary>
    public string Raw => string.Join(Separator, Home, Away, HomeGoals.ToString(CultureInfo.InvariantCulture), AwayGoals.ToString(CultureInfo.InvariantCulture));

    /// <summary>The score <c>"h:a"</c>, as the 313 bet history's <c>gameScore</c> reads it (r007/VoltaHistoryItemView.ts:65-85).</summary>
    public string Score => FormattableString.Invariant($"{HomeGoals}:{AwayGoals}");

    /// <summary>The result in the player's words: <c>"Napoli 0-1 Tottenham"</c>.</summary>
    public string Words => FormattableString.Invariant($"{Home} {HomeGoals}-{AwayGoals} {Away}");

    /// <summary>The result of a match <paramref name="winner"/> won: what the feed writes. Names must be written as they are read.</summary>
    public static VoltaResult Of(string home, string away, VoltaGate winner)
    {
        if (!IsName(home) || !IsName(away))
        {
            throw new ArgumentException("A team's name is not empty, not blank, and holds no tab.");
        }

        if (winner is not (VoltaGate.Home or VoltaGate.Away))
        {
            throw new ArgumentOutOfRangeException(nameof(winner), winner, "A Volta match is won by Home or Away.");
        }

        return new VoltaResult(home, away, winner);
    }

    /// <summary>The result <paramref name="raw"/> holds, or null when it holds none.</summary>
    public static VoltaResult? TryRead(string? raw) => Read(raw, out _);

    /// <summary>
    /// The result <paramref name="raw"/> holds, or null with what is wrong with it: exactly four parts; two names, neither blank; two scores of
    /// digits only (no sign, no space, at most two digits); and one golden goal — 1–0 or 0–1.
    /// </summary>
    public static VoltaResult? Read(string? raw, out VoltaResultProblem problem)
    {
        if (string.IsNullOrEmpty(raw))
        {
            problem = VoltaResultProblem.Empty;
            return null;
        }

        var parts = raw.Split(Separator);
        if (parts.Length != 4)
        {
            problem = VoltaResultProblem.NotFourParts;
            return null;
        }

        if (!IsName(parts[0]))
        {
            problem = VoltaResultProblem.NoHomeName;
            return null;
        }

        if (!IsName(parts[1]))
        {
            problem = VoltaResultProblem.NoAwayName;
            return null;
        }

        if (!TryGoals(parts[2], out var home) || !TryGoals(parts[3], out var away))
        {
            problem = VoltaResultProblem.NotAScore;
            return null;
        }

        if (home == away)
        {
            problem = VoltaResultProblem.Level;
            return null;
        }

        if ((home, away) is not ((1, 0) or (0, 1)))
        {
            problem = VoltaResultProblem.NotGoldenGoal;
            return null;
        }

        problem = VoltaResultProblem.None;
        return new VoltaResult(parts[0], parts[1], home == 1 ? VoltaGate.Home : VoltaGate.Away);
    }

    private static bool IsName(string name) => !string.IsNullOrWhiteSpace(name) && !name.Contains(Separator, StringComparison.Ordinal);

    private static bool TryGoals(string text, out int goals) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out goals) && text.Length <= 2;
}

/// <summary>What is wrong with a stored string that holds no Volta result (for the admin page's diagnosis of a refunded round).</summary>
public enum VoltaResultProblem
{
    /// <summary>It holds a result.</summary>
    None = 0,

    /// <summary>Nothing at all.</summary>
    Empty,

    /// <summary>Not four tab-separated parts.</summary>
    NotFourParts,

    /// <summary>The home team's name is blank.</summary>
    NoHomeName,

    /// <summary>The away team's name is blank.</summary>
    NoAwayName,

    /// <summary>A score is not one or two digits.</summary>
    NotAScore,

    /// <summary>Both teams scored the same.</summary>
    Level,

    /// <summary>A score other than 1–0 or 0–1: not the provider's golden-goal game.</summary>
    NotGoldenGoal,
}
