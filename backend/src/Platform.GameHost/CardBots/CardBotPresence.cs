using System.Collections.Frozen;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.CardBots;

/// <summary>How many players a card game's table list shows in a pool besides those seated there.</summary>
internal interface ICardBotPresence
{
    /// <summary>The players shown at <paramref name="stake"/> and <paramref name="seats"/> of <paramref name="game"/> at <paramref name="now"/>; 0 for none.</summary>
    int Shown(ITableGame game, long stake, int seats, DateTimeOffset now);
}

/// <summary>
/// The players a card game's table list shows besides those seated (docs/THIET-KE-BOT-GAME-BAI.md §4.6; the owner
/// 2026-10-28: "không có người thì bot không chơi nhưng chọn bàn phải thấy bot"). A number in the lobby's answer and nothing
/// else: no table opens, no bot sits, nothing is written — so a lobby nobody plays in costs the server nothing. Whoever taps a
/// tile that shows players is matched into a table as always, and the bots of the game come and sit with them.
/// </summary>
/// <remarks>
/// <para>Shown only for a game whose bots are on (the admin's settings, as the director last read them) and that has bots
/// that play (<see cref="ICardBotGame"/>), at a stake its bots sit at — never a promise nobody keeps.</para>
/// <para>The shape: the admin's <c>list_peak</c> at the evening peak at the busiest stake; fewer toward the dearest stakes and
/// the cheapest (a bell over the stakes' order), fewer at the smaller table size, fewer in the small hours (the day's curve,
/// <see cref="BotAudience.OfDay"/>), and a slow shimmer of its own for each pool. A pure function of the time and the pool —
/// no draw, no state — so every lobby of every host shows the same number, and a number drifts, never jumps.</para>
/// </remarks>
internal sealed class CardBotPresence(Func<int, CardBotSettingsRow?> settingsOf, IEnumerable<ICardBotGame> botGames, TimeZoneInfo zone) : ICardBotPresence
{
    // Where the stakes are busiest, and how wide: a fraction of the way along the game's stakes (Tiến Lên: 1K–2K of 15).
    private const double BusiestAlong = 0.18;
    private const double WidthAlong = 0.18;

    // A table smaller than the game's largest shows this share of its players: most play the full table.
    private const double SmallerTable = 0.45;

    private readonly FrozenSet<int> _playing = botGames.Select(game => game.GameId).ToFrozenSet();

    public int Shown(ITableGame game, long stake, int seats, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (!_playing.Contains(game.GameId)
            || settingsOf(game.GameId) is not { Enabled: true, ListPeak: > 0 } on
            || (on.StakeMin is { } least && stake < least)
            || (on.StakeMax is { } most && stake > most))
        {
            return 0;
        }

        var stakes = game.Rules.Stakes;
        var index = stakes.IndexOf(stake);
        if (index < 0 || !game.Rules.TableSizes.Contains(seats))
        {
            return 0;
        }

        var span = Math.Max(1, stakes.Length - 1);
        var busiest = BusiestAlong * span;
        var width = Math.Max(1, WidthAlong * span);
        var byStake = Math.Exp(-((index - busiest) * (index - busiest)) / (2 * width * width));
        var bySize = seats == game.Rules.TableSizes.Max() ? 1 : SmallerTable;
        var shown = on.ListPeak * byStake * bySize * BotAudience.OfDay(now, zone) * Shimmer(game.GameId, index, seats, now);
        return Math.Max(0, (int)Math.Round(shown));
    }

    // Two slow sines, their phases from the pool: within about ±15%, and minutes to move a step. No HashCode: it is seeded per
    // process, and every host must show the same number.
    private static double Shimmer(int gameId, int stakeIndex, int seats, DateTimeOffset now)
    {
        var t = now.ToUnixTimeMilliseconds() / 1000.0;
        var phase = (gameId * 0.7) + (stakeIndex * 1.3) + (seats * 0.37);
        return 1.0 + (0.09 * Math.Sin((2 * Math.PI * t / 540.0) + phase)) + (0.06 * Math.Sin((2 * Math.PI * t / 1_620.0) + (phase * 1.9)));
    }
}
