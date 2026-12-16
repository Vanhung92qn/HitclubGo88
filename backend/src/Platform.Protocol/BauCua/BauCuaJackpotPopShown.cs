namespace Platform.Protocol.BauCua;

/// <summary>A name a pop was shared to, as a game's jackpot history shows it: its name, what it won, what it had on the gate.</summary>
public readonly record struct BauCuaJackpotWinnerShown(string DisplayName, long Won, long Stake);

/// <summary>A pop as a game's jackpot history shows it: when, the pool that popped, the result laid, and its winners.</summary>
public sealed record BauCuaJackpotPopShown(DateTimeOffset At, long Amount, IReadOnlyList<int> Results, IReadOnlyList<BauCuaJackpotWinnerShown> Winners);
