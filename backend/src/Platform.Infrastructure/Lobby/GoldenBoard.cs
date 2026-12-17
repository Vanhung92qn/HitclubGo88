using System.Globalization;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.Infrastructure.Lobby;

/// <summary>One winner of the golden board: a name, the game it won at, what it won over the business day.</summary>
public sealed record GoldenEntry(string Name, string Game, long Amount);

/// <summary>
/// The daily golden board's rules (News &amp; Mail lane, Phase 2c; V485; lead's option E): Tài Xỉu's own ranking of the day — its real
/// players and the big names it already shows — and every other game's real players, the biggest first, at most <see cref="Lines"/>
/// lines, each naming the game. Every line is what that game's own board said, so the news never contradicts a game.
/// </summary>
public static class GoldenBoard
{
    /// <summary>Lines at the most.</summary>
    public const int Lines = 10;

    /// <summary>Tài Xỉu's name on the board — the history's "Dịch Vụ" for it too (HistoryRounds.ServiceOf(100)).</summary>
    public const string TaiXiu = "Tài Xỉu";

    /// <summary>
    /// A Tài Xỉu jackpot share's name on the board (the lead, 2026-12-18): never <see cref="TaiXiu"/>, which is its ranking's line — a
    /// player the ranking names and a pop paid is two lines, each what its own board says (the ranking; the game's jackpot history).
    /// </summary>
    public const string TaiXiuJackpot = "Hũ Tài Xỉu";

    /// <summary>Rounds one ranking read adds, as the lobby's ranking reads them (MiniGameRanking.RoundsPerRead).</summary>
    public const int TaiXiuRoundsPerRead = 100;

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>
    /// Tài Xỉu's top of a business day by the very rule of the lobby's ranking (MiniGameRanking.cs:146-152, 224-230): every round settled
    /// in [<paramref name="dayStart"/>, <paramref name="dayEnd"/>), read in pages by session number and summed by player; those who won,
    /// best first, level ones by the older player; <paramref name="count"/> at the most.
    /// </summary>
    public static async Task<IReadOnlyList<PlayerNet>> TaiXiuTopAsync(
        ITaiXiuRanking ranking, DateTimeOffset dayStart, DateTimeOffset dayEnd, int count, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ranking);
        var byPlayer = new Dictionary<long, (string DisplayName, long Net)>();
        var lastSid = 0L;
        RankingDelta added;
        do
        {
            added = await ranking.ReadNetWinningsAsync(dayStart, dayEnd, lastSid, TaiXiuRoundsPerRead, cancellationToken).ConfigureAwait(false);
            foreach (var player in added.Players)
            {
                var net = byPlayer.TryGetValue(player.PlayerId, out var known) ? known.Net + player.Net : player.Net;
                byPlayer[player.PlayerId] = (player.DisplayName, net);
            }

            lastSid = added.LastSid;
        }
        while (added.Rounds == TaiXiuRoundsPerRead);

        return [.. byPlayer
            .Where(player => player.Value.Net > 0)
            .OrderByDescending(player => player.Value.Net)
            .ThenBy(player => player.Key)
            .Take(count)
            .Select(player => new PlayerNet(player.Key, player.Value.DisplayName, player.Value.Net))];
    }

    /// <summary>The board's lines: those who won, the biggest first (level ones by game, then name), at most <see cref="Lines"/>.</summary>
    public static IReadOnlyList<GoldenEntry> Rank(IEnumerable<GoldenEntry> entries) =>
        [.. entries
            .Where(entry => entry.Amount > 0)
            .OrderByDescending(entry => entry.Amount)
            .ThenBy(entry => entry.Game, StringComparer.Ordinal)
            .ThenBy(entry => entry.Name, StringComparer.Ordinal)
            .Take(Lines)];

    public static string Title(DateOnly day) => $"Bảng vàng ngày {day.ToString("dd/MM", CultureInfo.InvariantCulture)}";

    /// <summary>The news's words: plain text, a line a winner — "tiền" in "đ", never "xu".</summary>
    public static string Content(DateOnly day, IReadOnlyList<GoldenEntry> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var rows = lines.Select((line, at) => $"{at + 1}. {line.Name} thắng {line.Amount.ToString("#,0", Vietnamese)}đ ở {line.Game}");
        return $"Những người thắng lớn nhất ngày {day.ToString("dd/MM", CultureInfo.InvariantCulture)}:\n" + string.Join("\n", rows);
    }
}
