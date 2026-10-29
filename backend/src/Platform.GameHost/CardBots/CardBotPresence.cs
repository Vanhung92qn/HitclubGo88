using System.Collections.Frozen;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.CardBots;

/// <summary>
/// How many bots SIT in a pool of a card game — a stake and a table size — and so how many players its table list shows
/// there besides the people (docs/THIET-KE-BOT-GAME-BAI.md §4.6, §4.7; the owner 2026-10-29: "hiển thị bao nhiêu thì bot ngồi
/// chờ sẵn bấy nhiêu"). The director seats that many, scaled to its reserve; the list counts the seats. Nothing here is shown
/// that nobody sits in.
/// </summary>
/// <remarks>
/// <para>None for a game whose bots are off (the admin's settings, as the director last read them) or do not play
/// (<see cref="ICardBotGame"/>), nor at a stake or size its bots do not sit at.</para>
/// <para>The shape: the admin's <c>list_peak</c> at the evening peak at the busiest stake; fewer toward the dearest stakes and
/// the cheapest (a bell over the stakes' order), fewer at the smaller table size, fewer in the small hours (the day's curve,
/// <see cref="BotAudience.OfDay"/>), and a slow shimmer of its own for each pool. A pure function of the time and the pool —
/// no draw, no state — so that every host wants the same, and a number drifts, never jumps.</para>
/// </remarks>
internal sealed class CardBotPresence(IEnumerable<ICardBotGame> botGames, TimeZoneInfo zone)
{
    // Where the stakes are busiest, and how wide: a fraction of the way along the game's stakes (Tiến Lên: 1K–2K of 15).
    private const double BusiestAlong = 0.18;
    private const double WidthAlong = 0.18;

    // A table smaller than the game's largest holds this share of the bots: most play the full table.
    private const double SmallerTable = 0.45;

    private readonly FrozenSet<int> _playing = botGames.Select(game => game.GameId).ToFrozenSet();

    /// <summary>The bots the pool holds at <paramref name="now"/>, before the director scales them to its reserve; 0 for none.</summary>
    public double Wanted(ITableGame game, CardBotSettingsRow? on, long stake, int seats, DateTimeOffset now)
    {
        var peak = AtPeak(game, on, stake, seats);
        return peak <= 0 ? 0 : peak * BotAudience.OfDay(now, zone) * Shimmer(game.GameId, game.Rules.Stakes.IndexOf(stake), seats, now);
    }

    /// <summary>The same at the evening's peak, with no shimmer: what the director measures its reserve against.</summary>
    public double AtPeak(ITableGame game, CardBotSettingsRow? on, long stake, int seats)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (!_playing.Contains(game.GameId)
            || on is not { Enabled: true, ListPeak: > 0 }
            || on.GameId != game.GameId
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
        return on.ListPeak * byStake * bySize;
    }

    // Two slow sines, their phases from the pool: within about ±15%, and minutes to move a step. No HashCode: it is seeded per
    // process, and every host must want the same.
    private static double Shimmer(int gameId, int stakeIndex, int seats, DateTimeOffset now)
    {
        var t = now.ToUnixTimeMilliseconds() / 1000.0;
        var phase = (gameId * 0.7) + (stakeIndex * 1.3) + (seats * 0.37);
        return 1.0 + (0.09 * Math.Sin((2 * Math.PI * t / 540.0) + phase)) + (0.06 * Math.Sin((2 * Math.PI * t / 1_620.0) + (phase * 1.9)));
    }
}
