using System.Text.Json;
using System.Text.Json.Serialization;
using Games.Plinko;

namespace Platform.Infrastructure.Games.Plinko;

/// <summary>One level of a stored mini game: where its free balls fell, and the rate its lucky wheel stopped on.</summary>
/// <param name="Steps">Each ball's distance from the middle bin. What it paid is read back from the board, never stored twice.</param>
/// <param name="WheelBp">The level's lucky wheel, in parts of ten thousand; null for none.</param>
public sealed record StoredLevel(
    [property: JsonPropertyName("s")] IReadOnlyList<short> Steps,
    [property: JsonPropertyName("w")] int? WheelBp);

/// <summary>One stored mini game round.</summary>
public sealed record StoredRound(
    [property: JsonPropertyName("l")] IReadOnlyList<StoredLevel> Levels,
    [property: JsonPropertyName("j")] bool Jackpot);

/// <summary>A visit to the mini game as the spin's row keeps it: one round, or two when a second followed the first.</summary>
public sealed record StoredMiniGame([property: JsonPropertyName("r")] IReadOnlyList<StoredRound> Rounds);

/// <summary>
/// The <c>mini</c> column of <c>game.plinko_spin</c>: a mini game kept whole, so the bet history can show it and the
/// reconciliation can settle it again by the rules. Only what cannot be worked out again is stored — a level's bins and its
/// wheel; what each paid comes back from <see cref="Board"/> and <see cref="LuckyWheel"/>.
/// </summary>
public static class PlinkoMiniJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static string Write(MiniGameVisit visit)
    {
        ArgumentNullException.ThrowIfNull(visit);
        var rounds = new List<StoredRound> { Round(visit.First) };
        if (visit.Second is { } second)
        {
            rounds.Add(Round(second));
        }

        return JsonSerializer.Serialize(new StoredMiniGame(rounds), Options);
    }

    public static StoredMiniGame Read(string json) =>
        JsonSerializer.Deserialize<StoredMiniGame>(json, Options)
        ?? throw new InvalidOperationException("A Plinko spin's mini game column holds no mini game.");

    /// <summary>
    /// The mini game a row keeps, whole again: its levels' balls and wheels at the spin's bet level. Everything but the bins and
    /// the wheels follows from the rules, so what comes back is what was played.
    /// </summary>
    public static MiniGameVisit Rebuild(StoredMiniGame mini, long stake)
    {
        ArgumentNullException.ThrowIfNull(mini);
        if (mini.Rounds.Count is < 1 or > 2)
        {
            throw new InvalidOperationException($"A Plinko mini game of {mini.Rounds.Count} rounds is not one the rules draw.");
        }

        return new MiniGameVisit(Rebuild(mini.Rounds[0], stake), mini.Rounds.Count > 1 ? Rebuild(mini.Rounds[1], stake) : null);
    }

    private static StoredRound Round(MiniGameRound round) =>
        new([.. round.Levels.Select(level => new StoredLevel([.. level.Falls.Select(fall => (short)fall.Step)], level.Wheel?.PayBp))], round.Jackpot);

    private static MiniGameRound Rebuild(StoredRound round, long stake)
    {
        var levels = new List<MiniGameLevel>(round.Levels.Count);
        for (var level = 0; level < round.Levels.Count; level++)
        {
            var stored = round.Levels[level];
            var wheel = stored.WheelBp is { } bp ? LuckyWheel.SliceOf(bp, mainGame: false) : (WheelSlice?)null;
            levels.Add(new MiniGameLevel(
                level,
                stored.Steps.Count,
                MiniGameRules.Falls(stake, [.. stored.Steps.Select(step => (int)step)], chargesBar: wheel is not null),
                wheel,
                wheel is { } slice ? LuckyWheel.Pay(slice, stake) : 0,
                Jackpot: round.Jackpot && level == round.Levels.Count - 1));
        }

        return new MiniGameRound(levels);
    }
}
