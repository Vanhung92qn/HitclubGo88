using Platform.Infrastructure.Games.TaiXiu.Classic;

namespace Platform.Infrastructure.Games.TaiXiu;

/// <summary>A share of a pop as the history shows it: the name the round showed, what it matched on the popped side, what it won.</summary>
public sealed record TaiXiuJackpotWinnerLine(string DisplayName, long Stake, long Won);

/// <summary>
/// One pop of Tài Xỉu's jackpot, of a round that ended: its session, the side that popped (1 Tài, 2 Xỉu), what popped, when it was
/// decided, what every name matched on that side together (every share's stake, not only the shares shown) and its largest shares.
/// </summary>
public sealed record TaiXiuJackpotPopLine(long Sid, short Gate, long Amount, DateTimeOffset At, long Matched, IReadOnlyList<TaiXiuJackpotWinnerLine> Winners);

/// <summary>A page of the history, newest first, and how many pops of rounds that ended each side has had.</summary>
public sealed record TaiXiuJackpotPage(IReadOnlyList<TaiXiuJackpotPopLine> Pops, long TaiPops, long XiuPops);

/// <summary>
/// Tài Xỉu's row of a lobby: the pool as the game has told it (<see cref="TaiXiuClassicJackpotHistoryStore.ReadShownPoolAsync"/>) and the dice
/// totals of its newest settled rounds, oldest first.
/// </summary>
public sealed record TaiXiuLobbyRow(long Amount, IReadOnlyList<int> Totals);
