using System.Text.Json.Nodes;

namespace Platform.Protocol.Plinko;

/// <summary>One of the board's multipliers and what the ball that fell there carries: a row of <c>rs</c> (PlinkoController.ts:481-500).</summary>
/// <param name="Multiplier"><c>bn</c>: the bin's multiplier, which MUST be one of <see cref="PlinkoSubscribed.Multipliers"/> — the client
/// matches it with <c>===</c> and drops a ball it cannot place without ever counting it, so the round never ends (PlinkoCommon.ts:229-263).</param>
/// <param name="BarCharge"><c>sP</c>: what the ball adds to the Spin Bonus bar, a fraction of a full bar (PlinkoCommon.ts:264-292).</param>
/// <param name="Won"><c>wA</c>: what the ball paid.</param>
/// <param name="MeterPoints"><c>p</c>: what it added to the "Thử Vận May" meter; above zero makes the client pick a path through a bonus peg.</param>
public readonly record struct PlinkoBallShown(decimal Multiplier, decimal BarCharge, long Won, int MeterPoints);

/// <summary>A player's "Thử Vận May" meter at one bet level: a row of <c>bs</c> (PlinkoController.ts:714-731).</summary>
public readonly record struct PlinkoMeterShown(long Stake, int Points, int Total);

/// <summary>One bet level's jackpot: a row of <c>Js</c> (PlinkoController.ts:732-745).</summary>
public readonly record struct PlinkoJackpotShown(long Stake, long Amount);

/// <summary>
/// One level of a mini game round (PlinkoMiniGameData.ts:20-45).
/// </summary>
/// <param name="Level">
/// <c>cLv</c>, counted from ONE: the client reads a level's balls into <c>lsLevels[cLv - 1]</c> (PlinkoMiniGameData.ts:77-90).
/// </param>
/// <param name="Balls">
/// <c>nB</c>. 🔴 The free-ball wheel is drawn by <c>nB / 2^(level − 1)</c> and has an animation only for 20, 30 … 100
/// (PlinkoMiniGameController.ts:314-338, PlinkoWheel.ts:101-141): any other count leaves the wheel without a stopping animation, so
/// <c>rollDoneFunction</c> never fires and the mini game hangs on screen.
/// </param>
/// <param name="WheelMultiplier"><c>mLw</c>, only with <paramref name="HasWheel"/>; the mini game's wheel has NO bonus slice (PlinkoWheel.ts:143-177).</param>
/// <param name="MeterTotal"><c>tP</c>: what this level's ring holds, which its balls' <c>p</c> fill exactly.</param>
public readonly record struct PlinkoLevelShown(
    int Level,
    int Balls,
    bool HasWheel,
    decimal WheelMultiplier,
    long WheelWon,
    int MeterTotal,
    long Won,
    bool Jackpot,
    long JackpotWon);

/// <summary>What 1902 tells: the board's multipliers, the player's meters and the jackpots.</summary>
/// <param name="ShowTutorial"><c>iF</c>: the three tutorial cards, shown once (PlinkoController.ts:267).</param>
public sealed record PlinkoSubscribed(
    IReadOnlyList<decimal> Multipliers,
    IReadOnlyList<PlinkoMeterShown> Meters,
    IReadOnlyList<PlinkoJackpotShown> Jackpots,
    bool ShowTutorial);

/// <summary>What 1901 tells: the balls, the lucky wheel the Spin Bonus bar earned, and whether a mini game follows.</summary>
/// <param name="HasWheel"><c>iLw</c>; <paramref name="WheelMultiplier"/> is 0 for the BONUS slice, which opens the mini game.</param>
/// <param name="TotalWon"><c>tWA</c>: everything the spin pays, the mini game and the jackpot included — the client counts up to it.</param>
public sealed record PlinkoSpun(
    long SpinId,
    IReadOnlyList<PlinkoBallShown> Balls,
    bool HasWheel,
    decimal WheelMultiplier,
    long WheelWon,
    bool HasFirstRound,
    bool HasSecondRound,
    long TotalWon);

/// <summary>
/// Plinko's frames, <c>[5,{cmd,…}]</c>, each spelled as the generation-B client reads it (docs/cong/go88/HOP-DONG-PLINKO.md §6).
/// Every name is written out — no naming policy: <c>aBn</c>, <c>bs</c>, <c>cP</c>, <c>tP</c>, <c>Js</c>, <c>J</c>, <c>iLw</c>,
/// <c>wALw</c>, <c>mLw</c>, <c>wMn1</c>, <c>wMn2</c>, <c>tWA</c>, <c>rs</c>, <c>bn</c>, <c>sP</c>, <c>wA</c>, <c>p</c>, <c>cLv</c>,
/// <c>nLv</c>, <c>nB</c>, <c>iJ</c>, <c>jpM</c>, <c>iF</c> are case-exact.
/// </summary>
public static class PlinkoFrames
{
    /// <summary>1902, the scene's first frame (PlinkoController.ts:264-268, 324-334).</summary>
    public static JsonArray Subscribed(PlinkoSubscribed state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var multipliers = new JsonArray();
        foreach (var multiplier in state.Multipliers)
        {
            multipliers.Add(JsonValue.Create(multiplier));
        }

        var meters = new JsonArray();
        foreach (var meter in state.Meters)
        {
            meters.Add(new JsonObject { ["b"] = Int(meter.Stake), ["cP"] = Int(meter.Points), ["tP"] = Int(meter.Total) });
        }

        return Frame(new JsonObject
        {
            ["cmd"] = Int(PlinkoWire.Subscribe),
            ["sid"] = Int(0),
            ["iF"] = JsonValue.Create(state.ShowTutorial),
            ["aBn"] = multipliers,
            ["bs"] = meters,
            ["Js"] = Rows(state.Jackpots),
        });
    }

    /// <summary>1304, the jackpots pushed; the client takes it only under its own gid (PlinkoController.ts:280-281).</summary>
    public static JsonArray Jackpots(IReadOnlyList<PlinkoJackpotShown> jackpots) =>
        Frame(new JsonObject
        {
            ["cmd"] = Int(PlinkoWire.UpdateJackpot),
            ["gid"] = Int(PlinkoWire.ClientGameId),
            ["Js"] = Rows(jackpots),
        });

    /// <summary>1901, a spin's answer (PlinkoController.ts:269-279, 519-542).</summary>
    public static JsonArray Spun(PlinkoSpun spin)
    {
        ArgumentNullException.ThrowIfNull(spin);
        var balls = new JsonArray();
        foreach (var ball in spin.Balls)
        {
            balls.Add(new JsonObject
            {
                ["bn"] = JsonValue.Create(ball.Multiplier),
                ["sP"] = JsonValue.Create(ball.BarCharge),
                ["wA"] = Int(ball.Won),
                ["p"] = Int(ball.MeterPoints),
            });
        }

        return Frame(new JsonObject
        {
            ["cmd"] = Int(PlinkoWire.Spin),
            ["sid"] = Int(spin.SpinId),
            ["iLw"] = JsonValue.Create(spin.HasWheel),
            ["mLw"] = JsonValue.Create(spin.WheelMultiplier),
            ["wALw"] = Int(spin.WheelWon),
            ["wMn1"] = JsonValue.Create(spin.HasFirstRound),
            ["wMn2"] = JsonValue.Create(spin.HasSecondRound),
            ["tWA"] = Int(spin.TotalWon),
            ["rs"] = balls,
        });
    }

    /// <summary>1903, a "Thử Vận May" that was taken: <c>w</c> says whether it opened the mini game (PlinkoController.ts:293-305).</summary>
    public static JsonArray Tried(bool won) =>
        Frame(new JsonObject { ["cmd"] = Int(PlinkoWire.TestLucky), ["w"] = JsonValue.Create(won) });

    /// <summary>
    /// 1908, a mini game whole: its first round under the key <c>"1"</c> and its second, when there is one, under <c>"2"</c>
    /// (PlinkoMiniGameData.ts:20-93). The keys are those strings — the client asks for them by name.
    /// </summary>
    public static JsonArray MiniGame(long spinId, IReadOnlyList<PlinkoLevelShown> first, IReadOnlyList<PlinkoLevelShown>? second)
    {
        ArgumentNullException.ThrowIfNull(first);
        var body = new JsonObject { ["cmd"] = Int(PlinkoWire.MiniGameInfo), ["sid"] = Int(spinId), ["1"] = Levels(spinId, first) };
        if (second is { Count: > 0 })
        {
            body["2"] = Levels(spinId, second);
        }

        return Frame(body);
    }

    /// <summary>
    /// 1907, one level's balls (PlinkoMiniGameData.ts:77-90). 🔴 The client drops what it already holds when the level starts and asks
    /// for nothing: every level's balls go out with the 1908 that announced them, or the level ends with no ball and the screen stands
    /// still (PlinkoMiniGameController.ts:152-161).
    /// </summary>
    /// <param name="round">1 the first round, 2 the second: the client's <c>id</c>.</param>
    /// <param name="level"><c>cLv</c>, counted from one.</param>
    public static JsonArray MiniGameBalls(int round, int level, IReadOnlyList<PlinkoBallShown> balls)
    {
        ArgumentNullException.ThrowIfNull(balls);
        ArgumentOutOfRangeException.ThrowIfLessThan(round, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(round, 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(level, 1);
        var rows = new JsonArray();
        foreach (var ball in balls)
        {
            rows.Add(new JsonObject
            {
                ["wA"] = Int(ball.Won),
                ["p"] = Int(ball.MeterPoints),
                ["sP"] = JsonValue.Create(ball.BarCharge),
                ["bn"] = JsonValue.Create(ball.Multiplier),
            });
        }

        return Frame(new JsonObject { ["cmd"] = Int(PlinkoWire.MiniGameBalls), ["id"] = Int(round), ["cLv"] = Int(level), ["rs"] = rows });
    }

    /// <summary>A spin that was refused, answered on its own command so the client frees its buttons (PlinkoController.ts:269-275).</summary>
    public static JsonArray SpinRefused(string words) => Refused(PlinkoWire.Spin, words);

    /// <summary>A "Thử Vận May" that was refused, answered on its own command (PlinkoController.ts:293-305).</summary>
    public static JsonArray TryRefused(string words) => Refused(PlinkoWire.TestLucky, words);

    /// <summary>1302, a message in a box for anything else.</summary>
    public static JsonArray Error(string words) => Refused(PlinkoWire.Error, words);

    private static JsonArray Refused(long command, string words)
    {
        ArgumentException.ThrowIfNullOrEmpty(words);
        return Frame(new JsonObject { ["cmd"] = Int(command), ["mgs"] = JsonValue.Create(words) });
    }

    private static JsonArray Levels(long spinId, IReadOnlyList<PlinkoLevelShown> levels)
    {
        var rows = new JsonArray();
        for (var index = 0; index < levels.Count; index++)
        {
            var level = levels[index];
            rows.Add(new JsonObject
            {
                ["sid"] = Int(spinId),
                ["cLv"] = Int(level.Level),
                ["nLv"] = Int(index + 1 < levels.Count ? levels[index + 1].Level : 0),
                ["iLw"] = JsonValue.Create(level.HasWheel),
                ["mLw"] = JsonValue.Create(level.WheelMultiplier),
                ["wALw"] = Int(level.WheelWon),
                ["tP"] = Int(level.MeterTotal),
                ["tWA"] = Int(level.Won),
                ["iJ"] = JsonValue.Create(level.Jackpot),
                ["jpM"] = Int(level.JackpotWon),
                ["nB"] = Int(level.Balls),
            });
        }

        return rows;
    }

    private static JsonArray Rows(IReadOnlyList<PlinkoJackpotShown> jackpots)
    {
        ArgumentNullException.ThrowIfNull(jackpots);
        var rows = new JsonArray();
        foreach (var jackpot in jackpots)
        {
            rows.Add(new JsonObject { ["b"] = Int(jackpot.Stake), ["J"] = Int(jackpot.Amount) });
        }

        return rows;
    }

    private static JsonArray Frame(JsonObject body) => [Int(5), body];

    private static JsonValue Int(long value) => JsonValue.Create(value);
}
